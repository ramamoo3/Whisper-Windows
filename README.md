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

The published v0.62 installer is about 154 MB and includes .NET. The v0.63 features below are on the `dev` branch for testing. It is unsigned, so Windows may show a warning. Download it from the [official release](https://github.com/ramamoo3/Whisper-Windows/releases/tag/v0.62). Internet access is needed for model downloads. Once the selected models are on your PC, you can work offline.

## Two shortcuts to remember

| What you want to do | Default shortcut | What happens |
| --- | --- | --- |
| Dictate | Hold **Win + Ctrl + .** (period) | Speak, then release to transcribe and paste. If the target is uncertain, paste manually with **Ctrl + V**. |
| Record a meeting | Press **Win + Ctrl + ,** (comma) | Press once to start and again to stop. A floating timer stays visible during recording. |

To change a shortcut, click its field in **Shortcuts** and press the new combination. The app warns you if Windows cannot register it. **Record here** copies a dictation without pasting it.

## Choose a visual theme

![Default, Snow Globe, Aurora, Cyberpunk, Psychedelic and Point Cloud on the Record screen](docs/images/themes.png)

Choose **Settings → General → Visual theme** and select **Preview** to see recording and transcription without using the microphone. **The OG** brings back the multicolor ribbon from v0.5.5. It follows your voice and pulses while transcribing. Snow Globe, Aurora, Cyberpunk, Psychedelic and Point Cloud switch to a rotating ring during processing. **Default** keeps the standard controls and waveform. Appearance still follows your light, dark or system preference.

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

## Reading and updates

Select a meeting in **Library** and click the book icon at the top right. Reading mode opens a larger window with formatted notes and a timed transcript. Select a transcript turn to edit a speaker label or highlight misheard words and choose **Correct text**. **Replace & learn** updates that occurrence and teaches the Dictionary for future recordings. Review the existing summary separately. Choose **Done** or press **Esc** to return.

During a meeting, click **CC** on the floating bar to open resizable captions. Scroll back up to three minutes while the panel is open. Captions can lag or skip speech, especially on CPU. Try Tiny English on slower PCs. Closing captions stops the preview. The full transcript is processed separately.

At the bottom of **Settings**, select **Check for Updates** to check for a newer stable GitHub release. Confirm the download, then save any unsaved dictations before agreeing to restart. The app checks the installer size and SHA-256 before opening setup. Your saved notes, settings and models remain in place.

## Everyday controls

**History** searches saved dictations and up to 50 recent dictations from this session. **Record** shows the five newest. To teach a name, select a misheard phrase in History, choose **Teach spelling**, enter the correction and select **Learn**. In **Dictionary**, suggest repeated names from the current session or forget a rule. Whole-word corrections apply once to future dictations and meeting speech. Existing files stay unchanged.

Open **Settings → Speech recognition → Suggestions for this PC** for meeting and dictation choices. The guide uses available RAM, logical processors and the active speech device. When local analytics are on, it also considers the median processing time of the last five eligible dictations after three samples of at least two seconds. Timing samples stay in memory. One Whisper model serves both modes. Suggestions never change your model.

**Settings → Meetings → Auto-cutoff** can stop and save a new meeting after 15 minutes to four hours. The floating bar counts down the final minute. The default is Off. Changes apply to the next recording. Imports are unaffected.

Right-click the tray icon for **Microphone**, **Cleanup** and **Open notes folder**. Choose the microphone before recording.

**Cleanup** applies to dictations and meetings. **None** keeps the original wording, **Light** removes fillers, **Medium** also handles short explicit corrections, and **High** also collapses repeated starts. Learned spellings apply independently. Review important wording and names.

**Shortcuts** at the bottom left lets you change your keys at any time. Find voice commands beside **Ready to dictate** on **Record**. Try “first, milk, second, bread” for a numbered list, “new paragraph” for formatting or “scratch that” to undo the last sentence in the current recording. Enable each command separately there.

Both indicators start at the bottom center of your main screen. Drag the meeting bar to remember its location. **Check mic** indicates low input, which can also happen during a pause. Recording continues.

**Analytics** shows 30 days of local counts and durations. Disable counting or reset totals there. **Settings → Settings backup** exports a readable JSON file with learned spellings, shortcuts, appearance, text tools and privacy preferences. Keep it private. Restoring replaces these preferences after confirmation. Model files, device and folder choices, launch settings, activity totals and notes stay on the current machine. See **Help & docs** for storage and uninstall instructions.

## Choose a local summarizer

The installer includes llama.cpp for local summaries. For notes without an AI model, choose **Source excerpts**. For a prose draft, select a summary model.

In **Settings → Meeting summaries**, choose **Download & use**. The app estimates fit from available memory and detected graphics hardware. These are starting points. Check a familiar recording before relying on any model.

For **Preview 7**, try **Qwen3 4B Instruct 2507** (2.50 GB) for multi-topic drafts. The app suggests it with at least 8 GB available memory and a detected GPU with at least 4 GB dedicated memory. These are estimates. We tested on a 16 GB GPU. Existing model selections stay in place until you change them.

**Gemma 4 E2B** is a faster alternative. Try **Qwen 3.5 4B** for short, focused meetings. **Source excerpts** works without a summary model. Check opinions, decisions and deadlines against the timestamped transcript. A draft can miss topics even when it contains no warning.

On our Windows test PC, Qwen3 4B Instruct took 12.76 seconds for an 8-minute discussion and 19.57 seconds for an 18-minute discussion, including local server startup and excluding transcription. It missed the cooling discussion and presented some advice too confidently. The smaller transcript batches used for this model trade some speed for broader coverage.

### Earlier short-recording tests

These numbers predate Preview 7. LFM3 and Granite remain available to people who already have them installed. They are no longer offered as new downloads.

| Model | Download | 2 min | 5 min | 8 min 24 s | Peak MiB | What we saw |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Gemma 4 E2B | 3.11 GB | 6.42 | 6.53 | 8.16 | 2,278 | Covered all four topics. Lost some nuance. |
| Qwen 3.5 4B | 2.74 GB | 6.09 | 8.29 | 9.86 | 3,156 | Good for focused clips. Missed a topic in the full recap. |
| Qwen 3.5 9B | 5.68 GB | 9.12* | 11.42 | 13.97 | 5,460 | Broad coverage at full length. Overstated agreement. |
| Qwen 3.5 2B | 1.28 GB | 3.81* | 7.02 | 4.95 | 1,661 | Fast, but mixed unrelated topics. |
| LokalBot v4 4B | 2.74 GB | 5.88 | 8.28 | 9.96 | 3,186 | Produced prose each time. Check explanations and disagreements. |
| Granite 4.1 8B | 5.35 GB | 8.87 | 11.08 | 16.05* | 6,004 | Missed a topic at five minutes. |
| LFM3 1.7B (CPU) | 1.10 GB | 42.21 | 40.40* | 48.53* | 2,068 | Incomplete responses on both longer clips. |

\* No usable prose summary. Times are seconds from one sequential pass using the same podcast transcript truncated by turn start time on a Windows PC with an RTX 5070 Ti. They include local server startup and exclude model downloads and speech recognition. Peak MiB is the highest sampled summary process working set across the three runs. GPU memory and the rest of the app require additional capacity. This sample did not test long meetings or assigned tasks.

The app checks download size and SHA-256, loads the replacement, saves the selection and removes the previous verified model. Allow room for both models during a switch. If you cancel during download, the current model stays available. Change the model folder under **Settings → Storage**. The summary process exits after use.

## Storage and privacy

- **Settings → Storage** shows the active folders. Move speech and speaker models together or change where new notes are saved. Existing notes stay in their original folder.
- Dictation audio stays in memory. Temporary meeting audio is removed after processing. Allow about 1.5 GB per hour for a typical two-track recording. A crash can leave temporary files behind.
- Notes are plain text. Choose a private folder and check whether it syncs to a cloud service.
- For slower PCs, try Tiny or Base, Fast voice analysis and source excerpts. **Settings → Speech recognition** shows which device loaded Whisper.

[Meeting guide](docs/Meetings.md) · [Hardware compatibility](docs/Compatibility.md) · [Contributing](CONTRIBUTING.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose)

Please leave private recordings, transcripts and settings out of public issue reports.

## Contributors

[Vigneshwer Ramamoorthi](https://github.com/ramamoo3) and [Ayush Chinmay](https://github.com/ayushchinmay)

Whisper Windows is licensed under [Apache 2.0](LICENSE). See the [third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md).
