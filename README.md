# V2Go

Website: **https://vtwogo.github.io/v2go/**

A best simple V2Ray for Windows, Xray for Windows, macOS, Android and Android TV. One dark look on every device, country flags, and two cores: [v2fly/v2ray-core](https://github.com/v2fly/v2ray-core) 5.53.0, with [Xray](https://github.com/XTLS/Xray-core) 26.12.22 used automatically for REALITY and the other features v2fly does not have. 

## Download

| Device | File |
| --- | --- |
| Android phone | [V2Go-android-arm64.apk](https://github.com/vtwogo/v2go/releases/latest/download/V2Go-android-arm64.apk) |
| Android TV and older phones | [V2Go-android-tv.apk](https://github.com/vtwogo/v2go/releases/latest/download/V2Go-android-tv.apk) |
| Windows 10 and 11 | [V2Go-windows-x64.zip](https://github.com/vtwogo/v2go/releases/latest/download/V2Go-windows-x64.zip) |
| Mac with Apple silicon | [V2Go-mac-apple.zip](https://github.com/vtwogo/v2go/releases/latest/download/V2Go-mac-apple.zip) |
| Mac with Intel | [V2Go-mac-intel.zip](https://github.com/vtwogo/v2go/releases/latest/download/V2Go-mac-intel.zip) |

Every version is on the [Releases](https://github.com/vtwogo/v2go/releases) page.

## Usage

1. On Windows, unzip `V2Go-windows-x64.zip` into a permanent folder and run `V2Go.exe`. There is nothing to install.
2. Copy a link, a JSON config (v2ray, Xray or sing-box) or a subscription address, then press **Paste** on the configs page (or <kbd>Ctrl</kbd>+<kbd>V</kbd>). QR pictures work too.
3. Press the connect button on the home page.

Closing the window keeps the app in the taskbar tray. To quit, right-click its icon.

### Mac

Needs macOS 14 or later. Paste with <kbd>⌘</kbd>+<kbd>V</kbd>. Closing the window keeps the app in the menu bar, and <kbd>⌘</kbd>+<kbd>Q</kbd> quits.

- The app sets the Mac's system proxy and puts the previous setting back when it disconnects, so turn other VPNs off while you use it.
- The first connection asks for the Mac password to install a small helper that changes the proxy (`/Library/PrivilegedHelperTools/app.v2go.desktop.proxy`). Delete that file too if you remove the app completely.
- The app is signed locally, not with an Apple Developer ID, so macOS warns the first time you open it.

### Android

Needs Android 7 or later on a 64-bit ARM phone. The first connection asks for the VPN and notification permissions. All traffic goes through the VPN, and closing the app does not disconnect it; use the app or the button in the notification. QR codes can be scanned with the camera or read from a picture.

### Android TV

The TV file is 32-bit, because most TVs only run 32-bit apps. It also works on older phones. The app recognises a TV by itself: the tabs move to the top and everything works with the remote. The easiest way to add a config is a code: choose "Share with a code" on your phone, then type the code on the TV.

## What it supports

| | |
| --- | --- |
| Protocols | VLESS, VMess, Trojan (and `trojan-go` links), Shadowsocks (AEAD, 2022 and the older AES-CFB, AES-CTR, ChaCha20 and RC4-MD5 ciphers), Hysteria2 (with salamander obfs), WireGuard and WARP (`wireguard://` links and `.conf` text, with the noise of AmneziaWG), DNS tunnels with dnstt (`dnst://`, `dnstt://` and `slipnet://` links, over UDP, DoT or DoH, with SOCKS, SSH or Shadowsocks behind) |
| Transports | TCP, WebSocket, HTTPUpgrade, gRPC, XHTTP, HTTP/2, mKCP, QUIC |
| Security | TLS, uTLS, REALITY, XTLS Vision, VLESS encryption |

**Free WARP:** in the add menu the app can make an anonymous WARP account for the device, after showing what that means and Cloudflare's terms. The private key stays on the device. It then tries several Cloudflare addresses and takes the first one that also holds for a few seconds. Many networks cut WireGuard off right after it begins; there the app makes the account anew for WARP's other way, which looks like any HTTPS connection. Where Cloudflare's address for accounts is blocked, a function of the database passes the request on (see [database](database/README.md)). This way of registering is not documented by Cloudflare for other programs and may stop working; existing configs are not affected.

**Connect inside WARP** (settings, Network): another config is reached through WARP. Sites see the country of that config, and the own network sees only WARP. If WARP fails, nothing goes out directly. It does not work for DNS tunnels, mKCP, QUIC, the older Shadowsocks ciphers, and Hysteria2 with an unchecked certificate; the app says so.

**Not supported:** Shadowsocks plugins, Hysteria2 obfs other than salamander, the extra encryption layer of trojan-go, AmneziaWG with changed packet headers, and DNS tunnels other than dnstt. These configs can be added, but they are disabled and the app says why. NPV Tunnel files (`npv`) are locked and only open in that app; V2Go recognises them and asks for the original link.

If a link has `allowInsecure`, the core cannot use uTLS with it, so ordinary TLS is used.

The app speaks nine languages. It asks on the first run, with the system language already selected.

## How it works

**Two modes.** By default the traffic of every app goes through the VPN (full tunnel). If you turn that off in the settings, V2Go only sets the system proxy.

- In full tunnel mode, a Mac asks for the password the first time, and Windows asks for administrator permission on every connection.
- DNS also goes through the tunnel and returns IPv4 addresses only.
- In system proxy mode, apps that ignore the system proxy have to be set by hand to the local ports: HTTP 10809 and SOCKS5 10808. For Telegram, the "Connect Telegram" button in the settings does this.

**Direct sites.** Choose your country in the settings, and its sites open without the server, from your own IP. They are recognised by country domain, IP address and geosite lists.

**Sharing the VPN.** Devices on the same Wi-Fi or hotspot can use the connection through an HTTP and SOCKS5 proxy on port 10810. The app shows the steps for each device. Apps that ignore the proxy do not go through it.

**Sharing a config.** "Share with a code" makes an 8-letter code that works for one hour; the config waits in the database encrypted, and the key is never sent there. If the database can't be reached, the app makes a long code starting with `v2go-` that contains the config itself. Treat it like a password.

## Build

You need the .NET 10 SDK. The scripts run on macOS, Linux and Windows (Git Bash).

```bash
./build.sh x64        # or arm64 → dist/V2Go-windows-<arch>.zip
./build-android.sh    # [phone|tv], needs Java 21, the Android SDK and the .NET android workload → dist/V2Go-android-arm64.apk or -tv.apk
./run-ios.sh          # shows the look in the iPhone simulator (Xcode 26 and the .NET ios workload); no VPN there yet
./build-mac.sh        # on macOS, [arm64|x64] → dist/V2Go.app
for p in dnstt masque; do tools/build-go.sh $p darwin arm64 CORE_DIR/$p; done; tools/build-go.sh dnstt/server darwin arm64 CORE_DIR/dnstt-server # the helpers, and the other end of dnstt for the tests
(cd dnstt && go test .) && (cd masque && go test .)
CORE_DIR=/folder/with/v2ray/xray/and/dat/files dotnet test tests/V2Go.Core.Tests
dotnet build tests/V2Go.App.Smoke && V2Go.App.Smoke PICTURES CORE_DIR # opens every page, connects, checks the proxy, writes pictures
```

- 32-bit Android cores are not published ready-made. `tools/build-cores-arm.sh` builds them from the official source (needs Go and the Android NDK).
- The Android signing key is kept in `signing/`, which is not in git. Back it up and keep it secret: without it you cannot update an installed app.

| Folder | What is in it |
| --- | --- |
| `src/V2Go.Core` | Reading links, building configs, running the cores, ping and subscriptions. Independent of the system |
| `dnstt` | The DNS tunnel, a small Go program that runs next to the core ([details](dnstt/README.md)) |
| `masque` | WARP over HTTP/2, another one ([details](masque/README.md)) |
| `src/V2Go.App` | The app (Avalonia). The parts for each system are in `Platform` |
| `src/V2Go.App/Languages` | The texts. A new language needs a file here, a line in `Strings.Languages` and a column in `src/V2Go.Core/countries.txt` |
| `website` | The landing page, with no build step. Download links and the GitHub address are at the top of `main.js`. A push to `main` publishes it on GitHub Pages, with the support address from the `SUPPORT` secret |
| `database` | Short codes and the number of users, on Supabase ([guide](database/README.md)) |

## Licence

V2Go is released under [GPL-3.0](LICENSE). Third-party components and their licences are listed in [THIRD-PARTY.md](THIRD-PARTY.md).
