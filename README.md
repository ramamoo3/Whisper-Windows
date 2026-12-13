<p align="center">
  <img src="src/WhisperWindows/Assets/whisper-windows-neon.png" width="80" alt="">
</p>

<h1 align="center">Whisper Windows</h1>

<p align="center">
  Dictate into a text field. Record a conversation. Find the decision you made last week.<br>
  English transcription, speaker labels and optional AI summaries run on your PC.
</p>

<p align="center">
  <a href="https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.62/Whisper-Windows-Setup.exe"><strong>Download for Windows 11 x64</strong></a>
  &nbsp; · &nbsp; <a href="https://github.com/ramamoo3/Whisper-Windows/releases/tag/v0.62">v0.62 release notes</a>
  &nbsp; · &nbsp; <a href="docs/INSTALLATION.md">Installation guide</a>
</p>

<p align="center">
  <a href="https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.62/Whisper-Windows-Neon.mp4">
    <img src="docs/images/launch-neon.jpg" alt="Whisper Windows launch trailer showing dictation, meeting notes and audio-reactive themes" width="100%"><br>
    <strong>▶ NEON launch trailer</strong> · 26 seconds · MP4 · 49 MB
  </a>
</p>

## Get started

1. Run **Whisper-Windows-Setup.exe**. If you’re updating, first quit Whisper Windows from the system tray. Setup installs for your Windows account and adds a Start menu shortcut.
2. Choose a speech model in the tour. **Base English** (141 MiB) is a good starting point on a laptop. **Large v3 Turbo** (547 MiB) is the default. Choose where to keep models and notes, try the shortcuts, and decide whether the app should launch at sign-in.
3. Wait for **Ready to dictate**. You can revisit any of these choices in **Settings → Take the tour**.

The installer is about 154 MB and includes .NET. It is unsigned, so Windows may show a warning. Download it from the [official release](https://github.com/ramamoo3/Whisper-Windows/releases/tag/v0.62). Internet access is needed for model downloads. Once the selected models are on your PC, you can work offline.

## Two shortcuts to remember

| What you want to do | Default shortcut | What happens |
| --- | --- | --- |
| Dictate | Hold **Win + Ctrl + .** (period) | Speak, then release to transcribe and paste. If the target is uncertain, paste manually with **Ctrl + V**. |
| Record a meeting | Press **Win + Ctrl + ,** (comma) | Press once to start and again to stop. A floating timer stays visible during recording. |

To change a shortcut, click its field in **Settings → Keyboard shortcuts** and press the new combination. The app warns you if Windows cannot register it. **Record here** copies a dictation without pasting it.

## Choose a visual theme

![Default, Snow Globe, Aurora, Cyberpunk, Psychedelic and Point Cloud on the Record screen](docs/images/themes.png)

Choose **Settings → General → Visual theme** to try Snow Globe, Aurora, Cyberpunk, Psychedelic or Point Cloud. **Preview** simulates dictation and transcription without using the microphone. Each theme changes the app palette, recorder and floating indicators. The animation responds to captured audio, then switches to a rotating ring while processing. Select **Default** to restore the original controls and waveform. Appearance still follows your light, dark or system preference.

## Record a conversation

Ask everyone for permission before recording. Check the input label below the record button. PC audio includes notifications and other sounds from the default playback device.

| Choose under **Notes** | Audio captured | Useful for |
| --- | --- | --- |
| Automatic, Meeting or General | Microphone and PC | Calls and screen shares. Headphones help reduce echo. |
| Podcast | PC only | A video or podcast playing on this computer |
| Interview, Lecture or Personal notes | Microphone only | In-person conversations, classes and voice memos |

**Voice analysis** estimates speaker changes without asking for a headcount. Auto reuses an installed model or downloads Fast on first use (about 34 MiB). Choose Detailed for more analysis or Off to skip labels. You can correct speakers in Library.

**Import audio** accepts WAV, MP3, M4A and FLAC files supported by Windows. The original file stays in place.

> Closing the main window leaves the app in the tray. Recording continues until you stop it. Keep the app running while it saves and transcribes.

## Read and search your notes

Open **Library** to search meeting notes and quick dictations. Meeting notes are saved as Markdown. A local AI draft can include takeaways, a prose summary and possible action items, followed by the timed transcript. Review names, decisions and commitments against the recording. Echo filtering can miss repeated speech, and speaker labels can be wrong.

Quick dictations stay in the current session until you save them or turn on **Auto-save new dictations**. To remove notes, select one, Ctrl-click several, or Shift-click a range and choose **Delete**. Review the confirmation before continuing.

## Choose a local summarizer

Transcription and speaker labels work without Ollama. For notes without an AI model, choose **Use source excerpts instead of AI**. For a prose draft, turn that option off and select a local chat model.

In **Settings → Meeting summaries → More models**, choose **Download & use**. The app estimates fit from available memory and detected graphics hardware. These are starting points. Check a familiar recording before relying on any model.

| PC | Suggested models | What to expect |
| --- | --- | --- |
| Entry-level | Gemma 3 1B, Granite 3.3 2B, LFM3 1.7B | Smaller downloads for quick recaps. Check omissions carefully. |
| Mid-range | Granite 4.1 3B, Qwen 3.5 4B | A starting point for summaries and action items |
| High-end | Granite 4.1 8B, Qwen 3.5 9B | Optional larger models. Allow extra memory and time on CPU. |

You can use an existing local Ollama model. If the app needs a runtime, it downloads a private copy of Ollama (about 1.77 GB compressed) plus the selected model. Switching replaces the previous verified private model. Models in your own Ollama library are left alone.

## Storage and privacy

- **Settings → Storage** shows the active folders. Move speech and speaker models together or change where new notes are saved. Existing notes stay in their original folder.
- Dictation audio stays in memory. Temporary meeting audio is removed after processing. Allow about 1.5 GB per hour for a typical two-track recording. A crash can leave temporary files behind.
- Notes are plain text. Choose a private folder and check whether it syncs to a cloud service.
- For slower PCs, try Tiny or Base, Fast voice analysis and source excerpts. **Settings → Speech recognition** shows which device loaded Whisper. Ollama manages its own acceleration.

[Meeting guide](docs/Meetings.md) · [Hardware compatibility](docs/Compatibility.md) · [Contributing](CONTRIBUTING.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose)

Please leave private recordings, transcripts and settings out of public issue reports.

## Contributors

[Vigneshwer Ramamoorthi](https://github.com/ramamoo3) and [Ayush Chinmay](https://github.com/ayushchinmay)

Whisper Windows is licensed under [Apache 2.0](LICENSE). See the [third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md).
