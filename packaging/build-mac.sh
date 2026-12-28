#!/bin/bash
# Builds "File System Tool.app" for Apple silicon and Intel. Must run on a Mac (needs codesign).
# Usage: packaging/build-mac.sh [arm64] [x64]      Output: dist/
set -euo pipefail
cd "$(dirname "$0")/.."

archs=("$@"); [ $# -gt 0 ] || archs=(arm64 x64)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' FileSystemTool.csproj)

iconset=$(mktemp -d)/icon.iconset
mkdir -p "$iconset" dist
for size in 16 32 128 256 512; do
    sips -z $size $size icon.png --out "$iconset/icon_${size}x${size}.png" >/dev/null
    sips -z $((size * 2)) $((size * 2)) icon.png --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done

for arch in "${archs[@]}"; do
    app="dist/$arch/File System Tool.app"
    rm -rf "$app"
    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
    dotnet publish FileSystemTool.csproj -c Release -r "osx-$arch" --self-contained true \
        -p:DebugType=none -o "$app/Contents/MacOS"
    sed "s/@VERSION@/$version/" packaging/Info.plist > "$app/Contents/Info.plist"
    iconutil -c icns "$iconset" -o "$app/Contents/Resources/icon.icns"
    # Ad-hoc signature: required to run on Apple silicon, but not a notarized Developer ID.
    codesign --force --deep --sign - "$app"
    codesign --verify --deep "$app"
    ditto -c -k --keepParent "$app" "dist/FileSystemTool-mac-$arch.zip"
    echo "Built dist/FileSystemTool-mac-$arch.zip"
done
