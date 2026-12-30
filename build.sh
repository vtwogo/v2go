#!/bin/bash
# Builds dist/V2Go-windows-<arch>.zip. Runs on macOS, Linux or Windows (Git Bash); needs the .NET 10 SDK and Go 1.25.
# Usage: ./build.sh [x64|arm64]
set -euo pipefail
cd "$(dirname "$0")"

ARCH=${1:-x64}
V2RAY_VERSION=v5.53.0
XRAY_VERSION=v26.12.22
case $ARCH in
  x64)   NAME=windows-64
         V2RAY_SHA=46ee170d031ea3be79cc583e61e6335a612e4c87925deed2a7179b0a5fb79f60
         XRAY_SHA=911102b2e68f91e38c44a54081657c25c586a1f4119a809b68e24c2e382a369d ;;
  arm64) NAME=windows-arm64-v8a
         V2RAY_SHA=163da0c80166f313fd73a36bc4faf16f43f4c25efe4625ce2bb55388d99fd36e
         XRAY_SHA=7617ed02a0cbe8c1257d042b3adc0ce480df148fbd60dce72259341e606811db ;;
  *) echo "unknown architecture: $ARCH" >&2; exit 1 ;;
esac

sha() { if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }
# Downloads a core once and checks it: fetch FILE URL SHA256
fetch() {
  if [ -f "$1" ] && [ "$(sha "$1")" = "$3" ]; then return; fi
  mkdir -p "$(dirname "$1")"
  curl -fL --progress-bar -o "$1" "$2"
  [ "$(sha "$1")" = "$3" ] || { echo "checksum mismatch: $1" >&2; exit 1; }
}
# Both cores are pinned by version and checksum. v2ray runs everything it can; Xray adds REALITY, XTLS Vision, XHTTP and VLESS encryption.
V2RAY=core/$V2RAY_VERSION/v2ray-$NAME.zip
XRAY=core/$XRAY_VERSION/Xray-$NAME.zip
fetch "$V2RAY" "https://github.com/v2fly/v2ray-core/releases/download/$V2RAY_VERSION/v2ray-$NAME.zip" "$V2RAY_SHA"
fetch "$XRAY" "https://github.com/XTLS/Xray-core/releases/download/$XRAY_VERSION/Xray-$NAME.zip" "$XRAY_SHA"

OUT="dist/windows-$ARCH/V2Go"
ZIP="V2Go-windows-$ARCH.zip"
rm -rf "dist/windows-$ARCH" "dist/$ZIP"
dotnet publish src/V2Go.App -c Release -r "win-$ARCH" --self-contained -o "$OUT" --nologo -v q \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
mv "$OUT/v2go.exe" "$OUT/V2Go.exe"
rm -f "$OUT"/*.pdb
mkdir -p "$OUT/core" "$OUT/licenses"
unzip -qo "$V2RAY" v2ray.exe geoip.dat geosite.dat -d "$OUT/core"
unzip -qo "$XRAY" xray.exe wintun.dll -d "$OUT/core"
for p in dnstt masque; do tools/build-go.sh $p windows "${ARCH/x64/amd64}" "$OUT/core/$p.exe"; done
unzip -qo "$XRAY" LICENSE-Wintun -d "$OUT/licenses"
cp THIRD-PARTY.md "$OUT/"
cp src/V2Go.App/Assets/Fonts/OFL-*.txt "$OUT/licenses/"
if command -v zip >/dev/null; then (cd "dist/windows-$ARCH" && zip -qr "../$ZIP" "V2Go"); else powershell -NoProfile -Command "Compress-Archive 'dist/windows-$ARCH/V2Go' 'dist/$ZIP'"; fi
ls -lh "dist/$ZIP"
