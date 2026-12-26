#Requires -Version 7
# Run with PowerShell 7. Only disposable fixtures under the project are changed.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$source = Get-Content -Raw -LiteralPath (Join-Path $repo 'src\Setup\InstallRecovery.cs')
$registration = Get-Content -Raw -LiteralPath (Join-Path $repo 'src\Setup\InstallRegistration.cs')
Add-Type -TypeDefinition ("using System; using System.IO;`n" + $registration + @'

public static class RegistrationTest {
    public static string Startup(string exe) => InstallRegistration.StartupCommand(exe);
    public static string Remove(string script) => InstallRegistration.UninstallCommand(script);
    public static string Hash(string script) => InstallRegistration.UninstallerDigest(script);
}
'@)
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
    $license=Join-Path $folder 'LICENSE'
    [IO.File]::WriteAllText($license,'unrelated')
    Assert-Blocked
    [IO.File]::Copy((Join-Path $repo 'LICENSE'),$license,$true)
    [WhisperWindows.Setup.RecoveryTest]::Check($folder,$payload)
    $runtime=[IO.Directory]::CreateDirectory((Join-Path $folder 'llama')).FullName
    $server=Join-Path $runtime 'llama-server.exe'
    [IO.File]::WriteAllText($server,'modified')
    Assert-Blocked
    [IO.File]::Delete($server)
    $archive=Join-Path $repo '.local-build\llama-b13146.zip'
    if(Test-Path -LiteralPath $archive) {
        $zip=[IO.Compression.ZipFile]::OpenRead($archive)
        try {
            foreach($part in $zip.Entries) {
                if($source.Contains('@"llama\'+$part.Name+'"')) {
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($part,(Join-Path $runtime $part.Name))
                }
            }
        } finally { $zip.Dispose() }
        if([IO.Directory]::GetFiles($runtime).Length -ne 24) { throw 'Missing legacy files' }
        'PASS reconstructed legacy runtime from b13146'
    }
    $extra=Join-Path $runtime 'private.txt'
    [IO.File]::WriteAllText($extra,'keep')
    Assert-Blocked
    [WhisperWindows.Setup.RecoveryTest]::Clean($folder,$payload)
    if(![IO.File]::Exists($extra) -or ![IO.File]::Exists($license)) { throw 'Unsafe legacy cleanup' }
    [IO.File]::Delete($extra)
    [WhisperWindows.Setup.RecoveryTest]::Check($folder,$payload)
    [WhisperWindows.Setup.RecoveryTest]::Clean($folder,$payload)
    if([IO.Directory]::Exists($folder)) { throw 'Legacy files remained' }
    'PASS license and runtime recovery, modified and unrelated file protection'
    [void][IO.Directory]::CreateDirectory($folder)
    $exe=Join-Path $folder 'WhisperWindows.exe'
    $scriptFile=Join-Path $folder 'Uninstall-WhisperWindows.ps1'
    [IO.File]::WriteAllText($exe,'test')
    [IO.File]::WriteAllLines($scriptFile,@("`$packageList = @'","WhisperWindows.exe","'@"))
    $expectedShell=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $expected='"'+$expectedShell+'" -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "'+$scriptFile+'"'
    if ([WhisperWindows.Setup.RegistrationTest]::Startup($exe) -cne ('"'+$exe+'" --background') -or
        [WhisperWindows.Setup.RegistrationTest]::Remove($scriptFile) -cne $expected -or
        [WhisperWindows.Setup.RegistrationTest]::Hash($scriptFile) -cne (Get-FileHash -LiteralPath $scriptFile).Hash) {
        throw 'Uninstall command, SHA-256 or sign-in command mismatch'
    }
    'PASS absolute Windows PowerShell uninstall command, exact script SHA-256 and background launch'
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
