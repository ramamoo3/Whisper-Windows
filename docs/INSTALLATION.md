# Install Whisper Windows

Whisper Windows 0.70.0 runs on Windows 11 x64 (Intel or AMD). Setup includes .NET and installs for your Windows account. Allow [microphone access for desktop apps](https://support.microsoft.com/en-us/windows/privacy/turn-on-app-permissions-for-your-microphone-in-windows) for live recording. Connect to the internet to download the models you choose.

## Install

1. Download [Whisper-Windows-Setup.exe](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe). If Edge says it “isn’t commonly downloaded”, open the list of downloads and choose **⋯ → Keep → Show more → Keep anyway**.
2. Open the file. If Windows says it “protected your PC”, choose **More info → Run anyway**. Do this only for a file you downloaded from this repository. On a managed PC, ask IT first.
3. Choose **Install**. If setup asks to add a Microsoft component, the [Visual C++ x64 runtime](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170), accept it. The app then opens.
4. Follow the five-step tour. Choose your language, and the app picks a speech model for this PC. Choose how much to clean up your words, check the two shortcuts, then select **Apply & start**. Wait for the speech model to download. To change your priorities later, open **Settings → Speech → Recommend for my PC → Review setup**.
5. Click in a text field, hold **Win + Ctrl + .** (period), speak and release. If the app can't confirm where to paste, check the clipboard. For a microphone-only recording, choose **Voice memo**. For calls, see [Meeting notes](Meetings.md).

If the app closes or won't start because of a graphics driver, run setup again and select **Don't use my graphics card**.

## Verify the download

This is optional. It shows that the file matches the release.

1. Get [Whisper-Windows-Setup.exe](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/Whisper-Windows-Setup.exe) and [SHA256SUMS.txt](https://github.com/ramamoo3/Whisper-Windows/releases/latest/download/SHA256SUMS.txt) from the same [stable release](https://github.com/ramamoo3/Whisper-Windows/releases/latest).
2. In File Explorer, open the folder containing both files. Right-click an empty area, choose **Open in Terminal** and use PowerShell to run [Get-FileHash](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.utility/get-filehash).

```powershell
(Get-FileHash -LiteralPath .\Whisper-Windows-Setup.exe -Algorithm SHA256).Hash
```

Compare all 64 characters with the installer entry in `SHA256SUMS.txt`. Uppercase and lowercase letters are equivalent. **If the checksum differs or the source is uncertain, stop.**

> **Windows warning** · The 0.70.0 installer is unsigned. [Microsoft Defender SmartScreen](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) may flag an unfamiliar download. A matching checksum verifies the file against the release. It cannot establish the publisher's identity. On a managed PC, leave protections enabled and ask your administrator to review the [security guidance](../SECURITY.md).

## Updating

Finish processing and save any session dictations you need before restarting. Open **Settings → App & updates → Check for Updates**. The app checks GitHub for a newer stable release. Choose **Download**, then **Install and restart** after verification. Saved notes, settings and installed models stay in place.

If the check fails, try again later or quit from the tray and run the verified setup manually. You can upgrade without uninstalling first.

## Storage and backups

Open **Settings → Privacy & files** to find the actual folders. Changing the notes folder affects future saves. Existing notes stay in their original location.

| Contents | Default location |
| --- | --- |
| Program files | `%LOCALAPPDATA%\Programs\Whisper Windows` |
| Settings and logs | `%LOCALAPPDATA%\Whisper Windows` |
| Saved notes, memos and dictations | `%LOCALAPPDATA%\Whisper Windows\Notes` |
| Downloaded models | `%LOCALAPPDATA%\Whisper Windows\Models` |
| Temporary audio and recovery files | `%LOCALAPPDATA%\Whisper Windows\Temp` |

Copy your notes folder separately. **Settings → App & updates → Settings backup → Back up…** saves shortcuts, spellings, and appearance, text, language and transcript preferences to a readable JSON file. Keep it private. It excludes presets, speaker settings, the summary choice, notes, snippets, models, devices and folder choices.

## Uninstall and reinstall

1. Stop recording, save any unsaved dictations and back up what you need.
2. Select **Settings → App & updates → Uninstall…** and choose **Continue**. Alternatively, quit from the tray and use **Windows Settings → Apps → Installed apps → Whisper Windows → Uninstall**.
3. **Leave all three boxes unchecked** to keep meeting notes, memos, transcripts, saved dictations and unfinished recordings with their recovery files. Review the list and choose **Uninstall**. Selecting a category and confirming deletion permanently removes its listed files.

Removal clears the app, its shortcuts, startup entry, settings (including snippets), app logs and verified model downloads. If a file is locked, close the app using it and retry. If Setup finds an unfamiliar file during reinstall, inspect it and move it outside the program folder before retrying.

## Managed deployment

Install the Visual C++ x64 runtime first. Run the verified installer under the intended user's account. Silent setup skips launching the app and creating a new Desktop shortcut.

```powershell
$setup = Start-Process -FilePath .\Whisper-Windows-Setup.exe -ArgumentList '/S' -WindowStyle Hidden -Wait -PassThru
$setup.ExitCode
```

Check for exit code `0` and review `%LOCALAPPDATA%\Whisper Windows\setup.log` for warnings. For unattended removal, use the installed app's registered `QuietUninstallString`. It keeps the same three personal file groups by default. Both removal paths require Windows PowerShell. If your organization's [script policy](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies?view=powershell-5.1) blocks removal, contact IT.
