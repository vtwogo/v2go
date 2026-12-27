#!/bin/bash
# Builds both cores for 32-bit Android (most televisions) into core/android-armeabi-v7a. The projects themselves publish only 64-bit ones.
# Needs Go 1.27 and the Android NDK r27 (ANDROID_NDK_HOME). build-android.sh runs it when the files are missing.
set -euo pipefail
cd "$(dirname "$0")/.."
OUT="$PWD/core/android-armeabi-v7a"
CC=$(ls "${ANDROID_NDK_HOME:?set it to the folder of the Android NDK}"/toolchains/llvm/prebuilt/*/bin/armv7a-linux-androideabi24-clang)
export CC CGO_ENABLED=1 GOOS=android GOARCH=arm GOARM=7
SOURCE=$(mktemp -d)
trap 'rm -rf "$SOURCE"' EXIT
mkdir -p "$OUT"
# build NAME REPOSITORY TAG COMMIT LDFLAGS
build() {
  git -c advice.detachedHead=false clone -q --depth 1 -b "$3" "https://github.com/$2" "$SOURCE/$1"
  [ "$(git -C "$SOURCE/$1" rev-parse HEAD)" = "$4" ] || { echo "$2: $3 is not the expected commit" >&2; exit 1; }
  (cd "$SOURCE/$1" && go build -o "$OUT/lib$1.so" -trimpath -buildvcs=false -ldflags "$5 -s -w -buildid=" ./main)
}
build xray XTLS/Xray-core v26.12.22 cb0b20ee851d7fd68a903756b0c6ae3cd6486349 "-X github.com/xtls/xray-core/core.build=cb0b20e -checklinkname=0"
build v2ray v2fly/v2ray-core v5.53.0 b53bebbb859f2970e99432d53047a1bb8620e987 ""
