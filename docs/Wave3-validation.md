# Wave 3 validation

Release win-x64 built with zero warnings and errors. All 245 offline checks passed, including the 228 Wave 1/2 checks. Both layout themes, the eight uninstall choices and the unsafe-path test passed. The uninstaller tests include a changed encoder, interrupted downloads and an unrelated file.

## AVX2 gate before Parakeet integration

On Windows x64 with AVX2 enabled, both versions produced identical times to the nearest 10 ms on the 16-second [Sherpa two-speaker recording](https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-segmentation-models/1-two-speakers-en.wav). Automatic clustering had no forced speaker count.

| Embeddings | 1.12.20 | 2.0.4 | First voice | Second voice |
|---|---|---|---|---|
| CAM++ fast | 2 speakers | 2 speakers | 1.58–3.42, 4.40–6.46 | 9.35–11.47, 12.17–14.65 |
| WeSpeaker detailed | 2 speakers | 2 speakers | 1.58–3.42, 4.40–6.46 | 9.35–11.00, 11.00–11.47, 12.17–14.65 |

The [single-speaker regression](https://github.com/k2-fsa/sherpa-onnx/issues/4315) did not reproduce on this fixture. Release output contained one ONNX Runtime DLL, version 1.28.2, SHA-256 `7F66F939A881BAF4F46A2216496798EDF4A1429878B646D12674AA62F27D8A25`, matching the win-x64 native package. The Wave 2 and Wave 3 Whisper Turbo Vulkan imports produced identical timestamped speaker lines on the original clip. The input digest was unchanged.

## Model verification

[MeetingModels.cs](../src/WhisperWindows/MeetingModels.cs) pins each download. The local SHA-256 values and byte lengths matched all four Parakeet files and Silero. ONNX graph inspection found 217 MatMulNBits operations at four bits with block size 32 and 77 Conv operations with FP32 weights. The encoder takes 128 features and outputs 1,024 channels with 8× subsampling. The two-layer decoder produces 640 channels. The joiner accepts 1,024 and 640 channels and outputs 8,198 values for 8,192 vocabulary items, a blank and five duration classes. The encoder reports NeMo version 2. See [NVIDIA's model card](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) and [the Q4 export](https://huggingface.co/fyychs/parakeet-tdt-0.6b-v3-nbits-sherpa-onnx).

## CPU comparison

Two fresh processes ran sequentially. Each transcribed the same 128-second mono English recording, made by repeating the 16-second fixture eight times with its natural pauses. Repetitions four and eight had their peak amplitude reduced to 0.0018. The reference contains 264 words. Time includes recognizer initialization, VAD and transcript writing. It excludes downloads, fixture creation, speaker analysis and summary. Peak RAM uses Windows peak process working set. RTF is elapsed seconds divided by audio seconds.

| Recognizer | Seconds | RTF | Peak MiB | Word errors | Attributed anchors |
|---|---:|---:|---:|---:|---:|
| Parakeet TDT v3 Q4 | 9.51 | 0.074 | 1071 | 0/264 | 16/16 |
| Whisper Large v3 Turbo Q5_0, auto | 429.87 | 3.358 | 1052 | 2/264 (0.76%) | 16/16 |

The input WAV digests matched (SHA-256 `D941F64131F5445C52AB2AB4D2CE0F23A47A8144EB8A288BD917C0F95F740C53`). Whisper omitted the first article in both quiet repetitions and assigned “clothes” to the first speaker in repetitions three and seven. Those two attribution errors do not count toward WER or the anchor score. Parakeet kept those words with the second speaker. The unusually slow Whisper CPU time is specific to this host and run. GPU Whisper was excluded from the timing comparison.

The harness computes word edit distance after case and punctuation normalization. It supplies fixed alternating eight-second speaker intervals to Meeting.Attribute and looks for “pencil” or “lodging” in the expected speaker's transcript line within two seconds of the interval start. This measures speaker routing with timestamped recognition results. It does not measure diarization error rate or claim 20 ms acoustic precision. A separate simulated hour of continuous samples tests the chunk clock for drift.

Early runs lost quiet words. Bounded probe gain, lookahead and half-second padding improved the result. The fixture was used while tuning these parameters, which limits its value as an independent accuracy estimate. Long calls, far-field recordings and other languages need separate evaluation. Continuous speech uses a one-second replay with matching at word boundaries. Recognition changes across the cut can still defeat exact text matching.

## Short clips and silence

The native test sends 65 seconds of zeros through Silero and verifies that no audio goes to recognition. Quiet audio below the former cutoff survives bounded gain. On the short two-speaker fixture, passing the entire waveform to Parakeet initially lost the first speaker. Keeping half a second of padding around detected speech restored all 33 words. Whisper retains the full short-clip context. On the final Parakeet run the first words of the two voices started at 1.29 s and 9.05 s, about 0.3 s earlier than the segmentation model's onsets. Parakeet token starts are native timestamps. The adapter estimates word ends and ignores delayed punctuation when extending a word.

A separate post-fix Parakeet rerun on the 128-second input took 9.31 s (RTF 0.073, 1,071 MiB peak, zero word errors, 16/16 anchors).

## Lifecycle

Three runs of ten cycles each used real speaker analysis, Parakeet recognition, disposal, b13146 launch and Whisper processor restoration. In each run, five cycles cancelled the summary worker, one injected an inference exception and one simulated GPU failure followed by CPU retry. All 33 tracked workers exited. Each callback confirmed disposal before server launch and each cycle created a new Whisper processor on restore.

| Run | Private MiB after each restore | Handles, first → last |
|---|---|---|
| Initial | 693, 700, 695, 702, 708, 703, 704, 705, 701, 708 | 888 → 885 |
| After short-clip fix | 715, 740, 731, 736, 738, 749, 725, 728, 725, 844 | 915 → 912 |
| Repeat with settling check | 1299, 1304, 1309, 1306, 1300, 1301, 1299, 1300, 1302, 1305 | 958 → 949 |

The second run had a last-cycle spike. It did not recur in the third run, which settled at 1,303 MiB after five seconds and collection with Whisper loaded. The different starting footprints and the spike remain unexplained. None of the three processes showed monotonic growth. These measurements cannot rule out small leaks.

The notes runtime stays at b13146. Wave 2 did not establish a timeout or bandwidth cause for f16 verifier rejections. CPU and Vulkan still use f16.

## Reproduce

From the repository root, build `tests/Checks/Checks.csproj` for Release win-x64. The no-argument run uses local synthetic data. The optional native checks expect the fixture above at `.local-build/1-two-speakers-en.wav`, with SHA-256 `f1c877dc01595e28be7147bf2fe38e5268147a868bf3fdb5c37b97f5940e21f3`. Place the speaker models, segmentation and Turbo weights named in [Models.cs](../src/WhisperWindows/Models.cs) under `local-data/Models`. The assets command downloads any missing pinned meeting files under `.local-build/w3` (about 700 MB). The handoff command also requires the installed E2B worker directory with its runtime and weights.

```powershell
$checks = 'tests/Checks/bin/Release/net10.0-windows/win-x64/Checks.dll'
dotnet $checks
dotnet $checks --avx2-gate
dotnet $checks --wave3-assets
dotnet $checks --vad-gate
dotnet $checks --wave3 parakeet
dotnet $checks --wave3 whisper
dotnet $checks --handoff-parakeet local-data/Models/ggml-large-v3-turbo-q5_0.bin $e2bDirectory .local-build/1-two-speakers-en.wav
./tests/Uninstall.Tests.ps1
```
