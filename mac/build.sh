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
# Real signatures get a timestamp and the hardened runtime, which Apple's check (notarization) requires.
sign() {
  if [ -n "$SIGN_AS" ]; then codesign --force --timestamp --options runtime -s "$SIGN_AS" "$@"
  else codesign --force -s - "$@"; fi
}
find "$app/Contents/MacOS" -name '*.dylib' | while IFS= read -r lib; do sign "$lib"; done
sign --entitlements mac/StickerBench.entitlements "$app"
codesign --verify --strict "$app"
case "$arch" in arm64) kind=apple-silicon ;; *) kind=intel ;; esac
zip="dist/StickerBench-mac-$kind.zip"
rm -f "$zip"
ditto -c -k --keepParent "$app" "$zip"
# Set NOTARY_PROFILE to the name used with "xcrun notarytool store-credentials" to have Apple check the app.
if [ -n "$NOTARY_PROFILE" ]; then
  xcrun notarytool submit "$zip" --keychain-profile "$NOTARY_PROFILE" --wait
  xcrun stapler staple "$app"
  rm -f "$zip"
  ditto -c -k --keepParent "$app" "$zip"
fi
echo "Built $app ($version, $arch)"
