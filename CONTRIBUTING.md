# Contributing

Bug reports and focused improvements are welcome. Please do not include recordings, transcripts, model files, settings files, or other private data in an issue.

## Build the installer

1. Use Windows 11 x64 and install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and the Visual Studio Desktop development with C++ workload (MSVC x64 and Windows SDK).
2. Clone the repository and run `./scripts/Build-Setup.ps1` in PowerShell from the repository root.
3. The installer is written to `artifacts/Whisper-Windows-Setup.exe`. Build outputs under `artifacts/` are generated locally and should not be committed.

The first build restores the pinned NuGet packages. The build script packages the `win-x64` app and installer; it never downloads or embeds speech model weights. The model is downloaded by the app on first run.

## Issue details

Please include the Whisper Windows version, Windows version, microphone/backend if known, steps to reproduce, expected behavior, and actual behavior. Remove names, dictated text, and other personal information from screenshots or logs before sharing them.

## Licensing

The project is distributed under the Apache License 2.0 in [`LICENSE`](LICENSE). Include license notices for any new third-party dependencies.
