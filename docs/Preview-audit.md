# Whisper Windows preview audit · December 11, 2026 (Historical · Preview 2)

> **Historical snapshot:** This audit was recorded on December 11, 2026 against `0.6.0-preview.2` (when onboarding had 4 steps and summaries used an external Ollama server). Starting in `v0.63`, onboarding has 7 steps and local summaries run on bundled `llama.cpp` (no external Ollama server).

## Verdict

This build is suitable for supervised testing of Windows dictation and local meeting notes. It lacks the full workflow described on [Granola’s product page](https://www.granola.ai/), including calendar preparation, combining typed notes with the conversation, cross-meeting chat and follow-up drafting. No controlled transcription accuracy comparison was run.

## First use

The earlier local Preview 2 installer measured about 154 MB and the extracted app about 258 MB. GitHub build sizes can vary. Both Whisper CPU and Vulkan runtimes and the ONNX speaker runtime are included. The preview and packaged application DLLs had identical SHA-256 hashes. The installer itself was not run on a clean PC.

The four-step walkthrough appears on first launch and once on upgrade for profiles without a tour preference. It supports Back, Skip and replay from Settings. The first page lets a new user choose one speech download before setup. Downloads are approximately 78 MB for Tiny, 148 MB for Base, 488 MB for Small or 574 MB for the default Large v3 Turbo. Speaker detection adds 26.5 MB on first use. With both default models the total transfer is 754 MB and persistent storage for the application and weights is about 859 MB. This excludes runtime extraction, notes, temporary audio and optional Ollama assets.

The app contacts an existing Ollama server at 127.0.0.1:11434. It does not install or manage Ollama, llama.cpp or summary weights. The suggested commands in Settings require the user to run them separately. An Ollama installation may use llama-server internally. The artifact has no standalone LLM engine.

## Measurements on this PC

Earlier preview samples follow. These are workload examples, not minimum system requirements.

| Sample | Observation |
| --- | --- |
| Idle, Large v3 Turbo, Vulkan | 207 MiB working set, 688 MiB private commit, 580 MiB dedicated GPU memory, 0.07% system CPU over seven seconds |
| Synthetic dictation | 770 MiB peak working set. First transcription took 8.7 seconds after key release |
| Synthetic two-track meeting | Approximately 230 MiB working set during simulated recording. App peak up to 772 MiB, including startup |
| Qwen summary on CPU | App 267 MiB plus Ollama and llama-server 2,116 MiB at the same sample, about 2.33 GiB combined. Summary took about 8–10 seconds. CPU use was substantial during generation |
| Temporary meeting audio | About 1.50 GB/hour at 16 kHz mono PCM16 mic and 48 kHz stereo float32 playback. Varies by device |

Working sets include shared memory. Private commit is a different measure and should not be added to resident RAM. Combined numbers are sampled and can miss brief peaks. The meeting harness fed the same short synthetic speech to two fake endpoints. It did not measure hardware capture, a real hour-long call, or independent speaker separation.

## Verification and risks

- Windows reported DWM backdrop type 3. Windows accessibility automation exercised Next, Back, Finish, restart, replay and Skip in a separate test profile with cached weights. Fresh network downloads and clean installation remain untested.
- The isolated shortcut harness used Windows registration, a simulated 1.2-second Win + Ctrl + period chord and synthetic speech. It entered Recording, changed to Processing after release, and returned the expected text. Clipboard and paste were disabled for this test.
- Preview 2 rejected duplicate assignments and a combination registered by another process. Reassigning and restoring both shortcuts succeeded. The meeting timer remained visible with the main window hidden.
- Automatic and manual Vulkan selection loaded Whisper on the RTX 5070 Ti. Switching to CPU and back worked. A test copy with Vulkan unavailable reported CPU fallback. Dedicated-first ordering on a hybrid laptop was tested with simulated devices. A physical Razer Blade remains untested.
- Reviewed Record, Settings, Library and the tour in both themes. The installed 0.5.5 shortcut appears in Windows Start. The preview uses the same installer shortcut logic. The new icon contains ten sizes from 16 to 256 pixels.
- The meeting control changed to Stop, saved both tracks as timestamped text and generated notes. On repeated input Qwen missed a deadline in one action list. The subsequent fallback quotes explicit first-person commitments for review if the action array is empty. Automated tests covered this fallback and deduplication. It cannot detect all omissions or incorrect assignments.
- High priority before release: add recoverable recording checkpoints. An interruption before transcription or an output error can lose temporary audio. Transcription starts after Stop, delaying notes on long calls. The current workflow can block normal quit until transcription ends.
- Validate speaker changes, echo, device disconnects, quiet voices and words crossing 28-second boundaries. Run multi-hour memory and device tests. One hundred simulated cleanup cycles passed, which does not establish leak freedom.
- The library scans Markdown files for each search. Evaluate indexing for large archives. Test setup on a clean Windows machine and sign the installer before public distribution.
