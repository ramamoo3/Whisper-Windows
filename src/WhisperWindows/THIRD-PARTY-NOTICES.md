# Third-party notices

Whisper Windows includes the following open-source components:

- Whisper.net and the Whisper.net CPU/Vulkan runtimes — MIT: https://github.com/sandrohanea/whisper.net
- whisper.cpp model format and `large-v3-turbo-q5_0` model — MIT: https://github.com/ggml-org/whisper.cpp
- NAudio — MIT: https://github.com/naudio/NAudio
- .NET runtime — Microsoft .NET license and notices: https://dotnet.microsoft.com/en-us/dotnet
- sherpa-onnx 1.12.20 — Apache-2.0: https://github.com/k2-fsa/sherpa-onnx
- ONNX Runtime — MIT: https://github.com/microsoft/onnxruntime

The speech models are downloaded from https://huggingface.co/ggerganov/whisper.cpp.
Optional speaker detection uses the WeSpeaker English VoxCeleb ResNet34 model from the [sherpa-onnx release](https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models).
The app checks model sizes and SHA-256 digests before loading them. Model weights and Ollama are separate downloads.
