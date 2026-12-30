package main

import (
	"encoding/binary"
	"net"
	"strings"
	"syscall"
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
				result = syscall.SetsockoptInt(syscall.Handle(fd), syscall.IPPROTO_IPV6, 31, i.Index) // IPV6_UNICAST_IF
				return
			}
			var swapped [4]byte // IP_UNICAST_IF, and only this one, wants the number in network byte order
			binary.BigEndian.PutUint32(swapped[:], uint32(i.Index))
			result = syscall.SetsockoptInt(syscall.Handle(fd), syscall.IPPROTO_IP, 31, int(int32(binary.LittleEndian.Uint32(swapped[:]))))
		})
		if err != nil {
			return err
		}
		return result
	}
}
