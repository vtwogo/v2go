package main

import (
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"log"
	"net"
	"strconv"
	"sync"
	"time"

	"golang.org/x/crypto/ssh"
)

type sshConfig struct {
	User       string `json:"user"`
	Password   string `json:"password"`
	Key        string `json:"key"`
	Passphrase string `json:"passphrase"`
}

// sshTunnel is one SSH connection through the DNS tunnel, for all connections of the app.
type sshTunnel struct {
	mu      sync.Mutex
	current *ssh.Client
	open    func() (net.Conn, error)
	config  *ssh.ClientConfig
}

func newSSH(c sshConfig, open func() (net.Conn, error)) (*sshTunnel, error) {
	var auth []ssh.AuthMethod
	if c.Key != "" {
		var signer ssh.Signer
		var err error
		if c.Passphrase != "" {
			signer, err = ssh.ParsePrivateKeyWithPassphrase([]byte(c.Key), []byte(c.Passphrase))
		} else {
			signer, err = ssh.ParsePrivateKey([]byte(c.Key))
		}
		if err != nil {
			return nil, fmt.Errorf("SSH key: %w", err)
		}
		auth = append(auth, ssh.PublicKeys(signer))
	}
	if c.Password != "" {
		auth = append(auth, ssh.Password(c.Password), ssh.KeyboardInteractive(func(_, _ string, questions []string, _ []bool) ([]string, error) {
			answers := make([]string, len(questions))
			for i := range answers {
				answers[i] = c.Password
			}
			return answers, nil
		}))
	}
	return &sshTunnel{open: open, config: &ssh.ClientConfig{
		User: c.User, Auth: auth,
		// Noise has already proven that this is the server of the public key, and links carry no SSH host key.
		HostKeyCallback: ssh.InsecureIgnoreHostKey(),
	}}, nil
}

func (s *sshTunnel) client() (*ssh.Client, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.current != nil {
		return s.current, nil
	}
	conn, err := s.open()
	if err != nil {
		return nil, err
	}
	late := time.AfterFunc(handshakeTimeout, func() { conn.Close() })
	c, channels, requests, err := ssh.NewClientConn(conn, "dnstt", s.config)
	if !late.Stop() && err == nil {
		err = errors.New("the SSH server did not answer in time")
	}
	if err != nil {
		conn.Close()
		return nil, err
	}
	client := ssh.NewClient(c, channels, requests)
	s.current = client
	go func() {
		client.Wait()
		s.mu.Lock()
		defer s.mu.Unlock()
		if s.current == client {
			s.current = nil
		}
	}()
	return client, nil
}

// readRequest does the opening of SOCKS5 and returns the wanted address.
func readRequest(c net.Conn) (string, error) {
	b := make([]byte, 256)
	if _, err := io.ReadFull(c, b[:2]); err != nil {
		return "", err
	}
	if b[0] != 5 {
		return "", errors.New("not SOCKS5")
	}
	if _, err := io.ReadFull(c, b[:b[1]]); err != nil {
		return "", err
	}
	if _, err := c.Write([]byte{5, 0}); err != nil {
		return "", err
	}
	if _, err := io.ReadFull(c, b[:4]); err != nil {
		return "", err
	}
	command := b[1]
	var host string
	switch b[3] {
	case 1, 4:
		n := 4
		if b[3] == 4 {
			n = 16
		}
		if _, err := io.ReadFull(c, b[:n]); err != nil {
			return "", err
		}
		host = net.IP(b[:n]).String()
	case 3:
		if _, err := io.ReadFull(c, b[:1]); err != nil {
			return "", err
		}
		n := int(b[0])
		if _, err := io.ReadFull(c, b[:n]); err != nil {
			return "", err
		}
		host = string(b[:n])
	default:
		return "", errors.New("unknown kind of address")
	}
	if _, err := io.ReadFull(c, b[:2]); err != nil {
		return "", err
	}
	if command != 1 { // SSH carries TCP only
		c.Write([]byte{5, 7, 0, 1, 0, 0, 0, 0, 0, 0})
		return "", errors.New("only TCP")
	}
	return net.JoinHostPort(host, strconv.Itoa(int(binary.BigEndian.Uint16(b)))), nil
}

func (s *sshTunnel) serveSOCKS(local net.Conn) {
	local.SetDeadline(time.Now().Add(20 * time.Second))
	to, err := readRequest(local)
	if err != nil {
		local.Close()
		return
	}
	local.SetDeadline(time.Time{})
	client, err := s.client()
	var remote net.Conn
	if err == nil {
		remote, err = client.Dial("tcp", to)
	} else {
		log.Printf("dnstt: %v", err)
	}
	if err != nil {
		local.Write([]byte{5, 1, 0, 1, 0, 0, 0, 0, 0, 0})
		local.Close()
		return
	}
	local.Write([]byte{5, 0, 0, 1, 0, 0, 0, 0, 0, 0})
	join(local, remote)
}
