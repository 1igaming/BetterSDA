#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$ROOT_DIR/SteamDesktopAuthenticator.MacGui/SteamDesktopAuthenticator.MacGui.csproj"
RID="${1:-win-x64}"
DIST_DIR="$ROOT_DIR/dist"
PUBLISH_DIR="$ROOT_DIR/SteamDesktopAuthenticator.MacGui/bin/Release/net8.0/$RID/publish"
OUTPUT_DIR="$DIST_DIR/BetterSDA-$RID"
ZIP_PATH="$DIST_DIR/BetterSDA-$RID.zip"

mkdir -p "$DIST_DIR"

dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true

rm -rf "$OUTPUT_DIR"
mkdir -p "$OUTPUT_DIR"
cp "$PUBLISH_DIR/SteamDesktopAuthenticator.MacGui.exe" "$OUTPUT_DIR/BetterSDA.exe"

export OUTPUT_DIR
export ZIP_PATH

python3 - <<'PY'
import os
import zipfile

root = os.environ["OUTPUT_DIR"]
zip_path = os.environ["ZIP_PATH"]

with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    for dirpath, _, filenames in os.walk(root):
        for filename in filenames:
            full = os.path.join(dirpath, filename)
            rel = os.path.relpath(full, os.path.dirname(root))
            zf.write(full, rel)
PY

echo "Created: $ZIP_PATH"
