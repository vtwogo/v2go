#!/bin/bash
# Builds dist/V2Go-android-arm64.apk for phones or, with "tv", dist/V2Go-android-tv.apk: 32-bit, as most televisions are, and it runs on old phones too.
# Needs the .NET 10 SDK with the android workload, Go 1.25, the Android SDK (platform 36) and Java 17 or 21.
# The app is signed with signing/v2go.keystore, which is made the first time. Keep that folder: Android accepts updates only with the same key.
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-phone}" in
  phone) CPU=arm64 FILE=dist/V2Go-android-arm64.apk ;;
  tv) CPU=arm FILE=dist/V2Go-android-tv.apk ;;
  *) echo "usage: $0 [phone|tv]" >&2; exit 1 ;;
esac

V2RAY_VERSION=v5.53.0
XRAY_VERSION=v26.12.22
NAME=android-arm64-v8a
V2RAY_SHA=28517513a1f3f93a5c1ac0ef0d14514b765948c6bbdc04f4309cb23061e1c71b
XRAY_SHA=ba5dd0993cb79f43f061cdc786d1b01bd7476782696d787b4e43388daf129373
export ANDROID_HOME=${ANDROID_HOME:-$HOME/Library/Android/sdk}
export JAVA_HOME=${JAVA_HOME:-$(/usr/libexec/java_home -v 21 2>/dev/null || true)}
[ -x "$JAVA_HOME/bin/keytool" ] || { echo "Java 17 or 21 not found; set JAVA_HOME" >&2; exit 1; }
TOOLS=$(ls "$ANDROID_HOME/build-tools" | grep '^3[56]' | sort -V | tail -1)

sha() { if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }
# Downloads a core once and checks it: fetch FILE URL SHA256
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
CORE="$PWD/core/$NAME"
mkdir -p "$CORE"
unzip -qo "$V2RAY" v2ray geoip.dat geosite.dat -d "$CORE" && mv "$CORE/v2ray" "$CORE/libv2ray.so"
unzip -qo "$XRAY" xray -d "$CORE" && mv "$CORE/xray" "$CORE/libxray.so"

LISTS=$CORE
if [ $CPU = arm ]; then
  CORE="$PWD/core/android-armeabi-v7a"
  [ -f "$CORE/libxray.so" ] && [ -f "$CORE/libv2ray.so" ] || tools/build-cores-arm.sh
fi

for p in dnstt masque; do tools/build-go.sh $p android $CPU "$CORE/lib$p.so"; done

if [ ! -f signing/v2go.keystore ]; then
  mkdir -p signing && chmod 700 signing
  (umask 077; LC_ALL=C tr -dc 'A-Za-z0-9' < <(head -c 4096 /dev/urandom) | head -c 32 > signing/password)
  "$JAVA_HOME/bin/keytool" -genkeypair -keystore signing/v2go.keystore -storetype PKCS12 -alias v2go -keyalg RSA -keysize 4096 -validity 20000 -dname "CN=v2go" -storepass:file signing/password
fi
export V2GO_KEY="$(cat signing/password)"
OUT=dist/android
rm -rf "$OUT" "$FILE" src/V2Go.App/bin/android # a half-made package would be taken as finished
dotnet publish src/V2Go.App -c Release -p:AppOs=android -o "$OUT" --nologo -v q -p:DebugType=none \
  -p:AndroidCpu=$CPU -p:CoreFiles="$CORE" -p:ListFiles="$LISTS" -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" -p:AndroidSdkBuildToolsVersion="$TOOLS" \
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$PWD/signing/v2go.keystore" -p:AndroidSigningKeyAlias=v2go \
  -p:AndroidSigningStorePass=env:V2GO_KEY -p:AndroidSigningKeyPass=env:V2GO_KEY
mv "$OUT"/app.v2go-Signed.apk "$FILE"
rm -rf "$OUT"
"$ANDROID_HOME/build-tools/$TOOLS/apksigner" verify "$FILE"
ls -lh "$FILE"
