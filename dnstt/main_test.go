package main

import (
	"bytes"
	"crypto/ed25519"
	"crypto/rand"
	"encoding/pem"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"testing"
	"time"

	"golang.org/x/crypto/ssh"
	"v2go/dnstt/noise"
)

const domain = "t.example.com"

func freeUDP(t *testing.T) string {
	c, err := net.ListenPacket("udp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	return c.LocalAddr().String()
}

// server runs dnstt-server as the only DNS server between both ends.
type server struct{ program, key, at, to string }

func newServer(t *testing.T, to string) (*server, string) {
	folder := t.TempDir()
	s := &server{filepath.Join(folder, "server.exe"), filepath.Join(folder, "key"), freeUDP(t), to}
	if out, err := exec.Command("go", "build", "-o", s.program, "./server").CombinedOutput(); err != nil {
		t.Fatalf("%v %s", err, out)
	}
	key, err := noise.GeneratePrivkey()
	if err != nil {
		t.Fatal(err)
	}
	os.WriteFile(s.key, []byte(noise.EncodeKey(key)), 0600)
	return s, noise.EncodeKey(noise.PubkeyFromPrivkey(key))
}

func (s *server) run(t *testing.T) (stop func()) {
	c := exec.Command(s.program, "-udp", s.at, "-privkey-file", s.key, domain, s.to)
	if err := c.Start(); err != nil {
		t.Fatal(err)
	}
	stop = func() { c.Process.Kill(); c.Wait() }
	t.Cleanup(stop)
	return stop
}

func client(t *testing.T, c config) string {
	c.Listen, c.Domain = "127.0.0.1:0", domain
	l, handle, err := start(c)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { l.Close() })
	go serve(l, handle)
	return l.Addr().String()
}

func web(t *testing.T) (*httptest.Server, []byte) {
	body := make([]byte, 200_000)
	rand.Read(body)
	w := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) { w.Write(body) }))
	t.Cleanup(w.Close)
	return w, body
}

func get(t *testing.T, transport *http.Transport, url string, want []byte) error {
	transport.DisableKeepAlives = true
	r, err := (&http.Client{Transport: transport, Timeout: 45 * time.Second}).Get(url)
	if err != nil {
		return err
	}
	defer r.Body.Close()
	got, err := io.ReadAll(r.Body)
	if err == nil && !bytes.Equal(got, want) {
		err = fmt.Errorf("%d bytes are not the ones sent", len(got))
	}
	return err
}

func TestCarriesConnectionsAndComesBack(t *testing.T) {
	w, body := web(t)
	s, key := newServer(t, w.Listener.Addr().String())
	stop := s.run(t)
	// The first DNS server never answers and the second one is closed.
	silent, _ := net.ListenPacket("udp", "127.0.0.1:0")
	defer silent.Close()
	at := client(t, config{PubKey: key, Resolvers: []string{"udp://" + silent.LocalAddr().String(), "udp://" + freeUDP(t), "udp://dns.example:" + port(s.at)}, Hosts: map[string]string{"dns.example": "127.0.0.1"}})
	for i := 0; i < 2; i++ {
		if err := get(t, &http.Transport{}, "http://"+at, body); err != nil {
			t.Fatal(err)
		}
	}
	stop()
	time.Sleep(500 * time.Millisecond)
	s.run(t)
	started := time.Now()
	for get(t, &http.Transport{}, "http://"+at, body) != nil {
		if time.Since(started) > 90*time.Second {
			t.Fatal("the tunnel did not come back")
		}
		time.Sleep(time.Second)
	}
	t.Logf("back after %v", time.Since(started))
}

func port(at string) string { _, p, _ := net.SplitHostPort(at); return p }

// sshServer knows one user and opens every connection it is asked for.
func sshServer(t *testing.T, password string, key ssh.PublicKey) string {
	_, private, _ := ed25519.GenerateKey(rand.Reader)
	host, _ := ssh.NewSignerFromKey(private)
	c := &ssh.ServerConfig{
		PasswordCallback: func(m ssh.ConnMetadata, p []byte) (*ssh.Permissions, error) {
			if m.User() == "me" && string(p) == password {
				return nil, nil
			}
			return nil, fmt.Errorf("no")
		},
		PublicKeyCallback: func(m ssh.ConnMetadata, k ssh.PublicKey) (*ssh.Permissions, error) {
			if bytes.Equal(k.Marshal(), key.Marshal()) {
				return nil, nil
			}
			return nil, fmt.Errorf("no")
		},
	}
	c.AddHostKey(host)
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { l.Close() })
	go serve(l, func(n net.Conn) {
		_, channels, requests, err := ssh.NewServerConn(n, c)
		if err != nil {
			return
		}
		go ssh.DiscardRequests(requests)
		for one := range channels {
			var to struct {
				Host     string
				Port     uint32
				From     string
				FromPort uint32
			}
			ssh.Unmarshal(one.ExtraData(), &to)
			remote, err := net.Dial("tcp", net.JoinHostPort(to.Host, fmt.Sprint(to.Port)))
			if err != nil {
				one.Reject(ssh.ConnectionFailed, "")
				continue
			}
			channel, more, _ := one.Accept()
			go ssh.DiscardRequests(more)
			go func() { io.Copy(channel, remote); channel.CloseWrite() }()
			go func() { io.Copy(remote, channel); remote.Close() }()
		}
	})
	return l.Addr().String()
}

func TestTunnelsThatEndAtSSH(t *testing.T) {
	w, body := web(t)
	_, private, _ := ed25519.GenerateKey(rand.Reader)
	signer, _ := ssh.NewSignerFromKey(private)
	block, _ := ssh.MarshalPrivateKeyWithPassphrase(private, "", []byte("phrase"))
	s, key := newServer(t, sshServer(t, "right", signer.PublicKey()))
	s.run(t)
	for name, c := range map[string]struct {
		ssh sshConfig
		ok  bool
	}{
		"password": {sshConfig{User: "me", Password: "right"}, true},
		"key":      {sshConfig{User: "me", Key: string(pem.EncodeToMemory(block)), Passphrase: "phrase"}, true},
		"wrong":    {sshConfig{User: "me", Password: "wrong"}, false},
	} {
		t.Run(name, func(t *testing.T) {
			at := client(t, config{PubKey: key, Resolvers: []string{"udp://" + s.at}, SSH: &c.ssh})
			proxy := &http.Transport{Proxy: http.ProxyURL(parse("socks5://" + at))}
			for i := 0; i < 2; i++ {
				if err := get(t, proxy, w.URL, body); (err == nil) != c.ok {
					t.Fatal(err)
				}
			}
			if err := get(t, proxy, "http://127.0.0.1:1", nil); err == nil {
				t.Fatal("a closed port answered")
			}
		})
	}
}

func TestSettingsThatCannotWork(t *testing.T) {
	for _, c := range []config{{Domain: "", PubKey: "00"}, {Domain: domain, PubKey: "xyz"}, {Domain: domain, PubKey: key64, SSH: &sshConfig{Key: "nothing"}}} {
		c.Listen = "127.0.0.1:0"
		if l, _, err := start(c); err == nil {
			l.Close()
			t.Errorf("%+v was taken", c)
		}
	}
}

const key64 = "0000111122223333444455556666777788889999aaaabbbbccccddddeeeeffff"

func parse(s string) *url.URL { u, _ := url.Parse(s); return u }
