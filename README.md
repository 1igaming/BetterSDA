# Better SDA

Better Steam Desktop Authenticator with native desktop GUI builds for macOS and Windows, Steam Guard code generation, and a built-in TOTP vault.

> This project is not affiliated with Valve, Steam, or Scrap.TF.

## What this project is

The original SDA desktop app is Windows-only (`WinForms`).  
This repository keeps the original code and adds:

- `SteamDesktopAuthenticator.MacGui` - native-style Avalonia GUI for macOS
- `SteamDesktopAuthenticator.MacCli` - cross-platform CLI helper
- macOS packaging pipeline (`.app` + `.dmg`)

## Features

### Steam Guard

- Load from:
  - a `maFiles` directory with `manifest.json`
  - a directory containing plaintext `.maFile` files
  - a single plaintext `.maFile`
- Add `.maFile` files incrementally; selected files are stacked and persisted across restarts
- Generate current Steam Guard code
- Live refresh timer and progress indicator
- One-click copy to clipboard
- Passkey support for encrypted manifest workflows

### TOTP Vault

- Add and edit entries with:
  - label
  - issuer
  - secret
  - digits (6-8)
  - period
- Import TOTP from QR images or screenshots (`otpauth://` QR payload)
- Live TOTP generation with progress timer
- Copy current TOTP code to clipboard
- Local JSON storage for vault entries on macOS

## Security notes

- Running an authenticator on the same desktop used for browsing and downloads is inherently risky.
- If the machine is compromised, 2FA secrets can be exposed.
- Use strong device security, disk encryption, and regular backups.
- Back up your Steam recovery / revocation data and `maFiles`.

A static source audit summary is included in `SECURITY_AUDIT.md`.

## Project layout

- `Steam Desktop Authenticator` - original Windows app
- `lib/SteamAuth` - Steam auth library dependency
- `SteamDesktopAuthenticator.MacGui` - macOS GUI app
- `SteamDesktopAuthenticator.MacCli` - CLI app
- `scripts/build-macos-dmg.sh` - macOS app + DMG packaging script
- `scripts/build-windows-release.sh` - Windows zip packaging script

## Build requirements

- macOS 12+ (for running packaging scripts)
- .NET SDK 8+ (tested with newer SDKs)

## Local run

GUI:

```bash
dotnet run --project SteamDesktopAuthenticator.MacGui
```

CLI examples:

```bash
dotnet run --project SteamDesktopAuthenticator.MacCli -- list --mafiles-path "/path/to/maFiles"
dotnet run --project SteamDesktopAuthenticator.MacCli -- code --account "accountNameOrSteamId" --mafiles-path "/path/to/maFiles" --passkey "your-passkey"
```

## Build macOS release

Apple Silicon:

```bash
./scripts/build-macos-dmg.sh osx-arm64
```

Intel:

```bash
./scripts/build-macos-dmg.sh osx-x64
```

Output:

- `dist/BetterSDA-<rid>.app`
- `dist/BetterSDA.app` (arm64 convenience copy)
- `dist/BetterSDA-macOS-<rid>.dmg`

## Build Windows release

```bash
./scripts/build-windows-release.sh win-x64
```

Output:

- `dist/BetterSDA-win-x64/BetterSDA.exe`
- `dist/BetterSDA-win-x64.zip`

## Build latest-only release set

```bash
./scripts/build-latest-release.sh
```

This removes old artifacts in `dist` first, then builds the latest macOS (arm64/x64) and Windows releases.

## First launch on macOS

If Gatekeeper blocks the first run:

```bash
xattr -dr com.apple.quarantine "/Applications/BetterSDA.app"
```

or right-click the app and choose **Open**.

## Sponsorship

Sponsored by [sbox.trading](https://sbox.trading).
