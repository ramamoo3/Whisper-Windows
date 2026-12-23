# Installation

1. Download [Whisper-Windows-Setup.exe](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe) from the latest GitHub Release (and optionally verify its digest against `SHA256SUMS.txt` on the release page).
2. Run the installer. Leave **Create a Desktop shortcut** checked if you want a desktop icon, and click **Install**. Setup installs Whisper Windows for your Windows account, creates shortcuts, checks for the Visual C++ runtime (offering automatic installation via `winget` or the official Microsoft download if missing), and opens the app. For silent or scripted deployment, run `Whisper-Windows-Setup.exe /S`.
3. Choose your shortcuts, models, storage and startup preferences in the tour. Speech models range from 74 to 547 MiB. Leave the app open while your selection downloads.
4. Click an editable text field and hold **Win + Ctrl + .** (period) while speaking. Release the shortcut to stop and transcribe.

The app automatically pastes when it can confirm the active text caret. If it cannot confirm a safe paste target, the transcript stays in the clipboard. Default shortcuts can be changed in **Shortcuts**. Launching Whisper Windows again while it is already running brings the existing window back to the front.

## Updating

Run the new setup executable or use **Settings → Check for Updates**. When updating an existing installation, Setup prompts to close a running Whisper Windows instance cleanly before replacing program files (for older builds such as v0.62 or v0.5.5, quit from the tray icon first). Your settings, saved notes, and valid models remain in place without re-downloading.

## System requirements

- Windows 11, 64-bit Intel or AMD PC.
- Internet access for the first model download.
- Microphone access enabled for desktop apps.
- Microsoft Visual C++ 2015–2022 Redistributable (x64), [available from Microsoft](https://aka.ms/vs/17/release/vc_redist.x64.exe) (Setup checks automatically).

The installer bundles the app and .NET runtime in one self-contained executable. Speech and summary weights are downloaded on demand. Because releases are currently unsigned, Windows may display a SmartScreen warning on a fresh download — choose **More info → Run anyway** after verifying the release checksum in `SHA256SUMS.txt`.

## Storage and removal

The app installs under `%LOCALAPPDATA%\Programs\Whisper Windows`. Settings and temporary meeting audio use `%LOCALAPPDATA%\Whisper Windows`. The tour and **Settings → Storage** let you choose another local drive for all models and llama.cpp and a separate folder for notes.

Use **Settings → Check for Updates** (at the bottom of Settings) to check GitHub for a newer stable release on demand. The app verifies the installer size and SHA-256 before launching setup.

## Uninstall and reinstall

1. Save any session dictations you want to keep. Stop active recordings and quit Whisper Windows from the system tray.
2. In **Windows Settings → Apps → Installed apps → Whisper Windows**, choose **Uninstall**. This runs the copy that came with your installation. Avoid scripts saved from earlier downloads.
3. Leave the personal file boxes unchecked to keep meeting notes, saved dictations and temporary recordings with their recovery metadata. Uninstall removes the app, its settings including the last working copy, diagnostics and recognized local model files. To preserve preferences, export a backup first under **Settings → Settings backup**.

For unattended removal, run the installed `%LOCALAPPDATA%\Programs\Whisper Windows\Uninstall-WhisperWindows.ps1` with `-Silent`. This keeps personal files. If a package file is locked, close the application holding the file and run Uninstall again.

If an older installer says the install folder already contains other files, use the updated Setup. It recognizes the original `LICENSE` and bundled `llama` files left by older uninstallers. If Setup identifies an unknown or modified file, keep a backup of that item outside the program folder before retrying. The separate `%LOCALAPPDATA%\Whisper Windows` folder contains user data.
