# Local meetings preview

## Start a meeting

1. Open **Whisper Windows** from the Windows Start menu. The app only connects to an existing local Ollama server at 127.0.0.1:11434. It never starts or stops Ollama.
2. The first-launch tour lets you pick a Whisper download before it starts. Select **Next** or **Skip tour**. Return through **Settings → Take the tour**. Open **Settings → Meeting summaries**. The selector lists installed local chat models. Embedding-only models cannot generate summaries. Expand **Get more local models** for optional PowerShell download commands and RAM estimates. Copying a command does not run it. Without Ollama you can still record, transcribe, label speakers and search notes. You can generate summaries later from Library.
3. Get everyone's permission. Use headphones and the default Windows output device. **Include all PC audio** captures every sound on that device, including notifications. Turn it off for an in-person meeting.
4. Press **Win + Ctrl + ,** (comma) or the red **Record meeting** button. Wait for the timer. A floating recording indicator opens automatically with an elapsed timer and Stop button. Drag its timer or use **Win+Tab → right-click the floating window → Move to**. The indicator stays visible when you hide the main window. You can also stop recording from the tray menu. Reopen the main window from the tray.
5. Press the same shortcut again or the square **Stop meeting** button. The app transcribes in 28-second blocks and saves the transcript before asking Ollama for a draft. Open **Library** to search file names and text, copy notes, or regenerate a summary. Review names and actions against the transcript. Regenerating a summary keeps personal notes and edited drafts. Only the last unchanged app-generated draft is replaced.
6. Use **Quit Whisper Windows** in the tray menu to exit. Closing the main window hides the app.

## Files and privacy

The preview detects its source tree and keeps settings, models, temporary audio and the default notes folder under `local-data`. Installed builds outside the repository use the per-user Whisper Windows folder. **Browse** changes where new notes are written and which folder Library searches. Existing notes stay in place. Files are unencrypted Markdown. Avoid shared or cloud-synced folders for confidential notes. Dictation saving and rule-based cleanup are opt-in. Clearing the session does not delete saved files.

Temporary raw audio files are deleted when the recording session is disposed. At 48 kHz stereo float plus a mono microphone, allow around 1.5 GB per hour. A crash, a full disk, or an unavailable destination can lose audio. Keep the app open until transcription completes. Switching speech models removes only other known Whisper binaries with matching digests after loading the replacement. Ollama weights are managed separately.

If speaker labeling fails during transcription, the app continues with Mic and PC labels. Speaker numbers are estimated independently on each track from voice embeddings. A Whisper segment gets one label, so interruptions, short turns, background voices and overlapping speech can cause errors. The same person may have different numbers on Mic and PC. There is no calendar or identity lookup. Audio never goes to Ollama. The local model receives the transcript. The app contacts model hosts for downloads.

## Build and checks

From the repository root with .NET 10 SDK on Windows x64, run `dotnet publish src/WhisperWindows -c Release -r win-x64 --self-contained true -o artifacts/Preview`. The source checkout excludes generated builds, private notes and model caches. Double-click **Start-Preview.cmd** in the project root after building. A fresh checkout uses Large v3 Turbo by default and requires a separate local Ollama installation for summaries.

Run `dotnet run --project tests/Checks` for the basic checks. For integration tests append `-- <original-whisper-model-filename.bin> <wespeaker.onnx> <mono.wav> [local-model-name]`. Use a short English sample starting immediately with a commitment due Friday. The optional model test expects Ollama running locally.

For further testing, try a real call with multiple voices, interruptions, a device disconnect and a desktop change. Check hour-long recording and transcription memory, disk use, idle CPU and repeated model switching. Confirm an offline summary failure keeps the full transcript. Compare notes with a known reference before relying on them.
