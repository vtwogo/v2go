package main

import (
	"net"
	"strings"
	"syscall"

	"golang.org/x/sys/unix"
)

func control(card string) func(string, string, syscall.RawConn) error {
	if card == "" {
		return nil
	}
	return func(network, _ string, c syscall.RawConn) error {
		i, err := net.InterfaceByName(card)
		if err != nil {
			return err
		}
		var result error
		err = c.Control(func(fd uintptr) {
			if strings.HasSuffix(network, "6") {
				result = unix.SetsockoptInt(int(fd), unix.IPPROTO_IPV6, unix.IPV6_BOUND_IF, i.Index)
			} else {
				result = unix.SetsockoptInt(int(fd), unix.IPPROTO_IP, unix.IP_BOUND_IF, i.Index)
			}
		})
		if err != nil {
			return err
		}
		return result
	}
}
