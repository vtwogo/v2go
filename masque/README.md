# WARP over HTTP/2 for V2Go

A small program that carries connections through Cloudflare's WARP in the way its own apps fall back to: IP packets inside one HTTP/2 connection on port 443. Networks that cut off WireGuard often let it through. The app starts it next to the core and talks to it on a local SOCKS5 port, for TCP and UDP.

- `main.go` takes the settings as one line of JSON on standard input and ends when its standard input is closed.
- `tunnel.go` keeps the connection. The server is recognised by its public key, not by a name, so the name in the TLS greeting can be any.
- `socks.go` is the local SOCKS5 server on a network stack inside the program (gVisor's, through wireguard-go).
- `bind_*.go` choose the network card, which keeps the tunnel out of the app's own VPN.

How WARP uses HTTP/2 was learned from [usque](https://github.com/Diniboy1123/usque) and [connect-ip-go](https://github.com/Diniboy1123/connect-ip-go) (both MIT). Cloudflare has not documented it.

`../tools/build-go.sh` builds it for every system. `go test .` runs a complete tunnel on this computer.
