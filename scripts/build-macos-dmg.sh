#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$ROOT_DIR/SteamDesktopAuthenticator.MacGui/SteamDesktopAuthenticator.MacGui.csproj"
RID="${1:-osx-arm64}"
APP_NAME="BetterSDA"
PUBLISH_DIR="$ROOT_DIR/SteamDesktopAuthenticator.MacGui/bin/Release/net8.0/$RID/publish"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/$APP_NAME-$RID.app"
DMG_PATH="$DIST_DIR/${APP_NAME}-macOS-$RID.dmg"
ICON_ICNS="$ROOT_DIR/SteamDesktopAuthenticator.MacGui/Assets/AppIcon.icns"
PLIST_TEMPLATE="$ROOT_DIR/SteamDesktopAuthenticator.MacGui/Packaging/Info.plist"

mkdir -p "$DIST_DIR"

dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true

rm -rf "$APP_BUNDLE"
mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"
cp "$PUBLISH_DIR/SteamDesktopAuthenticator.MacGui" "$APP_BUNDLE/Contents/MacOS/$APP_NAME"
chmod +x "$APP_BUNDLE/Contents/MacOS/$APP_NAME"
cp "$ICON_ICNS" "$APP_BUNDLE/Contents/Resources/AppIcon.icns"
cp "$PLIST_TEMPLATE" "$APP_BUNDLE/Contents/Info.plist"
codesign --force --deep --sign - "$APP_BUNDLE"
codesign --verify --deep "$APP_BUNDLE"

if [[ "$RID" == "osx-arm64" ]]; then
  rm -rf "$DIST_DIR/$APP_NAME.app"
  cp -R "$APP_BUNDLE" "$DIST_DIR/$APP_NAME.app"
fi

hdiutil create -volname "$APP_NAME" -srcfolder "$APP_BUNDLE" -ov -format UDZO "$DMG_PATH"
echo "Created: $DMG_PATH"
