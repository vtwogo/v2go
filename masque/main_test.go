package main

import (
	"bufio"
	"bytes"
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"encoding/base64"
	"encoding/binary"
	"io"
	"math/big"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"sync/atomic"
	"testing"
	"time"

	"golang.zx2c4.com/wireguard/tun"
	"golang.zx2c4.com/wireguard/tun/netstack"
)

func newKey(t *testing.T) (*ecdsa.PrivateKey, string, string) {
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	own, _ := x509.MarshalECPrivateKey(key)
	open, _ := x509.MarshalPKIXPublicKey(&key.PublicKey)
	return key, base64.StdEncoding.EncodeToString(own), base64.StdEncoding.EncodeToString(open)
}

// far is the other end: a server that takes the tunnel, with a page and a UDP echo at 10.9.0.1 behind it.
type far struct {
	at     string
	listen net.Listener
	conns  []net.Conn
	seen   atomic.Pointer[tls.ConnectionState]
	opened atomic.Int32
}

func newFar(t *testing.T, key *ecdsa.PrivateKey, at string, body []byte) *far {
	certificate, _ := x509.CreateCertificate(rand.Reader, &x509.Certificate{SerialNumber: big.NewInt(1), NotAfter: time.Now().Add(time.Hour)}, &x509.Certificate{}, &key.PublicKey, key)
	device, stack, err := netstack.CreateNetTUN([]netip.Addr{netip.MustParseAddr("10.9.0.1")}, nil, 1280)
	if err != nil {
		t.Fatal(err)
	}
	page, err := stack.ListenTCP(&net.TCPAddr{Port: 80})
	if err != nil {
		t.Fatal(err)
	}
	go http.Serve(page, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		n, _ := io.Copy(io.Discard, r.Body)
		w.Header().Set("Got", big.NewInt(n).String())
		w.Write(body)
	}))
	echo, err := stack.ListenUDP(&net.UDPAddr{Port: 7})
	if err != nil {
		t.Fatal(err)
	}
	go func() {
		b := make([]byte, 2000)
		for {
			n, from, err := echo.ReadFrom(b)
			if err != nil {
				return
			}
			echo.WriteTo(b[:n], from)
		}
	}()
	f := &far{}
	raw, err := net.Listen("tcp", at)
	if err != nil {
		t.Fatal(err)
	}
	f.at, f.listen = raw.Addr().String(), &remember{raw, f}
	packets := outgoing(device, 1280)
	s := &http.Server{
		TLSConfig: &tls.Config{Certificates: []tls.Certificate{{Certificate: [][]byte{certificate}, PrivateKey: key}}, ClientAuth: tls.RequireAnyClientCert, NextProtos: []string{"h2"}},
		Handler: http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			if r.Method != http.MethodConnect || r.Host != "cloudflareaccess.com:443" || r.Header.Get("cf-connect-proto") != "cf-connect-ip" {
				w.WriteHeader(400)
				return
			}
			f.seen.Store(r.TLS)
			f.opened.Add(1)
			w.WriteHeader(200)
			// Something of another kind comes first and has to be passed over.
			w.Write([]byte{0x41, 0x23, 3, 1, 2, 3})
			w.(http.Flusher).Flush()
			go receive(r.Body, device)
			send(flushing{w}, packets, r.Context().Done())
		}),
	}
	go s.ServeTLS(f.listen, "", "")
	t.Cleanup(func() { s.Close(); device.Close() })
	return f
}

type remember struct {
	net.Listener
	f *far
}

func (l *remember) Accept() (net.Conn, error) {
	c, err := l.Listener.Accept()
	if err == nil {
		l.f.conns = append(l.f.conns, c)
	}
	return c, err
}

type flushing struct{ w http.ResponseWriter }

func (f flushing) Write(b []byte) (int, error) {
	n, err := f.w.Write(b)
	f.w.(http.Flusher).Flush()
	return n, err
}

func near(t *testing.T, c config) string {
	ctx, stop := context.WithCancel(context.Background())
	t.Cleanup(stop)
	c.Listen, c.Addresses, c.Name = "127.0.0.1:0", []string{"10.9.0.2"}, "www.example.com"
	l, err := start(ctx, c)
	if err != nil {
		t.Fatal(err)
	}
	return l.Addr().String()
}

func get(at string, body []byte, wait time.Duration) (*http.Response, []byte, error) {
	proxy, _ := url.Parse("socks5://" + at)
	r, err := (&http.Client{Timeout: wait, Transport: &http.Transport{Proxy: http.ProxyURL(proxy), DisableKeepAlives: true}}).Post("http://10.9.0.1/", "", bytes.NewReader(body))
	if err != nil {
		return nil, nil, err
	}
	defer r.Body.Close()
	b, err := io.ReadAll(r.Body)
	return r, b, err
}

func TestCarriesTcpAndUdpAndComesBack(t *testing.T) {
	serverKey, _, serverOpen := newKey(t)
	ownKey, own, _ := newKey(t)
	body := make([]byte, 5_000_000)
	rand.Read(body)
	f := newFar(t, serverKey, "127.0.0.1:0", body)
	at := near(t, config{Server: f.at, Key: own, ServerKey: serverOpen})

	started := time.Now()
	r, got, err := get(at, body[:1_000_000], 40*time.Second)
	if err != nil || !bytes.Equal(got, body) || r.Header.Get("Got") != "1000000" {
		t.Fatalf("%v, %d bytes, %v", err, len(got), r)
	}
	t.Logf("6 MB in %v", time.Since(started))
	if s := f.seen.Load(); s.ServerName != "www.example.com" || !s.PeerCertificates[0].PublicKey.(*ecdsa.PublicKey).Equal(&ownKey.PublicKey) {
		t.Fatal("the server saw another name or key")
	}

	// UDP, two targets' worth of questions over one association
	c, err := net.Dial("tcp", at)
	if err != nil {
		t.Fatal(err)
	}
	c.Write([]byte{5, 1, 0})
	io.ReadFull(c, make([]byte, 2))
	c.Write([]byte{5, 3, 0, 1, 0, 0, 0, 0, 0, 0})
	answer := make([]byte, 10)
	if _, err := io.ReadFull(c, answer); err != nil || answer[1] != 0 {
		t.Fatal(err, answer)
	}
	u, _ := net.DialUDP("udp4", nil, &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: int(binary.BigEndian.Uint16(answer[8:]))})
	question := append([]byte{0, 0, 0, 1, 10, 9, 0, 1, 0, 7}, "hello"...)
	for range 3 {
		u.Write(question)
		u.SetReadDeadline(time.Now().Add(5 * time.Second))
		b := make([]byte, 100)
		n, err := u.Read(b)
		if err != nil || !bytes.Equal(b[:n], question) {
			t.Fatal(err, b[:n])
		}
	}
	c.Close()

	// The connection breaks.
	for _, one := range f.conns {
		one.Close()
	}
	started = time.Now()
	for {
		if _, got, err := get(at, nil, 5*time.Second); err == nil && bytes.Equal(got, body) {
			break
		}
		if time.Since(started) > 30*time.Second {
			t.Fatal("the tunnel did not come back")
		}
	}
	t.Logf("back after %v, opened %d times", time.Since(started), f.opened.Load())
}

func TestRefusesAnotherServer(t *testing.T) {
	serverKey, _, _ := newKey(t)
	_, own, _ := newKey(t)
	_, _, other := newKey(t)
	f := newFar(t, serverKey, "127.0.0.1:0", nil)
	if _, _, err := get(near(t, config{Server: f.at, Key: own, ServerKey: other}), nil, 3*time.Second); err == nil || f.opened.Load() != 0 {
		t.Fatal("it was taken", err)
	}
}

func TestNumbers(t *testing.T) {
	for _, n := range []int{0, 63, 64, 1280, 16383, 16384, 65536} {
		if got, err := readNumber(bufio.NewReader(bytes.NewReader(appendNumber(nil, n)))); err != nil || got != uint64(n) {
			t.Error(n, got, err)
		}
	}
}

func TestSettingsThatCannotWork(t *testing.T) {
	_, own, open := newKey(t)
	for _, c := range []config{{Key: "x", ServerKey: open, Addresses: []string{"10.0.0.1"}}, {Key: own, ServerKey: own, Addresses: []string{"10.0.0.1"}}, {Key: own, ServerKey: open}, {Key: own, ServerKey: open, Addresses: []string{"x"}}} {
		c.Listen = "127.0.0.1:0"
		if l, err := start(context.Background(), c); err == nil {
			l.Close()
			t.Errorf("%+v was taken", c)
		}
	}
}

var _ tun.Device
