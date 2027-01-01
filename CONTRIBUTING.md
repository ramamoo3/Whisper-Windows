# Contributing to Whisper Windows

For bugs, [open an issue](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose) with the app version, Windows build, steps to reproduce, expected behavior and what happened. Include the model, audio device or display scaling if relevant. Use sample text and redact screenshots and logs. Report potential vulnerabilities through the [security policy](SECURITY.md#report-a-vulnerability).

## Run the app from source

On Windows 11 x64, install [PowerShell 7](https://learn.microsoft.com/en-us/powershell/scripting/install/installing-powershell-on-windows), the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Git and [Rust](https://rustup.rs). You also need the [Desktop development with C++ workload](https://learn.microsoft.com/en-us/cpp/build/vscpp-step-0-installation?view=msvc-170) with MSVC x64 and the Windows SDK. Quit the installed app from its tray menu before launching a development build.

```powershell
git clone https://github.com/ramamoo3/Whisper-Windows.git
Set-Location Whisper-Windows
dotnet run --project src/WhisperWindows
```

The default Debug build uses `local-data/` inside the checkout. The first build restores NuGet packages and checks the pinned llama.cpp runtime archive against its SHA-256 before extraction. It also fetches the TinyASR engine source at a pinned commit and builds it with Rust. Speech and summary models download on demand.

## Test and package

Run these commands from the repository root in PowerShell 7. They follow the [Windows release workflow](.github/workflows/windows-release.yml). Stop on a failed check.

```powershell
$PSNativeCommandUseErrorActionPreference = $true
$ErrorActionPreference = 'Stop'
dotnet run --project tests/Checks
dotnet run --project tests/Checks -- --update-ui
dotnet run --project tests/Checks -- --long-recording
dotnet run --project tests/Checks -- --animations
dotnet run --project tests/Checks -- --layout light
dotnet run --project tests/Checks -- --layout dark
./tests/Uninstall.Tests.ps1
./tests/SetupRecovery.Tests.ps1
./scripts/Build-Setup.ps1 -Verify
```

The [long recording checks](docs/Benchmarks.md) simulate both audio sources without opening your microphone. The update interface test uses simulated GitHub replies. Optional real call measurements require separate local fixtures.

The build creates `artifacts/Whisper-Windows-Setup.exe` and `SHA256SUMS.txt`. With `-Verify`, it checks the payload and runs the packaged uninstall tests under PowerShell 7 and Windows PowerShell 5.1. The build removes the intermediate publish and setup folders and package ZIP, including after a failed build. Use `-KeepIntermediates` only for debugging. See [installation and verification](docs/INSTALLATION.md) for release builds.

## Keep local builds small

Use one build tree. Run ordinary regression tests without downloading model weights. For optional speech benchmarks, reuse approved local model files and choose a temporary folder on a drive with enough space. Remove downloaded test copies and temporary recordings after scoring. Keep only aggregate metrics. Never put private recordings, app settings or original model files in temporary output folders.

For installer changes, also run `./tests/Uninstall.Tests.ps1 -Dialog` and `./tests/Launcher.Tests.ps1` on an interactive Windows desktop. The first checks the removal dialog with disposable data. The second opens and dismisses Setup twice without installing.

## Submit a change

Keep each pull request focused. Explain the user-visible change, list the checks you ran and include a regression test for bug fixes. For interface changes, include light and dark screenshots with fictional content.

Keep recordings, transcripts, model weights, settings, `local-data/`, `.local-build/` and `artifacts/` out of commits. The project uses [Apache 2.0](LICENSE). Update the [third-party notices](src/WhisperWindows/THIRD-PARTY-NOTICES.md) for dependency changes.
