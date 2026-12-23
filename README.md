# Whisper Windows

Turn speech into text in the app you’re using, or record a meeting and come back to searchable notes. Whisper Windows runs multilingual Whisper transcription, speaker detection and optional AI summaries on your PC. Once your models are downloaded, you can work offline.

**[Download v0.64.1 for Windows 11 x64](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe)** · [Release notes](https://github.com/ramamoo3/Whisper-Windows/releases/latest) · [Getting started](#getting-started) · [Update notes](#update-notes-v0641) · [Screenshots](#screenshots)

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
| **History and Library** | History searches recent and saved dictations. Library searches meeting notes and imported transcripts and lets you regenerate summaries. |
| **Reading mode** | Open a distraction-free view, rename speakers and correct selected words. **Replace & learn** adds the correction to your Dictionary. |
| **Models and performance** | Use a supported Vulkan GPU or CPU, see suggestions for your PC and switch models. Choose where to store notes and models. |
| **Personalization** | Pick light, dark or system appearance, seven independent app themes, seven compact recording indicators (**Studio** default, **Frosted**, **Halo**, **Island**, **Classic**, plus muted text-free **Helix** and **Stream**), custom transcribing animations (**The OG** default), and three multi-monitor anchor modes (**Near text box**, **Follow cursor**, **Bottom center**). |
| **Privacy & resilience** | Dictation clipboard writes exclude Win+V history and cloud sync with sequence-guarded restore; optional **Type text directly** skips the clipboard entirely. Crash logging, last-good settings backup, Job-Object `llama-server` cleanup, resumable pinned model downloads, `--background` sign-in launch, and unfinished-meeting recovery. |
| **App controls** | Review 30 days of optional local activity counts, back up and restore preferences, launch at sign-in, revisit the tour or check for updates in Settings. |

## Getting started

1. **[Download the installer](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe)** and run it on Windows 11 x64. Setup adds Start menu and optional Desktop shortcuts, prompts to close any running Whisper Windows instance cleanly when updating, and checks for the Visual C++ runtime automatically (run `Whisper-Windows-Setup.exe /S` for silent install).
2. **Choose a speech model** in the tour. Start with **Base English** (141 MiB) on a laptop or **Large v3 Turbo** (547 MiB) for multilingual recognition. Choose auto or a spoken language code under **Settings → Speech recognition**. Set your folders and shortcuts. Choose **Transcript only** to skip the optional summary download.
3. **Try dictation** when you see **Ready to dictate**. Click a text field, hold **Win + Ctrl + .** (period), speak and release. If the app can’t confirm where to paste, use **Ctrl + V**.
4. **Try a meeting** with everyone’s permission. Check the audio sources under **Notes**, then press **Win + Ctrl + ,** (comma) to start. Press again to stop. Open **Library** to read the result.

The installer includes .NET and llama.cpp as a single self-contained executable (models download separately) alongside release checksums in `SHA256SUMS.txt`. The installer is unsigned, so Windows may display a warning (**More info → Run anyway**). Use the official GitHub release. See the [installation and removal guide](docs/INSTALLATION.md) for requirements and update instructions.

> Closing the main window leaves Whisper Windows in the tray. Recording continues until you stop it or reach your chosen auto-cutoff.

## Update notes (v0.64.1)

- **Fixes repeated-sentence dictation loops:** Removes the experimental `WithAudioContextSize(...)` override from quick dictation, which stretched timestamps and triggered verbatim repetition loops on short clips with `ggml-large-v3-turbo-q5_0.bin` (for example, a 3.8 s clip stretched to 19.4 s and repeated sentences on `ctx=256`). Uses the full 1500-frame Whisper window, enables `WithNoContext()` for all dictation lengths so longer dictations cannot echo earlier windows, and adds a conservative consecutive-repeat guard across dictation, meetings, and live captions that preserves natural short repeats (such as “No, no.” or “Thank you. Thank you.”).

<details>
<summary>Previous update notes (v0.64.0)</summary>

- **New default & 7 compact recording indicators:** **Studio** (muted dark obsidian waveform bar) with **The OG** transcribing animation is now the default setup, anchored near your active text box across mixed-DPI multi-monitor displays. Choose from **Studio**, **Frosted**, **Halo**, **Island**, **Classic**, and two new muted, timer-free, text-free animations: **Helix** (double-helix dot filaments) and **Stream** (horizontal flaring point-cloud narrowing into 4 parallel ribbons).
- **Decoupled themes & softer matte UI:** **App theme**, **Recording indicator** theme, and **Transcribing animation** are now three independent settings with softer hairline borders, reduced sheen, and full High Contrast and Light Mode legibility across all styles.
- **Privacy, typing & clipboard safety:** Auto-paste marks dictation clipboard writes to skip Win+V history and cloud sync, safely restores previous clipboard contents when unchanged, and adds **Type text directly** (`SendInput` Unicode typing) to bypass the clipboard completely.
- **Smaller temp audio & crash recovery:** Meeting capture resamples incoming audio to 16 kHz mono int16 (~115 MB/hr, ~12× smaller than 48 kHz stereo float32), writes `.meta.json` sidecars, and prompts to recover unfinished meetings on launch.
- **Resumable pinned downloads & Whisper prompting:** Model downloads resume deterministic `.part` files via HTTP `Range` requests with full SHA-256 verification; Whisper and segmentation URLs are pinned to verified Hugging Face commit SHAs; learned **Dictionary** terms feed into Whisper's initial prompt for dictation, meetings, and live captions.
- **Resilience, diagnostics & footprint:** Adds global unhandled-exception logging (`app.log`), Win32 Job Object (`KILL_ON_JOB_CLOSE`) for `llama-server.exe`, 8-second `QuitAsync` timeout, `--background` sign-in launch, red-dot recording tray icon, rolling `settings.lastgood.json` backup with corrupt-file notice, debounced background usage saves, silent setup `--log` reporting, **Copy diagnostics** button, and trims ~79 MB of unused native runtimes, PDBs, `ggml-rpc.dll`, and non-English satellite DLLs (`326 MB` / `306 files`).

</details>

<details>
<summary>Previous update notes (v0.63.3)</summary>

- **Faster local AI summaries & smaller runtime footprint:** Bundles only `llama-server.exe`, required DLLs, and licenses in `llama/` instead of embedding `llama.zip` in `WhisperWindows.dll`; enables Vulkan Flash Attention, Q8 KV cache, and 256 MiB prompt caching with standard-Vulkan and CPU fallbacks; uses single-pass grounded synthesis with selective repair only for unverified items.
- **Faster Whisper dictation & smarter meeting chunking:** Multi-threaded Whisper inference, leading/trailing silence trimming, dynamic audio context sizing for clips under 20s, and 30-second rolling meeting buffers split at quiet pauses instead of fixed 28-second cuts.
- **Faster diarization, Library search & overlays:** Scaled speaker-diarization threads with reused audio buffers, modified-time/size caching for Library note search, and faster glow-field rendering.
- **Smoother Windows setup & updates:** Adds an optional Desktop shortcut, graceful close prompt when updating over a running app, automatic Visual C++ 2015–2022 Redistributable check, single-instance bring-to-front on relaunch, full **Settings → Apps** metadata, silent install/uninstall (`/S` and `-Silent`), `SHA256SUMS.txt` release digests, and WinGet manifest tooling.
- **Reliability, upgrade & security fixes:** Fixes the in-app updater shutdown deadlock, restores v0.5.5 upgrade compatibility, strengthens crash-safe meeting audio preservation and multi-channel resampling, enforces strict local path/UNC/OneDrive reparse checks, verifies SHA-256 checksums on local summary receipts, upgrades `sherpa-onnx` to `2.0.3`, and gates CI releases on full test checks.

</details>

## Screenshots

| Default · Light | Aurora · Dark |
| --- | --- |
| [![Light Record page with keyboard shortcuts and voice commands](docs/images/record-light.png)](docs/images/record-light.png) | [![Dark Record page with the Aurora waveform](docs/images/record-dark.png)](docs/images/record-dark.png) |

**Library** keeps the timed transcript alongside your notes. Select the book icon to open reading mode.

[![Library showing a sample meeting with takeaways, summary, action items and speaker turns](docs/images/library.png)](docs/images/library.png)

**Recording indicators (v0.64.0)** — **Studio** + **The OG** transcribing animation is the new default, alongside six other compact styles and independent theme/transcribing controls.

[![All seven compact recording indicators showing Listening, Transcribing, and Done](docs/images/indicator-styles.png)](docs/images/indicator-styles.png)

| Muted text-free styles (**Helix** & **Stream**) | Custom transcribing animations across all 7 styles |
| --- | --- |
| [![Zoomed preview of Helix and Stream muted text-free indicators across Listening, Silent mic, Transcribing and Done](docs/images/indicator-muted.png)](docs/images/indicator-muted.png) | [![Custom transcribing ring and ribbon animations across Studio, Halo, Island, Frosted, Classic, Helix and Stream](docs/images/indicator-transcribing.png)](docs/images/indicator-transcribing.png) |

**Independent App theme, Recording indicator, and Transcribing animation** in Settings:

[![Settings showing independent App theme, Recording indicator default Studio, and The OG transcribing animation](docs/images/settings-indicators.png)](docs/images/settings-indicators.png)

**Settings → General → App theme** lets you preview all seven styles without turning on the microphone.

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

**Speech recognition in the development build** lets you share Whisper or Parakeet across dictation, captions, meetings and imports. Under **Settings → Speech recognition**, choose your model and leave **Meetings and imports** on **Same as dictation**. Parakeet runs on CPU and covers 25 European languages. You can [choose a separate model for completed recordings](docs/Meetings.md#recording-preferences), including Qwen3-ASR.

**Local summaries** are optional. Try **Qwen3 4B Instruct 2507** (2.50 GB) for multi-topic discussions or **Gemma 4 E2B** for faster drafts. On a slower PC, try **Tiny English** or **Base English** with **Source excerpts**. Review speaker labels, names, dates and commitments against the transcript. AI drafts can miss topics or present opinions as facts.

[Meeting guide](docs/Meetings.md) · [Model comparisons and limitations](docs/Summary-models.md) · [Hardware compatibility report](docs/Compatibility.md)

## Storage and privacy

- **Audio** stays on your PC. Quick dictation uses memory. Meeting audio is captured as 16 kHz mono int16 (~115 MB per hour for one track, ~230 MB for two), removed after processing, and accompanied by a small sidecar so interrupted meetings can be recovered at launch. Imported originals stay in place.
- **Dictations** stay in History for the current session, up to 50 entries. Save important text before quitting or enable auto-save. **Meeting notes** are plain Markdown files. Choose a private folder and check whether it syncs to a cloud service.
- **Settings → Storage** shows your folders. Changing the notes folder affects future saves. Model switches need space for both models until the replacement is verified. The summary process exits after use.
- **Settings → Check for Updates** contacts GitHub when you ask. Save any session-only dictations before restarting. Keep exported settings backups private because they include your Dictionary.

## Contributors

[Vigneshwer Ramamoorthi](https://github.com/ramamoo3) and [Ayush Chinmay](https://github.com/ayushchinmay)

[Contributing](CONTRIBUTING.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose) · [Apache 2.0 license](LICENSE) · [Third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md)

Please leave recordings, transcripts and settings out of public issue reports.
