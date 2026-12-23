# Whisper Windows · v0.64.1

**Setup option** — Choose **Use CPU transcription and source excerpts** to avoid GPU inference and AI generation. This saves CPU, Fast and excerpts as your preferences. To return to GPU detection, select Automatic under Speech recognition and quit from the tray before reopening. To use AI summaries again, select a local model in Meeting summaries.

## Get started

Choose a speech model in the first-launch tour. Tiny English downloads about 74 MiB. Large v3 Turbo, the default, downloads about 547 MiB. Wait for **Ready to dictate**.

Click a text field, hold **Win + Ctrl + .** while speaking, then release. If the app cannot confirm the paste target, use **Ctrl + V**. Click a shortcut in the tour or **Shortcuts** and press the new combination. Press Esc to cancel.

## Reading and updates

Select a meeting in **Library** and click the book icon at the top right. Reading mode opens a larger window with formatted notes and a timed transcript. Select a transcript turn to edit a speaker label or highlight misheard words and choose **Correct text**. **Replace & learn** updates that occurrence and teaches the Dictionary for future recordings. Review the existing summary separately. Choose **Done** or press **Esc** to return.

During a meeting, click **CC** on the floating bar to open resizable captions. Scroll back up to three minutes while the panel is open. Captions can lag or skip speech, especially on CPU. Try Tiny English on slower PCs. Closing captions stops the preview. The full transcript is processed separately.

At the bottom of **Settings**, select **Check for Updates** to check for a newer stable GitHub release. Confirm the download, then save any unsaved dictations before agreeing to restart. The app checks the installer size and SHA-256 before opening setup. Your saved notes, settings and models remain in place.

## Everyday controls

**History** searches saved dictations and up to 50 recent dictations from this session. **Record** shows the five newest. To teach a name, select a misheard phrase in History, choose **Teach spelling**, enter the correction and select **Learn**. In **Dictionary**, suggest repeated names from the current session or forget a rule. Whole-word corrections apply once to future dictations and meeting speech. Existing files stay unchanged.

Open **Settings → Speech recognition → Recommended system settings** for meeting and dictation choices. The guide uses available RAM, logical processors and the active speech device. When local analytics are on, it also considers the median processing time of the last five eligible dictations after three samples of at least two seconds. Timing samples stay in memory. Choose Whisper or Parakeet v3 Q4 for **Dictation and live captions**. Leave **Meetings and imports** on **Same as dictation** to share one model. Parakeet uses the CPU and supports 25 European languages. You can also choose Parakeet or Qwen3-ASR for final transcripts separately. The app releases the primary model before loading a different recognizer. Suggestions never change your model.

**Settings → Meetings → Auto-cutoff** can stop and save a new meeting after 15 minutes to four hours. The floating bar counts down the final minute. The default is Off. Changes apply to the next recording. Imports are unaffected.

Right-click the tray icon for **Microphone**, **Cleanup** and **Open notes folder**. Choose the microphone before recording.

**Cleanup** applies to dictations and meetings. **None** keeps the original wording, **Light** removes fillers, **Medium** also handles short explicit corrections, and **High** also collapses repeated starts. Learned spellings apply independently. Review important wording and names.

**Shortcuts** at the bottom left lets you change your keys at any time. Find voice commands beside **Ready to dictate** on **Record**. Try “create a list, one milk, two bread” or “first, milk, second, bread” for a numbered list, “new paragraph” for formatting or “scratch that” to undo the last sentence in the current recording. Enable each command separately there.

Both indicators start at the bottom center of your main screen. Drag the meeting bar to remember its location. **Check mic** indicates low input, which can also happen during a pause. Recording continues.

**Analytics** shows 30 days of local counts and durations. Disable counting or reset totals there. **Settings → Settings backup** exports a readable JSON file with learned spellings, shortcuts, appearance, text tools and privacy preferences. Keep it private. Restoring replaces these preferences after confirmation. Model files, device and folder choices, launch settings, activity totals and notes stay on the current machine. See **Help & docs** for storage and uninstall instructions.

## Choose a transcription device

In **Settings → Speech recognition**, Automatic prioritizes a dedicated Vulkan GPU. Pick an available GPU or CPU to change it. Check the active device shown below the selector. If your GPU is missing, check the laptop’s graphics drivers and restart Whisper Windows. Base or Tiny can improve response time on CPU.

## Record a meeting

Get everyone's permission. **PC audio** captures notifications too. Press **Win + Ctrl + ,** or the red record button and wait for the timer. The floating timer stays visible when you hide the main window. Press the meeting shortcut again or select **Stop** and keep the app running while it transcribes. Use **Library** to find the transcript.

**Notes** sets both the format and the audio inputs. Automatic, Meeting and General capture the microphone and PC. Podcast captures PC sound only. Lecture, Interview and Personal notes use only the microphone. Check the input label before starting. Use headphones on calls to reduce echo.

**Voice analysis** estimates how many people spoke. Auto reuses an installed model or chooses Fast. Detailed uses more overlapping audio. Off skips speaker labels. The first download takes 31–34 MiB. Keep the app open until the transcript is saved.

Speaker labels are estimates. Overlap and unclear turns can appear as **overlap** or **unknown**. To correct a label, open **Library → Edit speakers**, select a turn and type a name or choose a label. To merge or rename a speaker, apply the change to all matching turns on that source. Select **Save speaker**. Generated notes use anonymous speaker IDs during processing. Renaming all matching turns also updates attendee, owner and citation labels locally in an unchanged draft. Edited drafts stay intact.


## Files and privacy

Meeting audio is temporarily stored on disk. Notes are plain Markdown in the folder shown in Settings. Saving dictations is optional. Clearing session history leaves saved files in place. Your last dictation may remain on the clipboard.

Closing the window hides the app. To exit, choose **Quit Whisper Windows** from the system tray.

[User guide](https://github.com/ramamoo3/Whisper-Windows/blob/main/docs/Meetings.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose)

Please keep private recordings, transcripts and personal information out of bug reports.


## Checking a summary

Select a template on Record or in Library. Automatic uses transcript cues. Meeting, Podcast, Lecture, Interview, Personal notes and General change the writing instructions and headings. Podcast omits clearly bounded sponsor reads from the draft. The original recording transcript stays intact.

AI drafts list attendees, a summary, key discussion points and action items before the transcript. The app asks the local model to review its draft and checks supporting phrases against the transcript. When a passage cannot be summarized reliably, it marks the fallback as **Source excerpts**. Check commitments against the timed transcript. Overlapping speech, short replies and corrections remain difficult. Speaker labels do not establish identity.

**Source excerpts** in Settings works without a summary model. It also avoids AI paraphrasing. For lower memory use, try Tiny or Base English with Fast voice analysis. Automatic transcription prefers a dedicated Vulkan GPU when available and falls back to CPU. Voice analysis uses CPU.

## Import a recording

Choose **Import audio** to process a local WAV, MP3, M4A or FLAC file. Import reads the original using Windows codecs without recording the microphone or changing the file. Cancelling during transcription may leave partial text in Library. Keep the original if you plan to compare voice settings.

**Fast** uses 3D-Speaker CAM++ with overlapping ten-second windows. **Detailed** uses WeSpeaker and examines more overlapping windows. **Auto** reuses an existing speaker model and prefers Fast on fresh installs. The first use of each model requires a download. An added speaker model stays available for offline switching. Uncertain turns can still be labeled unknown.

For a model comparison, choose **Off · transcript only** before recording. Choose **Podcast** for prerecorded audio. Start a new recording for each duration, stop it, and wait for the transcript to appear in Library. Save each transcript once so every model receives the same text.

## Model downloads

**Settings → Storage → Speech, speakers and summaries → Change** moves verified speech models, speaker files, llama.cpp and the selected summary model into a dedicated folder. Keep both drives connected and allow space for the copy. Notes stay in their existing location unless you choose another folder for future saves.

Select a model in the tour or use **Settings → Meeting summaries → Download & use**. The installer includes llama.cpp. The selected weights download from Hugging Face. Transcript only and Source excerpts need no summary model.

Summaries run in a private local process. The app stops it after writing a draft or cancelling the job. The selected model and extracted runtime stay in the LocalSummaries subfolder of the model folder for offline use.

## Reading and removing notes

Choose **Library** and select a note. The list stays narrow so the reading area can grow. Select **Summarize** (or **Highlights** in Source excerpts mode) to regenerate a draft from an existing transcript. To switch between prose AI summaries and Source excerpts, select the desired option under **Settings → Meeting summaries**.

Choose one note, Ctrl-click several, or Shift-click a range. Select **Delete** and review the confirmation. Saved Markdown files go to the Windows Recycle Bin where supported. Other drives may delete permanently. Removing a session-only dictation cannot be undone. Original imported audio files stay in place.
