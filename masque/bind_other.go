//go:build !darwin && !windows

package main

import "syscall"

// Android leaves the whole app out of its own VPN.
func control(string) func(string, string, syscall.RawConn) error { return nil }
