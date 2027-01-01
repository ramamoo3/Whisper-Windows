# Whisper Windows user guide

Windows 11 x64 · [Install](INSTALLATION.md) · [Meeting notes](Meetings.md) · [Model choices](Compatibility.md) · [Benchmark results](Benchmarks.md)

## Try it in three minutes

Once the speech model is ready, choose how you want to use the recording. No calendar, meeting bot or subscription is required.

![Record page with Voice memo, Import audio and dictation](images/app-home.png)

- **Capture a thought.** Choose **Voice memo**, speak, then stop. Only the microphone is recorded. You'll find the note in **Library** with a microphone icon. Choose **⋯ → Edit title…** to give it a searchable title. Search for **voice memo** to see all memos. This uses your dictation model and skips speaker analysis. Your meeting preset stays unchanged. When summaries are enabled, you get quick excerpts. If you have a local AI model, use **Summarize** later for a longer draft.
- **Dictate into an app.** Put the cursor in a text field, hold **Win + Ctrl + .**, speak and release. For a draft in Whisper Windows, enable **Live preview** and choose **Record here**. A six-second window refreshes about every two seconds on a fast PC. Only the final pass copies or pastes. Try **Dictionary → Voice snippets** for reusable replies. Speak the entire trigger, such as “insert my office hours,” by itself.
- **Run a meeting.** Ask everyone before recording. Check the **Preset**, audio sources and **Speakers** on Record. Press **Win + Ctrl + ,** or **Record meeting**. On the timer, **CC** opens live captions. Bookmark an important moment or enter a timestamped comment under **Notes**. Press the shortcut again to stop.

## From a meeting to a recap

![Floating progress bar with elapsed time and Open note](images/app-progress.png)

1. For a new meeting with local AI enabled, select **Open note** as soon as the transcript and excerpts are ready. You can read them while the model works. **Skip summary** keeps the saved text. If you try to regenerate a draft and the job fails, the previous draft stays in place.
2. In **Library**, click a citation to check a claim. Open the book icon and press **Ctrl+F** to search words or move through a speaker's turns. Correct names before sharing. **Export** creates a separate TXT, SRT or WebVTT file. Saved start times have one-second precision and end times are estimates.

![Library in light mode with a timestamped source link and playback controls](images/app-library.png)

3. Choose **Read summary aloud**, or use the arrow beside it to play one section such as **Action items**. Under **Voice**, choose an installed Microsoft desktop voice and speed for this session. You can pause, skip sections, resume or stop. Switching notes or starting a recording stops playback. The reader skips personal notes, citations, attendee lists and the full transcript. For a transcript-only file, first choose **Highlights** or **Summarize** with the corresponding option enabled in Settings.
4. Choose **⋯ → Copy recap…** on an unchanged generated draft. Review and edit what will go on the clipboard. Edits here leave the saved file intact. The recap omits personal annotations, the attendee list, citations and the full transcript. Check for names, dates, tasks and verbatim quotes, which may include entire short turns.

![Playing the last of three sections with pause and skip controls](images/app-playback.png)

5. Choose **⋯ → Tasks…** to add a follow-up or review suggestions from the generated draft. Check the owner and due date. **Save tasks** writes the checklist to the same Markdown file. Replacing the summary leaves it intact. The checklist stays out of read-aloud and copied recaps. The original action in the summary can still appear there.
6. Filter **All notes** by **Open tasks**, **Meetings** or **Voice memos**. Press **Ctrl+F** to search within that filter. After a crash, you can keep one unfinished recording for later and recover another.

![Follow-up tasks with separately selectable suggestions](images/app-tasks.png)

## Find a setting

![Seven searchable groups of settings](images/app-settings.png)

Use **Ctrl+F** in Settings and type a term such as “GPU”, “speaker”, “Cohere” or “remove model”. Press **Enter** for the first match. Click an **ⓘ** for a short explanation. **Alt+Left** returns to the index.

| Where | What to choose |
| --- | --- |
| Speech | Choose the microphone, spoken language and speech models for dictation and meetings. **Recommend for my PC** suggests a setup. Pick a processing device and when to free memory. New profiles release the speech model after five minutes of inactivity. Older profiles keep their setting. **Always ready** keeps the model loaded. |
| Shortcuts | Change the keys for dictation and meetings. |
| Dictation | Set typing, auto-save, spoken lists, formatting, editing and cleanup. |
| Meetings & memos | Turn speaker labels on or off, set an automatic stop time and choose the summary mode. |
| Appearance | Choose color mode, app theme and the style, size, colors and position of the dictation bar. Open a list and point at an entry to preview it. **Bar size** also applies to the bar shown while recording. |
| Privacy & files | Choose screen sharing behavior, activity counts and folders. To remove a download, expand **Manage speech models**, select an inactive speech or speaker model and choose **Remove…**. The app verifies the files before deleting them. It protects active models. Auto speaker mode can use either speaker model. Select one to release the other. |
| App & updates | Manage launch at sign-in, which can defer model loading until needed, the tour, settings backups, update checks, diagnostics and uninstall. |

Switching between Whisper downloads already removes the previous verified Whisper file on success. Summary weights are managed separately. Removing a model leaves notes intact. Reusing it later requires downloading it again.

## How the recommendation works

![PC recommendations in a CPU-only test window](images/app-guide.png)

Select **Settings → Speech → Recommend for my PC**. Choose your language coverage and priority. **Review setup** shows the proposed changes. **Cancel** leaves settings alone. The example above uses a CPU-only test window.

The guide checks the active device, available dedicated GPU memory, free RAM, processor count, AVX2 support and space on a fixed local model drive. It can drop AI notes, select smaller speech weights or block setup to leave a 500 MB working reserve. Model size includes voice activity detection and speaker models. Existing downloads can reduce transfer size. The app verifies hashes before use.

| Priority | Behavior |
| --- | --- |
| Balanced | Prefer Cohere Nano for English, and in the tour for any of its 14 languages. For other languages, prefer TheWhisper with enough GPU headroom, CPU Parakeet for compatible languages and Whisper Base on smaller PCs. Keep a compatible model that is already fast. With less than 3.5 GB available dedicated graphics memory, choose source excerpts. |
| Quick dictation | Favor Cohere Nano, Parakeet or Whisper Base, Fast speakers and excerpts. |
| Detailed meetings | Prefer Detailed speakers with at least 8 GB free RAM and eight logical processors. Consider local AI notes within the memory budget, including CPU generation. |
| Small downloads | Choose Whisper Base, Fast speakers and excerpts. |

**Quick test** silently synthesizes 21 English words with a Windows desktop voice. It measures two passes and counts word edits on the repeat. **Test with audio file** measures speed on up to 12 seconds of your own audio without scoring words. Both test the active primary recognizer. Reload time appears separately when needed. Switch engines and test the same clip again to compare with the previous result. Only repeat speed affects the recommendation. Measurements stay in memory. With local counting enabled, the guide can also use the median of up to five recent eligible dictations when at least three are available.

One recognizer serves all modes by default. Applying a PC recommendation returns to this shared setup. To try a separate recognizer for completed recordings, choose **Settings → Speech → Meetings and imports → Cohere Transcribe 2**. Allow an initial 2.27 GB download. Cohere Transcribe 2 Nano is smaller at 518 MB, runs on CPU and needs you to choose **Audio language** before recording or importing. Memos, live captions and dictation keep using the primary model.

![Choosing French audio for a final transcript using Cohere Nano](images/app-cohere.png)

## Privacy on a shared or work PC

- **Skip history** pauses new dictation history, automatic saving and counts until you switch it off or quit. The clipboard and destination app may still receive text. **Discard** cancels a dictation before it can copy or type. Esc also works when Record has focus.
- **Screen privacy** asks Windows to [exclude app windows from capture](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) for this session. Check your actual screen-sharing preview. Capture methods vary and dialogs, menus and other apps can still expose information.
- Download missing models once. Speech recognition, speaker labeling, summary generation and read-aloud then work offline. Keep the notes folder away from cloud sync unless you intend to share it.
- The app writes unencrypted Markdown, temporary audio and recovery metadata. It saves submitted comments and bookmarks in that metadata until processing completes. A crash may lose unsent text or the last change. The app excludes **My notes** from summary input. Voice memos share the meeting notes folder, cutoff, usage counts and uninstall retention choices.
- Snippets live in plain-text local settings and their recovery copy. The app excludes expansions from ordinary dictation history and snippets from portable settings exports. Keep secrets out of snippets.
- The recap copy requests exclusion from [Windows clipboard history and cloud sync](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats). Another app may still read the clipboard. Follow your organization's recording, access and retention policies.

## What informed this build

| Reference | Design decision |
| --- | --- |
| [Wispr Flow snippets](https://docs.wisprflow.ai/articles/5784437944-create-and-use-snippets) and [Superwhisper modes](https://superwhisper.com/docs/billing/plans) | Separate reusable replies from spelling rules. Require the whole utterance to match a snippet to avoid accidental insertion in ordinary speech. |
| [Granola's meeting notes workflow](https://www.granola.ai/blog/ai-meeting-notes-human-in-loop) and [Meetily](https://github.com/Zackriya-Solutions/meetily) | Let the user mark moments and add personal notes during recording. Keep comments distinct from AI claims and link generated facts to the transcript. |
| [Handy](https://github.com/cjpais/Handy) and [OpenWhispr](https://github.com/OpenWhispr/openwhispr) | Keep hotkey dictation fast, expose local model choices and give users a way to time the actual installed engine. |
| [Buzz](https://github.com/chidiwilliams/buzz) and [WhisperX](https://github.com/m-bain/whisperX) | Search by speaker and words, support common subtitle exports, and use timing overlaps for word attribution. |
| [Microsoft's progressive disclosure guidance](https://learn.microsoft.com/en-us/windows/desktop/uxguide/ctrl-progressive-disclosure-controls) and [Windows SAPI](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/ee125639%28v%3Dvs.85%29) | Group settings by task, keep recommendations next to the speech models, and keep voice and speed choices next to playback. |

## Model review

Setup usually picks Cohere Transcribe 2 Nano for its 14 languages. [TheWhisper Large V3 Turbo](https://huggingface.co/TheStageAI/thewhisper-large-v3-turbo) covers 39 languages, and made fewer mistakes than [Whisper Turbo](https://huggingface.co/openai/whisper-large-v3-turbo) in the [English test](Benchmarks.md#newer-speech-models). Whisper Turbo and the small [multilingual Base weights](https://huggingface.co/ggerganov/whisper.cpp/tree/5359861c739e955e79d9a303bcbc70fb988958b1) stay for languages the others don't cover. [NVIDIA Parakeet v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) supports 25 European languages. Its word timings help assign turns. [Qwen3-ASR](https://huggingface.co/Qwen/Qwen3-ASR-1.7B) is no longer offered for new setups. It made more mistakes than both Cohere models in the same test. The Qwen models used for notes are separate text models.

[Cohere Transcribe 2](https://huggingface.co/CohereLabs/cohere-transcribe-2.0) has 2 billion parameters. Its [Nano sibling](https://huggingface.co/CohereLabs/cohere-transcribe-2.0-nano) has 450 million. Both official models support language detection and word alignment. The larger one runs on the bundled llama.cpp server from [ggml-org's Q8_0 conversion](https://huggingface.co/ggml-org/cohere-transcribe-2.0-GGUF/tree/b26fe47af11efd31155c56ae45299a56840fcfb8), with language detection but without word times. For Nano, Whisper Windows uses the [community INT8 conversion](https://huggingface.co/Sporer/sherpa-onnx-cohere-transcribe-2.0-nano-int8) with the existing sherpa-onnx 2.0.4 CPU runtime. This keeps the download smaller and avoids adding another model server. The app checks the seven [pinned files](https://huggingface.co/Sporer/sherpa-onnx-cohere-transcribe-2.0-nano-int8/tree/9bff1a1247b6d156ed361deecbebbc644faeba79) including license and notice.

The Nano conversion needs an explicit language. It has no word timestamps. Whisper Windows splits at speaker changes and reports chunk times. The [decoder limits tokens per second](https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/v2.0.4/sherpa-onnx/csrc/offline-cohere-transcribe-greedy-search-decoder.cc). If it hits the limit the app can retry once with padded audio. Check dense speech for missing endings. Only English accuracy was tested locally.

[TinyASR](https://huggingface.co/TelegramMessenger/TinyASR) is Telegram's small model for eight languages: English, French, German, Italian, Portuguese, Russian, Spanish and Ukrainian. It runs on the CPU with its [own engine](https://github.com/dkaraush/tinyasr), built from a pinned commit and included in the app. The app downloads three language files, 98 MB in total, and loads the one that matches **Spoken language**. It gives word times. It was the fastest model in the [English test](Benchmarks.md#newer-speech-models) and made nearly three times as many mistakes as Nano on short clips, so the app never recommends it for speed alone. Choose it when a quick reply on a slow PC matters more than accuracy.

The most relevant streaming candidates are [NVIDIA Nemotron Labs Unified ASR](https://huggingface.co/nvidia/nemotron-labs-unified-asr-0.6b), which supports offline and streaming inference across 25 European languages, and [Mistral Voxtral Mini Realtime](https://huggingface.co/mistralai/Voxtral-Mini-4B-Realtime-2602). Other candidates include [TranscribePsy2](https://huggingface.co/blog/qvac/transcribepsy2), [Nemotron 3 Diarization](https://huggingface.co/nvidia/Nemotron-3-Diarization) and [pyannote Community-1](https://huggingface.co/pyannote/speaker-diarization-community-1). These were researched only. The newer [Parakeet Ultra](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8) was tested and left out because it did not beat Parakeet v3 on the same call. Published results on other hardware and corpora cannot predict Windows cold starts, memory use or speaker errors on a real call.

### Same audio, five local recognizers

One English two-speaker WAV, 16 seconds long. The same voice activity detector supplied 14.10 seconds to each CPU recognizer. Whisper used English with token timestamps, Nano used English and Parakeet used its automatic language handling. The times below are one sequential run under variable load. Model loading is separate. Neither pass includes speaker analysis or summary generation.

| CPU engine | Load | First pass | Repeat | Word edits on repeat |
| --- | ---: | ---: | ---: | ---: |
| Cohere Transcribe 2 Nano INT8 | 3.30 s | 0.73 s | 0.70 s | 0 / 33 |
| Parakeet v3 Q4 | 2.17 s | 0.84 s | 0.98 s | 0 / 33 |
| Whisper Tiny multilingual | 0.14 s | 0.95 s | 0.84 s | 3 / 33 |
| Whisper Base multilingual | 0.16 s | 1.68 s | 1.69 s | 0 / 33 |
| Whisper Large v3 Turbo Q5_0 | 0.56 s | 25.33 s | 25.26 s | 0 / 33 |

Nano had the fastest repeat in this run. In another run Parakeet finished in 0.95 s and Nano took 1.16 s. Tiny loaded fastest and used the smallest download. Base had a short load time and retained all words on this clip. Turbo benefits substantially from GPU acceleration. These trade-offs support retaining choices. The sample is too small to rank overall accuracy.

## Pre-release validation

These measurements come from development previews. See the [0.65.0 benchmark report](Benchmarks.md) for long recordings, updated speaker grouping and release checks.

These are individual runs on a Windows PC with an RTX 5070 Ti, 16 logical processors and variable background load. The tests use synthetic text and existing English speech fixtures. No recordings were sent to competing products. Summary timings start from an available transcript and include launching the local model server.

| Check | Observation |
| --- | --- |
| Release and interface | 548 offline checks passed on Windows including hard-link protection. Offscreen WPF tests covered light and dark layouts at four sizes from 720×440 to 1120×760, 200 tour cycles per theme, seven motion presets, reduced motion and recorder rendering at 96, 144 and 192 DPI. Tests exercised the settings index, information toggles, model languages, speaker synchronization, tasks, filters, dictation discard, snippets, citation navigation and playback. |
| PC guide | Tested isolated apply and cancellation. On the same 10.4-second file, first / repeat CPU times were 2.00 / 1.98 s for multilingual Base, 1.18 / 1.00 s for multilingual Tiny and 0.65 / 0.69 s for Parakeet. All three showed a draft and stopped on cancellation. The separate 7.4-second synthetic English test yielded zero edits against 21 words for all three on repeat. |
| Idle | With Tiny on CPU the offscreen WPF test process measured 66 MiB private memory before waking, 147 MiB loaded and 68 MiB after release. Checked tray startup, a failed switch, post-summary release, Always ready, changed files and retry. These figures exclude GPU memory. |
| GPU standby | The Turbo WPF harness transcribed all 33 words on the RTX 5070 Ti. Windows GPU Process Memory showed 571.3 MiB of dedicated memory for that process after transcription and 23.4 MiB after explicitly triggering the idle release method. Private process memory went from 843 to 132 MiB. These are samples from one run. The test invoked the timeout handler directly. |
| Voice memo | A 16-second simulated mic recording recovered with comments. CPU Parakeet transcription and saving took 3.25 s including 33 ms for excerpts. Verified search, playback text and removal of temporary recovery files. |
| Short dictation | On the 16-second WAV, Parakeet lost the first 15 words before the edge-trimming fix. The corrected path preserved all 33. A quiet version at 0.0018 peak retained both ends within one word edit. |
| Cohere | The native Nano import with CAM++ produced two correctly labeled rows, zero word edits and an unchanged source file. VAD and transcription took 0.83 s after speaker analysis. Silence, one-second audio and pre-decode cancellation were also checked. A separate WPF run switched from Tiny to Nano, saved excerpts, prepared recap and read-aloud text and returned to standby. Removing the inactive Nano test copy preserved the note, shared detector and Tiny. |
| Screen privacy | Windows reported capture exclusion on all five tested window handles and cleared it on request across two cycles. Specific conferencing applications remain untested. |
| Longer transcription | CPU Parakeet processed 128 seconds in 12.51 s including model creation. It had 0 word edits against 264 reference words and aligned 16 of 16 supplied anchors. This test repeats two speakers and supplies the boundaries. |
| Automatic speaker detection | On a separate 16-second clip, both CAM++ and WeSpeaker detected both speakers. Parakeet recognized 33 of 33 reference words at normal gain and 32 of 33 at 0.0018 peak. All recognized words went to the expected speakers. This does not measure general diarization error. |
| Quiet speech and captions | On that clip, pause-aware Parakeet captions reduced word edits from 9 to 1 against 33 reference words compared with fixed windows. Quiet Whisper Base produced 4 word edits at a level previously filtered as silence. |
| Cold GPU performance | In separate processes on a desktop RTX 5070 Ti with Whisper.net 1.9.1 and Turbo Q5_0, the first three-second caption took 23.628 s with default Vulkan initialization and 7.549 s with the Preview 3 adjustment. All five caption strings matched byte for byte. The warm 16-second decode took 0.546 s and 0.508 s respectively with no word edits. The adjustment only applies to that card, runtime and model. Set `WHISPER_WINDOWS_DEFAULT_VULKAN=1` before launching to use the runtime default. |
| Synthetic meeting | Preview 3 with the packaged llama.cpp runtime and Gemma 4 E4B QAT on CPU saved excerpts in 101 ms and generated a draft in 112.63 s from a 30-turn transcript. It used one request with no truncation. The six checks covered a reversed decision, dissent, named and unassigned actions, a Friday deadline and a security review. The transcript remained unchanged and the worker exited. Earlier runs on the same transcript took 474.75 s on Preview 1 CPU and 73.67 s on Preview 2 Vulkan. Background load varied. |
| Recorded panel | In Preview 2, on a 17-minute, 42-second transcript, excerpts took 70 ms. The model considered eight sections in podcast mode and picked seven timed quotes in 22.75 s. All seven matched the source and the tested promotion was absent. These highlights can include conversational fragments and miss important points. |
| Read-aloud | Microsoft David and Zira synthesized two successive utterances each at different speeds to in-memory output. WPF tests exercised section selection, pause, resume, skip and interruption with a test voice. |
| Packaging | All 309 extracted files matched the build. Recovery, uninstall, reinstall, unknown-file protection and eight retention combinations passed on disposable files. The launcher showed progress at 545 ms and 95 ms in two runs. Setup opened at 1.284 s and 0.802 s, blocked duplicate launches and cleaned up on close. Neither run installed the app. Downloaded weights, settings and recordings were excluded. |

Remaining manual coverage includes a physical mic and loopback, global paste into third-party apps, audible voice quality, Save As, a fresh installation and noisy multilingual sessions. Verify names and commitments against the transcript. This report makes no head-to-head accuracy or speed claim against subscription services.

### Reproducing the checks

Build `tests/Checks` in Release using the .NET 10 SDK on Windows x64. Run Checks.exe without arguments, then in separate processes with `--layout dark`, `--layout light`, `--animations`, `--indicator-preview` and `--local-voices`. The last uses installed Microsoft SAPI voices and in-memory output.

Preview 3 adds `--quick-test`, `--pc-quick-ui`, `--screen-privacy`, `--standby-model .local-build/pc-guide-models`, `--gpu-standby` and `--gpu-startup`. Run the GPU startup check twice in fresh processes with the opt-out set and then unset. For standby, sample Windows GPU Process Memory → Dedicated Usage for the test PID during each phase.

For `--cohere`, place the seven pinned files in `.local-build/w3/Cohere-2-Nano-int8`. The test also needs the Parakeet and VAD fixtures there, plus CAM++ and segmentation under `local-data/Models`. Use `--compare-asr` to include Tiny, Base and Turbo with CPU inference. Turbo is read from `local-data/Models`. Set `WHISPER_TEST_MODELS` to an installed model folder for `--cohere-workflow`. It links those files into a temporary folder on the same drive, then dictates, imports the fixture with each model and switches between them. `--tiny` and `--tour-setup` use the same variable. They check TinyASR in all eight languages and the first-run model choices.

Native tests require the ignored project fixtures. Place verified multilingual Base and Tiny files in `.local-build/pc-guide-models`. Use `--pc-plan`, `--pc-speed`, `--preview-audio` and `--memo-replay` with the existing two-speaker WAV and Parakeet bundle. Set `WHISPER_VERIFY_HANDOFF=1` for the additional automatic handoff test with `--avx2-gate`. See [speaker and speech checks](Wave3-validation.md) and [local summary checks](Wave2-validation.md) for further fixture details.

Use `--wave2 <llama-directory> 8 <E4B.gguf> none f16` to run the synthetic summary test on CPU. It verifies the model digest, transcript preservation, the six expected details and worker exit.
