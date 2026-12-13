# Installation

1. Download [Whisper-Windows-Setup.exe](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe) from the latest GitHub Release.
2. Run the installer. It installs Whisper Windows for the current account, creates a Start menu shortcut, and opens the app.
3. Choose your shortcuts, models, storage and startup preferences in the tour. Speech models range from 74 to 547 MiB. Leave the app open while your selection downloads.
4. Click an editable text field and hold **Win + Ctrl + .** (period) while speaking. Release the shortcut to stop and transcribe.

The app automatically pastes when it can confirm the active text caret. If it cannot confirm a safe paste target, the transcript stays in the clipboard. The default shortcut can be changed in **Settings**.

## Updating

Quit the app from its notification-area menu, then run the new setup executable. The installer replaces the program files but leaves the settings and model in `%LOCALAPPDATA%\Whisper Windows` in place. A valid model is reused, so updates do not download the same model again.

## System requirements

- Windows 11, 64-bit Intel or AMD PC.
- Internet access for the first model download.
- Microphone access enabled for desktop apps.
- Microsoft Visual C++ 2015–2022 Redistributable (x64), [available from Microsoft](https://aka.ms/vs/17/release/vc_redist.x64.exe).

The installer contains the app and .NET runtime in one executable. It does not contain the Whisper model. The app is unsigned; Windows may show a SmartScreen prompt when running a new download.

## Storage and removal

The app installs under `%LOCALAPPDATA%\Programs\Whisper Windows`. Settings and temporary meeting audio use `%LOCALAPPDATA%\Whisper Windows`. The tour and **Settings → Storage** let you choose another local drive for all models and llama.cpp and a separate folder for notes.

From v0.63, use **Settings → General → Check for Updates**. Check for a newer stable release, confirm the download and approve the restart after saving any session-only dictations. The app checks GitHub only on request. Older builds can run the newer installer directly after quitting from the tray.

To uninstall, save any session dictations you want to keep, quit from the tray, then use **Settings → Apps → Installed apps → Whisper Windows → Uninstall**. The uninstaller offers separate choices for deleting meeting notes, saved dictations and leftover temporary recordings. Leave them unchecked to keep those files. Other applications’ models remain untouched.
