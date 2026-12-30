#!/bin/sh
# Builds dist/Sticker Bench.app and a zip of it. Use "mac/build.sh x64" for Intel Macs.
set -e
cd "$(dirname "$0")/.."
arch="${1:-arm64}"
PATH="$HOME/.dotnet:$PATH"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/StickerBench.csproj)
app="dist/Sticker Bench.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
dotnet publish mac/app -c Release -r "osx-$arch" --self-contained -p:PublishSingleFile=true -p:DebugType=none -o "$app/Contents/MacOS"
sed "s/VERSION/$version/" mac/Info.plist > "$app/Contents/Info.plist"
cp mac/AppIcon.icns "$app/Contents/Resources/"
# Without a paid Apple certificate this is only a local signature. Set SIGN_AS to use a real one.
find "$app/Contents/MacOS" -name '*.dylib' -exec codesign --force -s "${SIGN_AS:--}" {} \;
codesign --force -s "${SIGN_AS:--}" "$app"
codesign --verify --strict "$app"
zip="dist/StickerBench-mac-$arch.zip"
rm -f "$zip"
ditto -c -k --keepParent "$app" "$zip"
echo "Built $app ($version, $arch)"
