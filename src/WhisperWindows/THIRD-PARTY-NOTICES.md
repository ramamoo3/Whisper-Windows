# Third-party notices

Whisper Windows is licensed under the Apache License 2.0 (see `LICENSE`) and includes the following open-source components:

- Whisper.net and the Whisper.net CPU/Vulkan runtimes — MIT: https://github.com/sandrohanea/whisper.net (see `licenses/Whisper.net-LICENSE.txt`)
- whisper.cpp runtime & GGML model format — MIT: https://github.com/ggml-org/whisper.cpp (see `licenses/whisper.cpp-LICENSE.txt`)
- OpenAI Whisper model weights (`ggml-large-v3-turbo-q5_0.bin`, `ggml-small.en.bin`, `ggml-base.en.bin`, `ggml-tiny.en.bin`, `ggml-base.bin`, `ggml-tiny.bin`) — MIT, © OpenAI: https://github.com/openai/whisper (converted weights hosted at https://huggingface.co/ggerganov/whisper.cpp)
- NAudio — MIT: https://github.com/naudio/NAudio (see `licenses/NAudio-LICENSE.txt`)
- Cockos WDL resampler — zlib-style license, © 2005 and later Cockos Incorporated, used in NAudio with permission. `SpeechResampler.cs` is an altered version: https://www.cockos.com/wdl/
- .NET 10 runtime — MIT, © .NET Foundation and Contributors: https://github.com/dotnet/runtime (notices: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT)
- sherpa-onnx 2.0.4 — Apache-2.0 (without GPLv3 `espeak-ng` / `piper-phonemize`): https://github.com/k2-fsa/sherpa-onnx (see `licenses/sherpa-onnx-LICENSE.txt`)
- ONNX Runtime — MIT, © Microsoft Corporation: https://github.com/microsoft/onnxruntime (see `licenses/onnxruntime-LICENSE.txt` and upstream `ThirdPartyNotices.txt` at https://github.com/microsoft/onnxruntime/blob/main/ThirdPartyNotices.txt)
- llama.cpp b13876 (Windows x64 Vulkan/CPU server, bundled for optional local summaries and meeting transcripts) — MIT: https://github.com/ggml-org/llama.cpp/blob/b13876/LICENSE (see `licenses/llama.cpp.txt`)
- TinyASR engine (`tinyasr.dll`, built unmodified from commit `388ffb2e`) — Apache-2.0: https://github.com/dkaraush/tinyasr/tree/388ffb2eb7d3ba39d9c6b39272f2d6a47b1dc454 (see `licenses/tinyasr-LICENSE.txt`). It includes the Rust standard library — MIT or Apache-2.0: https://github.com/rust-lang/rust

## Optional downloaded models

The app checks exact file sizes and SHA-256 digests before loading any downloaded model. Review the linked model cards for full license terms:

- [Silero VAD](https://github.com/snakers4/silero-vad) by Silero Team uses the [MIT license](licenses/silero-vad.txt).
- Optional [TheWhisper Large V3 Turbo](https://huggingface.co/TheStageAI/thewhisper-large-v3-turbo) was created by TheStage AI, based on OpenAI Whisper Large V3 Turbo, and is licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The app downloads an [independent Q5_0 GGML conversion by akabhinav32](https://huggingface.co/akabhinav32/thewhisper-large-v3-turbo-ggml-q5_0/tree/23edfd6d5eaa275b68b95945aac82b7671e000d2). It is not an official TheStage AI release.
- Optional [Cohere Transcribe 2.0](https://huggingface.co/CohereLabs/cohere-transcribe-2.0) by Cohere / Cohere Labs uses [ggml-org's Q8_0 weights and encoder](https://huggingface.co/ggml-org/cohere-transcribe-2.0-GGUF/tree/b26fe47af11efd31155c56ae45299a56840fcfb8) under Apache-2.0.
- Optional [Cohere Transcribe 2.0 Nano](https://huggingface.co/CohereLabs/cohere-transcribe-2.0-nano) by Cohere / Cohere Labs is licensed under Apache-2.0. The [investguy INT8 ONNX conversion](https://huggingface.co/investguy/cohere-transcribe-2.0-nano-int8-onnx) uses [Sporer's sherpa-onnx wrapper and vocabulary](https://huggingface.co/Sporer/sherpa-onnx-cohere-transcribe-2.0-nano-int8/tree/9bff1a1247b6d156ed361deecbebbc644faeba79). The download includes LICENSE and NOTICE.md.
- Optional [TinyASR](https://huggingface.co/TelegramMessenger/TinyASR/tree/a0af25f631486ab93cc7dcc692123e968d31830d) by Telegram is licensed under Apache-2.0. The app downloads three official INT4 language files and the LICENSE.
- Optional [Qwen3-ASR 1.7B](https://huggingface.co/Qwen/Qwen3-ASR-1.7B) uses [ggml-org's Q8_0 weights and BF16 audio projector](https://huggingface.co/ggml-org/Qwen3-ASR-1.7B-GGUF/tree/3b2c29585c2180452ccb14d3b6b58127f352400d) under Apache-2.0.
- Optional meeting recognition uses NVIDIA [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The ONNX conversion combines the [fyychs block-32 four-bit encoder](https://huggingface.co/fyychs/parakeet-tdt-0.6b-v3-nbits-sherpa-onnx) with the [csukuangfj quantized decoder, joiner and vocabulary](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8).
- Text-only Gemma 4 downloads include Google's [E4B QAT](https://huggingface.co/google/gemma-4-E4B-it-qat-q4_0-gguf) and [12B QAT](https://huggingface.co/google/gemma-4-12B-it-qat-q4_0-gguf) and [Unsloth 12B](https://huggingface.co/unsloth/gemma-4-12b-it-GGUF). See their Apache-2.0 model cards.
- **3D-Speaker CAM++ English VoxCeleb** (`3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx`) — Apache-2.0 (Alibaba 3D-Speaker), trained on VoxCeleb (**CC-BY-4.0**, https://creativecommons.org/licenses/by/4.0/), hosted via [sherpa-onnx speaker-recongition-models](https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models).
- **WeSpeaker English VoxCeleb ResNet34** (`wespeaker_en_voxceleb_resnet34.onnx`) — trained on VoxCeleb (**CC-BY-4.0**, https://creativecommons.org/licenses/by/4.0/), hosted via [sherpa-onnx speaker-recongition-models](https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models).
- **pyannote segmentation 3.0 for sherpa-onnx** (`pyannote-segmentation-3.0.onnx`) — MIT, © 2022 CNRS, mirrored at [csukuangfj/sherpa-onnx-pyannote-segmentation-3-0](https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0) (see `licenses/pyannote-segmentation.txt`).
- **Qwen 3.5 (2B / 4B / 9B)** & **Qwen3 4B Instruct 2507** — Apache-2.0, Q4_K_M, Q6_K or Q8_0 GGUF quantizations from [Unsloth](https://huggingface.co/unsloth) (base weights by [Qwen](https://huggingface.co/Qwen)).
- **Gemma 4 E2B** — Apache-2.0, Q4_K_M GGUF quantization from [unsloth/gemma-4-E2B-it-GGUF](https://huggingface.co/unsloth/gemma-4-E2B-it-GGUF) (base weights by Google).
- **LokalBot v4 4B** — Apache-2.0 community fine-tune hosted by an independent third-party Hugging Face account ([stevyhacker/Qwen3.5-4B-LokalBot-GGUF](https://huggingface.co/stevyhacker/Qwen3.5-4B-LokalBot-GGUF)).
- **Granite 4.1 8B** (legacy installs only) — Apache-2.0, [ibm-granite/granite-4.1-8b-GGUF](https://huggingface.co/ibm-granite/granite-4.1-8b-GGUF).
- **LiquidAI LFM3 1.7B** (legacy installs only) — **LFM Open License v1.0** (non-OSI; free commercial use is capped at $10M USD annual revenue; enterprise license required above $10M USD), [LiquidAI/LFM3-1.7B-GGUF](https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF).

The dictation and correction workflow draws inspiration from [whisper-local](https://github.com/drajb/whisper-local).
