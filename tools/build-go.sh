#!/bin/bash
# Builds one of the small Go programs for one system: tools/build-go.sh FOLDER OS CPU FILE, for example dnstt darwin arm64 core/dnstt.
# The folders are dnstt, masque and, only for the tests, dnstt/server.
# Needs Go 1.25 or newer. They are built without C, so any computer can build them for any system.
set -euo pipefail
case "$4" in /*) OUT=$4 ;; *) OUT="$PWD/$4" ;; esac
cd "$(dirname "$0")/../$1"
# Without C, Go can't build for 32-bit Android. A static Linux program runs there as well.
OS=$2; if [ "$2 $3" = "android arm" ]; then OS=linux; fi
CGO_ENABLED=0 GOOS=$OS GOARCH=$3 GOARM=7 go build -o "$OUT" -trimpath -buildvcs=false -ldflags "-s -w -buildid=" .
