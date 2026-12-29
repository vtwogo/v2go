// The client end of a DNS tunnel, for V2Go. See README.md.
package main

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log"
	"net"
	"os"
	"sync"
	"time"

	"github.com/xtaci/kcp-go/v5"
	"github.com/xtaci/smux"
	"v2go/dnstt/dns"
	"v2go/dnstt/noise"
	"v2go/dnstt/turbotunnel"
)

type config struct {
	Listen string `json:"listen"`
	Domain string `json:"domain"`
	PubKey string `json:"pubkey"`
	// "udp://1.1.1.1:53", "tls://dns.example:853" or "https://dns.example/dns-query"
	Resolvers []string `json:"resolvers"`
	// Addresses of the names in Resolvers. They can't be looked up later, when the tunnel itself answers such questions.
	Hosts     map[string]string `json:"hosts"`
	Interface string            `json:"interface"`
	SSH       *sshConfig        `json:"ssh"`
}

const (
	// A session without any answer for this long, or up to twice as long, is given up, and the next connection starts a new one.
	idleTimeout = 20 * time.Second
	keepAlive   = 5 * time.Second
	// Time for the handshake and for opening a stream, which waits for no answer but may meet a full queue.
	handshakeTimeout = 30 * time.Second
)

var settings config

// dial connects past the app's own VPN.
func dial(ctx context.Context, network, addr string) (net.Conn, error) {
	host, port, err := net.SplitHostPort(addr)
	if err != nil {
		return nil, err
	}
	if ip, ok := settings.Hosts[host]; ok {
		host = ip
	}
	return (&net.Dialer{Timeout: 10 * time.Second, Control: control(settings.Interface)}).DialContext(ctx, network, net.JoinHostPort(host, port))
}

// session is one tunnel: smux on Noise on KCP on DNS messages.
type session struct {
	*smux.Session
	close func()
}

func newSession(domain dns.Name, pubkey []byte) (*session, error) {
	mtu := dnsNameCapacity(domain) - 8 - 1 - numPadding - 1 // client id, padding length, padding, data length
	if mtu < 80 {
		return nil, fmt.Errorf("the domain %s is too long", domain)
	}
	transport, err := openResolvers(settings.Resolvers)
	if err != nil {
		return nil, err
	}
	pconn := NewDNSPacketConn(transport, turbotunnel.DummyAddr{}, domain)
	conn, err := kcp.NewConn2(turbotunnel.DummyAddr{}, nil, 0, 0, pconn)
	if err != nil {
		pconn.Close()
		transport.Close()
		return nil, err
	}
	stop := func() { conn.Close(); pconn.Close(); transport.Close() }
	conn.SetStreamMode(true)
	conn.SetNoDelay(0, 0, 0, 1) // no congestion window, only the fixed ones
	conn.SetWindowSize(turbotunnel.QueueSize/2, turbotunnel.QueueSize/2)
	if !conn.SetMtu(mtu) {
		stop()
		return nil, errors.New("MTU refused")
	}
	conn.SetDeadline(time.Now().Add(handshakeTimeout))
	rw, err := noise.NewClient(conn, pubkey)
	if err != nil {
		stop()
		return nil, fmt.Errorf("no answer through the DNS servers: %w", err)
	}
	conn.SetDeadline(time.Time{})
	c := smux.DefaultConfig()
	c.Version = 2
	c.KeepAliveInterval = keepAlive
	c.KeepAliveTimeout = idleTimeout
	c.MaxStreamBuffer = 1024 * 1024
	s, err := smux.Client(rw, c)
	if err != nil {
		stop()
		return nil, err
	}
	return &session{s, func() { s.Close(); stop() }}, nil
}

// tunnel keeps one session for all connections and builds a new one after it broke.
type tunnel struct {
	mu      sync.Mutex
	current *session
	make    func() (*session, error)
}

func (t *tunnel) open() (net.Conn, error) {
	t.mu.Lock()
	defer t.mu.Unlock()
	for try := 0; ; try++ {
		if t.current != nil && t.current.IsClosed() {
			t.current.close()
			t.current = nil
		}
		if t.current == nil {
			s, err := t.make()
			if err != nil {
				return nil, err
			}
			log.Printf("tunnel is open")
			t.current = s
		}
		stream, err := t.current.OpenStream()
		if err == nil {
			return stream, nil
		}
		t.current.close()
		t.current = nil
		if try == 1 {
			return nil, err
		}
	}
}

// join copies in both directions until both have ended.
func join(a, b net.Conn) {
	var both sync.WaitGroup
	one := func(to, from net.Conn) {
		defer both.Done()
		io.Copy(to, from)
		if half, ok := to.(interface{ CloseWrite() error }); ok {
			half.CloseWrite()
		} else {
			to.Close()
		}
	}
	both.Add(2)
	go one(a, b)
	go one(b, a)
	both.Wait()
	a.Close()
	b.Close()
}

func serve(listener net.Listener, handle func(net.Conn)) error {
	for {
		c, err := listener.Accept()
		if err != nil {
			return err
		}
		go handle(c)
	}
}

// start opens the local port and returns what serves it.
func start(c config) (net.Listener, func(net.Conn), error) {
	settings = c
	domain, err := dns.ParseName(c.Domain)
	if err != nil {
		return nil, nil, fmt.Errorf("domain: %w", err)
	}
	pubkey, err := noise.DecodeKey(c.PubKey)
	if err != nil {
		return nil, nil, fmt.Errorf("public key: %w", err)
	}
	listener, err := net.Listen("tcp", c.Listen)
	if err != nil {
		return nil, nil, err
	}
	t := &tunnel{make: func() (*session, error) { return newSession(domain, pubkey) }}
	if c.SSH != nil {
		s, err := newSSH(*c.SSH, t.open)
		if err != nil {
			listener.Close()
			return nil, nil, err
		}
		return listener, s.serveSOCKS, nil
	}
	return listener, func(local net.Conn) {
		remote, err := t.open()
		if err != nil {
			log.Printf("dnstt: %v", err)
			local.Close()
			return
		}
		join(local, remote)
	}, nil
}

func main() {
	log.SetFlags(0)
	in := bufio.NewReader(os.Stdin)
	line, err := in.ReadBytes('\n')
	var c config
	if err == nil {
		err = json.Unmarshal(line, &c)
	}
	if err != nil {
		log.Fatalf("dnstt: settings: %v", err)
	}
	listener, handle, err := start(c)
	if err != nil {
		log.Fatalf("dnstt: %v", err)
	}
	go func() { io.Copy(io.Discard, in); os.Exit(0) }() // the app is gone
	log.Fatalf("dnstt: %v", serve(listener, handle))
}

// dnsNameCapacity returns the number of bytes for encoded data beside domain in a DNS name. From dnstt.
func dnsNameCapacity(domain dns.Name) int {
	capacity := 255 - 1
	for _, label := range domain {
		capacity -= len(label) + 1
	}
	capacity = capacity * 63 / 64 // each label holds up to 63 bytes and needs one more
	return capacity * 5 / 8       // base32
}
