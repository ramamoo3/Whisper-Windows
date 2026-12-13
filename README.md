# Whisper Windows

Turn speech into text in the app you’re using, or record a meeting and come back to searchable notes. Whisper Windows runs English transcription, speaker detection and optional AI summaries on your PC. Once your models are downloaded, you can work offline.

**[Download v0.63.3 for Windows 11 x64](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe)** · [Release notes](https://github.com/ramamoo3/Whisper-Windows/releases/latest) · [Getting started](#getting-started) · [Update notes](#update-notes-v0633) · [Screenshots](#screenshots)

[![Whisper Windows v0.63 with the Aurora theme, meeting recorder and dictation controls](docs/images/launch-063.png)](https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.62/Whisper-Windows-Neon.mp4)

[▶ Watch the 26-second launch trailer](https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.62/Whisper-Windows-Neon.mp4) · Earlier v0.62 footage · MP4, 49 MB

## Features

| | What you can do |
| --- | --- |
| **Quick dictation** | Hold a shortcut to talk and release to paste. Use **Record here** to copy instead. A meter shows input and warns when the mic is quiet. |
| **Voice commands** | Dictate numbered lists and bullets, add punctuation or paragraphs, and undo a phrase with “scratch that.” Turn each tool on separately. |
| **Cleanup and Dictionary** | Choose None, Light, Medium or High for filler words, corrections and repeated starts. Teach names and spellings once for future dictations and meetings. |
| **Meeting recorder** | Capture your microphone, PC sound or both. Choose a preset for calls, interviews, lectures, podcasts or personal notes. Import WAV, MP3, M4A and FLAC files. |
| **Live captions** | Open **CC** on the floating timer and scroll back up to three minutes. Move the bar, follow transcription and summary progress, or open the saved folder when done. |
| **Recording limits** | Set an optional auto-cutoff from 15 minutes to four hours. The timer counts down the last minute, then stops and saves the meeting. |
| **Meeting notes** | Get a timestamped transcript with optional speaker labels. Choose source excerpts or generate takeaways, a summary and possible action items locally with bundled llama.cpp. |
| **History and Library** | Search saved Markdown notes and recent dictations. Copy, save, auto-save or delete selected items. Regenerate a summary from a saved transcript. |
| **Reading mode** | Open a distraction-free view, rename speakers and correct selected words. **Replace & learn** adds the correction to your Dictionary. |
| **Models and performance** | Use a supported Vulkan GPU or CPU, see suggestions for your PC and switch models. Choose where to store notes and models. |
| **Personalization** | Pick light, dark or system appearance and seven visual themes. Customize shortcuts with conflict warnings. Change the mic or cleanup level from the tray. |
| **App controls** | Review 30 days of optional local activity counts, back up and restore preferences, launch at sign-in, revisit the tour or check for updates in Settings. |

## Getting started

1. **[Download the installer](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe)** and run it on Windows 11 x64. Setup adds Start menu and optional Desktop shortcuts, prompts to close any running Whisper Windows instance cleanly when updating, and checks for the Visual C++ runtime automatically (run `Whisper-Windows-Setup.exe /S` for silent install).
2. **Choose a speech model** in the tour. Start with **Base English** (141 MiB) on a laptop or **Large v3 Turbo** (547 MiB) for more detail. Set your folders and shortcuts. Choose **Transcript only** to skip the optional summary download.
3. **Try dictation** when you see **Ready to dictate**. Click a text field, hold **Win + Ctrl + .** (period), speak and release. If the app can’t confirm where to paste, use **Ctrl + V**.
4. **Try a meeting** with everyone’s permission. Check the audio sources under **Notes**, then press **Win + Ctrl + ,** (comma) to start. Press again to stop. Open **Library** to read the result.

The installer includes .NET and llama.cpp as a single self-contained executable (models download separately) alongside release checksums in `SHA256SUMS.txt`. The installer is unsigned, so Windows may display a warning (**More info → Run anyway**). Use the official GitHub release. See the [installation and removal guide](docs/INSTALLATION.md) for requirements and update instructions.

> Closing the main window leaves Whisper Windows in the tray. Recording continues until you stop it or reach your chosen auto-cutoff.

## Update notes (v0.63.3)

- **Faster local AI summaries & smaller runtime footprint:** Bundles only `llama-server.exe`, required DLLs, and licenses in `llama/` instead of embedding `llama.zip` in `WhisperWindows.dll`; enables Vulkan Flash Attention, Q8 KV cache, and 256 MiB prompt caching with standard-Vulkan and CPU fallbacks; uses single-pass grounded synthesis with selective repair only for unverified items.
- **Faster Whisper dictation & smarter meeting chunking:** Multi-threaded Whisper inference, leading/trailing silence trimming, dynamic audio context sizing for clips under 20s, and 30-second rolling meeting buffers split at quiet pauses instead of fixed 28-second cuts.
- **Faster diarization, Library search & overlays:** Scaled speaker-diarization threads with reused audio buffers, modified-time/size caching for Library note search, and faster glow-field rendering.
- **Smoother Windows setup & updates:** Adds an optional Desktop shortcut, graceful close prompt when updating over a running app, automatic Visual C++ 2015–2022 Redistributable check, single-instance bring-to-front on relaunch, full **Settings → Apps** metadata, silent install/uninstall (`/S` and `-Silent`), `SHA256SUMS.txt` release digests, and WinGet manifest tooling.
- **Reliability, upgrade & security fixes:** Fixes the in-app updater shutdown deadlock, restores v0.5.5 upgrade compatibility, strengthens crash-safe meeting audio preservation and multi-channel resampling, enforces strict local path/UNC/OneDrive reparse checks, verifies SHA-256 checksums on local summary receipts, upgrades `sherpa-onnx` to `2.0.3`, and gates CI releases on full test checks.

## Screenshots

| Default · Light | Aurora · Dark |
| --- | --- |
| [![Light Record page with keyboard shortcuts and voice commands](docs/images/record-light.png)](docs/images/record-light.png) | [![Dark Record page with the Aurora waveform](docs/images/record-dark.png)](docs/images/record-dark.png) |

**Library** keeps the timed transcript alongside your notes. Select the book icon to open reading mode.

[![Library showing a sample meeting with takeaways, summary, action items and speaker turns](docs/images/library.png)](docs/images/library.png)

**Settings → General → Visual theme** lets you preview all seven styles without turning on the microphone.

[![Animated previews of Default, Snow Globe, Aurora, Cyberpunk, Psychedelic, Point Cloud and The OG](docs/images/themes.gif)](docs/images/themes.gif)

**All seven themes on the Record page** · [Open the full-size comparison](docs/images/home-themes.png)

[![Whisper Windows v0.63 Record page in Default, Snow Globe, Aurora, Cyberpunk, Psychedelic, Point Cloud and The OG](docs/images/home-themes.png)](docs/images/home-themes.png)

<details>
<summary>Appearance and microphone settings</summary>

![Settings with Snow Globe selected, launch at sign-in and microphone controls](docs/images/settings.png)

</details>

## Recording and notes

| Notes preset | Audio captured |
| --- | --- |
| Automatic, Meeting or General | Microphone and PC sound |
| Podcast | PC sound only |
| Interview, Lecture or Personal notes | Microphone only |

PC audio can include notification sounds. Headphones help prevent microphone echo. **Voice analysis** estimates speaker changes. Auto reuses an installed model or downloads Fast on first use. Choose Detailed for more analysis or Off to skip labels. Live captions may lag behind speech, especially on CPU. The final transcript is processed separately.

**Local summaries** are optional. Try **Qwen3 4B Instruct 2507** (2.50 GB) for multi-topic discussions or **Gemma 4 E2B** for faster drafts. On a slower PC, try **Tiny English** or **Base English** with **Source excerpts**. Review speaker labels, names, dates and commitments against the transcript. AI drafts can miss topics or present opinions as facts.

[Meeting guide](docs/Meetings.md) · [Model comparisons and limitations](docs/Summary-models.md) · [Hardware compatibility report](docs/Compatibility.md)

## Storage and privacy

- **Audio** stays on your PC. Quick dictation uses memory. Meeting audio uses temporary disk space, roughly 1.5 GB per hour for two tracks, and is removed after processing. A crash can leave temporary files. Imported originals stay in place.
- **Dictations** stay in History for the current session, up to 50 entries. Save important text before quitting or enable auto-save. **Meeting notes** are plain Markdown files. Choose a private folder and check whether it syncs to a cloud service.
- **Settings → Storage** shows your folders. Changing the notes folder affects future saves. Model switches need space for both models until the replacement is verified. The summary process exits after use.
- **Settings → Check for Updates** contacts GitHub when you ask. Save any session-only dictations before restarting. Keep exported settings backups private because they include your Dictionary.

## Contributors

[Vigneshwer Ramamoorthi](https://github.com/ramamoo3) and [Ayush Chinmay](https://github.com/ayushchinmay)

[Contributing](CONTRIBUTING.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose) · [Apache 2.0 license](LICENSE) · [Third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md)

Please leave recordings, transcripts and settings out of public issue reports.
