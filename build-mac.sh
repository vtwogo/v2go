#!/bin/bash
# Builds "dist/V2Go.app" for macOS. Runs on macOS; needs the .NET 10 SDK and Go 1.25.
# Usage: ./build-mac.sh [arm64|x64]
set -euo pipefail
cd "$(dirname "$0")"

ARCH=${1:-$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)}
V2RAY_VERSION=v5.53.0
XRAY_VERSION=v26.12.22
case $ARCH in
  arm64) NAME=macos-arm64-v8a
         V2RAY_SHA=75d0b4bf571b33aff8fb3eacb4a7ff16061a2d227503d75c5247852ef0958b15
         XRAY_SHA=c3557df4142391c5d10e9f05ef35bd7ed5ea0bb6e6d847eeb03ec350db2f130d ;;
  x64)   NAME=macos-64
         V2RAY_SHA=73e907f20355a6be16e4090c5c3693404f0c56b48a00111160cfafc874e1f317
         XRAY_SHA=feb840618e02b5df981a920f19b00222c5ff939dfde8e56ac2f7b2cf5a91e6da ;;
  *) echo "unknown architecture: $ARCH" >&2; exit 1 ;;
esac

# Downloads a core once and checks it: fetch FILE URL SHA256
sha() { shasum -a 256 "$1" | cut -d' ' -f1; }
fetch() {
  if [ -f "$1" ] && [ "$(sha "$1")" = "$3" ]; then return; fi
  mkdir -p "$(dirname "$1")"
  curl -fL --progress-bar -o "$1" "$2"
  [ "$(sha "$1")" = "$3" ] || { echo "checksum mismatch: $1" >&2; exit 1; }
}
V2RAY=core/$V2RAY_VERSION/v2ray-$NAME.zip
XRAY=core/$XRAY_VERSION/Xray-$NAME.zip
fetch "$V2RAY" "https://github.com/v2fly/v2ray-core/releases/download/$V2RAY_VERSION/v2ray-$NAME.zip" "$V2RAY_SHA"
fetch "$XRAY" "https://github.com/XTLS/Xray-core/releases/download/$XRAY_VERSION/Xray-$NAME.zip" "$XRAY_SHA"

APP="dist/V2Go.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources/core" "$APP/Contents/Resources/licenses"
dotnet publish src/V2Go.App -c Release -r "osx-$ARCH" --self-contained -o "$APP/Contents/MacOS" --nologo -v q -p:PublishSingleFile=true -p:DebugType=none
clang -O2 -Wall -Werror -arch "${ARCH/x64/x86_64}" -mmacosx-version-min=14.0 -o "$APP/Contents/MacOS/proxy-helper" src/V2Go.App/Platform/Mac/proxy-helper.c
clang -O2 -Wall -Werror -arch "${ARCH/x64/x86_64}" -mmacosx-version-min=14.0 -framework SystemConfiguration -framework CoreFoundation -o "$APP/Contents/MacOS/tunnel-helper" src/V2Go.App/Platform/Mac/tunnel-helper.c
unzip -qo "$V2RAY" v2ray geoip.dat geosite.dat -d "$APP/Contents/Resources/core"
unzip -qo "$XRAY" xray -d "$APP/Contents/Resources/core"
for p in dnstt masque; do tools/build-go.sh $p darwin "${ARCH/x64/amd64}" "$APP/Contents/Resources/core/$p"; done
chmod +x "$APP/Contents/Resources/core/"{v2ray,xray,dnstt,masque}
cp THIRD-PARTY.md "$APP/Contents/Resources/"
cp src/V2Go.App/Assets/Fonts/OFL-*.txt "$APP/Contents/Resources/licenses/"
cp src/V2Go.App/Platform/Mac/app.icns "$APP/Contents/Resources/"
cat > "$APP/Contents/Info.plist" <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>V2Go</string>
  <key>CFBundleDisplayName</key><string>V2Go</string>
  <key>CFBundleIdentifier</key><string>app.v2go.desktop</string>
  <key>CFBundleExecutable</key><string>v2go</string>
  <key>CFBundleIconFile</key><string>app</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>1.0.5</string>
  <key>CFBundleVersion</key><string>6</string>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
P
# A local signature: enough for this Mac. Other Macs also want a Developer ID and notarization.
codesign --force --sign - "$APP/Contents/Resources/core/v2ray" "$APP/Contents/Resources/core/xray" "$APP/Contents/Resources/core/dnstt" "$APP/Contents/Resources/core/masque" "$APP/Contents/MacOS/"{proxy,tunnel}-helper
codesign --force --deep --sign - "$APP"
codesign --verify --deep --strict "$APP"
du -sh "$APP"
