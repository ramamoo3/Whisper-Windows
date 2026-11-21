# Whisper Windows

English dictation for Windows 11. Open a text field, hold your configured shortcut while speaking, then release it to transcribe. The app pastes when it can safely identify the active text target and keeps a copy on the clipboard as a fallback.

## First launch

Keep Whisper Windows open while it downloads the English speech model (about 547 MiB) and initializes the local speech engine. The model is stored at `%LOCALAPPDATA%\Whisper Windows\Models\ggml-large-v3-turbo-q5_0.bin`. A later app update reuses the existing validated model.

The default shortcut is **Ctrl + Win + F9**. Change it in **Settings → Change shortcut** if Windows or another app already uses that combination. Hold the full combination while speaking; releasing it stops recording and starts transcription.

## Data and support

Microphone audio stays in memory while it is processed. Transcripts stay in session history until you quit or clear it. The newest transcript may also remain in the Windows clipboard. Settings and model files live outside the installed app folder and are not removed when installing an update.

For setup, requirements, privacy details, screenshots, and the source build steps, see the [project README](../../README.md). Report problems at [GitHub Issues](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose). Do not attach private dictations or audio recordings.
