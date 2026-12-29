#!/bin/bash
# Builds the DNS tunnel (dnstt/) for one system: tools/build-dnstt.sh OS CPU FILE, for example darwin arm64 core/dnstt.
# A fourth word "server" builds the other end instead, which only the tests need: tools/build-dnstt.sh darwin arm64 core/dnstt-server server
# Needs Go 1.24 or newer. It is built without C, so any computer can build it for any system.
set -euo pipefail
cd "$(dirname "$0")/../dnstt"
case "$3" in /*) OUT=$3 ;; *) OUT="$OLDPWD/$3" ;; esac
# Without C, Go can't build for 32-bit Android. A static Linux program runs there as well.
OS=$1; if [ "$1 $2" = "android arm" ]; then OS=linux; fi
CGO_ENABLED=0 GOOS=$OS GOARCH=$2 GOARM=7 go build -o "$OUT" -trimpath -buildvcs=false -ldflags "-s -w -buildid=" "./${4:-}"
