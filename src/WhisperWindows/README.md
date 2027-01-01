# Whisper Windows · v0.70.0

**Setup option** — Choose **Don’t use my graphics card** only if you had graphics problems. This saves CPU, Fast and excerpts as your preferences. To return to GPU detection, select Automatic under **Settings → Speech** and quit from the tray before reopening. To use AI summaries again, select a local model in Meeting summaries.

## Get started

Choose your language in the first-launch tour. The app picks a speech model for your PC. For 14 languages that is usually Cohere Transcribe 2 Nano, a 518 MB download. **Advanced choices** holds the other models, folders, speaker labels and summaries. Wait for **Ready to dictate**.

Click a text field, hold **Win + Ctrl + .** while speaking, then release. If the app cannot confirm the paste target, use **Ctrl + V**. Click a shortcut in the tour or in **Settings → Shortcuts** and press the new combination. Press Esc to cancel.

**Skip history** on Record pauses automatic saving, recent entries and usage counts for new dictations until you turn it off or quit. It leaves existing history, memos and meetings alone. The destination app and clipboard may still receive the text. While recording a dictation, **Discard** stops it without saving, typing or copying. Esc does the same when the Record page has focus.

**Screen privacy** in the sidebar asks Windows to exclude this app's windows from supported capture methods for this session. Check your share preview before showing sensitive information. Some sharing tools, pop-ups and file dialogs can still expose content. The text you paste into another application remains visible there.

## Voice memos and meetings

Choose **Voice memo** on Record to capture a thought with just the microphone. Use the red Stop button when you finish. You get a saved Library note without typing into another app or changing your meeting preset. This shortcut uses your primary speech model and skips speaker analysis. When summaries are enabled, it saves quick excerpts. You can run the full local model later from Library.

In **Library**, choose **⋯ → Edit title…** to give a note a searchable title. Enter **voice memo** in Search to find memos. To keep existing installations compatible, the underlying file still has a Whisper Meeting name. Memos share your notes folder, recording cutoff, analytics totals and meeting retention choices.

For a newly completed meeting with AI summaries enabled, **Open note** lets you review the transcript and early source excerpts while the model runs. The timer shows elapsed time. **Skip summary** keeps saved text. If a retry fails, the previous draft stays in place. Long lectures and podcasts may use AI to select direct quotes across sections.

In **Library**, choose **⋯ → Tasks…** to type a follow-up or accept a suggested action. Check the wording and owner first. Mark tasks done or reopen them, then **Save tasks**. Your checklist lives in the same Markdown file. It stays separate from the generated summary, copied recap and read-aloud. Changing the summary or a speaker name leaves your checklist unchanged. Use **All notes → Open tasks** to find unfinished items across meetings and memos. Press **Ctrl+F** to search within the current filter.

Choose **⋯ → Copy recap…** to edit an intact generated recap before copying. Check names, tasks and quoted speech. Your edits affect only this copy. The app leaves out the full transcript, personal annotations and attendee list. Short quoted excerpts can still contain everything someone said. Windows clipboard exclusions cannot prevent other applications from reading copied material.

## Reading and updates

**Read summary aloud** appears in Library and reading mode when the meeting has a summary or source excerpts. Use the adjacent arrow to listen to one section, such as action items. Choose an installed Microsoft desktop voice and speed under **Voice**. Pause, skip sections, resume or stop. Starting a recording stops playback. Voice and speed choices last for this session. If the wrong language is spoken, install a compatible Microsoft desktop voice in Windows and select it before playback.

**Find** or **Ctrl+F** in reading mode searches transcript turns by words and speaker. You can also review unassigned or overlapping speech, numeric details and explicit uncertainty markers. Use **More (…) → Suggest names from another note** to reuse speaker names from a meeting you choose. Assignments stay manual. Select a summary citation to go to its source. **Export** in Library saves a new TXT, SRT or VTT file from the timed transcript. Check the captions against the recording before publishing. Start times have one-second precision and end times are estimates.

While recording, tap the bookmark on the timer or add a comment in **Notes**. **My notes** stays separate from the summary and is excluded from model input. Submitted comments and bookmarks are saved to temporary recovery metadata on this PC until processing finishes. A crash can lose unsent text or the most recent change. The temporary audio, metadata and saved Markdown are unencrypted.

Open a meeting in **Library**. Double-click a spoken word or highlight a phrase and press **Ctrl+H**. **Replace once** changes only the selection. **Replace all in meeting** shows a count and matches whole words across all speakers, ignoring case. Only **Replace & remember** teaches Dictionary for future recordings.

Use the book icon for reading mode. Press **F2** on a turn to assign a speaker. Right-click to split a turn between words or join adjacent turns from the same speaker and source. **Ctrl+Z** and **Ctrl+Y** undo and redo saved transcript edits in the last edited meeting during this session. Refresh the summary after corrections and check task owners separately. Choose **Done** or press **Esc** to return.

During a meeting, click **CC** on the floating bar to open resizable captions. Scroll back up to three minutes while the panel is open. Captions can lag or skip speech, especially on CPU. Try Parakeet or Whisper Base on slower PCs. Closing captions stops the preview. The full transcript is processed separately.

In **Settings → App & updates**, select **Check for Updates** to check for a newer stable GitHub release. Confirm the download, then save any unsaved dictations before agreeing to restart. The app checks the installer size and SHA-256 before opening setup. Your saved notes, settings and models remain in place.

Choose **Uninstall…** in the same group to close the app and open the removal window. Finish recording and save any unsaved dictations first. Review what you want to keep. Windows Settings → Apps → Installed apps also offers removal.

## Everyday controls

Turn on **Live preview** with Record open to see a rolling six-second draft during dictation. It refreshes about every two seconds on a fast PC. Only the final pass can copy or type. The checkbox resets on quit.

Use **Dictionary → Voice snippets** to insert saved replies by speaking a distinct phrase on its own. The expansion skips History, meeting transcription and settings exports. Local settings and the recovery copy store these phrases in plain text. Keep secrets out of snippets. Multiline text uses clipboard paste when enabled. Direct typing avoids sending Enter or Tab commands.

**History** searches saved dictations and up to 50 recent dictations from this session. **Record** shows the five newest. To teach a name, select a misheard phrase in History, choose **Teach spelling**, enter the correction and select **Learn**. In **Dictionary**, suggest repeated names from the current session or forget a rule. Whole-word corrections apply once to future dictations and meeting speech. Existing files stay unchanged.

In **Settings**, type a keyword such as “speaker”, “GPU” or “Cohere”. Press Enter to open the first match. Select the information icon beside a setting for an example or a short explanation. Alt+Left takes you back. Ctrl+F focuses search.

Choose **Settings → Speech → Recommend for my PC**. Select a language and a priority, then **Review setup** before applying. The guide considers available RAM, dedicated GPU memory, CPU capabilities, local disk space and speed. When local analytics are on, it uses the median of the last five eligible dictations after three samples of at least two seconds.

**Quick test** silently generates an English sample with an installed Microsoft desktop voice. It times two passes and counts word edits on the second. Real voices can give different results. For other languages or to check speed on your own audio, use **Test with audio file**. This times up to 12 seconds twice without scoring words. Only repeat speed affects the recommendation. Use the same sample after switching models to compare results. Measurements stay in memory until you quit.

Under **Settings → Speech**, choose TheWhisper, Cohere Transcribe 2 Nano, Parakeet v3 Q4, TinyASR or Whisper for **Dictation and live captions**. Leave **Meetings and imports** on **Same as dictation** to share one model. Parakeet uses the CPU and supports 25 European languages. TinyASR is a 100 MB download that replies fastest on a CPU, but it misses more words. It covers English, French, German, Italian, Portuguese, Russian, Spanish and Ukrainian. Whisper Base covers other languages on smaller PCs. Parakeet, Cohere Transcribe 2 Nano or the larger Cohere Transcribe 2 can handle the final transcript separately. Source excerpts work without a language model. Choose Detailed meetings to request AI notes if memory permits.

**Cohere Transcribe 2 Nano** runs on CPU. Choose the spoken language before recording or importing. This optional 518 MB download supports 14 languages. It gives times for speech chunks. Review names, fast speech and speaker changes. When it is only the meeting model, memos, live captions, dictation and Quick test still use the primary model.

**Settings → Meetings & memos → Stop and save after** can stop and save a new meeting after 15 minutes to four hours. The floating bar counts down the final minute. New installations start at 1 hour 30 minutes. Older profiles keep their setting. Changes apply to the next recording. Imports are unaffected.

Right-click the tray icon for **Microphone**, **Cleanup** and **Open notes folder**. Choose the microphone before recording.

**Cleanup** applies to dictations and meetings. New installations start with **Light**. **None** keeps the original wording, **Light** removes fillers, **Medium** also handles short explicit corrections, and **High** also collapses repeated starts. Learned spellings apply independently. Review important wording and names.

Change your keys at any time under **Settings → Shortcuts**, or select the keys shown on Record. Choose voice commands under **Settings → Dictation**. Smart formatting and smart editing are on for new installations. Try “create a list, one milk, two bread” or “first, milk, second, bread” for a numbered list, “new paragraph” for formatting or “scratch that” to undo the last sentence in the current recording. Each command has its own switch. Spoken punctuation uses English commands. Rules that would change ordinary words in another language, such as “um” in German or “i” in Polish, apply only to English.

The dictation indicator appears at the bottom center of your screen by default. Older profiles keep their position. The meeting bar starts at the bottom center of your main screen. Drag it to remember its location. **Check mic** indicates low input, which can also happen during a pause. **Check PC audio** means that no sound has played through the Windows default device for a few minutes. If you switch playback devices, the recording follows. If one source disconnects, the other keeps recording. The PC stays awake while recording and transcribing, but closing the lid can still put it to sleep. Some laptops may also sleep on battery.

**Analytics** shows 30 days of local counts and durations. Disable counting or reset totals there. **Settings → App & updates → Settings backup** exports a readable JSON file with learned spellings, shortcuts, and appearance, text, language, transcript and privacy preferences. Keep it private. Restoring replaces these preferences after confirmation. Presets, speaker settings, the summary choice, snippets, model files, device and folder choices, launch settings, activity totals and notes stay on the current machine. See **Help & docs** for storage and uninstall instructions.

## Choose a transcription device

In **Settings → Speech**, Automatic prioritizes a dedicated Vulkan GPU. Pick an available GPU or CPU to change it. Check the active device shown below the selector. If your GPU is missing, check the laptop’s graphics drivers and restart Whisper Windows. Cohere Nano, Parakeet or Whisper Base can improve response time on CPU.

**Unload speech model when idle** releases memory after five minutes on new profiles. Existing profiles keep their previous choice. Launch at sign-in can wait for the first request to load the model. **Always ready** trades memory for a faster first dictation.

To free disk space, open **Settings → Privacy & files → Manage speech models**. Select an inactive download and choose **Remove…**. Active models are protected. Select another model first if needed. A successful switch between Whisper models already replaces the old verified download. Summary models are managed separately.

## Record a meeting

Get everyone's permission. **PC audio** captures notifications too. Press **Win + Ctrl + ,** or the red record button and wait for the timer. The floating timer stays visible when you hide the main window. Press the meeting shortcut again or select **Stop** and keep the app running while it transcribes. Use **Library** to find the transcript.

**Preset** sets both the format and the audio inputs. Automatic, Meeting and General capture the microphone and PC. Podcast captures PC sound only. Lecture, Interview and Personal notes use only the microphone. Check the input label before starting. Use headphones on calls to reduce echo.

**Speakers** sets the maximum number of voices for this preset, including imports. For two hosts, choose **Podcast → Up to 2**. Set **Speakers** back to **Auto** to let the app estimate the count. **Settings → Meetings & memos → Speaker labels** selects the analysis method. Auto uses Fast, or Detailed if only that model is installed. Detailed uses more overlapping audio. Off skips speaker labels. The first download takes 31–34 MiB. Keep the app open until the transcript is saved.

Speaker labels are estimates. Overlap and unclear turns can appear as **overlap** or **unknown**. To correct a label, open **Library → Edit speakers**, select a turn and type a name or choose a label. To merge or rename a speaker, apply the change to all matching turns on that source. Select **Save speaker**. Generated notes use anonymous speaker IDs during processing. Renaming all matching turns also updates attendee, owner and citation labels locally in an unchanged draft. Edited drafts stay intact.


## Files and privacy

Meeting audio is temporarily stored on disk. Notes are plain Markdown in the folder shown in Settings. Saving dictations is optional. Clearing session history leaves saved files in place. Your last dictation may remain on the clipboard.

Closing the window hides the app. To exit, choose **Quit Whisper Windows** from the system tray.

[User guide](https://github.com/ramamoo3/Whisper-Windows/blob/main/docs/Meetings.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose)

Please keep private recordings, transcripts and personal information out of bug reports.


## Checking a summary

Select a template on Record or in Library. Automatic uses transcript cues. Meeting, Podcast, Lecture, Interview, Personal notes and General change the writing instructions and headings. Podcast omits clearly bounded sponsor reads from the draft. The original recording transcript stays intact.

AI drafts list attendees, a summary, key discussion points and action items before the transcript. The app asks the local model to review its draft and checks supporting phrases against the transcript. When a passage cannot be summarized reliably, it marks the fallback as **Source excerpts**. Check commitments against the timed transcript. Overlapping speech, short replies and corrections remain difficult. Speaker labels do not establish identity.

**Source excerpts** in Settings works without a summary model. It also avoids AI paraphrasing. For lower memory use, try Whisper Base with Fast voice analysis. Automatic transcription prefers a dedicated Vulkan GPU when available and falls back to CPU. Voice analysis uses CPU.

## Import a recording

Choose **Import audio** to process a local WAV, MP3, M4A or FLAC file. Import reads the original using Windows codecs without recording the microphone or changing the file. Cancelling during transcription may leave partial text in Library. Keep the original if you plan to compare voice settings.

**Fast** uses 3D-Speaker CAM++ with overlapping ten-second windows. **Detailed** uses WeSpeaker and examines more overlapping windows. **Auto** uses Fast, or Detailed if only that model is installed. The first use of each model requires a download. An added speaker model stays available for offline switching. Uncertain turns can still be labeled unknown.

For a model comparison, choose **Transcript only** before recording. Choose **Podcast** for prerecorded audio. Start a new recording for each duration, stop it, and wait for the transcript to appear in Library. Save each transcript once so every model receives the same text.

## Model downloads

**Settings → Privacy & files → Downloaded models → Change…** moves verified speech models, speaker files and the selected summary model into a dedicated folder. Keep both drives connected and allow space for the copy. Notes stay in their existing location unless you choose another folder for future saves.

Select a model in the tour or use **Settings → Meetings & memos → Meeting summaries → Download & use**. The installer includes llama.cpp. The selected weights download from Hugging Face. Transcript only and Source excerpts need no summary model.

Summaries run in a private local process. The app stops it after writing a draft or cancelling the job. The selected weights stay in the LocalSummaries subfolder for offline use. The runtime runs from the installed application folder.

## Reading and removing notes

Choose **Library** and select a note. The list stays narrow so the reading area can grow. Select **Summarize** (or **Highlights** in Source excerpts mode) to regenerate a draft from an existing transcript. To switch between prose AI summaries and Source excerpts, select the desired option under **Settings → Meetings & memos → Meeting summaries**.

In **Library**, select a note and choose **⋯ → Delete…**. In **History**, or with several notes selected, use the **Delete** button. Ctrl-click or Shift-click to select several. Review the confirmation. Saved Markdown files go to the Windows Recycle Bin where supported. Other drives may delete permanently. Removing a session-only dictation cannot be undone. Original imported audio files stay in place.
