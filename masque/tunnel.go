package main

import (
	"bufio"
	"context"
	"crypto/ecdsa"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"encoding/base64"
	"errors"
	"fmt"
	"io"
	"log"
	"math/big"
	"net"
	"net/http"
	"sync/atomic"
	"time"

	"golang.zx2c4.com/wireguard/tun"
)

const (
	// Where the request inside the connection goes; the same for everyone.
	target = "https://cloudflareaccess.com"
	// The only kind of capsule with a packet in it.
	datagram = 0
	// Larger than any packet of the tunnel. A longer capsule means that the stream has lost its place.
	longest = 1 << 16
)

type identity struct {
	certificate tls.Certificate
	server      *ecdsa.PublicKey
}

func newIdentity(key, server string) (*identity, error) {
	der, err := base64.StdEncoding.DecodeString(key)
	if err != nil {
		return nil, fmt.Errorf("key: %w", err)
	}
	own, err := x509.ParseECPrivateKey(der)
	if err != nil {
		return nil, fmt.Errorf("key: %w", err)
	}
	if der, err = base64.StdEncoding.DecodeString(server); err != nil {
		return nil, fmt.Errorf("server key: %w", err)
	}
	any, err := x509.ParsePKIXPublicKey(der)
	if err != nil {
		return nil, fmt.Errorf("server key: %w", err)
	}
	public, ok := any.(*ecdsa.PublicKey)
	if !ok {
		return nil, errors.New("server key: not of the expected kind")
	}
	// Only the key in it counts, but it has to be valid now, also after weeks of running.
	now := time.Now()
	certificate, err := x509.CreateCertificate(rand.Reader, &x509.Certificate{SerialNumber: big.NewInt(0), NotBefore: now.Add(-24 * time.Hour), NotAfter: now.Add(365 * 24 * time.Hour)}, &x509.Certificate{}, &own.PublicKey, own)
	if err != nil {
		return nil, err
	}
	return &identity{tls.Certificate{Certificate: [][]byte{certificate}, PrivateKey: own}, public}, nil
}

func (id *identity) tls(name string) *tls.Config {
	return &tls.Config{
		Certificates: []tls.Certificate{id.certificate}, ServerName: name, NextProtos: []string{"h2"}, MinVersion: tls.VersionTLS12,
		InsecureSkipVerify: true, // the key is compared instead, which is stricter
		VerifyConnection: func(s tls.ConnectionState) error {
			if len(s.PeerCertificates) == 0 {
				return errors.New("the server has shown no certificate")
			}
			if key, ok := s.PeerCertificates[0].PublicKey.(*ecdsa.PublicKey); !ok || !key.Equal(id.server) {
				return errors.New("this is not the server of the config")
			}
			return nil
		},
	}
}

// connect opens the tunnel: one CONNECT request whose two bodies carry the packets.
func connect(ctx context.Context, c config, id *identity) (io.WriteCloser, io.ReadCloser, func(), error) {
	var conn atomic.Pointer[tls.Conn]
	transport := &http.Transport{
		ForceAttemptHTTP2: true, DisableCompression: true,
		// Finds out that the network has changed underneath.
		HTTP2: &http.HTTP2Config{SendPingTimeout: 10 * time.Second, PingTimeout: 8 * time.Second, MaxReceiveBufferPerStream: 4 << 20, MaxReceiveBufferPerConnection: 4 << 20},
		DialTLSContext: func(ctx context.Context, _, _ string) (net.Conn, error) {
			raw, err := (&net.Dialer{Timeout: 8 * time.Second, Control: control(c.Interface)}).DialContext(ctx, "tcp", c.Server)
			if err != nil {
				return nil, err
			}
			over := tls.Client(raw, id.tls(c.Name))
			shake, done := context.WithTimeout(ctx, 10*time.Second)
			defer done()
			if err := over.HandshakeContext(shake); err != nil {
				raw.Close()
				return nil, err
			}
			conn.Store(over)
			return over, nil
		},
	}
	stop := func() {
		if one := conn.Load(); one != nil {
			one.Close()
		}
		transport.CloseIdleConnections()
	}
	body, packets := io.Pipe()
	request, err := http.NewRequestWithContext(ctx, http.MethodConnect, target, body)
	if err != nil {
		return nil, nil, nil, err
	}
	request.Host, request.ContentLength = request.URL.Host+":443", -1
	request.Header = http.Header{"User-Agent": {""}, "Cf-Connect-Proto": {"cf-connect-ip"}, "Pq-Enabled": {"false"}}
	late := time.AfterFunc(20*time.Second, stop)
	answer, err := transport.RoundTrip(request)
	late.Stop()
	if err == nil && answer.StatusCode/100 != 2 {
		answer.Body.Close()
		err = fmt.Errorf("the server answered %s", answer.Status)
	}
	if err != nil {
		packets.Close()
		stop()
		return nil, nil, nil, err
	}
	return packets, answer.Body, stop, nil
}

// appendNumber writes a number in the form of QUIC: the two highest bits tell how many bytes it takes.
func appendNumber(b []byte, n int) []byte {
	switch {
	case n < 1<<6:
		return append(b, byte(n))
	case n < 1<<14:
		return append(b, byte(n>>8)|0x40, byte(n))
	default:
		return append(b, byte(n>>24)|0x80, byte(n>>16), byte(n>>8), byte(n))
	}
}

func readNumber(r *bufio.Reader) (uint64, error) {
	first, err := r.ReadByte()
	if err != nil {
		return 0, err
	}
	n := uint64(first & 0x3f)
	for range 1<<(first>>6) - 1 {
		b, err := r.ReadByte()
		if err != nil {
			return 0, err
		}
		n = n<<8 | uint64(b)
	}
	return n, nil
}

// receive hands the packets of the server to the device until the connection ends.
func receive(from io.Reader, device tun.Device) error {
	r := bufio.NewReaderSize(from, 64<<10)
	buffer := make([]byte, longest)
	for {
		kind, err := readNumber(r)
		if err != nil {
			return err
		}
		length, err := readNumber(r)
		if err != nil {
			return err
		}
		if length > longest {
			return errors.New("the server sent something unreadable")
		}
		packet := buffer[:length]
		if _, err := io.ReadFull(r, packet); err != nil {
			return err
		}
		if kind != datagram || length == 0 {
			continue
		}
		if _, err := device.Write([][]byte{packet}, 0); err != nil {
			log.Printf("masque: packet: %v", err) // a strange one; the next may be fine
		}
	}
}

// outgoing reads the device all the time. What comes while there is no connection is lost, as on any network, and sent again by those who care.
func outgoing(device tun.Device, mtu int) <-chan []byte {
	out := make(chan []byte, 512)
	go func() {
		defer close(out)
		for {
			b, sizes := make([]byte, mtu+64), []int{0}
			if _, err := device.Read([][]byte{b}, sizes, 0); err != nil {
				return
			}
			select {
			case out <- b[:sizes[0]]:
			default: // too fast for the connection
			}
		}
	}()
	return out
}

// send joins packets that are waiting anyway, which saves many small writes.
func send(to io.Writer, packets <-chan []byte, ended <-chan struct{}) error {
	b := make([]byte, 0, 64<<10)
	for {
		select {
		case <-ended:
			return nil
		case p, ok := <-packets:
			if !ok {
				return errors.New("the device is closed")
			}
			b = b[:0]
			for {
				b = append(appendNumber(append(b, datagram), len(p)), p...)
				if len(b) > 48<<10 {
					break
				}
				select {
				case p = <-packets:
					if p != nil {
						continue
					}
				default:
				}
				break
			}
			if _, err := to.Write(b); err != nil {
				return err
			}
		}
	}
}

// keep holds the tunnel open and builds it again after it broke.
func keep(ctx context.Context, c config, id *identity, device tun.Device) {
	packets := outgoing(device, c.MTU)
	wait := time.Second
	for ctx.Err() == nil {
		to, from, stop, err := connect(ctx, c, id)
		if err != nil {
			log.Printf("masque: %v", err)
			select {
			case <-ctx.Done():
			case <-time.After(wait):
			}
			wait = min(wait*2, 15*time.Second)
			continue
		}
		wait = time.Second
		log.Print("masque: tunnel is open")
		ended := make(chan struct{})
		go func() {
			if err := receive(from, device); err != nil && ctx.Err() == nil {
				log.Printf("masque: %v", err)
			}
			close(ended)
			to.Close()
		}()
		send(to, packets, ended)
		stop()
		from.Close()
		<-ended
	}
}
