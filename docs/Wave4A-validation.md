# Wave 4A validation

The Release win-x64 build passed with zero warnings and errors. All 267 offline checks passed, including 245 earlier checks. Both WPF layout themes passed 200 onboarding cycles each. All eight uninstall choices and the unsafe-path check passed on synthetic files. The development preview includes the separate meeting selector, both optional recognizers and one ONNX Runtime DLL.

## Audio contract

Before integration, the bundled llama.cpp b13146 server ran with the [pinned Qwen3-ASR weights](https://huggingface.co/ggml-org/Qwen3-ASR-1.7B-GGUF/tree/3b2c29585c2180452ccb14d3b6b58127f352400d). Both downloaded files matched the SHA-256 digests in [MeetingModels.cs](../src/WhisperWindows/MeetingModels.cs). The Q8_0 model was 2,165,035,232 bytes and the BF16 projector was 641,774,016 bytes. The existing archive and installed runtime contained mtmd.dll. When a suitable installed runtime is unavailable, ASR extracts the bundled runtime to a temporary directory and removes it after use. Sherpa remains at 2.0.4.

Both Vulkan0 and CPU returned HTTP 200 for all four requests per device on the English clip, with automatic detection and explicit English.

- POST `/v1/audio/transcriptions` returned clean text without a separate detected language field.
- POST `/v1/chat/completions` with input_audio returned clean message.content plus `language English` in reasoning_content. The app uses this contract. It only disables reasoning for summary generation. A separate Vulkan probe verified a final assistant prefix of `language English<asr_text>` for explicit language selection.

The recognizer rejects truncated responses unless it can trim a repeated tail. It processes speech chunks up to 20 seconds, splitting at clear speaker gaps. It assigns the resulting sample intervals without inventing word times. Mixed and simultaneous speech can remain unknown or overlap.

## 128-second benchmark

Three sequential runs used the same [Wave 3 fixture](Wave3-validation.md), with eight repetitions of the English clip, including two quiet repetitions. The input SHA-256 was `D941F64131F5445C52AB2AB4D2CE0F23A47A8144EB8A288BD917C0F95F740C53`. Timing covers model initialization, VAD, recognition, transcript output and worker shutdown. RTF is elapsed time divided by audio duration.

| Recognizer | Seconds | RTF | Word errors | Peak RSS MiB | GPU start → peak MiB | Detected | Speaker anchors |
|---|---:|---:|---:|---:|---:|---|---:|
| Parakeet v3 Q4 CPU | 9.29 | 0.073 | 0/264 (0%) | 1,078 | 15,418 → 15,418 | unavailable | 16/16 |
| Qwen Vulkan0 | 22.73 | 0.178 | 2/264 (0.76%) | 4,203 | 15,372 → 15,373 | English | 16/16 |
| Qwen CPU | 63.67 | 0.497 | 2/264 (0.76%) | 3,651 | 12,241 → 15,296 | English | 16/16 |

RSS samples sum host and worker working sets every 100 ms. GPU samples from nvidia-smi every 200 ms cover the entire RTX 5070 Ti. Other workloads were active even during CPU tests. These readings cannot establish ASR-only VRAM consumption or full offload. The Vulkan benchmark completed without a CPU retry.

The benchmark supplies known speaker intervals. It checks for “pencil” and “lodging” under the expected speaker within two seconds of each nominal start. This measures routing only. Live handoffs separately use WeSpeaker. Qwen omitted the article “A” twice. No local non-English speech fixture was available. Multilingual and mixed-language parsing were tested offline. This small repeated sample cannot establish general accuracy.

## Five live handoffs

All five runs generated Gemma 4 E2B prose and retained the transcript. Each released Whisper, analyzed speakers with WeSpeaker, ran VAD and Qwen, waited for ASR exit, ran the summary server and restored a usable Whisper processor. The harness monitored 12 child processes. None overlapped or survived cleanup. The first cycle also cancelled after the first detected language, checked the untouched file, reloaded Whisper and retried. The second forced an unavailable Vulkan999 device and verified the CPU retry. The third selected English explicitly.

| Cycle | Workers | Restored private MiB | Handles |
|---|---:|---:|---:|
| 1 | 3 | 783 | 947 |
| 2 | 3 | 783 | 943 |
| 3 | 2 | 785 | 958 |
| 4 | 2 | 787 | 948 |
| 5 | 2 | 760 | 934 |

The process measurements show bounded memory over this run. A final guard against concurrent header edits was added after the live harness binary was built. The Release build and offline checks include that guard.

## Reproduction

Follow the [Wave 3 prerequisites](Wave3-validation.md#reproduce) for the clip, speaker models, Whisper Turbo and the installed Gemma 4 E2B directory. Set `$e2bDirectory` to the folder containing llama-server.exe and summary.gguf. Run from the repository root with a restored .NET 10 SDK. The assets commands download missing files to ignored test directories, about 700 MB for Wave 3 and 2.8 GB for Wave 4A. The Wave 3 Parakeet run builds the repeated WAV.

```powershell
dotnet build tests/Checks/Checks.csproj -c Release -r win-x64 --no-restore -p:UseSharedCompilation=false
$checks = 'tests/Checks/bin/Release/net10.0-windows/win-x64/Checks.dll'
dotnet $checks
dotnet $checks --layout light
dotnet $checks --layout dark
./tests/Uninstall.Tests.ps1
dotnet $checks --wave3-assets
dotnet $checks --wave4-assets
dotnet $checks --wave3 parakeet
dotnet $checks --wave4 $e2bDirectory parakeet
dotnet $checks --wave4 $e2bDirectory Vulkan0
dotnet $checks --wave4 $e2bDirectory none
dotnet $checks --handoff-qwen local-data/Models/ggml-large-v3-turbo-q5_0.bin $e2bDirectory .local-build/1-two-speakers-en.wav
```
