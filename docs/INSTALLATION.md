# Installation

1. Download [Whisper-Windows-Setup.exe](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe) from the latest GitHub Release.
2. Run the installer. It installs Whisper Windows for the current account, creates a Start menu shortcut, and opens the app.
3. Leave the app open while it downloads the speech model on first launch. The download is about 547 MiB and requires an internet connection.
4. Click an editable text field and hold **Ctrl + Win + F9** while speaking. Release the shortcut to stop and transcribe.

The app automatically pastes when it can confirm the active text caret. If it cannot confirm a safe paste target, the transcript stays in the clipboard. The default shortcut can be changed in **Settings**.

## Updating

Quit the app from its notification-area menu, then run the new setup executable. The installer replaces the program files but leaves the settings and model in `%LOCALAPPDATA%\Whisper Windows` in place. A valid model is reused, so updates do not download the 547 MiB model again.

## System requirements

- Windows 11, 64-bit Intel or AMD PC.
- Internet access for the first model download.
- Microphone access enabled for desktop apps.
- Microsoft Visual C++ 2015–2022 Redistributable (x64), [available from Microsoft](https://aka.ms/vs/17/release/vc_redist.x64.exe).

The installer contains the app and .NET runtime in one executable. It does not contain the Whisper model. The app is unsigned; Windows may show a SmartScreen prompt when running a new download.
