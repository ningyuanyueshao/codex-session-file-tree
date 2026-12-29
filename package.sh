#!/bin/bash
# Run on macOS with Apple Command Line Tools and Python 3.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p Build/release
stage="$(mktemp -d "$PWD/Build/release/package.XXXXXXXX")"
app="$stage/会话文件树.app"
version="$(plutil -extract CFBundleShortVersionString raw -o - Info.plist)"
archive="$PWD/Build/release/Codex-Session-Tree-v${version}-macOS-universal.zip"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" Build/AppIcon.iconset Build/cache
cp Info.plist "$app/Contents/Info.plist"
swiftc -module-cache-path Build/cache Icon.swift -o Build/Icon
Build/Icon "$PWD/Build/AppIcon.iconset" "$app/Contents/Resources/AppIcon.icns"
for arch in arm64 x86_64; do
  swiftc -swift-version 5 -target "${arch}-apple-macosx14.0" -O -whole-module-optimization \
    -module-cache-path Build/cache Source/*.swift -o "$stage/SessionTree-$arch"
done
executable="$app/Contents/MacOS/SessionTree"
lipo -create "$stage/SessionTree-arm64" "$stage/SessionTree-x86_64" -output "$executable"
lipo "$executable" -verify_arch arm64 x86_64
codesign --force --sign - --identifier local.SessionTree.CodexFiles "$app"
codesign --verify --all-architectures --strict --verbose=2 "$app"
python3 - "$app" "$archive" <<'PY'
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile
import sys
app, archive = map(Path, sys.argv[1:])
entries = ['Contents/Info.plist', 'Contents/MacOS/SessionTree',
           'Contents/Resources/AppIcon.icns', 'Contents/_CodeSignature/CodeResources']
with ZipFile(archive, 'w', compression=ZIP_DEFLATED, compresslevel=9) as package:
    for entry in entries:
        original = app/entry
        assert original.is_file() and not original.is_symlink()
        package.write(original, f'{app.name}/{entry}')
with ZipFile(archive) as package:
    assert package.testzip() is None
PY
mkdir "$stage/verify"
ditto -x -k "$archive" "$stage/verify"
unpacked="$stage/verify/会话文件树.app"
test -x "$unpacked/Contents/MacOS/SessionTree"
codesign --verify --strict --all-architectures "$unpacked"
lipo -archs "$unpacked/Contents/MacOS/SessionTree"
shasum -a 256 "$archive"
