<p align="center">
  <img src="src/WhisperWindows/Assets/whisper-windows-neon.png" width="160" alt="Whisper Windows logo">
</p>

<h1 align="center">Whisper Windows</h1>

<p align="center">Hold a shortcut, speak naturally, and let go. Whisper Windows transcribes on your PC and pastes into the field you were using.</p>

<p align="center">
  <a href="https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe"><strong>Download the Windows installer</strong></a>
  ·
  <a href="https://github.com/ramamoo3/Whisper-Windows/releases">Release notes</a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white" alt="Windows 11">
  <img src="https://img.shields.io/badge/Architecture-x64-666666" alt="x64">
  <img src="https://img.shields.io/badge/Language-English-666666" alt="English dictation">
  <a href="https://github.com/ramamoo3/Whisper-Windows/actions/workflows/windows-release.yml"><img src="https://github.com/ramamoo3/Whisper-Windows/actions/workflows/windows-release.yml/badge.svg?branch=main" alt="Windows build status"></a>
</p>

## Install

1. Download **Whisper-Windows-Setup.exe** from the link above and run it. It installs for your Windows account, adds a Start menu shortcut, and opens the app.
2. On the first launch, Whisper Windows downloads its English speech model (about **547 MiB**) once. Keep the app open until it says **Ready**.
3. Click an editable text field. Hold **Ctrl + Win + F9** while speaking, then release the shortcut. The transcript is copied and pasted automatically when the app can confirm the text caret. If it cannot confirm a safe paste target, the transcript stays on your clipboard.

The shortcut can be changed in **Settings → Change shortcut**. You can use Ctrl, Alt, or Win with letters, numbers, punctuation, numpad keys, or F1–F11. Windows may reserve a combination for another app; choose a different one if the app reports it as unavailable.

The installer is a single self-contained Windows x64 executable. You do not need to install the .NET runtime or unzip a separate app folder. The app itself and your model/settings are kept in separate folders, so installing a new version reuses a valid model already on the PC.

## Screenshots

### Settings

![Whisper Windows settings with microphone, push-to-talk shortcut, startup, and speech model controls](docs/images/settings.png)

### Compact voice overlay

The small glass overlay follows your voice, shows progress, and briefly confirms the result.
The overlay images below are still renders of the current UI states; the gloss and blur animate in the app.

| Listening | Transcribing | Copied |
| --- | --- | --- |
| ![Listening overlay with Siri-inspired ribbon and recording timer](docs/images/overlay-listening.png) | ![Transcribing overlay with animated ribbon](docs/images/overlay-transcribing.png) | ![Copied overlay with animated ribbon](docs/images/overlay-done.png) |

## What it does

- English dictation with the `large-v3-turbo-q5_0` Whisper model.
- Hold-to-talk global shortcut, with a compact animated overlay.
- Automatic paste into a detected text field, with clipboard fallback.
- Windows notification-area icon, microphone selection, configurable shortcut, and optional launch at sign-in.
- Vulkan GPU inference when available, with CPU fallback.
- Session history you can copy from the app.

## Requirements and privacy

- Windows 11, 64-bit Intel or AMD PC.
- An internet connection for the first model download. Later starts reuse the same model at `%LOCALAPPDATA%\Whisper Windows\Models\ggml-large-v3-turbo-q5_0.bin`.
- Microsoft Visual C++ 2015–2022 Redistributable (x64) for the bundled Whisper native runtime: [download from Microsoft](https://aka.ms/vs/17/release/vc_redist.x64.exe).
- A microphone and permission for desktop apps to use it.

The model runs locally. Audio is held in memory for transcription; it is not sent to a speech service. Recent transcripts stay in the app until you quit or clear the history, and the latest transcript may remain in the Windows clipboard. The app does not include model weights in the installer.

## Build from source

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows 11.
2. Clone this repository.
3. From the repository root, run:

   ```powershell
   ./scripts/Build-Setup.ps1
   ```

The script builds a self-contained `win-x64` setup executable at `artifacts/Whisper-Windows-Setup.exe`. It downloads NuGet dependencies as needed; it does not download or bundle Whisper model weights. The first run of the built app downloads the model.

GitHub Actions builds the installer for pushes and pull requests. Pushing a `v*` tag creates or updates a GitHub Release with the installer attached. This repository contains the current application and its build files; old app versions are not included.

## Project layout

- `src/WhisperWindows/` — WPF dictation app, overlay, logo, and dependency notices.
- `src/Setup/` — per-user installer source.
- `scripts/Build-Setup.ps1` — reproducible Windows packaging script.
- `docs/images/` — current UI screenshots used above.
- `.github/workflows/` — build and release workflow.

Third-party license texts are in [`src/WhisperWindows/licenses`](src/WhisperWindows/licenses) and [`THIRD-PARTY-NOTICES.md`](src/WhisperWindows/THIRD-PARTY-NOTICES.md). A license for the Whisper Windows application source itself has not yet been declared.

## Report a problem

Please include the app version, Windows version, selected microphone/backend if visible, the steps to reproduce the issue, and what you expected to happen. Do not attach recordings or private dictations. [Open an issue](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose).
