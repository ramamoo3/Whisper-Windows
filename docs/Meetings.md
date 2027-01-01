# Recording and meeting notes

Whisper Windows 0.70.0 · [Installation](INSTALLATION.md) · [Recommend for my PC](Compatibility.md#recommend-for-my-pc) · [Summary models](Summary-models.md)

| I want to… | Start here | Where the text goes |
| --- | --- | --- |
| Dictate into another app | Click an editable field and hold **Win + Ctrl + .** (period). Release to transcribe. | The focused field when possible. Check the status if the app falls back to copying. |
| Save a thought for later | **Record → Voice memo** | **Library → Voice memos** |
| Record a conversation | **Record → Record meeting** or **Win + Ctrl + ,** (comma) | **Library → Meetings** |
| Transcribe an existing file | **Record → Import audio** | **Library** |

These are the default shortcuts. Change them in **Settings → Shortcuts**. To revisit setup, choose **Settings → App & updates → Take the tour**. In Settings, press **Ctrl+F** to search, select a help icon for details or use **Alt+Left** to return to the sections.

## Start a meeting

1. Get everyone's permission. In **Record**, choose a **Preset** and check the audio sources shown underneath. PC audio can include calls, notifications and other apps. Headphones help prevent echo.
2. Leave **Speakers** on **Auto** or choose a maximum if you know how many people will speak. For audio source names only, set **Settings → Meetings & memos → Speaker labels** to **Off**. Pick the microphone under **Settings → Speech**.
3. Select **Record meeting**. Wait for the timer before speaking. New models may need to download first. Drag the floating timer to move it. Closing the main window hides it and leaves the recorder running.
4. Use **CC** for live captions. They show up to three minutes of recent speech from the time you turn them on. The first words may be delayed or missed. Closing captions leaves the recording running. The final transcript is processed separately.
5. Select **Stop** on the recorder, use the tray menu or press the meeting shortcut again. Keep the app open while it transcribes. The transcript is saved before the summary. When offered, **Open note** lets you read it early and **Skip summary** keeps the saved text.

| Preset on Record | Microphone | PC audio |
| --- | :---: | :---: |
| Automatic, Meeting, General | Yes | Yes |
| Podcast | No | Yes |
| Lecture, Interview, Personal notes | Yes | No |

**Automatic** still records both sources. For a lecture playing on the PC, choose **Podcast** to capture playback only, then choose the Lecture template in Library when summarizing. Changing the writing template later cannot recover a missing audio source.

### Notes, bookmarks and automatic stop

On the floating recorder, select the bookmark icon to mark a moment. Open **Notes**, type a comment and press **Enter** or **Add**. **Undo** removes the last annotation. Submitted entries appear under **My notes**. The app checkpoints annotations for recovery, but a crash can lose unfinished text or the most recent change. Text you are still typing is saved if Windows shuts down normally. Your annotations stay outside the text sent to the summary model.

**Settings → Meetings & memos → Stop and save after** sets a limit for new meetings and voice memos. New installations start at 1 hour 30 minutes, and older profiles keep their setting. The recording is saved when it stops. Choose **Off** to stop manually. A quiet microphone warning does not end the recording. Check mute, the selected input and Windows microphone permissions.

### Voice memos and imports

**Voice memo** uses the microphone and your dictation model. It skips speaker analysis and leaves the meeting preset unchanged. With summaries enabled, memos initially get excerpts. For a prose draft, enable a local summary model, open the memo in Library and select **Summarize**. **⋯ → Edit title…** lets you rename the displayed title. Memos use the same notes folder and removal options as meetings.

**Import audio** opens a local WAV, MP3, M4A or FLAC file using Windows codecs. WAV files can be 16-bit, 24-bit, 32-bit or surround. Compressed WAV files from phone systems work if Windows has the codec. It leaves the original file unchanged. Cancelling can leave partial text in Library. Keep the original if you want to compare recognizers or rerun speaker analysis.

## Recording preferences

**Settings → Speech → Dictation and live captions** selects the primary recognizer. Choose **Download & use** to switch. Voice memos and the [PC guide's speed tests](Compatibility.md#measure-the-active-speech-model) also use this model.

**Settings → Speech → Meetings and imports** controls final transcripts. The same choice appears under **Advanced · Meetings and imports** during setup. Leave **Same as dictation** selected to share one recognizer. A separate option replaces the primary recognizer for completed meetings and imported files. Missing files download before first use.

| Recognizer | Where to select it | Language and timing |
| --- | --- | --- |
| TheWhisper Large v3 Turbo | Primary, then **Same as dictation** for meetings | 39 languages. Set **Spoken language** for short or noisy clips. |
| Whisper Large v3 Turbo and Base | Primary, then **Same as dictation** for meetings | Many more languages than the others. Base is the smallest download. Set **Spoken language** for short or noisy clips. |
| Parakeet v3 Q4 · CPU | Primary or separate meeting model | Automatic recognition across 25 European languages. Uses word timings. It ignores the Whisper language override. |
| Cohere Transcribe 2 Nano · CPU | Primary or separate meeting model | 14 languages. Set the language explicitly. Times cover chunks of speech. |
| Cohere Transcribe 2 | Separate meeting model | The same 14 languages. Uses **Spoken language** or automatic detection. Best with a graphics card. Times cover chunks of speech. |

Releases before 0.68 also offered Qwen3-ASR and the Small and Tiny Whisper models. If you use one, it stays selected and keeps working until you switch to another model.

For **Cohere**, choose Arabic, Chinese, Dutch, English, French, German, Greek, Italian, Japanese, Korean, Polish, Portuguese, Spanish or Vietnamese. Select the language spoken in the recording before importing or starting the meeting. A wrong setting can affect the whole transcript. For mixed-language audio, try TheWhisper with automatic detection.

The [PC guide](Compatibility.md) recommends one recognizer for all speech. After applying a plan, check **Meetings and imports** again if you use a separate model. For lower idle memory use, set **Settings → Speech → Free memory when idle**. The next job may take longer to start.

## Check speaker labels

For a two-person podcast, choose **Record → Preset → Podcast**, then **Speakers → Up to 2** before starting or importing the file. Leave **Settings → Meetings & memos → Speaker labels** on **Auto** or select **Fast** or **Detailed**. A maximum limits numbered voices. It never forces a silent person to appear. In a long call, it also lets people who speak only briefly get their own label. Choose the number of people you expect. If a guest joins another episode, raise the limit or choose **Auto** again.

![Podcast preset with a maximum of two speakers](images/app-podcast.png)

The limit is saved separately for each preset on your PC. Imports use the selected preset. For a live meeting with two active tracks, the limit covers both tracks together. The app gives each speaking track one label when possible, then allocates the remaining labels by speech duration. Voices on different tracks are analyzed independently. A low limit can leave speech unidentified or group distinct people together. A voice memo skips speaker analysis.

**Speaker labels** in **Settings → Meetings & memos** controls diarization, the estimate of when different people spoke. **Auto** uses Fast, or Detailed if only that model is installed. **Fast** uses CAM++ and **Detailed** uses WeSpeaker with more frequent checks. **Off** keeps the source, such as Mic, PC or File. Speaker analysis runs on the CPU.

**Speaker numbers do not establish identity.** Numbering is independent for each audio source. One person can receive several labels, and similar voices can share one. Interruptions, echo, short replies and rapid changes within a single speech chunk are especially difficult. Look for **unknown** and **overlap**. Check any inferred attendee list and action owner before sharing.

1. In **Library**, choose **Edit speakers** or right-click a transcript turn and choose **Edit speaker**. In reading mode you can also press **F2**. Pick an existing speaker or type a name. Saving changes just that turn by default.
2. To merge a duplicate, choose the correct speaker, check the number of matching turns and select the checkbox to include them all. This affects only the same audio source. After a merge, **Remember limit of…** lets you choose a preset for future recordings. Only the number is saved in settings. Speaker names stay in the note.
3. Open the book icon for reading mode. Press **Ctrl+F** to find words or follow one speaker. Choose **Unassigned or overlapping** to review blank, unknown and overlap labels individually. **Numbers and unclear words** finds numeric details and explicit markers such as “inaudible”. Saved notes have no word-confidence scores.

For a recurring group, open **More (…) → Suggest names from another note** in reading mode. Choose a meeting from the current Library results. Its named speakers become choices in **Edit speaker** until you close this note or clear the suggestions. You choose who spoke. The app saves no voice profiles.

![Assigning one turn to Casey in reading mode, with an optional checkbox to rename both matching turns](images/assign-speaker.png)

If no words are recognized, check the message before closing the app. A recording with a signal but no transcript is kept for recovery on restart. The same applies when a track with detected speech yields no text while another track succeeds. Digital silence can be discarded. An imported file stays where you opened it.

## Correct the transcript

Double-click a spoken word in Library or reading mode. For a phrase, highlight complete words within one turn and press **Ctrl+H**. Enter the correction and choose its scope.

| Choice | What changes |
| --- | --- |
| **Replace once** | Only the selection. Use this for a name like “Mae” that sometimes sounds like the verb “may”. |
| **Replace all in meeting** | The displayed number of whole-word matches across all speakers and sources, ignoring case. Labels, notes and saved tasks stay intact. |
| **Replace & remember** | This occurrence and a local Dictionary rule for future dictations and meetings. Existing rules with different replacements are protected. |

![Correcting both occurrences of Mira to Meera in this meeting without changing the Dictionary](images/correct-transcript.png)

For a missed speaker change, put the cursor between words, right-click and choose **Split turn at cursor**. Both halves retain the original timestamp. Assign each half separately. **Join with next turn** combines adjacent speech from the same source and speaker and keeps the first timestamp. When multiple turns share a timestamp, source and speaker, citations remain plain text so they cannot take you to the wrong turn.

**Ctrl+Z** and **Ctrl+Y** in the reader undo and redo saved transcript edits. The arrows in **Edit speakers** use the same history. Undo also removes a spelling introduced by that edit if the rule is still unchanged. History stays in memory for the last edited meeting, up to 24 edits and fewer for large notes. Regenerating a summary, changing the file elsewhere, editing another meeting or quitting can end that history.

An edited transcript may leave the summary out of date. Check it before sharing. Use **Refresh summary** or **Refresh excerpts** in reading mode to generate notes again with your local settings. Manually edited drafts and saved tasks are preserved. Review task owners separately.

## Review, listen and share

Choose **Settings → Meetings & memos → Meeting summaries**. **Transcript only** skips notes. **Source excerpts** selects timed quotes. A [local AI model](Summary-models.md) can draft a recap and actions. Check the model removal notice when changing modes.

In **Library**, choose a writing template and select **Summarize** or **Highlights**. Select a citation or bookmark to jump to the transcript. The app keeps the transcript during regeneration. Check edited drafts separately. Items marked **To confirm** are quotes that sound like a decision or task. Accepting one in **⋯ → Tasks…** removes the marker. A generated draft can omit a topic, infer agreement or attach a task to the wrong person. Verify decisions, names, amounts and deadlines before circulating it.

| Control | What it does |
| --- | --- |
| **Read summary aloud** | Plays the draft or excerpts. Use the arrow for one section, or pause and skip between sections. Choose an installed Microsoft desktop voice and speed under **Voice**. The choice lasts until you quit. Starting a recording stops playback. |
| **⋯ → Tasks…** | Add your own items or accept suggested actions individually. **Save tasks** writes the checklist into the Markdown file. Completing an item leaves the original summary unchanged. Use the **Open tasks** filter to find unfinished work. |
| **⋯ → Copy recap…** | Review an editable copy of an unchanged generated draft. The copy omits the full transcript, attendee list, source links and personal annotations. The recap itself can still contain names and sensitive quotes. Other apps may read the clipboard. |
| **Export…** | Saves timed transcript rows as text, SubRip or WebVTT. Subtitle end times are approximate. Check synchronization before distribution. |

A transcript-only note needs excerpts or a summary before playback. Saved checklist entries stay outside summary generation, playback and copied recaps. The original action may still appear in the draft.

## Files and privacy

Release builds use `%LOCALAPPDATA%\Whisper Windows` for settings, temporary audio and the default model and notes folders. Notes, saved dictations and tasks are **unencrypted Markdown**. Choose a private folder and check any cloud sync or backup rules before recording confidential material.

- **Settings → Privacy & files → Hide app windows during screen sharing** requests capture exclusion for this session. Check your share preview. Menus, dialogs, notifications and some capture tools can still expose content.
- **Record → Skip history** pauses history, auto-saving and counts for new dictations. Meetings and voice memos are still saved. **History** includes saved dictations and up to 50 recent session entries. Save any session-only text you need before quitting.
- **Settings → Privacy & files** shows the current folders. **Change…** next to **Notes and saved dictations** sets the folder for future saves and Library searches. Existing notes stay where they are. **Change…** next to **Downloaded models** moves managed models. Allow room for a copy.
- **Downloaded speech models → Remove…** removes verified inactive downloads. Switch away from an active model first. Choose Fast or Detailed if Auto is keeping the other speaker model available.

If the chosen notes folder becomes unavailable, the app tries to save the transcript in `%LOCALAPPDATA%\Whisper Windows\Notes`. Check the status message and that folder if a meeting is missing from Library.

Temporary meeting tracks use about 115 MB per hour each. The app normally removes them after transcription. Interrupted jobs may leave audio and recovery metadata. Reopen Whisper Windows and check for a recovery prompt before clearing those files. A recovered recording can be incomplete.

## Reading and removing notes

Search Library by title or text. To delete one note, select it and choose **⋯ → Delete…**. To delete several, **Ctrl**-click them or **Shift**-click a range, then choose **Delete**. Review the confirmation. Saved files go to the Windows Recycle Bin where supported. Some drives may delete them permanently. Removing an unsaved session dictation cannot be undone. Imported source recordings stay in place.

## Storage and uninstall

Finish recording and processing first. Under **Settings → App & updates**, use **Back up…** for portable preferences. Copy important notes separately. **Check for Updates** checks stable releases on request. Choose **Uninstall…** to open the removal dialog, or quit from the tray and use **Windows Settings → Apps → Installed apps → Whisper Windows → Uninstall**.

Leave personal file options unchecked to keep meeting notes, voice memos, saved dictations and leftover recordings. Review every selected folder before approving deletion. Uninstalling removes settings. After reinstalling, use **Settings → Privacy & files** to point Library back to a custom notes folder. See [Installation and removal](INSTALLATION.md).

## Build and checks

For source builds on Windows x64, install the .NET 10 SDK and run these commands from the repository root. The first build needs network access for missing dependencies and the bundled llama.cpp archive.

```powershell
dotnet build src/WhisperWindows -c Release
dotnet run --project tests/Checks -c Release
```

The default checks exercise offline behavior. Add `-- --long-recording` to the second command for the simulated two-track recording test. See [speech and speaker validation](Wave3-validation.md) and [Qwen3-ASR validation](Wave4A-validation.md) for development fixtures and earlier measurements.

<details>
<summary>Optional checks with installed models</summary>

Append one set of arguments to the second command. Replace the paths with local files you have permission to use.

| Arguments | Check |
| --- | --- |
| `-- --live-llm "<LocalSummaries/GUID folder>"` | Run an installed summary model against test input. |
| `-- --idle-model "<path to Whisper .bin>"` | Check CPU model unloading and reloading. |
| `-- --voices "<16 kHz mono WAV>" 1800 0` | Replay 30 minutes with automatic speaker count. Put the verified WeSpeaker and segmentation files in `local-data/Models`. Use duration 0 to process the clip once. |
| `-- --shared-parakeet .local-build/w3` | Check shared recognition and idle reload with the Wave 3 fixtures. |

</details>
