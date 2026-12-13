#Requires -Version 7
# Validate the real launcher resource and verify the built setup host embeds the matching PackageSha256.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$zip="$root\artifacts\WhisperWindows.zip"
$setupExe="$root\artifacts\setup\WhisperWindowsSetup.exe"
$hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
# Verify the actual built Setup single-file executable embeds WhisperWindowsSetup.dll with the matching PackageSha256.
if (!(Test-Path -LiteralPath $setupExe)) { throw "Missing built setup executable: $setupExe" }
$setupBytes=[IO.File]::ReadAllBytes($setupExe)
$hashAscii=[Text.Encoding]::ASCII.GetBytes($hash)
# Locate the .NET single-file bundle header (32-byte bundle signature preceded by 8-byte Int64 header offset).
$sig=[byte[]](0x8b,0x12,0x02,0xb9,0x6a,0x61,0x20,0x38,0x72,0x7b,0x93,0x02,0x14,0xd7,0xa0,0x32,0x13,0xf5,0xb9,0xe6,0xef,0xae,0x33,0x18,0xee,0x3b,0x2d,0xce,0x24,0xb3,0x6a,0xae)
function Find-Bytes([byte[]]$Haystack,[byte[]]$Needle) {
    $start=0
    while ($start -le $Haystack.Length-$Needle.Length) {
        $pos=[Array]::IndexOf($Haystack,$Needle[0],$start,$Haystack.Length-$Needle.Length-$start+1)
        if ($pos -lt 0) { return -1 }
        $match=$true
        for ($j=1; $j -lt $Needle.Length; $j++) {
            if ($Haystack[$pos+$j] -ne $Needle[$j]) { $match=$false; break }
        }
        if ($match) { return $pos }
        $start=$pos+1
    }
    return -1
}
$sigPos=Find-Bytes $setupBytes $sig
if ($sigPos -lt 8) { throw 'Could not locate .NET single-file bundle header in WhisperWindowsSetup.exe' }
$headerOffset=[BitConverter]::ToInt64($setupBytes,$sigPos-8)
$found=$false
$ms=[IO.MemoryStream]::new($setupBytes,$false)
$br=[IO.BinaryReader]::new($ms,[Text.Encoding]::UTF8,$true)
try {
    $ms.Position=$headerOffset
    $major=$br.ReadUInt32(); $minor=$br.ReadUInt32(); $fileCount=$br.ReadInt32()
    [void]$br.ReadString() # bundleId
    if ($major -ge 2) { [void]$br.ReadInt64(); [void]$br.ReadInt64(); [void]$br.ReadInt64(); [void]$br.ReadInt64(); [void]$br.ReadUInt64() }
    for ($i=0; $i -lt $fileCount; $i++) {
        $offset=$br.ReadInt64(); $size=$br.ReadInt64()
        $compressedSize=if ($major -ge 6) { $br.ReadInt64() } else { 0L }
        [void]$br.ReadByte() # fileType
        $relPath=$br.ReadString()
        if ($relPath -ieq 'WhisperWindowsSetup.dll') {
            if ($compressedSize -gt 0) {
                $dllBytes=$null
                foreach ($streamType in [IO.Compression.ZLibStream],[IO.Compression.DeflateStream]) {
                    $compStream=[IO.MemoryStream]::new($setupBytes,[int]$offset,[int]$compressedSize,$false)
                    $decomp=$streamType::new($compStream,[IO.Compression.CompressionMode]::Decompress)
                    $out=[IO.MemoryStream]::new()
                    try { $decomp.CopyTo($out); if ($out.Length -eq $size) { $dllBytes=$out.ToArray(); break } }
                    catch [IO.InvalidDataException] { }
                    finally { $decomp.Dispose(); $compStream.Dispose(); $out.Dispose() }
                }
                if ($null -eq $dllBytes) { throw 'Could not decompress bundled WhisperWindowsSetup.dll' }
            } else {
                $dllBytes=[byte[]]::new($size)
                [Array]::Copy($setupBytes,$offset,$dllBytes,0,$size)
            }
            $found=(Find-Bytes $dllBytes $hashAscii) -ge 0
            break
        }
    }
} finally { $br.Dispose(); $ms.Dispose() }
if (!$found) { throw 'Built WhisperWindowsSetup.exe does not embed the matching PackageSha256 digest' }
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
    "PASS extracted and matched $($files.Count) files (verified embedded PackageSha256)"
} finally {
    if ((Test-Path -LiteralPath $target) -and (Resolve-Path -LiteralPath $target).Path -eq $target -and
        !(Get-Item -LiteralPath $target).LinkType) {Remove-Item -LiteralPath $target -Recurse -Force}
}
