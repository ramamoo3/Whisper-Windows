param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?\z')]
    [string]$Version,
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Fa-f]{64}\z')]
    [string]$Sha256,
    [ValidatePattern('^(?:v?\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)?\z')]
    [string]$Tag,
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Tag)) { $Tag = "v$Version" }
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path (Split-Path $PSScriptRoot) 'artifacts\winget'
}
$OutputDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
$Sha256Upper = $Sha256.ToUpperInvariant()
$InstallerUrl = "https://github.com/ramamoo3/Whisper-Windows/releases/download/$Tag/Whisper-Windows-Setup.exe"
$Id = 'ramamoo3.WhisperWindows'

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$utf8NoBom = [Text.UTF8Encoding]::new($false)

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.6.0.schema.json

PackageIdentifier: $Id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.6.0
"@

$installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.6.0.schema.json

PackageIdentifier: $Id
PackageVersion: $Version
InstallerType: exe
Scope: user
InstallerSwitches:
  Silent: /S
  SilentWithProgress: /S
Dependencies:
  PackageDependencies:
    - PackageIdentifier: Microsoft.VCRedist.2015+.x64
Installers:
  - Architecture: x64
    InstallerUrl: $InstallerUrl
    InstallerSha256: $Sha256Upper
ManifestType: installer
ManifestVersion: 1.6.0
"@

$localeYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.6.0.schema.json

PackageIdentifier: $Id
PackageVersion: $Version
PackageLocale: en-US
Publisher: Whisper Windows
PublisherUrl: https://github.com/ramamoo3/Whisper-Windows
PublisherSupportUrl: https://github.com/ramamoo3/Whisper-Windows/issues
PackageName: Whisper Windows
PackageUrl: https://github.com/ramamoo3/Whisper-Windows
License: Apache-2.0
LicenseUrl: https://github.com/ramamoo3/Whisper-Windows/blob/main/LICENSE
ShortDescription: Offline Windows speech dictation, meeting transcription, speaker labels, and local AI summaries.
Tags:
  - dictation
  - speech-to-text
  - transcription
  - whisper
  - llama-cpp
ReleaseNotesUrl: https://github.com/ramamoo3/Whisper-Windows/releases/tag/$Tag
ManifestType: defaultLocale
ManifestVersion: 1.6.0
"@

[IO.File]::WriteAllText((Join-Path $OutputDir "$Id.yaml"), $versionYaml, $utf8NoBom)
[IO.File]::WriteAllText((Join-Path $OutputDir "$Id.installer.yaml"), $installerYaml, $utf8NoBom)
[IO.File]::WriteAllText((Join-Path $OutputDir "$Id.locale.en-US.yaml"), $localeYaml, $utf8NoBom)
Write-Host "Generated WinGet 1.6.0 manifests in $OutputDir"
