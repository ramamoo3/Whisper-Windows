# Reinstall and interface audit

## Reinstall after uninstall

The failed installation directory contained a root LICENSE and 24 files in llama. The license matched the repository file. All 24 runtime files matched their counterparts in the pinned b13146 archive. The previous recovery code recognized only specific .NET runtime leftovers and stopped at the first unexpected path. Removing LICENSE alone would have left the runtime directory blocking Setup.

The new recovery path checks exact relative paths and SHA-256 digests. It validates again in the backup directory after the swap. Linked paths, modified files, extra files and unexpected directories still block recovery. The check against the actual installation directory was read-only. Removal tests used disposable fixtures. An older standalone uninstaller can have an incomplete package list. The new script checks for a mismatched installed script before deletion. Use Windows Settings → Apps → Installed apps → Whisper Windows → Uninstall for future removals. The exact script that ran previously is unknown.

## Visual and behavior checks

The WPF harness rendered light and dark modes at 1120×760, 968×720, 844×440 and 720×440 logical pixels. The two small sizes stress the content layout below the normal minimum window size. It also exercised the default appearance and six animated themes, the seven tour pages, inline help, confirmation, reading mode, model options and storage. Small windows still require vertical scrolling, especially during onboarding. The theme check now fails if app startup overrides the requested foreground color. The test dispatcher skips normal startup to avoid tray registration or loading the preview profile.

| Page | Result and remaining limits |
|---|---|
| Record | Checked record and stop labels, button hit areas, voice options, help, shortcut alignment and theme changes. Short and long dictation, caption decoding, meeting recognition and idle reload passed with recorded audio. No physical microphone or live call was used. |
| History | Checked dictation-only search, session versus saved entries, multi-select, selection reset, save visibility and teaching a spelling from selected text. Shortened the unsaved-session reminder. |
| Library | Checked meeting-only search, attendee and summary headings, reading mode, speaker edits and correction. The narrow toolbar now labels Speakers. A rename applies to matching labels on the same audio source. Unknown and overlap stay individual. |
| Dictionary | Checked the Learn button and rules learned through a meeting correction. Correcting the second occurrence left the first untouched. The existing summary remains unchanged after text correction. |
| Analytics | Verified an empty view, seven daily columns and synthetic totals including 42 words in one minute, two dictations and one meeting. |
| Settings | Added Jump to section with eight tested destinations. Collapsed recommendations by default, shortened the speech and storage explanations and removed repeated runtime labels and paths from the summary picker. Checked shared Parakeet, Qwen, model selection, cleanup and cutoff controls. |
| Shortcuts | Checked navigation, shortcut display, migration and preservation of custom bindings. Did not register new global shortcuts or test conflicts with other apps. |
| Help and docs | Checked page navigation and expanded folder help. Updated speaker instructions. External links and update installation were not exercised. |

## Editing regression

The WPF test writes a synthetic CRLF meeting to a temporary directory. Library changes both matching Mic turns to Rae and keeps the identically numbered PC speaker. Reading mode then renames Rae to Sam, updates unmodified draft fields and refreshes the visible preview. The test closes and reopens the reader, corrects one occurrence, checks the dictionary and attempts a stale write after a separate change on disk. Both editors now use the same guarded save path. The test verifies an external edit survives. Manual speaker names remain local. These checks cover editing behavior, not automatic diarization accuracy.

## Reproduction

Run the Release checks with no arguments and with `--layout light` and `--layout dark`. For native recorded audio, use `--shared-parakeet .local-build/w3` with the [Wave 3 fixtures](Wave3-validation.md). Run `tests/SetupRecovery.Tests.ps1` with the cached b13146 archive for full legacy coverage. After a standard setup build, run `tests/Payload.Tests.ps1` and `tests/Uninstall.Tests.ps1` against its packaged files. The recovery installer used the same build with an isolated output folder and a distinct filename.

The test scope excludes an in-place installation, system registration changes, real microphone and loopback capture, per-monitor DPI transitions and full Windows accessibility testing.
