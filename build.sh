#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
destination="${1:-$PWD/Build}"
out="$destination/会话文件树.app"
mkdir -p Build/cache Build/AppIcon.iconset "$out/Contents/MacOS" "$out/Contents/Resources"
cp Info.plist "$out/Contents/Info.plist"
plutil -lint "$out/Contents/Info.plist"
swiftc -module-cache-path Build/cache Icon.swift -o Build/Icon
Build/Icon "$PWD/Build/AppIcon.iconset" "$out/Contents/Resources/AppIcon.icns"
swiftc -swift-version 5 -target "$(uname -m)-apple-macosx14.0" -O -whole-module-optimization -module-cache-path Build/cache Source/*.swift -o Build/SessionTree
cp Build/SessionTree "$out/Contents/MacOS/SessionTree"
codesign --force --sign - --identifier local.SessionTree.CodexFiles "$out"
codesign --verify --strict --verbose=2 "$out"
printf '已生成 %s\n' "$out"
