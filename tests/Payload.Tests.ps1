# Validate the real launcher resource without installing or starting the app.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$zip="$root\artifacts\WhisperWindows.zip"
$hash=(Get-FileHash -LiteralPath $zip).Hash
$code=Get-Content -Raw "$root\src\Setup\Payload.cs"
$code=$code.Replace('namespace WhisperWindows.Setup;',('[assembly: AssemblyMetadata("PackageSha256","'+$hash+'")]'+"`nnamespace WhisperWindows.Setup;"))
$code=$code.Replace('internal static','public static')
Add-Type -TypeDefinition ("using System; using System.IO; using System.Linq;`n"+$code) -CompilerOptions '/unsafe'
$target=Join-Path $root ('.local-build\extract-'+[guid]::NewGuid().ToString('N'))
$publish=(Resolve-Path "$root\artifacts\publish").Path
try {
    [WhisperWindows.Setup.Payload]::Extract("$root\artifacts\Whisper-Windows-Setup.exe",$target)
    $files=@(Get-ChildItem $publish -Recurse -File -Force)
    if (@(Get-ChildItem $target -Recurse -File -Force).Count -ne $files.Count) {throw 'Payload count mismatch'}
    foreach ($file in $files) {
        $copy=Join-Path $target $file.FullName.Substring($publish.Length+1)
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {throw "Payload mismatch $copy"}
    }
    "PASS extracted and matched $($files.Count) files"
} finally {
    if ((Test-Path -LiteralPath $target) -and (Resolve-Path -LiteralPath $target).Path -eq $target -and
        !(Get-Item -LiteralPath $target).LinkType) {Remove-Item -LiteralPath $target -Recurse -Force}
}
