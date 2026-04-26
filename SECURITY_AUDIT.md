# Steam Desktop Authenticator Security Audit (quick static review)

This is a quick static review of the source tree in this repository snapshot plus the `SteamAuth` dependency fetched from the configured submodule URL.

## High-level result

No obvious credential-stealing/backdoor behavior was found in the reviewed code:

- No startup persistence hooks, scheduled tasks, or registry autorun writes.
- No execution of shell payloads (`cmd`, `powershell`, script runners).
- No hardcoded exfiltration endpoints beyond expected Steam and GitHub update APIs.
- No embedded wallet/crypto or unrelated telemetry endpoints.

## Network destinations found

- Steam APIs:
  - `https://api.steampowered.com/...`
  - `https://steamcommunity.com/...`
  - `https://store.steampowered.com/...`
- Update check:
  - `https://api.github.com/repos/Jessecar96/SteamDesktopAuthenticator/releases/latest`

## Security-relevant behavior

- maFiles can be encrypted with passphrase-derived key (PBKDF2 + Rijndael/AES-CBC).
- Session/access/refresh tokens are stored in account files and loaded into memory.
- Clipboard copy action exists for login tokens (user-initiated).

## Risk notes (important)

- This tool fundamentally reduces 2FA security on any compromised desktop host.
- Encryption uses legacy choices (RijndaelManaged + 8-byte salt + 50k PBKDF2 rounds), which are weaker than modern defaults.
- Auto-update logic opens a URL from release metadata and does not perform package signature verification in-app.

## Recommended hardening for production use

1. Use macOS Keychain or platform secure storage for secrets/passkeys.
2. Increase KDF strength and move to modern AES APIs with authenticated encryption metadata strategy.
3. Add signed-release verification (hash/signature pinning) before installation/update flow.
4. Run from a dedicated user profile and avoid co-installing untrusted software.
