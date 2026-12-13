# Uses synthetic files only. No real application, profile, shell shortcuts or registry access.
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $repo 'scripts\Uninstall-WhisperWindows.ps1')
$base = Join-Path $repo '.local-build'
Assert-WhisperPath $base
$root = Join-Path $base ('uninstall-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
function Assert-FileState([string]$File,[bool]$Expected) {
    if ([IO.File]::Exists($File) -ne $Expected) { throw "Incorrect file state: $File" }
}
try {
    for ($mask=0; $mask -lt 8; $mask++) {
        $install=Join-Path $root "case$mask\App"
        $data=Join-Path $root "case$mask\Data"
        $shared=Join-Path $root "case$mask\My [shared] notes"
        $exe=Join-Path $install 'WhisperWindows.exe'
        $dll=Join-Path $install 'runtime\test.dll'
        $settings=Join-Path $data 'settings.json'
        $tokens=Join-Path $data 'Models\ggml-base.en.bin'
        $voice=Join-Path $data 'Models\wespeaker_en_voxceleb_resnet34.onnx'
        $fast=Join-Path $data 'Models\3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx'
        $seg=Join-Path $data 'Models\pyannote-segmentation-3.0.onnx'
        $partial=Join-Path $data 'Models\ggml-tiny.en.bin.download'
        $mic=Join-Path $data ('Temp\'+[guid]::NewGuid().ToString()+'.pcm')
        $updater=Join-Path $data ('Temp\WhisperUpdate-'+[guid]::NewGuid().ToString('N')+'.exe')
        $meeting=Join-Path $shared ('Whisper Meeting 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        $dictation=Join-Path $data ('Notes\Whisper Dictation 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        $others=@((Join-Path $install 'user.txt'),(Join-Path $shared 'Whisper Meeting personal.md'),
            (Join-Path $shared 'recording.wav'),(Join-Path $data 'Temp\personal.pcm'),(Join-Path $data 'Models\other.bin'))
        foreach ($file in (@($exe,$dll,$settings,$tokens,$voice,$fast,$seg,$partial,$mic,$updater,$meeting,$dictation)+$others)) {
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
            [IO.File]::WriteAllText($file,'fixture')
        }
        $store=if ($mask -band 1) { 'LocalSummaries' } else { 'LocalOllama' }
        $tag=if ($mask -band 1) { "llama.cpp $([char]183) Qwen 3.5 2B" } else { 'qwen3.5:4b' }
        $private = Join-Path $data ($store+'\'+[guid]::NewGuid().ToString('N'))
        $custom = Join-Path $shared 'Whisper Windows Models'
        if ($mask -band 2) {
            $parent=if($mask -band 4){$custom}else{Join-Path $data 'Models'}
            $private=Join-Path $parent ('LocalSummaries\'+[guid]::NewGuid().ToString('N'))
            $tag=if($mask -eq 7){"llama.cpp $([char]183) Qwen3 4B Instruct 2507"}else{"llama.cpp $([char]183) LFM3 1.7B"}
        }
        $unverified = Join-Path $custom 'ggml-base.en.bin'
        [void][IO.Directory]::CreateDirectory($custom)
        [IO.File]::WriteAllText($unverified,'personal')
        [void][IO.Directory]::CreateDirectory((Join-Path $private 'blobs'))
        $blob = Join-Path $private 'blobs\test'
        $receipt = Join-Path $private 'whisper-owned.json'
        [IO.File]::WriteAllText($blob,'abc')
        $blobHash=(Get-FileHash -LiteralPath $blob -Algorithm SHA256).Hash
        [IO.File]::WriteAllText($receipt,(@{Tag=$tag;Files=@(@{File='blobs\test';Size=3;Modified=[IO.File]::GetLastWriteTimeUtc($blob).Ticks;Sha256=$blobHash})}|ConvertTo-Json -Depth 4))
        [IO.File]::WriteAllText($settings,(@{Folder=$shared;ModelFolder=$custom}|ConvertTo-Json))
        $package=@(Get-WhisperPackagePaths $install "WhisperWindows.exe`nruntime\test.dll")
        $plan=Get-WhisperDataPlan $data
        if ($plan.Meeting.Count -ne 1 -or $plan.Dictation.Count -ne 1 -or $plan.Audio.Count -ne 1) { throw 'Incorrect personal file count' }
        $selection=@()
        if ($mask -band 1) { $selection+='Meeting' }
        if ($mask -band 2) { $selection+='Dictation' }
        if ($mask -band 4) { $selection+='Audio' }
        Remove-WhisperContent $plan $selection $package $install $data
        foreach ($file in $exe,$dll,$settings,$tokens,$voice,$fast,$seg,$partial,$updater) { Assert-FileState $file $false }
        Assert-FileState $unverified $true
        Assert-FileState $blob $false
        Assert-FileState $receipt $false
        foreach ($file in $others) { Assert-FileState $file $true }
        Assert-FileState $meeting (!($mask -band 1))
        Assert-FileState $dictation (!($mask -band 2))
        Assert-FileState $mic (!($mask -band 4))
        "PASS file choices $mask"
    }
    foreach ($invalid in '..\escape','C:\escape','abc\..\outside','file:stream') {
        $blocked=$false
        try { Get-WhisperPackagePaths $root $invalid } catch { $blocked=$true }
        if (!$blocked) { throw "Unsafe path allowed: $invalid" }
    }
    'PASS unsafe package paths rejected'
    $packaged = Join-Path $repo 'artifacts\publish\Uninstall-WhisperWindows.ps1'
    if (Test-Path -LiteralPath $packaged) {
        . $packaged
        $publish=Split-Path -LiteralPath $packaged
        $actual=@(Get-WhisperPackagePaths $publish $packageList)
        $expected=@(Get-ChildItem -LiteralPath $publish -File -Recurse)
        if ($actual.Count+1 -ne $expected.Count -or $actual -notcontains (Join-Path $publish 'WhisperWindows.exe')) { throw 'Package list mismatch' }
        "PASS $($actual.Count) packaged files verified"
        $copy=Join-Path $root 'Full payload'
        $appdata=Join-Path $root 'Dummy profile'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $repo 'artifacts\WhisperWindows.zip'),$copy)
        $scriptCopy=Join-Path $copy 'Uninstall-WhisperWindows.ps1'
        $payloadFiles=@(Get-WhisperPackagePaths $copy $packageList)
        Remove-WhisperContent (Get-WhisperDataPlan $appdata) @() $payloadFiles $copy $appdata
        Remove-WhisperFiles @($scriptCopy)
        Remove-WhisperEmptyDirectory $copy
        if ([IO.Directory]::Exists($copy)) { throw 'Full uninstall left a package folder' }
        'PASS full extracted payload uninstalled without remnants'
    }
} finally {
    $resolved=(Resolve-Path -LiteralPath $root).Path
    if ($resolved -ne $root -or !$resolved.StartsWith($base+'\uninstall-')) { throw 'Unexpected fixture path' }
    Assert-WhisperPath $resolved
    if (Get-ChildItem -LiteralPath $resolved -Recurse -Force -Attributes ReparsePoint) { throw 'Unexpected link in fixture' }
    Remove-Item -LiteralPath $resolved -Force -Recurse
}
