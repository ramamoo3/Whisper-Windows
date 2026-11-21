# Third-party notices

Whisper Windows includes the following open-source components:

- Whisper.net and the Whisper.net CPU/Vulkan runtimes — MIT: https://github.com/sandrohanea/whisper.net
- whisper.cpp model format and `large-v3-turbo-q5_0` model — MIT: https://github.com/ggml-org/whisper.cpp
- NAudio — MIT: https://github.com/naudio/NAudio
- .NET runtime — Microsoft .NET license and notices: https://dotnet.microsoft.com/en-us/dotnet

The model file is downloaded from Whisper.net's versioned Hugging Face model repository on first launch. The app verifies the downloaded file's size and SHA-256 before loading it.
