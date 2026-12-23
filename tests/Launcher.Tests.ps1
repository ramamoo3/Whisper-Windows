# Desktop smoke test. Open setup twice, then close without installing.
$ErrorActionPreference='Stop'
$exe=(Resolve-Path "$PSScriptRoot\..\artifacts\Whisper-Windows-Setup.exe").Path
if (Get-Process -Name Whisper-Windows-Setup,WhisperWindowsSetup -ErrorAction SilentlyContinue) {throw 'Close setup first.'}
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class SetupProbe {
    [DllImport("user32")] public static extern bool PostMessage(IntPtr window,uint msg,IntPtr w,IntPtr l);
}
"@
foreach ($run in 1,2) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $first=Start-Process -FilePath $exe -PassThru
    $returned=$timer.ElapsedMilliseconds
    do {
        $first.Refresh()
        if ($first.HasExited -or $timer.Elapsed.TotalSeconds -gt 20) {throw 'No splash'}
    } until ($first.MainWindowTitle -eq 'Preparing Whisper Windows Setup')
    $visible=$timer.ElapsedMilliseconds
    "Start-Process returned at $returned ms, startup window detected at $visible ms, process age $([int]([DateTime]::Now-$first.StartTime).TotalMilliseconds) ms"
    $duplicate=Start-Process -FilePath $exe -PassThru
    do {
        Start-Sleep -Milliseconds 15
        $child=Get-Process -Name WhisperWindowsSetup -ErrorAction SilentlyContinue
        $first.Refresh()
        if ($first.HasExited -or $timer.Elapsed.TotalSeconds -gt 60) {throw 'No setup dialog'}
    } until ($child.MainWindowTitle -eq 'Whisper Windows Setup' -and $first.MainWindowHandle -eq [IntPtr]::Zero)
    $ready=$timer.ElapsedMilliseconds
    if (!$duplicate.WaitForExit(5000) -or $duplicate.ExitCode -ne 0) {throw 'Duplicate setup'}
    $tempLong=(Get-Item -LiteralPath $env:TEMP).FullName.TrimEnd('\')
    if ($child.Count -ne 1 -or !$child.Path.StartsWith("$tempLong\WhisperSetup-",[StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected child'}
    $hostFolder=Split-Path $child.Path
    if (![SetupProbe]::PostMessage($child.MainWindowHandle,16,0,0)) {throw 'Could not dismiss setup'}
    if (!$first.WaitForExit(10000) -or $first.ExitCode -ne 0 -or (Test-Path -LiteralPath $hostFolder)) {throw 'Cleanup failed'}
    "PASS run $run - visible $visible ms, setup $ready ms, duplicate blocked, temporary host removed"
}
