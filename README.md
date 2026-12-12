<p align="center">
  <img src="src/WhisperWindows/Assets/whisper-windows-neon.png" width="88" alt="">
</p>

<h1 align="center">Whisper Windows</h1>

<p align="center">Dictate into any text field and turn meetings into searchable notes.<br>English speech recognition runs on your Windows PC.</p>

<p align="center">
  <a href="https://github.com/ramamoo3/Whisper-Windows/releases/download/0.6.0-preview.1/Whisper-Windows-Setup.exe"><strong>Download for Windows 11 x64 · Preview 1</strong></a>
  &nbsp; · &nbsp; <a href="https://github.com/ramamoo3/Whisper-Windows/releases/tag/0.6.0-preview.1">Release notes &amp; checksum</a>
  &nbsp; · &nbsp; <a href="https://github.com/ramamoo3/Whisper-Windows/releases">All releases</a>
</p>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/record-dark.png">
  <img src="docs/images/record-light.png" alt="Whisper Windows showing meeting recording, microphone and computer audio options, and the dictation shortcut" width="100%">
</picture>

## Get started

1. [Download the installer](https://github.com/ramamoo3/Whisper-Windows/releases/download/0.6.0-preview.1/Whisper-Windows-Setup.exe) (about 155 MB). If you're updating, quit Whisper Windows from the system tray first.
2. Run **Whisper-Windows-Setup.exe**. It installs for your Windows account, adds a Start menu shortcut and opens the app. The .NET runtime is included.
3. Pick a speech model in the welcome tour. **Tiny English** is the smallest download at 74 MiB. **Large v3 Turbo** is the default at 547 MiB. Wait for **Ready to dictate**.

> [!IMPORTANT]
> This preview installer is unsigned. Windows may show a warning. Verify the SHA-256 checksum on the [release page](https://github.com/ramamoo3/Whisper-Windows/releases/tag/0.6.0-preview.1) before running it. For the previous stable dictation release, see [v0.5.5](https://github.com/ramamoo3/Whisper-Windows/releases/tag/v0.5.5).

You'll need Windows 11 on an Intel or AMD x64 PC, a microphone with desktop app access, and an internet connection for model downloads. Once downloaded, speech recognition works offline. If the speech engine fails to load, check the [Microsoft Visual C++ x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe).

## Dictate anywhere

> The shortcuts below apply to the development build. The published Preview 1 uses **Ctrl + Win + F9** for dictation and the red button for meetings.

Click a text field, hold <kbd>Win</kbd> + <kbd>Ctrl</kbd> + <kbd>.</kbd> (period) and speak. Release the keys to transcribe. If Whisper Windows can't confirm where to paste, your words stay on the clipboard. Press <kbd>Ctrl</kbd> + <kbd>V</kbd> to paste them yourself.

![Voice meter and timer while recording](docs/images/dictation-meter.png) &nbsp; ![Processing animation during transcription](docs/images/dictation-progress.png)

Use **Record here** to copy text without pasting. In **Settings**, you can change the shortcut, choose a microphone, save dictations and optionally remove fillers and simple spoken corrections.

In **Settings → Keyboard shortcuts**, click a field and press the new combination. It saves immediately. Press Esc to cancel. A conflicting shortcut leaves the existing assignment in place.

### Choose a transcription device

**Settings → Speech recognition** shows which device loaded Whisper. Automatic mode prefers a dedicated Vulkan GPU, then an integrated GPU. Choose a listed GPU or CPU to override it. The change reloads Whisper while recording is idle. If only CPU is available, check your graphics drivers and restart the app. Base or Tiny can reduce CPU latency. This setting does not change how Ollama runs.

## Record a meeting

1. Ask everyone for permission. For a call, leave **Include all PC audio** on and use headphones. For an in-person conversation, turn it off. PC audio includes notifications.
2. Press <kbd>Win</kbd> + <kbd>Ctrl</kbd> + <kbd>,</kbd> (comma) or the red **Record meeting** button. A movable timer appears above your windows. **Detect speakers** adds estimated speaker labels and downloads a 25 MiB model on first use.
3. Press the same shortcut again or select **Stop** on the timer or in the app. Keep Whisper Windows open while it transcribes. Open **Library** to search your notes or copy the transcript.

![Floating meeting timer with a Stop button](docs/images/meeting-timer.png)

Closing the main window hides it in the system tray. **Recording continues until you stop it.** You can also stop a meeting from the tray menu.

### Add local AI summaries

Summaries are optional. Dictation, meeting transcripts, speaker labels and search work without Ollama.

1. Install and start [Ollama for Windows](https://ollama.com/download/windows).
2. Use a local chat model you already have, or open **Settings → Meeting summaries → Get more local models** for suggestions based on available memory.
3. Select **Refresh** and choose a model. New meetings get a draft summary, possible attendees and action items. To summarize an earlier transcript, select it in **Library** and choose **Summarize meeting**.

The app connects to Ollama on `127.0.0.1:11434`. It does not start, stop or manage your Ollama installation. Review generated notes against the transcript, especially names, deadlines and overlapping speech.

## Your files and privacy

- **Storage** — Use **Settings → Browse** to choose where new Markdown files go. Existing files stay in their original folder. Notes are plain text, so choose a private folder for sensitive meetings.
- **Audio** — Dictation audio stays in memory. Temporary meeting audio uses about 1.5 GB per hour with typical stereo PC audio and a microphone. The app deletes it after processing. A crash or full disk can lose a recording.
- **Models** — The app verifies Whisper downloads and removes other recognized Whisper models after a successful switch. Ollama models are managed separately.
- **History** — Saving dictations is opt-in. Clearing the session leaves saved files and clipboard contents in place.

## Learn more

[Meeting guide](docs/Meetings.md) · [Build from source](CONTRIBUTING.md) · [Report an issue](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose) · [Releases](https://github.com/ramamoo3/Whisper-Windows/releases)

Please omit recordings, transcripts and personal information from public issue reports.

Whisper Windows is licensed under [Apache 2.0](LICENSE). See the [third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md) for included components.
