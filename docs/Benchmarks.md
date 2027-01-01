# How Whisper Windows handles long recordings

A reliable meeting note needs a complete recording, the right words, useful speaker labels and a way to check an important claim. These tests measure those separately. All speech processing ran locally on one Windows 11 x64 desktop with 16 logical processors. Timings include other activity on this PC. Expect different results on other hardware.

## Newer speech models

The same 33:48 American Express call from [Earnings-21](https://github.com/revdotcom/speech-datasets/tree/c05ab6fd8b4b627d123c922a22a39e993dd37635/earnings21) was transcribed with each model. **WER** is the share of words that were wrong, missing or added. For dictation, the call was cut into 235 short clips and each was transcribed alone, the way a shortcut press works.

| Model | Runs on | Whole call WER | Time | Short clips WER | Typical clip |
| --- | --- | ---: | ---: | ---: | ---: |
| Cohere Transcribe 2 Nano | CPU | **5.09%** | 152 s | **4.61%** | 0.52 s |
| Cohere Transcribe 2 | GPU | 5.24% | **71 s** | Not tested | |
| Parakeet v3 Q4, measured in 0.65.0 | CPU | 7.83% | Not comparable | Not tested | |
| Parakeet Ultra INT8 | CPU | 8.64% | 122 s | 5.52% | 0.36 s |
| Qwen3-ASR 1.7B | GPU | 9.46% | 86 s | Not tested | |
| TheWhisper Large v3 Turbo | GPU | 10.11% | 89 s | 7.77% | 0.44 s |
| TinyASR INT4 | CPU | 14.18% | 81 s | 12.54% | **0.19 s** |
| Whisper Large v3 Turbo | GPU | 14.89% | 88 s | 10.92% | 0.41 s |

This is one English call on one PC with an RTX 5070 Ti. Whole-call times include speech detection, and a GPU and a CPU model ran side by side, so treat them as approximate. Clip times were measured with nothing else running. Some of the difference comes from filler words, which some models leave out. Other languages were not measured.

TinyASR used its English, Russian and Ukrainian file, the more accurate of its two that cover English. It peaked at 386 MiB of memory on the whole call. Other checks were running during that pass, so its 81 seconds may be slower than usual.

## Two-person false splits in 0.65.1

The Detailed model in 0.65.0 produced a false third speaker on an eight-minute replay of [Sherpa-ONNX clip 2](https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-segmentation-models/2-two-speakers-en.wav). The same short fragments appeared in overlapping analysis windows. Counting all the context gave them 34 seconds of weight even though their retained spans covered just 11.6 seconds.

The updated grouping checks how much of each sample belongs to the recording after trimming the overlapping context. For a cluster made entirely of short edge fragments, it checks for a strong match to an established voice. It protects a guest with a sustained sample or a voice heard alongside that host.

| Eight-minute replay | Fast, automatic count | Detailed, automatic count | Detailed, unidentified speech |
| --- | ---: | ---: | ---: |
| Clip 2 before | 2 | 3 | 18.0 s |
| Clip 2 after | 2 | 2 | 18.0 s |
| [Clip 3](https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-segmentation-models/3-two-speakers-en.wav) after | 2 | 2 | 5.4 s |

The 11.6 seconds moved to an existing label. These clips test overcounting, not word accuracy or the identity of each speaker. Both replays repeat shorter audio in memory. Clip 2 was used to diagnose the problem. Neither is an uninterrupted eight-minute conversation. Separate checks cover a third guest, a second audio source, manual limits and recovery.

Run the test harness with `--speaker-regression` to use the three numbered Sherpa clips already in `.local-build` and both speaker models and the segmentation model in `local-data/Models`. The Windows release workflow runs `--speaker-ci` with verified downloads in a disposable folder. The regular offline suite uses synthetic evidence and does not download these assets.

## Recorded calls in 0.65.0

The test uses English calls from [Rev’s Earnings-21](https://github.com/revdotcom/speech-datasets/tree/c05ab6fd8b4b627d123c922a22a39e993dd37635/earnings21) with publisher-supplied word and speaker references. See [Del Rio et al., Interspeech 2021](https://www.isca-archive.org/interspeech_2021/delrio21_interspeech.pdf). The benchmark keeps audio, transcripts and speaker tracks out of version control.

The 72-minute YETI call was used to tune how the app groups similar voices. On the first pass, Fast merged twelve voices into five. Detailed left long stretches unlabeled. When enough clean speech is available, the app now requires a closer match before combining voices and sustained evidence for additional speakers. This can still miss a participant who speaks only briefly.

| Recording | Length | Reference speakers | Fast labels | DER | Parakeet WER |
| --- | ---: | ---: | ---: | ---: | ---: |
| YETI, 4385388 · tuning call | 72:26 | 12 | 12 | 4.59% | 8.58% |
| Constellium, 4359971 · held out | 62:40 | 10 | 10 | 6.14% | Labels only |
| American Express, 4374910 | 33:48 | 2 | 2 | 5.69% | 7.83% |
| Cumulus, 4386541 | 18:17 | 5 | 5 | 5.03% | Labels only |

**YETI before and after the change.** On this tuning call the Fast speaker error rate fell from 17.02% to 4.59%. Of the 4.59 percentage points, 1.72 came from missed speech, 1.62 from false alarms and 1.25 from speaker confusion. The earlier Detailed result was 36.09%. The revised Detailed grouping reached 11.10% in a replay of the same speaker embeddings, still merging four voices. On American Express its result changed from 5.79% to 5.85%. On Cumulus it improved from 11.92% to 4.71%. These Detailed runs reused the same segmentation and embeddings for each set of parameters. YETI and Cumulus informed the choice. Constellium was held out from parameter selection. More analysis time does not guarantee better labels.

With Parakeet v3 Q4 on CPU, the final YETI note had **288 timestamped rows in order**, from 00:00:00 to 01:12:24. The 72:26 source took 9:55 to process including Fast speaker labels, recognition and excerpts. Peak working set was 1,286 MiB. There were 437 substitutions, 141 deletions and 409 insertions against 11,508 reference words. The last 250 words had 244 matches. Speaker agreement on matching words rose from 84.80% to **98.01%** (10,712 of 10,930).

The first replay had a run of 27 deleted words near 01:08. A recognizer returned its first word almost 14 seconds into a segment containing speech. The app now checks for sustained speech and retries a missing opening in up to two shorter windows. It keeps the original ending. On the complete rerun WER improved from 8.73% to 8.58% and the longest deletion dropped to **five words**.

The **two-person American Express** note had 135 rows in order, with the last starting at 33:45. The 33:48 recording took 4:01 including recognition, labels and excerpts with a peak working set of 1,224 MiB. There were 120 substitutions, 103 deletions and 163 insertions against 4,928 reference words. Of the last 250 words, 230 matched. Speaker agreement on matched words was 98.13%.

These are individual recordings from one domain. A professionally moderated call with long individual turns is different from a room microphone with echo and overlapping discussion. The reference files may also contain errors. The tests do not compare paid services or establish accuracy for other languages.

**How the tests were run.** Fast uses CAM++ and Detailed uses WeSpeaker. Speaker counts exclude overlap and unknown labels. The app reran speaker detection directly on all four recordings after the last grouping change. The 72- and 33-minute calls also went through full recognition. The word measurements include speech detection, transcription, attribution, note compaction and a source-excerpts pass. Both verified the input hash and the saved transcript after writing the note.

## Recording and recovery

The disk-backed test replays 39,120 time steps of 100 ms each, equivalent to **65 minutes 12 seconds** of a microphone plus PC audio. It uses the app’s capture writer, resampling and recovery code with simulated audio devices and a controlled clock. It writes 250,368,000 bytes of PCM across two files.

- Verified both files end on the same sample, including after an intentional 2.8-second mic gap, a delayed PC signal and silence around the one-hour mark.
- Checked the recording cutoff and recovered timestamped annotations across one hour.
- Kept the second recovery file busy on purpose. Both recordings and their checkpoints survived the failed attempt. A retry recovered the session and cleanup completed.

These tests cover file import and accelerated capture. They do not establish uninterrupted live microphone and loopback capture through sleep, Bluetooth changes, driver failures or a particular conferencing app. For a critical call, check consent, free space, power, the selected sources and cutoff. Make a short recording and listen to the result first.

## Local summaries

**Meeting mode on the complete 72-minute recording.** The initial implementation hit the output limit nine times in 20 requests and kept the original excerpts. Simply limiting list sizes also failed. The revised approach reviewed all 287 text sections, selected source turns and prepared a short draft in five requests with no truncated responses. On the final transcript, Gemma 4 E4B QAT took 179.95 seconds with Vulkan on an RTX 5070 Ti. All seven cited turn IDs and timestamps matched the transcript. The summary worker exited and the original transcript stayed intact. The citation check measures traceability. It does not establish that every statement was correct or every important detail was included.

The quick excerpt pass preserved the transcript. A separate test gave the first YETI transcript to Gemma 4 E4B QAT through bundled llama.cpp in **Podcast** mode. It selected eight highlights in 63.35 seconds on CPU. All eight quotes appeared verbatim in the saved transcript. The last was at 01:06:25. Exact quotes can still omit important information or reproduce a recognition error.

On a scripted 30-turn meeting, the same model finished in 115.87 seconds on CPU. The draft retained six checked details, including a reversed decision, dissent, assigned and unassigned work, a deadline and a security review. The original transcript stayed unchanged and the local process exited.

## Additional release checks

The local Release build passed 612 offline checks. The self-contained installer opened twice and blocked duplicate launches. The first progress window appeared after 1.08 seconds on the first run and 0.17 seconds on the second. Setup was closed before installation. An isolated extraction test matched all 309 packaged files. The removal tests used disposable app files with Windows PowerShell 5.1 and PowerShell 7. They exercised the confirmation dialog, all eight retention combinations, modified files, locked files, old installations and recovery. These tests did not remove an existing installation.

The release suite exercises the native Windows interface offscreen in light and dark at 720×440, 844×440, 968×720 and 1120×760. It includes search and help, opening and canceling removal, update prompts with simulated GitHub replies, recovery and settings changes. A separate native CPU test with Whisper Tiny measured 67 MiB private process memory before waking, 147 MiB loaded and 67 MiB after the idle release. This measures the test process. Model choice, drivers and the desktop can change real memory use.

## How scoring works

- **Word error rate (WER)** counts substitutions, deletions and insertions divided by reference words. The scorer normalizes Unicode, folds case, removes apostrophes and splits punctuation. It does not rewrite numbers or company names. Because normalization differs across benchmarks, compare runs using this scorer.
- **Diarization error rate (DER)** measures missed speech, false speech detections and incorrect speaker time relative to the reference. The scorer uses 10 ms frames, includes overlap, gives no grace period around speaker changes and finds the best one-to-one mapping between speaker numbers. Unknown labels receive no credit.
- **Speaker agreement on matched words** checks the labels in the final saved note after aligning its words with the reference. Only matching words are counted. A matching number of speakers alone cannot prove that turns are assigned correctly.

## Reproduce locally

Build [the Windows test harness](../CONTRIBUTING.md) in Release. The accelerated recording test needs about 800 MB free on the temporary drive. It uses no recording device. For the real calls, use the pinned [dataset revision](https://github.com/revdotcom/speech-datasets/tree/c05ab6fd8b4b627d123c922a22a39e993dd37635/earnings21) and respect its terms. Copy `media/<id>.mp3`, `transcripts/nlp_references/<id>.nlp` and `rttms/<id>.rttm` to `.local-build/long-call/` with their original filenames.

Place the verified speaker and segmentation models in `local-data/Models` and Parakeet v3 Q4 and Silero VAD in `.local-build/w3` as described in [the speech checks](Wave3-validation.md). Install NumPy, SciPy and RapidFuzz in your Python environment to score the outputs.

```powershell
$check = ".\tests\Checks\bin\Release\net10.0-windows\Checks.exe"
& $check --long-recording
& $check --long-call .local-build/long-call/4385388.mp3 fast parakeet
```

Use the unique output stem printed on the first line of the call test. Wait for completion before scoring the JSON and its adjacent Markdown file.

```powershell
$stem = Read-Host "Output stem without .json"
python tests/score_long_call.py ".local-build/long-call/$stem.json" .local-build/long-call/4385388.nlp
```

Replace `parakeet` with `labels` for diarization alone, or `fast` with `detailed` for the other speaker model. Test data and output files are local and persist until you remove them. Use only recordings you are authorized to process.

[User guide](Guide.md) · [Model choices](Compatibility.md) · [Summary models](Summary-models.md) · [Release notes](releases/v0.65.0.md)
