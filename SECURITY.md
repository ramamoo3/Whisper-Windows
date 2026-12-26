# Security and privacy

## Report a vulnerability

Check the repository's [Security tab](https://github.com/ramamoo3/Whisper-Windows/security). If **Report a vulnerability** is available, follow [GitHub's private reporting instructions](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/report-privately). Otherwise, [open an issue](https://github.com/ramamoo3/Whisper-Windows/issues/new) asking for a confidential contact. Keep technical details out of public issues.

In a private report, include the affected version, Windows build, impact and steps to reproduce with synthetic data. Exclude recordings, transcripts, credentials, settings files and unredacted logs. For routine bugs, see [Contributing](CONTRIBUTING.md).

## Installer and updates

Download [Whisper-Windows-Setup.exe](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe) and [SHA256SUMS.txt](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/SHA256SUMS.txt) from the same [stable release](https://github.com/ramamoo3/Whisper-Windows/releases/latest). [Verify the checksum](docs/INSTALLATION.md#verify-the-download) before opening Setup. Stop if verification fails.

The 0.65.0 installer is unsigned. A checksum from the same release helps detect changed downloads but cannot independently authenticate the publisher. A license agreement (EULA) describes terms of use. Windows uses [Authenticode signatures](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/authenticode) to establish signer identity. [SmartScreen](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) also considers reputation. Keep Windows protections enabled.

**Check for Updates** contacts GitHub on request. The app checks the stable release asset's size and SHA-256, rejects invalid signatures and discloses unsigned installers before asking to restart. The in-app uninstall action checks the installed script against the hash saved during setup. These checks assume a trusted release source and a trusted Windows account.

## Protect your recordings

- **Processing** runs on your PC. Model downloads use Hugging Face and GitHub. Once the selected models are available, transcription and note generation can run offline. Local AI summaries use a llama.cpp process on `127.0.0.1` with a temporary access key.
- **Storage** includes readable Markdown notes, settings and backups. Temporary recording audio is unencrypted and may remain after interrupted processing. Choose a protected local folder. Cloud-synced folders and clipboard sync can copy content to other devices.
- **Dictation** can put text on the Windows clipboard. Turn on **Skip history** to exclude new dictations from history and automatic saving. Check the destination app and Windows clipboard settings separately.
- **Recording** can capture other people's voices and computer audio. Get permission, review the selected sources and follow your organization's retention rules. Check generated summaries and speaker labels before sharing.
- **Removal** keeps saved notes, dictations and unfinished recordings by default. Review the [uninstall options](docs/INSTALLATION.md#uninstall-and-reinstall) and any separate backups before handing off a device.
