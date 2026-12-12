# Whisper Windows · v0.61

**Setup option** — Choose **Use CPU transcription and source excerpts** to avoid GPU inference and AI generation. This saves CPU, Fast and excerpts as your preferences. To return to GPU detection, select Automatic under Speech recognition and quit from the tray before reopening. To use Ollama again, uncheck source excerpts and select a local model.

## Get started

Choose a speech model in the first-launch tour. Tiny English downloads about 74 MiB. Large v3 Turbo, the default, downloads about 547 MiB. Wait for **Ready to dictate**.

Click a text field, hold **Win + Ctrl + .** while speaking, then release. If the app cannot confirm the paste target, use **Ctrl + V**. Click a shortcut in the tour or **Settings** and press the new combination. Press Esc to cancel.

## Choose a transcription device

In **Settings → Speech recognition**, Automatic prioritizes a dedicated Vulkan GPU. Pick an available GPU or CPU to change it. Check the active device shown below the selector. If your GPU is missing, check the laptop’s graphics drivers and restart Whisper Windows. Base or Tiny can improve response time on CPU.

## Record a meeting

Get everyone's permission. **PC audio** captures notifications too. Press **Win + Ctrl + ,** or the red record button and wait for the timer. The floating timer stays visible when you hide the main window. Press the meeting shortcut again or select **Stop** and keep the app running while it transcribes. Use **Library** to find the transcript.

**Notes** sets both the format and the audio inputs. Automatic, Meeting and General capture the microphone and PC. Podcast captures PC sound only. Lecture, Interview and Personal notes use only the microphone. Check the input label before starting. Use headphones on calls to reduce echo.

**Voice analysis** estimates how many people spoke. Auto reuses an installed model or chooses Fast. Detailed uses more overlapping audio. Off skips speaker labels. The first download takes 31–34 MiB. Keep the app open until the transcript is saved.

Speaker labels are estimates. Overlap and unclear turns can appear as **overlap** or **unknown**. To correct a label, open **Library → Edit speakers**, select a turn and type a name or choose a label. To merge or rename a speaker, apply the change to all matching turns on that source. Select **Save label**. Names stay in the transcript. Summaries omit speaker labels to avoid implying identities.


## Files and privacy

Meeting audio is temporarily stored on disk. Notes are plain Markdown in the folder shown in Settings. Saving dictations is optional. Clearing session history leaves saved files in place. Your last dictation may remain on the clipboard.

Closing the window hides the app. To exit, choose **Quit Whisper Windows** from the system tray.

[User guide](https://github.com/ramamoo3/Whisper-Windows/blob/main/docs/Meetings.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose)

Please keep private recordings, transcripts and personal information out of bug reports.


## Checking a summary

Select a template on Record or in Library. Automatic uses transcript cues. Meeting, Podcast, Lecture, Interview, Personal notes and General change the writing instructions and headings. Podcast omits clearly bounded sponsor reads from the draft. The original recording transcript stays intact.

Local AI drafts start with short takeaways and a prose summary. The app asks the local model to review its draft and checks supporting phrases against the transcript. When a passage cannot be summarized reliably, it marks the fallback as **Source excerpts**. Check commitments against the timed transcript. Overlapping speech, short replies and corrections remain difficult. Speaker labels do not establish identity.

**Use source excerpts instead of AI** in Settings works without an Ollama model. It also avoids AI paraphrasing. For lower memory use, try Tiny or Base English with Fast voice analysis. Automatic transcription prefers a dedicated Vulkan GPU when available and falls back to CPU. Voice analysis uses CPU. Ollama manages its own GPU placement.

## Import a recording

Choose **Import audio** to process a local WAV, MP3, M4A or FLAC file. Import reads the original using Windows codecs without recording the microphone or changing the file. Cancelling during transcription may leave partial text in Library. Keep the original if you plan to compare voice settings.

**Fast** uses 3D-Speaker CAM++ with overlapping ten-second windows. **Detailed** uses WeSpeaker and examines more overlapping windows. **Auto** reuses an existing speaker model and prefers Fast on fresh installs. The first use of each model requires a download. An added speaker model stays available for offline switching. Uncertain turns can still be labeled unknown.

For a model comparison, choose **Off · transcript only** before recording. Choose **Podcast** for prerecorded audio. Start a new recording for each duration, stop it, and wait for the transcript to appear in Library. Save each transcript once so every model receives the same text.

## Model downloads

**Settings → Storage → Whisper and speaker models → Change** moves verified speech files into a dedicated folder. Keep both drives connected and allow space for the copy. Notes stay in their existing location unless you choose another folder for future saves.

Select a local model in the tour or use **Settings → Meeting summaries → More models → Download & use**. The app reuses a detected Ollama executable or downloads a private Windows runtime (1.77 GB compressed) from the official release. Allow additional space for extraction and the selected model. Internet is needed for downloads. Source excerpts and transcript-only mode work without Ollama.

The shared server at 127.0.0.1 on port 11434 supplies existing chat models. With automatic startup enabled, Whisper Windows can start that server for a saved personal model. A separately installed server stays running when the app exits. Private models use a temporary local server and a separate LocalOllama folder in app data. Switching to another model removes the previous verified private copy after the new selection is saved. Files added to or changed in a private model folder can prevent cleanup. Personal models are never pruned.

## Reading and removing notes

Choose **Library** and select a note. The list stays narrow so the reading area can grow. Select **Summarize meeting** to regenerate a draft from an existing transcript. To get prose, select a local chat model and turn off **Use source excerpts instead of AI**.

Choose one note, Ctrl-click several, or Shift-click a range. Select **Delete** and review the confirmation. Saved Markdown files go to the Windows Recycle Bin where supported. Other drives may delete permanently. Removing a session-only dictation cannot be undone. Original imported audio files stay in place.
