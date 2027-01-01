# Whisper Windows

**Dictate in any text field, save a voice memo, or turn a meeting into searchable notes.** Whisper Windows runs transcription, speaker labeling, summaries and read-aloud on your Windows PC. Download the models you need once, then work offline. No account, meeting bot, calendar access or subscription required.

**[Download for Windows 11 x64](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe)** · [Release notes](https://github.com/ramamoo3/Whisper-Windows/releases/latest) · [Verify the download](docs/INSTALLATION.md#verify-the-download) · [Get started](#get-started) · [FAQ](#faq)

[![Whisper Windows with the Aurora theme, Record page, meeting controls and dictation shortcuts](docs/images/intro.png)](https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.65.0/Whisper-Windows-Intro.mp4)

[Watch the 46-second walkthrough](https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.65.0/Whisper-Windows-Intro.mp4) · MP4 with narration and captions, recorded in 0.65.0 · [Caption file](https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.65.0/Whisper-Windows-Intro.srt)

> [!IMPORTANT]
> The installer is **unsigned**. Windows may show an unknown publisher or SmartScreen warning. Download only from this repository, compare the SHA-256 with the same release’s [checksum](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/SHA256SUMS.txt) and follow your organization’s software policy. If the checksum differs or you’re unsure of the source, stop. A checksum verifies the file against the release. It cannot establish publisher identity. [Installation and removal guide](docs/INSTALLATION.md)

## Get started

1. **Install** and open Whisper Windows from Start. The installer includes .NET and the local summary runtime. Model downloads are separate.
2. **Choose a speech model** in the tour. For a small first download, try Whisper Base. Choose **Source excerpts** for timed highlights without a second large model. Later, use **Settings → Speech → Recommend for my PC** to review a setup based on your language, priorities and available memory.
3. **Try one sentence.** When the app says **Ready to dictate**, place your cursor in a text field, hold **Win + Ctrl + .** (period), speak, then release. Use **Record here** to try it in the app first.
4. **Try a meeting.** Get permission to record, check the audio sources and press **Win + Ctrl + ,** (comma) to start. Press again to finish. Open **Library** for the transcript, summary and tasks.

Closing the window leaves the app in the tray. Recording continues until you stop it or reach your chosen cutoff. Use the tray menu to quit.

## Features

| For | What you can do |
| --- | --- |
| Everyday dictation | See a live draft, speak lists and punctuation, teach spellings, insert voice snippets and skip session history. |
| Personal memos | Save a microphone-only thought directly to Library without changing your meeting preset. |
| Calls and interviews | Capture your microphone and PC sound together, open live captions, bookmark moments and add private timestamped comments. Import WAV, MP3, M4A or FLAC. |
| Review | Follow citations, reassign speakers, [correct words or split turns](docs/Meetings.md#correct-the-transcript), undo saved edits and listen to a summary or action items. |
| Follow-up | Review suggested tasks, edit owners and dates, then filter Library for open tasks. Preview the recap before copying. Export plain text, SRT or WebVTT. |
| Your PC | Search Settings, time your speech model, remove unused downloads and release idle model memory. Customize the theme, shortcuts and recording indicator. |

### From a decision to its source

Click a timestamp in the summary to check what was said. A draft can misstate a date or assign work to the wrong person. Verify decisions and owners before sharing.

![A meeting note in the light theme with a linked source, action item, transcript and Read summary aloud button](docs/images/v065-library.png)

<details>
<summary>See follow-up tasks, read-aloud controls, live dictation and the floating bars</summary>

**Follow-up tasks** stay with the Markdown note. Add only the suggestions you want to track.

![Follow-up task editor with a completed item and two suggestions](docs/images/v065-tasks.png)

**Read aloud** uses installed Windows desktop voices. Pause, skip to the next section, or change voice and speed.

![Local playback while listening to the action items in a summary](docs/images/v065-playback.png)

**Live preview** shows a rolling draft as you speak. Only the final pass can paste or type.

![Live dictation draft on the Record page with Skip history selected](docs/images/v065-draft.png)

**Floating bars** come in seven styles and any size from 80% to 200%. Point at a style to preview it.

![Appearance settings with the dictation bar style preview and the bar size slider](docs/images/appearance.png)

</details>

### Choose a model for your computer

Start with **Settings → Speech → Recommend for my PC**. Pick a priority and review the plan before applying it. **Quick test** uses a short synthetic English sample. **Test with audio file** times a sample of your own speech. These checks run locally.

![PC recommendation for a CPU configuration with options to test a sample or review setup](docs/images/v065-guide.png)

TheWhisper, Cohere Transcribe 2 Nano and Parakeet can handle everyday speech. For completed meetings, you can also choose the larger Cohere Transcribe 2, which works best with a graphics card. Speech recognition, speaker labeling and optional AI notes use different models. [Compare models and trade-offs](docs/Guide.md#model-review) · [Hardware and languages](docs/Compatibility.md) · [Long-call benchmark](docs/Benchmarks.md)

## FAQ

### Why did a two-person podcast get three speaker labels?
Brief changes in sound can split one voice into several labels. In **Record**, choose **Podcast → Speakers → Up to 2** before recording or importing. For an existing note, open **Library → Edit speakers** and merge the extra label into the correct one. You can remember the limit for that preset. [Speaker controls and examples](docs/Meetings.md#check-speaker-labels)

### Can I use this for a meeting over an hour?
Yes. Check your recording cutoff, free space and power settings first. The [long-call report](docs/Benchmarks.md) covers a 72-minute recorded call and an accelerated 65-minute two-track recovery test. Overlapping or brief speakers can be missed. Try a short recording with the same headset and meeting software before an important call.

### What leaves my PC?
The app contacts download hosts for models and GitHub for updates. Recognition and summaries run locally. Notes are readable Markdown files. Recovery audio, settings and drafts may contain sensitive material. Choose a folder outside cloud sync if needed. A destination app, shared screen or clipboard manager can expose text. [Privacy and retention](docs/Guide.md#privacy-on-a-shared-or-work-pc)

### Can I use it without a dedicated GPU?
Yes. Try Cohere Transcribe 2 Nano or Parakeet where your language is supported, or Whisper Base. Use source excerpts to avoid the memory and processing time of AI generation. New profiles release the speech model after five idle minutes.

### Where are settings and help?
Open **Settings**, press **Ctrl + F** and type a keyword like “speaker” or “GPU”. Press **Enter** to open the first group and **Alt + Left** to go back. Select the information icon for details. [Settings guide](docs/Guide.md#find-a-setting)

### How do I update, free space or uninstall?
Use **Settings → App & updates** for **Check for Updates** and **Uninstall…**. To remove an inactive speech model, open **Settings → Privacy & files → Manage speech models**. Saved notes and recordings are kept by default during removal. [Update and uninstall options](docs/INSTALLATION.md#uninstall-and-reinstall)

## Documentation and support

[User guide](docs/Guide.md) · [Meetings and recovery](docs/Meetings.md) · [Summary models](docs/Summary-models.md) · [Installation and deployment](docs/INSTALLATION.md) · [What changed in 0.67.0](docs/releases/v0.67.0.md)

[Report a bug](https://github.com/ramamoo3/Whisper-Windows/issues/new) · [Report a security issue](SECURITY.md) · [Build and contribute](CONTRIBUTING.md) · [Apache 2.0 license](LICENSE) · [Third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md)

Keep private recordings, transcripts and unredacted logs out of public issues. Downloaded models have their own license terms.
