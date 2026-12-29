# dnstt for V2Go

A small program that carries connections through a DNS tunnel to a [dnstt](https://www.bamsoftware.com/software/dnstt/) server. The app starts it next to the core and talks to it on a local port.

- `dns`, `noise`, `turbotunnel`, `dns.go`, `http.go`, `tls.go` and `utls.go` come from dnstt by David Fifield, in the copy of https://github.com/Mygod/dnstt (public domain, see `COPYING`). Only the import paths and the way a connection is opened in `utls.go` differ.
- `main.go` takes the settings as one line of JSON on standard input, so that no password shows in the list of processes. It ends when its standard input is closed. A broken tunnel is built again by itself.
- `resolvers.go` spreads the questions over several DNS servers and prefers those that answer.
- `ssh.go` is a local SOCKS5 server for tunnels that end at an SSH server.
- `bind_*.go` choose the network card, which keeps the tunnel out of the app's own VPN.

`../tools/build-dnstt.sh` builds it for every system. `go test ./...` also runs a complete tunnel on this computer.
