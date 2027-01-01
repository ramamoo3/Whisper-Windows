#Requires -Version 7
# -Signer names a script that signs the files passed to its -Path parameter.
# Releases use scripts/Sign-Files.ps1. Without it, the build is unsigned.
param([switch]$Verify, [switch]$KeepIntermediates, [string]$Signer)
$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'artifacts'))
$publish = Join-Path $artifactRoot 'publish'
$setupOutput = Join-Path $artifactRoot 'setup'
$package = Join-Path $artifactRoot 'WhisperWindows.zip'
$installer = Join-Path $artifactRoot 'Whisper-Windows-Setup.exe'
$appProject = Join-Path $repoRoot 'src\WhisperWindows\WhisperWindows.csproj'
$setupProject = Join-Path $repoRoot 'src\Setup\Setup.csproj'

$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnetCommand) {
    throw 'Install the .NET 10 SDK and make sure dotnet is available on PATH.'
}

function Reset-GeneratedDirectory([string]$Path, [switch]$RemoveOnly) {
    $fullPath = [IO.Path]::GetFullPath($Path)
    $safePrefix = $artifactRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (!$fullPath.StartsWith($safePrefix, [StringComparison]::OrdinalIgnoreCase) -or
        $fullPath -notin @($publish,$setupOutput) -or
        ((Get-Item -LiteralPath $artifactRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to clear a path outside artifacts: $fullPath"
    }

    if (Test-Path -LiteralPath $fullPath) {
        $attributes = [IO.File]::GetAttributes($fullPath)
        if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
            (Get-ChildItem -LiteralPath $fullPath -Force -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
            throw "Refusing to clear a reparse point: $fullPath"
        }
        Remove-Item -LiteralPath $fullPath -Recurse -Force
    }
    if (!$RemoveOnly) { New-Item -ItemType Directory -Path $fullPath -Force | Out-Null }
}

# Each file is packed into the next one, so it must be signed before that
# happens. Signing a file later would break the checksum of its container.
function Add-Signature([string[]]$Files) {
    if (!$Signer) { return }
    & $Signer -Path $Files
    foreach ($file in $Files) {
        $signature = Get-AuthenticodeSignature -LiteralPath $file
        if ($null -eq $signature.SignerCertificate -or $signature.Status -in @('NotSigned','HashMismatch')) {
            throw "The file was not signed correctly: $file ($($signature.Status))"
        }
    }
}

if ($Signer) { $Signer = (Resolve-Path -LiteralPath $Signer).Path }
New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null
Reset-GeneratedDirectory $publish
Reset-GeneratedDirectory $setupOutput
if (Test-Path -LiteralPath $package) {
    $oldPackage=Get-Item -LiteralPath $package -Force
    if ($oldPackage.PSIsContainer -or ($oldPackage.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Refusing to replace an unexpected package path.'
    }
    Remove-Item -LiteralPath $package -Force
}

try {
& dotnet publish $appProject -c Release -r win-x64 --self-contained true -o $publish
if ($LASTEXITCODE -ne 0) { throw 'The app did not compile.' }

Copy-Item -LiteralPath (Join-Path $repoRoot 'src\WhisperWindows\README.md') -Destination $publish -Force

$runtimes = (Resolve-Path -LiteralPath (Join-Path $publish 'runtimes')).Path
foreach ($relative in @('win-arm64', 'win-x86', 'vulkan\linux-x64')) {
    $candidate = Join-Path $runtimes $relative
    if (Test-Path -LiteralPath $candidate) {
        $resolved = (Resolve-Path -LiteralPath $candidate).Path
        if (!$resolved.StartsWith($runtimes.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw "Unexpected runtime directory: $resolved"
        }
        if (([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Unexpected runtime link: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

Add-Signature @((Join-Path $publish 'WhisperWindows.exe'), (Join-Path $publish 'WhisperWindows.dll'), (Join-Path $publish 'tinyasr.dll'))

# Embed only the published payload paths. The uninstaller never recursively
# deletes an installation or a user-selected notes folder.
$uninstallName = 'Uninstall-WhisperWindows.ps1'
$template = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot $uninstallName)
$files = @(Get-ChildItem -LiteralPath $publish -File -Recurse -Force | ForEach-Object {
    $relative = $_.FullName.Substring($publish.Length + 1)
    if ($relative -match "['\r\n]") { throw "Invalid payload path: $relative" }
    $relative
})
$fileList = $files -join [Environment]::NewLine
$script = [regex]::Replace($template, '(?m)^__WHISPER_PACKAGE_FILES__\r?$', { param($m) $fileList })
# The first packages with a loose llama.cpp runtime could be removed with a
# pre-runtime file list. Identify those files independently, by path and content.
foreach ($required in 'WhisperWindows.exe','tinyasr.dll','LICENSE','llama\llama-server.exe','llama\llama-server-impl.dll','llama\mtmd.dll') {
    if ($files -notcontains $required) { throw "Missing required package file: $required" }
}
$runtimeList = foreach ($relative in $files) {
    if ($relative -eq 'LICENSE' -or $relative -match '^llama\\[^\\]+$') {
        $hash = (Get-FileHash -LiteralPath (Join-Path $publish $relative) -Algorithm SHA256).Hash
        "$hash $relative"
    }
}
$script = $script.Replace('__WHISPER_RUNTIME_HASHES__', ($runtimeList -join [Environment]::NewLine))
$uninstall = Join-Path $publish $uninstallName
# The registered command uses Windows PowerShell 5.1, which needs a BOM for UTF-8.
Set-Content -LiteralPath $uninstall -Value $script -Encoding utf8BOM
Copy-Item -LiteralPath $uninstall -Destination (Join-Path $artifactRoot $uninstallName) -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($publish, $package, [IO.Compression.CompressionLevel]::SmallestSize, $false)
if (!(Test-Path -LiteralPath $package)) { throw 'The app package was not created.' }

$digest = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
& dotnet publish $setupProject -p:PackageSha256=$digest -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=None `
    -o $setupOutput
if ($LASTEXITCODE -ne 0) { throw 'Setup did not compile.' }

$builtSetup = Join-Path $setupOutput 'WhisperWindowsSetup.exe'
if (!(Test-Path -LiteralPath $builtSetup)) { throw 'The setup executable was not created.' }
Add-Signature $builtSetup
& (Join-Path $PSScriptRoot 'Build-Launcher.ps1') -Output $setupOutput -Package $package -Installer $installer
Add-Signature $installer

if ($Verify) {
    $version=(Get-Item -LiteralPath $installer).VersionInfo.ProductVersion
    $appVersion=(Get-Item -LiteralPath (Join-Path $publish 'WhisperWindows.exe')).VersionInfo.ProductVersion -split '\+'
    if ($appVersion[0] -ne $version -or
        ($env:GITHUB_REF_TYPE -eq 'tag' -and "v$version" -ne $env:GITHUB_REF_NAME)) {
        throw 'The release tag, installer and application versions must match.'
    }
    & (Join-Path $repoRoot 'tests/Payload.Tests.ps1')
    $uninstallTest=Join-Path $repoRoot 'tests/Uninstall.Tests.ps1'
    & $uninstallTest
    & powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File $uninstallTest
    if ($LASTEXITCODE -ne 0) { throw 'Windows PowerShell uninstall tests failed.' }
}
$hash=(Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash
Set-Content -LiteralPath (Join-Path $artifactRoot 'SHA256SUMS.txt') -Value "$hash  Whisper-Windows-Setup.exe" -Encoding ASCII
Write-Host "Created $installer"
} finally {
    # Keep the installer and checksum. Never sweep the rest of artifacts,
    # which can also contain manually saved previews and recordings.
    if (!$KeepIntermediates) {
        Reset-GeneratedDirectory $publish -RemoveOnly
        Reset-GeneratedDirectory $setupOutput -RemoveOnly
        if (Test-Path -LiteralPath $package -PathType Leaf) { Remove-Item -LiteralPath $package -Force }
    }
}
