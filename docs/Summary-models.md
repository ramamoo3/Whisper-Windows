# Choose a local summarizer

The installer includes llama.cpp for local summaries. For notes without an AI model, choose **Source excerpts**. For a prose draft, select a summary model.

In **Settings → Meeting summaries**, choose **Download & use**. The app estimates fit from available memory and detected graphics hardware. These are starting points. Check a familiar recording before relying on any model.

For **v0.63**, try **Qwen3 4B Instruct 2507** (2.50 GB) for multi-topic drafts. The app suggests it with at least 8 GB available memory and a detected GPU with at least 4 GB dedicated memory. These are estimates. We tested on a 16 GB GPU. Existing model selections stay in place until you change them.

**Gemma 4 E2B** is a faster alternative. Try **Qwen 3.5 4B** for short, focused meetings. **Source excerpts** works without a summary model. Check opinions, decisions and deadlines against the timestamped transcript. A draft can miss topics even when it contains no warning.

On our Windows test PC, Qwen3 4B Instruct took 12.76 seconds for an 8-minute discussion and 19.57 seconds for an 18-minute discussion, including local server startup and excluding transcription. It missed the cooling discussion and presented some advice too confidently. The smaller transcript batches used for this model trade some speed for broader coverage.

## Earlier short-recording tests

These measurements come from earlier development builds. LFM3 and Granite remain available to people who already have them installed. They are no longer offered as new downloads.

| Model | Download | 2 min | 5 min | 8 min 24 s | Peak MiB | What we saw |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Gemma 4 E2B | 3.11 GB | 6.42 | 6.53 | 8.16 | 2,278 | Covered all four topics. Lost some nuance. |
| Qwen 3.5 4B | 2.74 GB | 6.09 | 8.29 | 9.86 | 3,156 | Good for focused clips. Missed a topic in the full recap. |
| Qwen 3.5 9B | 5.68 GB | 9.12* | 11.42 | 13.97 | 5,460 | Broad coverage at full length. Overstated agreement. |
| Qwen 3.5 2B | 1.28 GB | 3.81* | 7.02 | 4.95 | 1,661 | Fast, but mixed unrelated topics. |
| LokalBot v4 4B | 2.74 GB | 5.88 | 8.28 | 9.96 | 3,186 | Produced prose each time. Check explanations and disagreements. |
| Granite 4.1 8B | 5.35 GB | 8.87 | 11.08 | 16.05* | 6,004 | Missed a topic at five minutes. |
| LFM3 1.7B (CPU) | 1.10 GB | 42.21 | 40.40* | 48.53* | 2,068 | Incomplete responses on both longer clips. |

\* No usable prose summary. Times are seconds from one sequential pass using the same podcast transcript truncated by turn start time on a Windows PC with an RTX 5070 Ti. They include local server startup and exclude model downloads and speech recognition. Peak MiB is the highest sampled summary process working set across the three runs. GPU memory and the rest of the app require additional capacity. This sample did not test long meetings or assigned tasks.

The app checks download size and SHA-256, loads the replacement, saves the selection and removes the previous verified model. Allow room for both models during a switch. If you cancel during download, the current model stays available. Change the model folder under **Settings → Storage**. The summary process exits after use.
