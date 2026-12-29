# Fix report for 0.66.0

This report lists the problems found in 0.65.1 plus the unreleased commit `14a3342`, how each one was reproduced, and what the fix has to do. Each problem has a check that runs unchanged against the old and the new source. The **Old code** column is measured, except where it says the problem was found by reading the code. The results for the new code are under [Proof](#proof).

## Data loss

| # | Problem | Old code | Fix |
| --- | --- | --- | --- |
| 1 | If another program holds `settings.json` when the app starts, defaults load without a message. The next change then overwrites the real settings. | Cleanup level 3 became 0, a learned spelling disappeared, no notice | Retry briefly, use the last good copy, and say so |
| 2 | One lost device ends the recording for every source. A headset running out of battery stops the PC audio too. | Recording ends | Continue on the remaining source and show which one dropped |
| 3 | PC audio stays on the playback device that was active at the start. Switching to a headset mid-call records silence, with no warning. | No warning after 6 min 40 s of silence | Follow the Windows playback device and warn when PC audio is silent |
| 4 | Nothing asks Windows to stay awake while recording or transcribing. | No request made | Hold a power request during both |
| 5 | A meeting note still being typed is lost when Windows shuts down. | Lost | Submit it before closing the recording |
| 6 | If the microphone drops during dictation, everything already said is thrown away. | Error, no text | Transcribe what was captured and say it was cut short |

## Meeting notes

| # | Problem | Old code | Fix |
| --- | --- | --- | --- |
| 7 | Long meetings keep at most one decision, task, question and concern per section. | Most tasks and decisions in a 12-person test call were missing | Allow several of each per section |
| 8 | Common wording is rejected: "We've decided…", "We decided not to…", "let's go with…", "Marcus, can you…?", "Marcus will own…". | 13 of 13 typical lines missing from long-meeting notes | Recognize them. Mark anything that isn't explicit **To confirm** |
| 9 | A line that mentions a labelled speaker by name is dropped. | Dropped | Restore the name after the model has answered |
| 10 | One "um" on an otherwise quiet source marks the transcript as partial, and a partial transcript gets no summary. | Found by reading the code | Ignore filler sounds here. Still write notes for a partial transcript |

## Speakers

| # | Problem | Old code | Fix |
| --- | --- | --- | --- |
| 11 | In a long call, anyone who speaks for less than 12 seconds in total becomes "unknown", even when the speaker limit leaves room for them. | 14 people with 4 quiet ones: 10 labelled | Use the free places for quieter voices that are clearly different |
| 12 | **Auto** speaker labels picked the slower Detailed model on capable PCs, but recovery of the same meeting picked Fast. | Found by reading the code | One rule for both: Fast if installed, otherwise Detailed if installed |
| 24 | In a large, noisy call, setting the correct speaker limit made labels worse. Noise fragments used up places, so real people were merged. | 14 people, limit 14: 17.5% of speech under the wrong person | Count only voices with enough speech against the limit |

## Settings

| # | Problem | Old code | Fix |
| --- | --- | --- | --- |
| 13 | Settings search doesn't find settings by the names shown on screen. | 11 of 16 names not found, nor "captions", "timeout" or "shortcut" | Search the visible labels. Point shortcut searches to the Shortcuts page |
| 14 | A saved microphone connected after launch is ignored until the list is refreshed. | Windows default used | Look for it when recording starts |
| 15 | The setup tour accepts note folders that the Library later refuses to open. | A network folder was saved | Run the same folder check in the tour |
| 16 | Accepting a Parakeet recommendation resets the saved spoken language to automatic. | French became automatic | Leave the language alone |
| 17 | Text doesn't match behavior: help says comments "stay in memory" although they are written to recovery files, the tour calls speaker labels "Speakers", and backup doesn't mention what it leaves out. | Wrong text found | Correct the text |

## Text and files

| # | Problem | Old code | Fix |
| --- | --- | --- | --- |
| 18 | Removing fillers damages other words. | "Uh-huh, that works." → "-huh, that works." | Match whole words only |
| 19 | "Scratch that" stops at the dot in a number or web address. | "The price is 3.50 dollars scratch that we will call you" → "The price is 3. we will call you" | Only treat a dot at the end of a word as the end of a sentence |
| 20 | Smart formatting turns ordinary phrases into email addresses. | "Find us at example.com" → "Find us@example.com" | Leave these phrases alone. Keep `sam@example.com` working |
| 21 | File names use the calendar of the Windows region, so notes sort wrongly and lose their date in the Library. | 2026-12-28 became 1405-10-07, 1448-07-19 and 2569-12-28 | Always use the same date format |
| 22 | After 24 hours the timer starts again from zero and turns are merged. | Turns 40 s apart merged | Count hours past 24 |
| 23 | After saving one session dictation, **Save** stays disabled for the next. | Disabled | Enable it again |

## Not changed

- **Qwen and unsupported languages.** A reviewer suggested the app should warn about them. The supported list wasn't verified, so nothing was changed.
- **Closing a laptop lid.** The power request prevents idle sleep. It can't override a lid or power button action. Some laptops may also sleep on battery despite the request.
- **Other languages in meeting notes.** The wording rules are written for English.
- **Microphone changes mid-meeting.** Only PC audio follows a new device. A lost microphone is reported, and the recording continues on PC audio.

## Proof

The same check program was built twice, once with the old source and once with the new. Only the app code differs.

| Check | Old code | New code |
| --- | --- | --- |
| Files, recording, notes, speakers and text (1–3, 7–9, 11, 18–22) | 33 wrong results | 0 |
| App window and settings (4, 5, 13–17, 23) | 12 wrong results | 0 |
| Real Whisper Turbo model, microphone dropped mid-dictation (6) | No text | Both spoken sentences kept |
| 12 people, 3 quiet, simulated voices (11) | 9 labelled | 12 labelled |
| 14 people, 4 quiet, simulated voices (11) | 10 labelled | 14 labelled |
| 14 people, heavy noise, limit 14 (24) | 17.5% wrong | 0.0% wrong |
| 12 people, heavy noise, limit 12 (24) | 6.3% wrong | 0.0% wrong |

PC audio capture (3) also ran against two real playback devices on the test PC. It changed device in 21 ms, received audio from both and stopped cleanly. Windows accepted the request to stay awake (4) during recording and transcription, and it was released afterwards.

The checks are now part of the test suite as `tests/Checks/ReliabilityChecks.cs`, so a later change that brings a problem back fails the build. Run only these with `dotnet run --project tests/Checks -- --reliability`.

### Meeting notes on an unseen meeting

The wording rules were tuned on one 12-person practice transcript. A second transcript stayed unread until the rules were finished, then was scored once. A simulated model stood in for the AI: it picks every correct line it is offered, so the numbers show the most the app can keep, not what a real model will choose.

| Kept in the notes | Practice, old | Practice, new | Unseen, old | Unseen, new |
| --- | ---: | ---: | ---: | ---: |
| Tasks | 0 of 27 | 26 of 27 | 0 of 28 | 18 of 28 |
| Decisions | 0 of 14 | 14 of 14 | 0 of 14 | 5 of 14 |
| Open questions | 0 of 7 | 7 of 7 | 0 of 7 | 7 of 7 |
| Concerns | 0 of 9 | 6 of 9 | 0 of 9 | 1 of 9 |
| **Total** | **0 of 57** | **53 of 57** | **0 of 58** | **31 of 58** |

**Use the unseen column.** Notes from long meetings are much better than before, but about half of the outcomes can still be missing, mostly decisions and concerns. All 16 owners named in the unseen meeting were right. One of its 33 listed tasks, decisions, questions and concerns was a deliberate trap that should have been left out. With a careless simulated model that picks whatever it is offered first, the new code kept 23 of 58 and listed 6 traps.

The rules changed after that score, but not because of the unseen transcript. An existing test failed, and a separate review of the code found the problems below. Both transcripts were scored again. The totals stayed at 53 of 57 and 31 of 58.

### Problems found while checking the fixes

A second reviewer read the finished change without seeing these conclusions. Each suggestion was turned into a check first. These were real and are fixed:

| Problem in the new code | Example |
| --- | --- |
| Actions during the call became tasks | "Okay, I'll share my screen." |
| Ordinary words became owners | "Thanks, can you send me the deck?" → Owner: Thanks |
| Small talk became an agreed decision | "So we decided to drive up to Vermont…" |
| The same request to two labelled people became one task | "Priya, can you…" and "Marcus, can you…" |
| "We're not launching…" was not seen as a decision | Missing |
| "No owner yet." after a task deleted the task | Missing |
| An unplugged playback device was never closed | One device left open per disconnect |
| Stopping while a new device failed to start gave no stop signal | The app would wait 8 seconds |

The review also found that problem 1 was only partly fixed. If the settings file was locked and no backup copy existed, defaults could still replace it. The app now refuses to save until it has read the real file.

As a further test, the fixes for the last two rows and the settings file were removed again. Exactly those three checks failed.

### Full test run

All suites passed on the final code: 715 unit checks, 8 long-recording, 18 layout checks in each theme, 6 update, 2 animation, plus the uninstall and setup recovery scripts. One unit check was skipped because this PC doesn't allow symbolic links.

## Not proven

- **A real call with 9–14 people.** No such recording was available. The voices were simulated, and the transcripts were written for the test.
- **A real AI summary model.** None was installed on the test PC, and nothing was downloaded.
- **Quiet people in heavy noise.** They can still be missed. In one of four simulated runs with 14 people and 15% noise, only 10 were labelled.
- **A speaker limit that is too low.** With 9 people and a limit of 8, wrong labels went from 8.6% to 11.1%. Set the limit to at least the number of people you expect.
- **An actual device switch during a live call.** The switch was tested by redirecting the app between two devices. The Windows default itself was left alone.
- **A full recording to finished notes for 10 and 12.** Their rules are tested separately, not through a complete meeting on real hardware.
