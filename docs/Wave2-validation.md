# Wave 2 validation

Windows x64, RTX 5070 Ti (16 GB), llama.cpp b13146, reasoning off, 8,192-token context, JSON schema. Each row is one sequential run on the Wave 1 synthetic fixture except the last, which uses a separate scripted recording transcript. Qwen 3.5 9B was absent from the local model stores. No confirmed real meeting fixture was available.

| Gemma 4 | Backend | KV | Seconds | Peak RSS MiB | GPU MiB start → peak | Map accepted / rejected | Checks |
|---|---|---|---:|---:|---:|---:|---:|
| E2B | Vulkan | f16 | 15.47 | 2158 | 8166 → 10056 | 37 / 0 | 6/6 |
| E2B | Vulkan | q8_0 | 41.74 | 2058 | 8327 → 10327 | 37 / 0 | 6/6 |
| E2B | CPU | f16 | 283.29 | 2917 | 7952 → 8458 | 20 / 15 | 6/6 |
| E2B | CPU | q8_0 | 150.58 | 2896 | 7952 → 8168 | 37 / 0 | 6/6 |
| E4B QAT | Vulkan | f16 | 61.32 | 3369 | 8154 → 11525 | 36 / 2 | 6/6 |
| 12B QAT | Vulkan | f16 | 25.82 | 7773 | 8260 → 15667 | 11 / 2 | 6/6 |
| E2B, scripted meeting9 | Vulkan | f16 | 19.22 | 1907 | 8096 → 9992 | 12 / 0 | — |

Timing includes server launch, notes generation and shutdown, excluding weight verification. All runs produced notes, preserved the original transcript and exited on the first attempt. RSS sums the harness and child working sets sampled about every 100 ms and can double-count shared pages. NVIDIA adapter 0 readings at 200 ms include other applications, even during CPU runs. Map counts include repeated evidence across chunks before reduction. The six checks look for reversal, dissent, named and unassigned owners, Friday and security review in the rendered notes. They measure a small sample of recall.

Both backends accepted `-ctk q8_0 -ctv q8_0`. CPU time improved in this sample, while Vulkan took longer without clear GPU savings. Keep f16 pending repeated measurements across devices. E4B and 12B both returned parseable JSON. Offline tests separately cover an empty leading Gemma thought channel and reject a nonempty one.

## Lifecycle and regression results

Release win-x64 built with zero warnings and errors. All 228 offline checks passed. Both layout themes and seven animation presets passed separate checks.

Ten live handoffs used CPU Whisper Large v3 Turbo, real speaker analysis, transcription on the first cycle and processor creation on every restore. The harness started real E2B servers, injected one GPU failure after startup to exercise CPU retry, cancelled five cycles and injected one inference exception. All 11 tracked children exited. These injections exercise cleanup without deliberately exhausting GPU memory.

Host private MiB after each restore and collection were 680, 681, 683, 683, 680, 682, 682, 682, 683 and 687. Handles went from 883 to 882. This run showed no monotonic increase. It covers the stage methods and server lifecycle independently of interactive capture.

## Reproduce

Build `tests/Checks/Checks.csproj` for Release win-x64, then run the resulting Checks executable with no arguments for the offline suite. Additional opt-in commands use local files.

```text
Checks.exe --handoff <turbo.bin> <E2B-server-directory> <audio.wav>
Checks.exe --wave2 <server-directory> <index> <weights.gguf> Vulkan0 f16 [meeting.md]
```

Use the original Whisper filename alongside the segmentation and WeSpeaker files. The server directory needs b13146 and its runtime libraries. Model indexes are 4 for E2B, 8 for Google E4B, 9 for Google 12B and 2 for Qwen 3.5 9B Q4_K_M. Use `none` for CPU and `q8_0` for the optional cache experiment. A missing NVIDIA meter reports -1. The optional Markdown input must contain a Transcript heading. The harness summarizes a temporary copy.
