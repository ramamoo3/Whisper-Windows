# Recording and meeting notes

**Setup option** — Choose **Use CPU transcription and source excerpts** to avoid GPU inference and AI generation. This saves CPU, Fast and excerpts as your preferences. To return to GPU detection, select Automatic under Speech recognition and quit from the tray before reopening. To use AI summaries again, select a local model under **Settings → Meeting summaries** and choose **Download & use** (or **Apply** if already installed).

## Start a meeting

1. Open **Whisper Windows** from the Windows Start menu.
2. Choose speech recognition, shortcuts, Notes, Voice analysis, storage, optional summaries and launch at sign-in. Return through **Settings → Take the tour**.
3. Get everyone's permission. Check the audio inputs under **Notes** before recording. PC audio includes notifications. Quick dictation always uses the microphone.
4. Press **Win + Ctrl + ,** (comma) or the red **Record meeting** button. Wait for the timer. A floating recording indicator opens automatically with an elapsed timer and Stop button. Drag its timer or use **Win+Tab → right-click the floating window → Move to**. The indicator stays visible when you hide the main window. You can also stop recording from the tray menu. Reopen the main window from the tray.
5. Press the same shortcut again or the **Stop** button. The app transcribes in 28-second blocks and saves the transcript before generating a draft. The floating bar shows transcription and summary progress. When saving finishes, select **Open folder** within four seconds to find the meeting file. Open **Library** to search file names and text, copy notes, or regenerate a summary. Review names and actions against the transcript. Regenerating a summary keeps personal notes and edited drafts. Only the last unchanged app-generated draft is replaced.
6. Use **Quit Whisper Windows** in the tray menu to exit. Closing the main window hides the app.

## Files and privacy

The app detects its source tree and keeps settings, models, temporary audio and the default notes folder under `local-data`. Installed builds outside the repository use the per-user Whisper Windows folder. **Browse** changes where new notes are written and which folder Library searches. Existing notes stay in place. Files are unencrypted Markdown. Avoid shared or cloud-synced folders for confidential notes. Dictation saving and rule-based cleanup are opt-in. Library shows **Meeting** and **Quick dictation** entries with separate filters. History includes up to 50 recent session dictations. Unsaved entries say **Session only**. Choose **Save** to keep one or enable **Auto-save new dictations** for future recordings. Clearing the session or quitting removes unsaved entries and leaves saved files intact.

Temporary raw audio files are deleted when the recording session is disposed. At 48 kHz stereo float plus a mono microphone, allow around 1.5 GB per hour. A crash, a full disk, or an unavailable destination can lose audio. Keep the app open until transcription completes. Switching speech models removes only other known Whisper binaries with matching digests after loading the replacement.

**Notes** sets both the format and the audio inputs. Automatic, Meeting and General capture the microphone and PC. Podcast captures PC sound only. Lecture, Interview and Personal notes use only the microphone. Check the input label before starting. Use headphones on calls to reduce echo.

**Voice analysis** estimates how many people spoke. Auto reuses an installed model or chooses Fast. Detailed uses more overlapping audio. Off skips speaker labels. The first download takes 31–34 MiB. Keep the app open until the transcript is saved.

Speaker labels are estimates. Overlap and unclear turns can appear as **overlap** or **unknown**. To correct a label, open **Library → Edit speakers**, select a turn and type a name or choose a label. To merge or rename a speaker, apply the change to all matching turns on that source. Select **Save label**. Names stay in the transcript. Summaries omit speaker labels to avoid implying identities.

If speaker labeling fails, the app continues with Mic and PC labels. The same person may have different numbers on Mic and PC. There is no calendar or identity lookup. The summary input omits speaker numbers and matching microphone echoes. When a recording ends, the app keeps distinct microphone comments and filters matching playback phrases before saving the readable transcript. Earlier notes keep their original transcript when you regenerate a summary. The local model receives the transcript. The app contacts model hosts for downloads.

## Storage and uninstall

**Settings → Storage** shows the active notes folder, local settings, speech models and temporary audio. **Browse** switches the Library and future saves to a different notes folder. It leaves existing notes in place. Save session-only dictations before quitting.

Quit from the system tray, then use **Windows Settings → Apps → Installed apps → Whisper Windows → Uninstall**. The installer also produces a standalone `artifacts/Uninstall-WhisperWindows.ps1` for the same package. Run it using Windows PowerShell. The script under `scripts/` is a build template.

The uninstaller removes the installed application, its Start menu and sign-in entries, app settings, known Whisper and speaker model files and partial downloads. It removes verified private summary files and leaves other applications’ files alone. Three unchecked options separately control permanent deletion of meeting notes, saved dictations and leftover temporary audio. Check the displayed paths and file list before confirming. Files in the current and default local notes folders are matched by their app-generated names. Other folders, renamed files, linked paths and unrelated files are left alone. If you keep custom notes, remember the folder so you can select it again after reinstalling.

## Build and checks

From the repository root with .NET 10 SDK on Windows x64, run `dotnet publish src/WhisperWindows -c Release -r win-x64 --self-contained true -o artifacts/Preview`. The source checkout excludes generated builds, private notes and model caches. Double-click **Start-Preview.cmd** in the project root after building. The build bundles `llama.cpp` automatically (cached in `.local-build/`); a fresh checkout uses Large v3 Turbo by default and downloads selected speech/summary weights on demand.

Run `dotnet run --project tests/Checks` for the basic checks. For speaker benchmarks place the verified speaker models in `local-data/Models` and append `-- --voices <16k-mono.wav> 1800 0` to replay 30 minutes in Auto. Set duration to 0 to use the clip once. The final argument is the maximum voices per source (0 for Auto). For integration tests place `pyannote-segmentation-3.0.onnx` next to the voice model and append `-- <original-whisper-model-filename.bin> <wespeaker.onnx> <mono.wav>`. Use a short English sample starting immediately with a commitment due Friday. Use `--storage-live` for the optional model-download and replacement test (about 4.4 GB of network traffic).

For further testing, try a real call with multiple voices, interruptions, a device disconnect and a desktop change. Check hour-long recording and transcription memory, disk use, idle CPU and repeated model switching. Confirm an offline summary failure keeps the full transcript. Compare notes with a known reference before relying on them.

## Choosing a summary model

Under **Settings → Meeting summaries**, choose a download and review the RAM estimate. Sizes refer to Q4_K_M model weights. Actual memory use varies with model format, context and GPU offload. The recommendations are starting points, not comparative accuracy benchmarks. Whisper transcribes audio separately.

The app checks download size and SHA-256, loads the replacement, saves the selection and removes the previous verified model. Allow room for both models during a switch. If you cancel during download, the current model stays available. Change the model folder under **Settings → Storage**. The summary process exits after use.

| Hardware tier | Optional downloads and estimated sizes |
| --- | --- |
| Light | Qwen 3.5 2B · 1.28 GB |
| Medium | [Qwen3 4B Instruct 2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) · 2.50 GB *(recommended with ≥8 GB free RAM + ≥4 GB GPU)* |
| Medium | Qwen 3.5 4B · 2.74 GB |
| Medium | [LokalBot v4 4B](https://huggingface.co/stevyhacker/Qwen3.5-4B-LokalBot-GGUF) · 2.74 GB *(community fine-tune)* |
| Medium | [Gemma 4 E2B](https://huggingface.co/unsloth/gemma-4-E2B-it-GGUF) · 3.11 GB |
| Heavy | Qwen 3.5 9B · 5.68 GB |

*(Legacy installs using LiquidAI LFM3 1.7B or Granite 4.1 8B remain supported and cleanly removable, but are no longer offered as new downloads.)*


## Checking a summary

Select a template on Record or in Library. Automatic uses transcript cues. Meeting, Podcast, Lecture, Interview, Personal notes and General change the writing instructions and headings. Podcast omits clearly bounded sponsor reads from the draft. The original recording transcript stays intact.

Local AI drafts start with short takeaways and a prose summary. The app asks the local model to review its draft and checks supporting phrases against the transcript. When a passage cannot be summarized reliably, it marks the fallback as **Source excerpts**. Check commitments against the timed transcript. Overlapping speech, short replies and corrections remain difficult. Speaker labels do not establish identity.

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
