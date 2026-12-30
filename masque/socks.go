package main

import (
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"net/netip"
	"strconv"
	"sync"
	"time"

	"golang.zx2c4.com/wireguard/tun/netstack"
)

// How long a UDP exchange may be silent.
const quiet = 60 * time.Second

// readAddress reads the kind of address, the address and the port, as SOCKS5 writes them.
func readAddress(r io.Reader) (string, error) {
	b := make([]byte, 257)
	if _, err := io.ReadFull(r, b[:1]); err != nil {
		return "", err
	}
	var host string
	switch b[0] {
	case 1, 4:
		n := 4
		if b[0] == 4 {
			n = 16
		}
		if _, err := io.ReadFull(r, b[:n]); err != nil {
			return "", err
		}
		host = net.IP(b[:n]).String()
	case 3:
		if _, err := io.ReadFull(r, b[:1]); err != nil {
			return "", err
		}
		n := int(b[0])
		if _, err := io.ReadFull(r, b[:n]); err != nil {
			return "", err
		}
		host = string(b[:n])
	default:
		return "", errors.New("unknown kind of address")
	}
	if _, err := io.ReadFull(r, b[:2]); err != nil {
		return "", err
	}
	return net.JoinHostPort(host, strconv.Itoa(int(binary.BigEndian.Uint16(b)))), nil
}

func reply(c net.Conn, code byte, at netip.AddrPort) {
	ip := at.Addr().As4()
	c.Write(binary.BigEndian.AppendUint16(append([]byte{5, code, 0, 1}, ip[:]...), at.Port()))
}

var nowhere = netip.AddrPortFrom(netip.IPv4Unspecified(), 0)

func serve(local net.Conn, stack *netstack.Net) {
	defer local.Close()
	local.SetDeadline(time.Now().Add(20 * time.Second))
	b := make([]byte, 256)
	if _, err := io.ReadFull(local, b[:2]); err != nil || b[0] != 5 {
		return
	}
	if _, err := io.ReadFull(local, b[:b[1]]); err != nil {
		return
	}
	local.Write([]byte{5, 0})
	if _, err := io.ReadFull(local, b[:3]); err != nil {
		return
	}
	command := b[1]
	to, err := readAddress(local)
	if err != nil {
		return
	}
	switch command {
	case 1:
		ctx, done := context.WithTimeout(context.Background(), 15*time.Second)
		remote, err := stack.DialContext(ctx, "tcp", to)
		done()
		if err != nil {
			reply(local, 4, nowhere)
			return
		}
		local.SetDeadline(time.Time{})
		reply(local, 0, nowhere)
		join(local, remote)
	case 3:
		associate(local, stack)
	default:
		reply(local, 7, nowhere)
	}
}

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

// associate carries UDP for as long as the connection that asked for it stays open.
func associate(local net.Conn, stack *netstack.Net) {
	port, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		reply(local, 1, nowhere)
		return
	}
	defer port.Close()
	reply(local, 0, port.LocalAddr().(*net.UDPAddr).AddrPort())
	local.SetDeadline(time.Time{})
	go func() { io.Copy(io.Discard, local); port.Close() }()

	var lock sync.Mutex
	open := map[string]net.Conn{}
	defer func() {
		lock.Lock()
		defer lock.Unlock()
		for _, c := range open {
			c.Close()
		}
	}()
	b := make([]byte, 64<<10)
	for {
		n, from, err := port.ReadFromUDPAddrPort(b)
		if err != nil {
			return
		}
		if n < 4 || b[2] != 0 { // no fragments
			continue
		}
		rest := &reader{b[3:n]}
		to, err := readAddress(rest)
		if err != nil {
			continue
		}
		head := append([]byte{0, 0, 0}, b[3:n-len(rest.b)]...)
		key := from.String() + ">" + to
		lock.Lock()
		remote := open[key]
		lock.Unlock()
		if remote == nil {
			ctx, done := context.WithTimeout(context.Background(), 5*time.Second)
			remote, err = stack.DialContext(ctx, "udp", to)
			done()
			if err != nil {
				continue
			}
			lock.Lock()
			open[key] = remote
			lock.Unlock()
			go func() {
				defer func() {
					remote.Close()
					lock.Lock()
					delete(open, key)
					lock.Unlock()
				}()
				answer := make([]byte, 64<<10)
				for {
					remote.SetReadDeadline(time.Now().Add(quiet))
					n, err := remote.Read(answer[copy(answer, head):])
					if err != nil {
						return
					}
					port.WriteToUDPAddrPort(answer[:len(head)+n], from)
				}
			}()
		}
		remote.Write(rest.b)
	}
}

type reader struct{ b []byte }

func (r *reader) Read(p []byte) (int, error) {
	if len(r.b) == 0 {
		return 0, io.EOF
	}
	n := copy(p, r.b)
	r.b = r.b[n:]
	return n, nil
}
