# Choose a local summarizer

Whisper Windows 0.66.2 · [Meeting guide](Meetings.md) · [PC recommendations](Compatibility.md#recommend-for-my-pc)

Open **Settings → Meetings & memos → Meeting summaries**. Choose how to turn an existing transcript into notes. Changing this setting does not change speech recognition or speaker labels.

| Choose | What appears in Library |
| --- | --- |
| **Transcript only** | Timestamped speech. You can add notes later by changing the summary setting and opening the recording in Library. |
| **Source excerpts** | Selected quotes with timestamps. No summary model is required. Errors in the transcript carry through to the quotes. |
| **Local AI model** | A draft based on the transcript, with sections that depend on the template. Generation takes extra memory and time. |

Select **Download & use** for new weights or **Apply** when the option needs no download. Check the removal notice before applying. In Settings, switching to another model, excerpts or transcript only can remove the previous verified summary model. Choosing excerpts in the setup tour keeps the installed model.

**For a first test**, try Source excerpts. If you need a written recap, use **Record → Recommend for my PC** and review the suggested plan. The guide also changes speech and speaker choices. To change just the summary, use the setting above. Qwen3 4B Instruct 2507 is a reasonable first prose model when it fits. On a busy PC, excerpts leave more room for other work.

## Available models

The picker compares an estimate with **currently available system RAM**. These numbers use decimal GB, rounded to match the app. Weight size excludes the runtime and temporary files. The RAM estimate includes extra space for processing. It is neither a measured peak nor a guarantee that the model fits entirely on a GPU.

| Model | Download | Estimated RAM |
| --- | ---: | ---: |
| Qwen 3.5 2B | 1.28 GB | 4.7 GB |
| Qwen3 4B Instruct 2507 | 2.50 GB | 6.2 GB |
| Qwen 3.5 4B | 2.74 GB | 6.6 GB |
| Gemma 4 E2B | 3.11 GB | 7.0 GB |
| Gemma 4 E4B QAT Q4_0 | 5.15 GB | 10.2 GB |
| Qwen 3.5 9B | 5.68 GB | 10.9 GB |
| Gemma 4 12B QAT Q4_0 | 6.98 GB | 12.6 GB |
| Gemma 4 12B UD-Q4_K_XL | 7.37 GB | 13.1 GB |
| Qwen 3.5 9B Q6_K | 7.46 GB | 13.2 GB |
| Qwen 3.5 9B Q8_0 | 9.53 GB | 15.9 GB |

LFM3 1.7B, LokalBot v4 4B and Granite 4.1 8B appear only for an existing installation of that model. If you switch away, the app no longer offers it as a new download.

The **Balanced** recommendation considers available dedicated GPU memory and system RAM. **Detailed meetings** can suggest larger models or CPU processing. The guide leaves room for other work and may suggest excerpts when memory or disk space is tight. A larger file does not guarantee that a particular meeting will be summarized more accurately.

## Check a draft

**Long meetings.** When a meeting has at least 40 transcript sections and no longer fits in a single model request, the app asks the local model to select turns from each part. A part can contribute several decisions, tasks, questions and concerns. Each one quotes the transcript. **To confirm** marks a decision or task that sounds likely but was not stated outright, such as “let’s go with option B” or “Marcus, can you send the deck?” The app also looks for later corrections across the whole recording. It uses a short second pass to paraphrase selected points. If a paraphrase fails the evidence checks, you can still read the cited source wording. Check the transcript for missing context. These rules look for English wording and still miss outcomes phrased in other ways, especially decisions and concerns. In one unseen test meeting they could list about half of the outcomes. See the [fix report](Fix-report-0.66.md).

1. Open a saved meeting in **Library**. Pick a template and choose **Summarize**, or **Highlights** for excerpts. Voice memos start with excerpts when notes are enabled. Generate a full draft here if needed.
2. Follow a source reference to the timed transcript. Check whether a suggestion became a decision, an owner was misidentified, a deadline changed or a correction was missed. Overlapping voices can affect both words and attribution.
3. Compare the main topics with the transcript, especially near the middle and end. Long discussions are processed in sections. A model can omit details, combine separate topics or produce excerpts instead of a complete draft.
4. Correct names and text before regenerating. Review personal edits separately. **Read summary aloud** plays the saved draft or excerpts in an installed Windows desktop voice. Playback does not check the facts.

The transcript is saved before generation. **Skip summary** leaves the saved text available. If generation fails, look for excerpts or a previous draft. For a fair model comparison, regenerate from the same transcript with the same template and compare the claims as well as elapsed time.

## Downloads and privacy

The app downloads selected weights from Hugging Face, verifies the expected size and SHA-256 and tries to load the replacement before switching. Leave space for both models. Cancelling the download keeps the current selection. Use **Settings → Storage & downloads → Speech, speakers and summaries → Change** to move managed models.

Summaries run in the app's bundled llama.cpp process on this PC. The app passes transcript content to a local loopback endpoint, then closes the worker after use. Speaker labels can be replaced by IDs for generation, but the words themselves may contain sensitive information. Saved Markdown files are unencrypted. Keep confidential notes out of shared or synced folders.

## Historical measurements

These are limited comparisons from **earlier development builds**. They are not 0.65.0 performance targets or a ranking of the current catalog. In a separate test, Qwen3 4B Instruct took 12.76 seconds for an eight-minute discussion and 19.57 seconds for an 18-minute discussion. It omitted a cooling discussion and overstated some advice. Both times included server startup and excluded speech recognition.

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
