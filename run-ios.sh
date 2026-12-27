#!/bin/bash
# Shows the look of the app in the iPhone simulator; it can't connect there. Needs Xcode 26 and the .NET 10 SDK with the ios workload.
# usage: ./run-ios.sh [simulator name or id], by default the one that is open, or else "iPhone 17 Pro"
set -euo pipefail
cd "$(dirname "$0")"
export DEVELOPER_DIR=${DEVELOPER_DIR:-/Applications/Xcode.app/Contents/Developer}
PHONE=${1:-booted}
if [ "$PHONE" = booted ] && ! xcrun simctl list devices booted | grep -q Booted; then PHONE="iPhone 17 Pro"; fi
[ "$PHONE" = booted ] || xcrun simctl bootstatus "$PHONE" -b >/dev/null
dotnet build src/V2Go.App -c Debug -p:AppOs=ios --nologo -v q
open -a "$DEVELOPER_DIR/Applications/Simulator.app"
xcrun simctl install "$PHONE" src/V2Go.App/bin/ios/Debug/net10.0-ios26.0/iossimulator-arm64/v2go.app
xcrun simctl launch "$PHONE" app.v2go
