#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p Build
python3 -B Tests/fixture.py Build/fixture
swiftc -module-cache-path Build/cache Source/{Sessions,Index,Storage,Cleanup,ThreadActions,CleanupReview,Browse,Writes,Library,Style,Preview,Tree,Inspector,Sidebar,Window}.swift Tests/Deletion.swift Tests/main.swift -o Build/check
Build/check "$PWD/Build/fixture" "$@"
