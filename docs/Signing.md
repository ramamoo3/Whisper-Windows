# Sign the installer

Releases can be signed with [Azure Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/overview). Windows then shows a verified publisher name instead of "Unknown publisher". Until the steps below are finished, builds work as before and the installer stays unsigned.

**Signing does not remove the Edge and SmartScreen prompts on day one.** Microsoft says a newly signed app can still show a warning until it has built up a reputation, which [can take several weeks and hundreds of clean installs](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation). Signing every release with the same identity lets that reputation carry over to later versions. An unsigned installer starts again from zero each time. Only a Microsoft Store install avoids the prompts from the start.

## Before you start

- **Individuals** must be in the United States or Canada. **Organizations** can also be in the countries on [Microsoft's list](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart#prerequisites).
- You need a paid Azure subscription. Free, trial and sponsored subscriptions don't work. The service starts at $9.99 a month.
- The publisher name is the verified legal name of the person or organization. It can't be customized. For a person, the city, state and country are also visible in the certificate.
- For a person, the Azure billing account type must be **Individual**, and its name and address must match a government ID.

## 1. Create the signing account

In the [Azure portal](https://portal.azure.com/):

1. Open **Subscriptions**, choose the subscription, then **Resource providers**. Register **Microsoft.CodeSigning**.
2. Search for **Artifact Signing Accounts** and create one on the **Basic** tier. Note its name, region and **Account URI**.
3. On the account, open **Access control (IAM)** and give yourself the **Artifact Signing Identity Verifier** role.
4. Open **Identity validations**, choose **Individual** or **Organization**, then **New identity → Public**. Follow the emailed steps. Microsoft quotes 1 to 30 business days for organizations.
5. When the status is **Completed**, open **Certificate profiles** and create a **Public Trust** profile with that identity. Note its name.

## 2. Let this repository sign

No password or key is stored. Azure accepts a short-lived sign-in from this repository's release workflow.

1. In the Azure portal, open **Microsoft Entra ID → App registrations → New registration**. Any name works. Note the **Application (client) ID** and **Directory (tenant) ID**.
2. In the new app, open **Certificates & secrets → Federated credentials → Add credential** and choose **Other issuer**. The ready-made GitHub option may fill in an older subject format that does not match this repository.

   | Field | Value |
   | --- | --- |
   | Issuer | `https://token.actions.githubusercontent.com` |
   | Subject identifier | `repo:ramamoo3@70613008/Whisper-Windows@1466825429:environment:signing` |
   | Audience | `api://AzureADTokenExchange` |

3. Return to the signing account's **Access control (IAM)** and give that app the **Artifact Signing Certificate Profile Signer** role.

## 3. Connect GitHub

The repository owner should create an environment named `signing` under **Settings → Environments** and limit it to the `main` branch and `v*` tags. Then add these under **Settings → Secrets and variables → Actions → Variables**. They are names, not secrets.

| Variable | Value |
| --- | --- |
| `AZURE_CLIENT_ID` | Application (client) ID |
| `AZURE_TENANT_ID` | Directory (tenant) ID |
| `SIGNING_ENDPOINT` | Account URI, such as `https://eus.codesigning.azure.net` |
| `SIGNING_PROFILE` | Certificate profile name |
| `SIGNING_ACCOUNT` | Signing account name. Add this last, because it turns signing on. |

## 4. Try it, then release

1. Open **Actions → Windows build and release → Run workflow** on `main`. This builds a signed installer without publishing it.
2. Download the installer from that run. Right-click it, open **Properties → Digital Signatures** and check the name.
3. Change the text that calls the installer unsigned in [README](../README.md), [SECURITY](../SECURITY.md), [INSTALLATION](INSTALLATION.md) and the new release notes.
4. Publish the next version as usual.

Once signing is on, a release stops if any file can't be signed. It never falls back to an unsigned installer.

## What gets signed

[Build-Setup.ps1](../scripts/Build-Setup.ps1) signs `WhisperWindows.exe`, `WhisperWindows.dll`, `tinyasr.dll`, the inner `WhisperWindowsSetup.exe` and the final `Whisper-Windows-Setup.exe`, each before it is packed into the next, and then writes `SHA256SUMS.txt`. [Sign-Files.ps1](../scripts/Sign-Files.ps1) does the signing and adds a timestamp, because each certificate lasts only three days.

Third-party files keep whatever signature their authors gave them.
