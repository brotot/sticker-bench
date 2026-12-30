#!/bin/sh
# Builds the Swift part for Apple silicon and Intel. The project runs this by itself when the source changes.
set -e
out="$1"; src="$(cd "$(dirname "$0")" && pwd)/Bluetooth.swift"
mkdir -p "$(dirname "$out")"
for arch in arm64 x86_64; do
  swiftc -O -emit-library -module-name StickerBenchNative -target $arch-apple-macos14 -Xlinker -install_name -Xlinker @rpath/libStickerBenchNative.dylib "$src" -o "$out.$arch"
done
lipo -create "$out.arm64" "$out.x86_64" -output "$out"
rm "$out.arm64" "$out.x86_64"
