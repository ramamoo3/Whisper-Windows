# Distributing Whisper Windows

## 1. Publish a GitHub Release

Push a version tag (for example `v0.63.0`) to trigger [the release workflow](../../.github/workflows/windows-release.yml):

```powershell
git tag v0.63.0
git push origin v0.63.0
```

GitHub Actions builds `Whisper-Windows-Setup.exe`, generates `SHA256SUMS.txt`, runs all checks, and attaches both files to the GitHub Release. Users can download directly from:

```text
https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe
```

## 2. Publish to WinGet (`winget install ramamoo3.WhisperWindows`)

Once the release is published on GitHub:

1. Copy the SHA-256 digest from `SHA256SUMS.txt` on the release page.
2. Generate the WinGet 1.6.0 manifest files:
   ```powershell
   .\scripts\New-WingetManifest.ps1 -Version 0.63.0 -Sha256 <SHA256_FROM_RELEASE>
   ```
3. Validate locally with `winget validate .\artifacts\winget` and submit a PR to `microsoft/winget-pkgs` under `manifests/r/ramamoo3/WhisperWindows/<Version>/`.

## 3. Sign the installer

Signing shows a verified publisher name and lets SmartScreen reputation carry over between releases. See [Sign the installer](../../docs/Signing.md).
