# Whisper Windows v0.63 · compatibility report

13 December 2026 · Windows desktop, English transcription

**Best fit** is a Windows 11 x64 laptop or desktop with a current Intel or AMD CPU. A dedicated GPU is optional. Start with Base or Tiny and source excerpts on a memory-constrained PC. Try a larger speech model and local AI summaries independently after confirming that recording works.

This assessment combines the build configuration, upstream requirements, community issue reports and local tests. There is no fleet survey, market coverage percentage or device certification.

## Hardware guidance

| Configuration | Expected behavior and first choices |
| --- | --- |
| Windows 11 x64, 8 GB RAM or heavily loaded system | Try Tiny or Base, CPU, Fast or Off, and source excerpts. Close competing heavy workloads. This is a suggested starting point, not a measured minimum. |
| Windows 11 x64, 16 GB RAM, integrated graphics | Try Base or Small, then Large v3 Turbo if responsive. Compare CPU with Automatic. Use a small summary model only when free memory permits. |
| Windows 11 x64, 32 GB or more, dedicated GPU | Try Large v3 Turbo and Fast. Compare Detailed on difficult speech. For multi-topic summaries, start with Qwen3 4B Instruct 2507 (or Gemma 4 E2B for faster drafts). See the [model comparison](../README.md#choose-a-local-summarizer). |
| Hybrid NVIDIA laptops, including Razer Blade | Check the active speech device in Settings while plugged in and after resume. Explicit GPU selection is available. The llama.cpp backend handles summaries separately. No Razer hardware was tested here. |
| AMD or Intel integrated graphics | Test CPU first if Vulkan causes instability. A device being listed does not establish that a workload will complete. |
| Windows 10, Windows on ARM, 32-bit Windows, older x64 CPUs | Outside this package’s supported target. No native ARM64, x86 or NoAvx speech binaries ship here. |
| Managed or locked-down PCs | The unsigned installer, PowerShell uninstaller, local server or first-use downloads may be restricted by policy. Check with the administrator. |

The self-contained .NET 10 app targets win-x64. The bundled [Whisper.net runtime](https://github.com/sandrohanea/whisper.net) lists Windows 11, a Visual C++ 2022 or newer x64 redistributable and AVX, AVX2, FMA and F16C for its normal CPU path. Shipping .NET does not guarantee that each native dependency is installed.

## What the community reports tell us

- [ggml issue 1437](https://github.com/ggml-org/ggml/issues/1437) reports a Vulkan crash on a Radeon 890M in a different application using ggml. This is a reason to test that hardware, not evidence of a crash rate for Whisper Windows. Recoverable initialization failures can fall back to CPU. A native driver crash can terminate the process.
- [Microsoft’s WASAPI guidance](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording) explains why PC capture depends on the shared output endpoint. Protected audio can be silent. Headphones reduce microphone echo. Check the selected output after changing docks or headsets.

## Storage and offline use

The speech download is 74–547 MiB. Initial voice analysis adds roughly 31–34 MiB. Trying both modes retains the two small embeddings and one shared segmentation model. Temporary meeting audio can use about 1.5 GB per hour with two typical tracks. Allow extra room for copies during moves, model replacement and installation.

AI summaries are optional. The build bundles llama.cpp. Download a model (1.28–5.68 GB) to the selected models folder. Allow space for both models during a switch. Notes have a separate location.

Once provisioned, transcription and local summaries can work offline. Test offline with the selected speech, speaker and summary models before relying on them. First use, switching to uncached models and repairing missing files need network access.

## Recommended community validation

Use the same consented sample across devices. Record OS build, CPU, RAM, graphics driver, active speech backend, model names, available storage, elapsed time and failures. Share only non-sensitive results.

1. Test a fresh profile, a non-system drive, an upgrade with an existing personal model, and an offline restart.
2. Compare a minute of dictation and a 30-minute two-person call. Check transcription time, speaker changes and unsupported claims against a reference.
3. Repeat on battery and AC power, after sleep, with Bluetooth, integrated audio and a USB headset. Verify the visible timer and stop control.
4. Measure private bytes, handles, VRAM and disk after repeated runs and after idle. Test cancellation, a failed download and low disk space. Confirm personal models and user files survive switching and uninstall.
5. Verify keyboard-only navigation and scaling at 100%, 150% and 200%. A user with a different keyboard layout should test reassignment and conflicts.
