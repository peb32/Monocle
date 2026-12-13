#!/bin/bash
# Usage: installer/macos.sh <version> <arm64|x64>   Run on macOS. Output: dist/Monocle-<version>-macos-<arch>.dmg
set -euo pipefail
cd "$(dirname "$0")/.."
version=$1 arch=$2
stage=dist/mac-$arch
app=$stage/Monocle.app
rm -rf "$stage"
mkdir -p "$app/Contents/Resources"
dotnet publish src -c Release -r "osx-$arch" --self-contained -p:PublishSingleFile=true -p:Version="$version" -p:DebugType=none -o "$app/Contents/MacOS"

iconset=dist/icon.iconset
mkdir -p "$iconset"
for s in 16 32 128 256; do
  sips -z $s $s src/Assets/icon.png --out "$iconset/icon_${s}x${s}.png" >/dev/null
  sips -z $((s * 2)) $((s * 2)) src/Assets/icon.png --out "$iconset/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/icon.icns"
cp LICENSE THIRD-PARTY-NOTICES.txt "$app/Contents/Resources/"

cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Monocle</string>
  <key>CFBundleIdentifier</key><string>io.github.monocle-screenshot</string>
  <key>CFBundleExecutable</key><string>Monocle</string>
  <key>CFBundleIconFile</key><string>icon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
EOF

# Ad-hoc signature. Set SIGN_IDENTITY to a Developer ID to sign for real; notarization is a separate step.
codesign --force --deep --sign "${SIGN_IDENTITY:--}" "$app"
codesign --verify --deep --strict "$app"
if [[ "$(uname -m)" == "${arch/x64/x86_64}" ]]; then "$app/Contents/MacOS/Monocle" --help >/dev/null; fi # proves the signed app starts
ln -s /Applications "$stage/Applications"
# hdiutil's own size estimate can be too small ("No space left on device"). Unused space is compressed away.
size=$(($(du -sm "$stage" | cut -f1) + 100))
hdiutil create -volname Monocle -srcfolder "$stage" -size "${size}m" -ov -format UDZO "dist/Monocle-$version-macos-$arch.dmg"
