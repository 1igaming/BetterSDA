#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"

rm -rf "$DIST_DIR"
mkdir -p "$DIST_DIR"

"$ROOT_DIR/scripts/build-macos-dmg.sh" osx-arm64
"$ROOT_DIR/scripts/build-macos-dmg.sh" osx-x64
"$ROOT_DIR/scripts/build-windows-release.sh" win-x64

shasum -a 256 \
  "$DIST_DIR/BetterSDA-macOS-osx-arm64.dmg" \
  "$DIST_DIR/BetterSDA-macOS-osx-x64.dmg" \
  "$DIST_DIR/BetterSDA-win-x64.zip" > "$DIST_DIR/SHA256SUMS.txt"

rm -f "$DIST_DIR/.DS_Store"

echo "Latest release artifacts created in $DIST_DIR"
