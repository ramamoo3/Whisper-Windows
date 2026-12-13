param([string]$Output,[string]$Package,[string]$Installer)
$ErrorActionPreference='Stop'
$src = Join-Path $PSScriptRoot '..\src'
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Install the Visual Studio C++ x64 build tools.' }
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install the Visual Studio C++ x64 build tools.' }
$tools = Get-Content -Raw (Join-Path $vs 'VC\Auxiliary\Build\Microsoft.VCToolsVersion.default.txt')
$vc = Join-Path $vs ('VC\Tools\MSVC\'+$tools.Trim())
$kits = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
$sdk = Get-ChildItem (Join-Path $kits 'Include') -Directory | Where-Object {
    $_.Name -match '^10\.' -and (Test-Path "$kits\bin\$($_.Name)\x64\rc.exe") -and (Test-Path "$($_.FullName)\um\Windows.h")
} | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty Name
if (!$sdk) { throw 'Install the Windows SDK.' }
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo("$Output\WhisperWindowsSetup.exe")
$numbers = @($version.FileMajorPart,$version.FileMinorPart,$version.FileBuildPart,$version.FilePrivatePart) -join ','
$productVersion = ($version.ProductVersion -split '\+')[0]
@("#define APP_NUMBERS $numbers",('#define APP_VERSION "' + $productVersion + '"')) | Set-Content "$Output\version.h" -Encoding ASCII

$oldInclude=$env:INCLUDE
$oldLib=$env:LIB
$oldPath=$env:PATH
Push-Location $Output
try {
    $env:INCLUDE="$vc\include;$kits\Include\$sdk\um;$kits\Include\$sdk\shared;$kits\Include\$sdk\ucrt"
    $env:LIB="$vc\lib\x64;$kits\Lib\$sdk\um\x64;$kits\Lib\$sdk\ucrt\x64"
    $env:PATH="$vc\bin\Hostx64\x64;$kits\bin\$sdk\x64;$oldPath"
    & rc.exe /nologo /i . /i (Split-Path $Package) /i "$src\WhisperWindows\Assets" /fo Launcher.res "$src\Setup\Launcher.rc"
    if ($LASTEXITCODE) { throw 'Setup resources did not compile.' }
    & cl.exe /nologo /std:c++17 /O1 /MT /W4 /EHsc /DUNICODE /D_UNICODE "$src\Setup\Launcher.cpp" Launcher.res user32.lib comctl32.lib ole32.lib /link /SUBSYSTEM:WINDOWS /MANIFEST:EMBED "/MANIFESTINPUT:$src\WhisperWindows\app.manifest" "/MANIFESTDEPENDENCY:type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'" "/OUT:$Installer"
    if ($LASTEXITCODE) { throw 'The native setup launcher did not compile.' }
} finally {
    Pop-Location
    $env:INCLUDE=$oldInclude
    $env:LIB=$oldLib
    $env:PATH=$oldPath
}
