#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p Build/cache
root="$PWD"
tmp="$(mktemp -d "$root/Build/compat.XXXXXXXX")"
(cd "$tmp" && python3 -B "$root/Tests/fixture.py" Build/fixture)
swiftc -swift-version 5 -module-cache-path Build/cache \
  Source/{Sessions,Index,Storage,Cleanup,Browse,Writes}.swift Compatibility/main.swift -o "$tmp/check"
"$tmp/check" "$tmp/Build/fixture"
python3 -B Compatibility/multi_root.py "$tmp/check"
