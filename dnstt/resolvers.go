package main

import (
	"context"
	"errors"
	"fmt"
	"net"
	"net/url"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	utls "github.com/refraction-networking/utls"
	"v2go/dnstt/turbotunnel"
)

// How many questions in a row may stay without an answer before a DNS server is hardly used any more.
const patience = 12

type resolver struct {
	net.PacketConn
	addr   net.Addr
	silent atomic.Int32
}

type packet struct {
	data []byte
	from net.Addr
}

// resolvers is a net.PacketConn over several DNS servers.
type resolvers struct {
	all    []*resolver
	next   atomic.Uint32
	in     chan packet
	done   chan struct{}
	closer sync.Once
}

func openResolver(text string) (*resolver, error) {
	u, err := url.Parse(text)
	if err != nil {
		return nil, err
	}
	switch strings.ToLower(u.Scheme) {
	case "https":
		c, err := NewHTTPPacketConn(NewUTLSRoundTripper(nil, &utls.HelloChrome_Auto), text, 16)
		return &resolver{PacketConn: c, addr: turbotunnel.DummyAddr{}}, err
	case "tls":
		c, err := NewTLSPacketConn(u.Host, func(ctx context.Context, network, addr string) (net.Conn, error) {
			return utlsDialContext(ctx, network, addr, nil, &utls.HelloChrome_Auto)
		})
		return &resolver{PacketConn: c, addr: turbotunnel.DummyAddr{}}, err
	case "udp":
		host, port, err := net.SplitHostPort(u.Host)
		if err != nil {
			return nil, err
		}
		if ip, ok := settings.Hosts[host]; ok {
			host = ip
		}
		addr, err := net.ResolveUDPAddr("udp", net.JoinHostPort(host, port))
		if err != nil {
			return nil, err
		}
		network := "udp4"
		if addr.IP.To4() == nil {
			network = "udp6"
		}
		c, err := (&net.ListenConfig{Control: control(settings.Interface)}).ListenPacket(context.Background(), network, ":0")
		return &resolver{PacketConn: c, addr: addr}, err
	}
	return nil, fmt.Errorf("unknown kind of DNS server: %s", u.Scheme)
}

func openResolvers(list []string) (net.PacketConn, error) {
	r := &resolvers{in: make(chan packet, 256), done: make(chan struct{})}
	var failures []error
	var lock sync.Mutex
	var wait sync.WaitGroup
	for _, text := range list { // at the same time, as one that can't be reached takes long to fail
		wait.Add(1)
		go func() {
			defer wait.Done()
			one, err := openResolver(text)
			lock.Lock()
			defer lock.Unlock()
			if err != nil {
				failures = append(failures, err)
				return
			}
			r.all = append(r.all, one)
		}()
	}
	wait.Wait()
	if len(r.all) == 0 {
		return nil, errors.Join(append(failures, errors.New("no DNS server can be used"))...)
	}
	for _, one := range r.all {
		go r.receive(one)
	}
	return r, nil
}

func (r *resolvers) receive(one *resolver) {
	for {
		buf := make([]byte, 4096)
		n, from, err := one.ReadFrom(buf)
		if err != nil {
			select {
			case <-r.done:
				return
			case <-time.After(200 * time.Millisecond): // such as "port unreachable" on Windows
				if errors.Is(err, net.ErrClosed) {
					return
				}
				continue
			}
		}
		one.silent.Store(0)
		select {
		case r.in <- packet{buf[:n], from}:
		case <-r.done:
			return
		}
	}
}

// pick takes the servers in turn and passes over silent ones, but asks those now and then too.
func (r *resolvers) pick() *resolver {
	n := r.next.Add(1)
	if n%16 != 0 {
		for i := range r.all {
			if one := r.all[(int(n)+i)%len(r.all)]; one.silent.Load() < patience {
				return one
			}
		}
	}
	return r.all[int(n/16+n)%len(r.all)]
}

func (r *resolvers) WriteTo(p []byte, _ net.Addr) (int, error) {
	one := r.pick()
	one.silent.Add(1)
	if _, err := one.WriteTo(p, one.addr); err != nil {
		select {
		case <-r.done:
			return 0, err
		default: // a lost question; KCP sends it again, perhaps through another server
			one.silent.Add(patience)
		}
	}
	return len(p), nil
}

func (r *resolvers) ReadFrom(p []byte) (int, net.Addr, error) {
	select {
	case one := <-r.in:
		return copy(p, one.data), one.from, nil
	case <-r.done:
		return 0, nil, net.ErrClosed
	}
}

func (r *resolvers) Close() error {
	r.closer.Do(func() {
		close(r.done)
		for _, one := range r.all {
			one.Close()
		}
	})
	return nil
}

func (r *resolvers) LocalAddr() net.Addr              { return turbotunnel.DummyAddr{} }
func (r *resolvers) SetDeadline(time.Time) error      { return errors.ErrUnsupported }
func (r *resolvers) SetReadDeadline(time.Time) error  { return errors.ErrUnsupported }
func (r *resolvers) SetWriteDeadline(time.Time) error { return errors.ErrUnsupported }
