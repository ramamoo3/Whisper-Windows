# Third-party notices

Whisper Windows includes the following open-source components:

- Whisper.net and the Whisper.net CPU/Vulkan runtimes — MIT: https://github.com/sandrohanea/whisper.net
- whisper.cpp model format and `large-v3-turbo-q5_0` model — MIT: https://github.com/ggml-org/whisper.cpp
- NAudio — MIT: https://github.com/naudio/NAudio
- .NET runtime — Microsoft .NET license and notices: https://dotnet.microsoft.com/en-us/dotnet
- sherpa-onnx 2.0.4 — Apache-2.0: https://github.com/k2-fsa/sherpa-onnx
- ONNX Runtime — MIT: https://github.com/microsoft/onnxruntime

[Silero VAD](https://github.com/snakers4/silero-vad) by Silero Team uses the [MIT license](licenses/silero-vad.txt).
Optional [Qwen3-ASR 1.7B](https://huggingface.co/Qwen/Qwen3-ASR-1.7B) uses [ggml-org's Q8_0 weights and BF16 audio projector](https://huggingface.co/ggml-org/Qwen3-ASR-1.7B-GGUF/tree/3b2c29585c2180452ccb14d3b6b58127f352400d) under Apache-2.0.
Optional meeting recognition uses NVIDIA [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The ONNX conversion combines the [fyychs block-32 four-bit encoder](https://huggingface.co/fyychs/parakeet-tdt-0.6b-v3-nbits-sherpa-onnx) with the [csukuangfj quantized decoder, joiner and vocabulary](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8).

The Whisper speech models are downloaded from https://huggingface.co/ggerganov/whisper.cpp.
Optional speaker detection uses 3D-Speaker CAM++ English VoxCeleb and WeSpeaker English VoxCeleb ResNet34 models from the [sherpa-onnx release](https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models).
Speaker turn detection uses [pyannote segmentation 3.0 for sherpa-onnx](https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0) under the MIT license, © 2022 CNRS. See licenses/pyannote-segmentation.txt.
The app checks model sizes and SHA-256 digests before loading them. New local summaries use [llama.cpp b13146](https://github.com/ggml-org/llama.cpp/releases/tag/b13146) for Windows x64, available under the [MIT license](https://github.com/ggml-org/llama.cpp/blob/b13146/LICENSE).
The optional [Qwen 3.5](https://huggingface.co/Qwen) models use Q4_K_M, Q6_K or Q8_0 weights from [Unsloth](https://huggingface.co/unsloth). The runtime is bundled. Legacy installations may use [LiquidAI LFM3 1.7B](https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF). Only the selected weights are downloaded.

Text-only Gemma 4 downloads include Google's [E4B QAT](https://huggingface.co/google/gemma-4-E4B-it-qat-q4_0-gguf) and [12B QAT](https://huggingface.co/google/gemma-4-12B-it-qat-q4_0-gguf) and [Unsloth 12B](https://huggingface.co/unsloth/gemma-4-12b-it-GGUF). See their Apache-2.0 model cards.

Other optional downloads include [Gemma 4 E2B](https://huggingface.co/unsloth/gemma-4-E2B-it-GGUF), legacy [LokalBot v4](https://huggingface.co/stevyhacker/Qwen3.5-4B-LokalBot-GGUF), [Qwen3 4B Instruct 2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) and legacy [Granite 4.1 8B](https://huggingface.co/ibm-granite/granite-4.1-8b-GGUF). See the linked model cards for terms. The dictation and correction workflow draws inspiration from [whisper-local](https://github.com/drajb/whisper-local).
