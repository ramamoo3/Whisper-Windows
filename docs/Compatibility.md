# Windows compatibility and PC recommendations

Whisper Windows 0.70.0 · [Installation](INSTALLATION.md) · [Recording guide](Meetings.md) · [Summary models](Summary-models.md)

The desktop release targets **Windows 11 x64 on Intel or AMD**. A dedicated GPU is optional. On an unfamiliar PC, start with a short dictation and a meeting recorded with permission. Check the words, speaker changes and time to finish before trying a larger model.

The installer includes the .NET runtime and checks for the Microsoft Visual C++ 2015–2022 x64 Redistributable. It can offer to install that dependency through Windows Package Manager. The PC guide checks for AVX2. Older CPUs without it may be incompatible, even with the smallest model. The package has no native ARM64, 32-bit or separate non-AVX speech build.

## Recommend for my PC

1. Open **Settings → Speech → Recommend for my PC**. The first-run tour makes a balanced choice for you when you pick your language.
2. Choose **Automatic / mixed**, **English only** or **25 European languages**. If you switch between languages outside the listed group, use **Automatic / mixed**.
3. Pick a priority. **Balanced** considers recent speed. **Quick dictation** favors a responsive speech model. **Detailed meetings** considers larger local summary models. **Small downloads** favors Whisper Base and source excerpts.
4. Select **Review setup**. Check the speech model, speaker labels, summary choice and download location. Use **Back** to change them, then **Apply setup** when ready.

The plan proposes **one speech model** for dictation, live captions and final transcripts. Applying it resets a separate meeting recognizer to **Same as dictation** unless you change that choice during review. To use Cohere Transcribe 2 for completed meetings and imports, see [Recording preferences](Meetings.md#recording-preferences).

The guide considers available RAM, logical processors, the active device's dedicated graphics memory budget and recent speech timings when available. On fixed drives it checks free space if Windows reports it. Its 500 MB working reserve is separate from the space you need for long recordings. Close heavy apps and refresh the recommendation if resources change. A suggested configuration is an estimate. Accuracy depends on the audio and language.

### Measure the active speech model

- **Quick test** uses synthetic English speech. Choose English or automatic detection for this test.
- **Test with audio file** uses the first 12 seconds or less of a local recording. Pick a clip that starts with at least two seconds of clear speech in your usual language.
- Compare the **first pass** and **repeat**. A repeat of 2× real time means that processing ten seconds of audio took about five seconds. Test the same clip again after switching models to compare.

These tests use the active dictation model. They do not measure a separate meeting model, speaker analysis, summary generation or the total time to finish a meeting. The app keeps timing data and a sample match in memory for comparison. It does not save the test transcript or upload the clip.

## Hardware guidance

| Situation | First choice to try |
| --- | --- |
| Limited available RAM or disk | Cohere Transcribe 2 Nano with at least 2 GB of free RAM and four logical processors. It peaked at 0.7 GB in our test. Otherwise Whisper Base. TinyASR is a 100 MB download and peaked at 0.4 GB, but it misses more words. Use Fast or Off for speakers, and Source excerpts. |
| CPU or shared graphics | Cohere Transcribe 2 Nano for its 14 languages, Parakeet v3 Q4 for other supported European languages, or Whisper Base. Compare the same sample on each. For AI summaries, try Gemma 4 E2B. |
| Dedicated GPU with memory available | Cohere Transcribe 2 Nano for its 14 languages, or TheWhisper Large v3 Turbo for other languages. Try Cohere Transcribe 2 for meetings. Check the active device after switching power modes, docking or waking the PC. |
| Difficult two-person conversation | Compare Fast and Detailed speaker labels on the same imported file. Review interruptions by hand. |
| Managed PC | Ask IT about the unsigned installer, PowerShell uninstaller, local model process and access to model downloads. Follow your organization's recording and storage rules. |

**Settings → Speech → Processing device** offers automatic selection, CPU and detected adapters. Automatic prefers a dedicated Vulkan GPU. Some initialization failures allow a CPU fallback. A driver crash can still close the app. If graphics are unstable, try **CPU only** and follow any restart prompt. Parakeet, Cohere Nano and TinyASR use the CPU.

**Unload speech model when idle** defaults to five minutes on new profiles. Older profiles without this preference retain **Always ready**. A timeout can release memory between sessions and add a delay on the next use. The installer option **Don't use my graphics card** selects CPU processing, Fast speaker analysis and quotes instead of generated prose.

## Storage and offline use

| Component | Approximate space |
| --- | ---: |
| One Whisper model | 141–547 MiB |
| Parakeet v3 Q4 | 698 MB |
| Cohere Transcribe 2 Nano | 518 MB |
| TinyASR | 98 MB |
| Cohere Transcribe 2 | 2.27 GB |
| Silero voice activity detection | 2.2 MB |
| First speaker analysis model and shared segmentation | 31–34 MiB |
| One optional [summary model](Summary-models.md) | 1.28–9.53 GB |
| Temporary recording audio | 115 MB per hour per track |

A meeting with both mic and PC audio uses about 230 MB per hour for temporary audio. Allow extra room for files in use, downloads, replacement models and moves. **Settings → Privacy & files** shows the notes, model and temporary folders. They may be on different drives.

Before going offline, complete a short recording with the exact speech, speaker and summary settings you plan to use. Some files download on first use. Try again offline, including playback if you rely on a Windows voice. Missing models, repairs and update checks need network access.

## Check a PC before deployment

- Test a fresh profile and an upgrade with existing notes and model files. Confirm that the right notes folder opens.
- Check the selected microphone and Windows playback output after changing headsets or docks. PC audio includes other apps and notifications. Headphones help reduce echo.
- Compare a short dictation and a longer two-person call. Check transcript accuracy, speaker labels, summary claims, memory use after idle and recovery from interrupted work.
- Test keyboard navigation, shortcut conflicts, display scaling and screen sharing with non-sensitive content. Record the Windows build, CPU, available RAM, driver, active model and timings when reporting issues. Keep private recordings and transcripts out of public reports.
