#Requires -Version 7
# Run with PowerShell 7. Only disposable fixtures under the project are changed.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$source = Get-Content -Raw -LiteralPath (Join-Path $repo 'src\Setup\InstallRecovery.cs')
Add-Type -TypeDefinition ("using System; using System.IO;`n" + $source + @'

public static class RecoveryTest {
    public static void Check(string folder, string payload) => InstallRecovery.Validate(folder, payload);
    public static void VerifyUpgrade(string folder) => InstallRecovery.CheckUpgrade(folder);
    public static void RemoveUpgrade(string folder) => InstallRecovery.CleanUpgrade(folder);
    public static void Clean(string folder, string payload) => InstallRecovery.Clean(folder, payload);
    public static bool IsLegacy(string relative) => InstallRecovery.IsLegacyAppFile(relative);
}
'@)
$root = Join-Path $repo ('.local-build\recovery-' + [guid]::NewGuid().ToString('N'))
$folder = Join-Path $root 'App'
$payload = Join-Path $root 'Payload'
$name = 'mscordaccore_amd64_amd64_10.0.1526.53008.dll'
$file = Join-Path $folder $name
function Assert-Blocked {
    try { [WhisperWindows.Setup.RecoveryTest]::Check($folder,$payload) }
    catch [IO.IOException] { return }
    throw 'Unexpected file accepted'
}
try {
    [void][IO.Directory]::CreateDirectory($folder)
    [void][IO.Directory]::CreateDirectory($payload)
    [WhisperWindows.Setup.RecoveryTest]::Check($folder,$payload)
    [IO.File]::WriteAllText($file,'modified')
    Assert-Blocked
    [IO.File]::WriteAllText((Join-Path $payload $name),'modified')
    [WhisperWindows.Setup.RecoveryTest]::Check($folder,$payload)
    $note = Join-Path $folder 'private.md'
    [IO.File]::WriteAllText($note,'keep')
    Assert-Blocked
    [WhisperWindows.Setup.RecoveryTest]::Clean($folder,$payload)
    if (![IO.File]::Exists($note) -or ![IO.File]::Exists($file)) { throw 'Unsafe cleanup' }
    [IO.File]::Delete($note)
    $original = Join-Path $repo ".local-build\official-v062\$name.recovered"
    if ([IO.File]::Exists($original)) {
        [IO.File]::Copy($original,$file,$true)
        [WhisperWindows.Setup.RecoveryTest]::Check($folder,$payload)
        'PASS original v0.62 runtime remnant'
    }
    [WhisperWindows.Setup.RecoveryTest]::Clean($folder,$payload)
    if ([IO.Directory]::Exists($folder)) { throw 'Remnant still present' }
    [void][IO.Directory]::CreateDirectory($folder)
    $exe=Join-Path $folder 'WhisperWindows.exe'
    $scriptFile=Join-Path $folder 'Uninstall-WhisperWindows.ps1'
    [IO.File]::WriteAllText($exe,'test')
    [IO.File]::WriteAllLines($scriptFile,@("`$packageList = @'","WhisperWindows.exe","'@"))
    [IO.File]::WriteAllText($note,'keep')
    [WhisperWindows.Setup.RecoveryTest]::RemoveUpgrade($folder)
    if(![IO.File]::Exists($note) -or ![IO.File]::Exists($exe)){throw 'Unexpected file lost during upgrade'}
    [IO.File]::Delete($note)
    [WhisperWindows.Setup.RecoveryTest]::VerifyUpgrade($folder)
    [WhisperWindows.Setup.RecoveryTest]::RemoveUpgrade($folder)
    if([IO.Directory]::Exists($folder)){throw 'Verified package remained'}
    'PASS upgrade protects extra files and cleans known package'
    if (![WhisperWindows.Setup.RecoveryTest]::IsLegacy('createdump.exe') -or
        ![WhisperWindows.Setup.RecoveryTest]::IsLegacy('cs\PresentationCore.resources.dll') -or
        ![WhisperWindows.Setup.RecoveryTest]::IsLegacy('pt-BR\System.Windows.Forms.resources.dll') -or
        [WhisperWindows.Setup.RecoveryTest]::IsLegacy('notes.txt') -or
        [WhisperWindows.Setup.RecoveryTest]::IsLegacy('extra\unknown.dll')) { throw 'Legacy app file check failed' }
    'PASS legacy v0.5.5 allowlist covers createdump and satellite resources'
    'PASS empty folder, changed DLL, matching DLL, unrelated file and cleanup'
} finally {
    foreach ($path in $file,$note,(Join-Path $payload $name)) { if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) } }
    foreach ($path in $folder,$payload,$root) { if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path,$false) } }
}
