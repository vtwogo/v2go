// WARP inside one HTTP/2 connection, for V2Go. See README.md.
package main

import (
	"bufio"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"net"
	"net/netip"
	"os"

	"golang.zx2c4.com/wireguard/tun/netstack"
)

type config struct {
	Listen    string   `json:"listen"`
	Server    string   `json:"server"` // address and port
	Name      string   `json:"name"`   // in the TLS greeting
	Key       string   `json:"key"`    // the own private key: base64 of SEC 1
	ServerKey string   `json:"serverKey"`
	Addresses []string `json:"addresses"`
	DNS       []string `json:"dns"`
	MTU       int      `json:"mtu"`
	Interface string   `json:"interface"`
}

func parse(all []string) (ips []netip.Addr, err error) {
	for _, a := range all {
		ip, err := netip.ParseAddr(a)
		if err != nil {
			return nil, err
		}
		ips = append(ips, ip)
	}
	return ips, nil
}

// start opens the local port and the tunnel, which end with ctx.
func start(ctx context.Context, c config) (net.Listener, error) {
	if c.MTU == 0 {
		c.MTU = 1280
	}
	id, err := newIdentity(c.Key, c.ServerKey)
	if err != nil {
		return nil, err
	}
	own, err := parse(c.Addresses)
	if err != nil || len(own) == 0 {
		return nil, fmt.Errorf("own addresses: %v", err)
	}
	dns, err := parse(c.DNS)
	if err != nil {
		return nil, fmt.Errorf("dns: %w", err)
	}
	listener, err := net.Listen("tcp", c.Listen)
	if err != nil {
		return nil, err
	}
	device, stack, err := netstack.CreateNetTUN(own, dns, c.MTU)
	if err != nil {
		listener.Close()
		return nil, err
	}
	go keep(ctx, c, id, device)
	go func() {
		for {
			one, err := listener.Accept()
			if err != nil {
				return
			}
			go serve(one, stack)
		}
	}()
	context.AfterFunc(ctx, func() { listener.Close(); device.Close() })
	return listener, nil
}

func main() {
	log.SetFlags(0)
	in := bufio.NewReader(os.Stdin)
	line, err := in.ReadBytes('\n')
	var c config
	if err == nil {
		err = json.Unmarshal(line, &c)
	}
	if err == nil {
		_, err = start(context.Background(), c)
	}
	if err != nil {
		log.Fatalf("masque: %v", err)
	}
	io.Copy(io.Discard, in) // until the app is gone
}
