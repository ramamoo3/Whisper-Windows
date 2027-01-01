# Whisper Windows

**Talk instead of type, in any app. Record a meeting and get searchable notes.** Everything runs on your own PC, and it works offline after one download. No account or subscription.

<p align="center">
  <a href="https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe"><img src="docs/images/download.svg" width="460" alt="Download for Windows 11, free"></a>
</p>

<p align="center"><a href="#install-in-3-steps">How to install</a> · <a href="#try-it">Try it</a> · <a href="#faq">Questions</a> · <a href="https://github.com/ramamoo3/Whisper-Windows/releases/latest">What’s new</a></p>

![Whisper Windows: the Record page in the dark theme in front of a meeting note in the light theme](docs/images/hero.png)

## Install in 3 steps

You need a Windows 11 PC with an Intel or AMD processor.

**1. Download.** Click the big button above. If Edge says the file “isn’t commonly downloaded”, point at it in the list of downloads and choose **⋯ → Keep → Show more → Keep anyway**.

**2. Open the file.** It’s called **Whisper-Windows-Setup** and it’s in your Downloads folder. If Windows says it “protected your PC”, choose **More info → Run anyway**. Then choose **Install**.

**3. Follow the short setup.** Choose your language. Whisper Windows picks the rest for your PC and downloads its speech model once, usually about 520 MB.

<p align="center"><img src="docs/images/app-setup.png" width="480" alt="First setup step with English selected and a speech model picked for the PC"></p>

> **Why does Windows warn me?** The app is new and its installer isn’t signed yet, so Windows doesn’t recognize it. Continue only if you downloaded it from this page. On a work PC, ask your IT team first.

<details>
<summary>Check the download yourself (optional)</summary>

Compare the file’s SHA-256 with the [checksum](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/SHA256SUMS.txt) from the same release. If they differ, don’t open the file. A matching checksum shows that you have the released file. It can’t prove who published it. [Step-by-step instructions](docs/INSTALLATION.md#verify-the-download)

</details>

## Try it

- **Dictate.** Click where you want text, hold **Win + Ctrl + .** (period), speak, then let go. You can also choose **Record here** in the app.
- **Record a meeting.** Ask everyone first. Press **Win + Ctrl + ,** (comma) to start and again to stop. The transcript and key quotes are in **Library**. On a new installation, recording stops and saves after 1 hour 30 minutes unless you change the limit.

Closing the window keeps the app running near the clock. To exit, right-click its icon there and choose **Quit**.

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

![A meeting note in the light theme with a linked source, action item, transcript and Read summary aloud button](docs/images/app-library.png)

<details>
<summary>See follow-up tasks, read-aloud controls, live dictation and the floating bars</summary>

**Follow-up tasks** stay with the Markdown note. Add only the suggestions you want to track.

![Follow-up task editor with a completed item and two suggestions](docs/images/app-tasks.png)

**Read aloud** uses installed Windows desktop voices. Pause, skip to the next section, or change voice and speed.

![Local playback while listening to the action items in a summary](docs/images/app-playback.png)

**Live preview** shows a rolling draft as you speak. Only the final pass can paste or type.

![Live dictation draft on the Record page with Skip history selected](docs/images/app-draft.png)

**Floating bars** come in seven styles and any size from 80% to 200%. Point at a style to preview it.

![Appearance settings with the dictation bar style preview and the bar size slider](docs/images/app-appearance.png)

</details>

### Choose a model for your computer

Start with **Settings → Speech → Recommend for my PC**. Pick a priority and review the plan before applying it. **Quick test** uses a short synthetic English sample. **Test with audio file** times a sample of your own speech. These checks run locally.

![Speech settings with the microphone, spoken language and the models for dictation and meetings](docs/images/app-speech.png)

Cohere Transcribe 2 Nano, TheWhisper and Parakeet can handle everyday speech. TinyASR is the smallest at 100 MB and was the fastest in our English test, but it made more mistakes. For completed meetings, you can also choose the larger Cohere Transcribe 2, which works best with a graphics card. Speech recognition, speaker labeling and optional AI notes use different models. [Compare models and trade-offs](docs/Guide.md#model-review) · [Hardware and languages](docs/Compatibility.md) · [Long-call benchmark](docs/Benchmarks.md)

## FAQ

### Why did a two-person podcast get three speaker labels?
Brief changes in sound can split one voice into several labels. In **Record**, choose **Podcast → Speakers → Up to 2** before recording or importing. For an existing note, open **Library → Edit speakers** and merge the extra label into the correct one. You can remember the limit for that preset. [Speaker controls and examples](docs/Meetings.md#check-speaker-labels)

### Can I use this for a meeting over an hour?
Yes. New installations stop and save after 1 hour 30 minutes, so raise **Settings → Meetings & memos → Stop and save after** first if you need longer. Also check free space and power settings. The [long-call report](docs/Benchmarks.md) covers a 72-minute recorded call and an accelerated 65-minute two-track recovery test. Overlapping or brief speakers can be missed. Try a short recording with the same headset and meeting software before an important call.

### What leaves my PC?
The app contacts download hosts for models and GitHub for updates. Recognition and summaries run locally. Notes are readable Markdown files. Recovery audio, settings and drafts may contain sensitive material. Choose a folder outside cloud sync if needed. A destination app, shared screen or clipboard manager can expose text. [Privacy and retention](docs/Guide.md#privacy-on-a-shared-or-work-pc)

### Can I use it without a dedicated graphics card?
Yes. Setup picks Cohere Transcribe 2 Nano for its 14 languages, which runs on the processor. If that feels slow, try TinyASR, which is quicker but misses more words. Meeting notes start as source excerpts, which need no AI model. For a written summary on a PC like this, the app suggests Gemma 4 E2B when about 7 GB of memory is free. Expect it to take several minutes for a long meeting. [Why this model](docs/Summary-models.md#without-a-dedicated-graphics-card)

### Where are settings and help?
Open **Settings**, press **Ctrl + F** and type a keyword like “speaker” or “GPU”. Press **Enter** to open the first group and **Alt + Left** to go back. Select the information icon for details. [Settings guide](docs/Guide.md#find-a-setting)

### How do I update, free space or uninstall?
Use **Settings → App & updates** for **Check for Updates** and **Uninstall…**. To remove an inactive speech model, open **Settings → Privacy & files → Manage speech models**. Saved notes and recordings are kept by default during removal. [Update and uninstall options](docs/INSTALLATION.md#uninstall-and-reinstall)

## Documentation and support

[User guide](docs/Guide.md) · [Meetings and recovery](docs/Meetings.md) · [Summary models](docs/Summary-models.md) · [Installation and deployment](docs/INSTALLATION.md) · [What changed in 0.70.0](docs/releases/v0.70.0.md)

[Report a bug](https://github.com/ramamoo3/Whisper-Windows/issues/new) · [Report a security issue](SECURITY.md) · [Build and contribute](CONTRIBUTING.md) · [Apache 2.0 license](LICENSE) · [Third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md)

Keep private recordings, transcripts and unredacted logs out of public issues. Downloaded models have their own license terms.
