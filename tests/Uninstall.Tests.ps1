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
    $current=Join-Path $root 'installed.ps1'
    $other=Join-Path $root 'standalone.ps1'
    [IO.File]::WriteAllText($current,'current')
    [IO.File]::WriteAllText($other,'stale')
    try { Assert-WhisperUninstaller $current $other; throw 'Accepted stale script' }
    catch { if($_.Exception.Message -notlike 'This script differs*'){ throw } }
    [IO.File]::Copy($current,$other,$true)
    Assert-WhisperUninstaller $current $other
    try { Assert-WhisperUninstaller (Join-Path $root 'missing.ps1') $other; throw 'Accepted missing installed script' }
    catch { if($_.Exception.Message -notlike 'The installed uninstaller is missing*'){ throw } }
    'PASS mismatched standalone script blocked'

    $install=Join-Path $root 'Retry\App'
    $data=Join-Path $root 'Retry\Data'
    $license=Join-Path $install 'LICENSE'
    $server=Join-Path $install 'llama\llama-server.exe'
    $extra=Join-Path $install 'llama\personal.dll'
    $scriptFile=Join-Path $install 'Uninstall-WhisperWindows.ps1'
    $locked=Join-Path $install 'runtime\locked.dll'
    $oldDir=Join-Path $install 'old\empty'
    [void][IO.Directory]::CreateDirectory($oldDir)
    foreach ($path in $license,$server,$extra,$scriptFile,$locked) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path,'original')
    }
    $hash=(Get-FileHash -LiteralPath $license -Algorithm SHA256).Hash
    $runtime=@("$hash LICENSE","$hash llama\llama-server.exe") -join [Environment]::NewLine
    $oldList=@('WhisperWindows.exe','runtime\locked.dll','old\empty\gone.dll') -join [Environment]::NewLine
    $repair=Get-WhisperInstallPlan $install $oldList $runtime
    if ($repair.Files.Count -ne 3 -or $repair.Files -notcontains $server -or $repair.Files -notcontains $license) { throw 'Incomplete list not repaired' }
    [IO.File]::WriteAllText($server,'changed')
    $newList=$oldList+[Environment]::NewLine+'llama\llama-server.exe'
    $repair=Get-WhisperInstallPlan $install $newList $runtime
    if ($repair.Files -contains $server) { throw 'Modified runtime included' }
    $handle=[IO.File]::Open($locked,'Open','Read','None')
    try {
        $failed=$false
        try { Remove-WhisperContent (Get-WhisperDataPlan $data) @() $repair.Files $install $data $repair.Paths }
        catch { $failed=$true }
        if (!$failed) { throw 'Locked package reported success' }
        Assert-FileState $scriptFile $true
    } finally { $handle.Dispose() }
    $repair=Get-WhisperInstallPlan $install $newList $runtime
    Remove-WhisperContent (Get-WhisperDataPlan $data) @() $repair.Files $install $data $repair.Paths
    foreach ($path in $locked,$license) { Assert-FileState $path $false }
    foreach ($path in $server,$extra,$scriptFile) { Assert-FileState $path $true }
    if ([IO.Directory]::Exists($oldDir)) { throw 'Retry left an empty package directory' }
    'PASS incomplete list, locked file retry, modified runtime and unrelated DLL protection'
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
        $meta=$mic+'.meta.json'
        $generated=@('settings.lastgood.json','settings.json.corrupt.bak','logs\app.log','logs\app.log.old',
            ('settings.lastgood.json.'+[guid]::NewGuid().ToString('N')+'.tmp'),'Models\ggml-base.en.bin.part','Models\silero_vad.onnx.part') |
            ForEach-Object { Join-Path $data $_ }
        $updater=Join-Path $data ('Temp\WhisperUpdate-'+[guid]::NewGuid().ToString('N')+'.exe')
        $meeting=Join-Path $shared ('Whisper Meeting 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        $dictation=Join-Path $data ('Notes\Whisper Dictation 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        $others=@((Join-Path $install 'user.txt'),(Join-Path $shared 'Whisper Meeting personal.md'),
            (Join-Path $shared 'recording.wav'),(Join-Path $data 'Temp\personal.pcm'),(Join-Path $data 'Models\other.bin'))
        $others+=@((Join-Path $data 'settings.personal.tmp'),(Join-Path $data 'logs\personal.log'),(Join-Path $data 'Models\personal.bin.part'))
        foreach ($file in (@($exe,$dll,$settings,$tokens,$voice,$fast,$seg,$partial,$mic,$meta,$updater,$meeting,$dictation)+$others+$generated)) {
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
            $tag=if($mask -eq 6){"llama.cpp $([char]183) Gemma 4 12B QAT Q4_0"}elseif($mask -eq 7){"llama.cpp $([char]183) Qwen3 4B Instruct 2507"}else{"llama.cpp $([char]183) LFM3 1.7B"}
        }
        $asr=Join-Path $custom 'Parakeet-v3-q4'
        [void][IO.Directory]::CreateDirectory($asr)
        $stage=Join-Path $custom ('Parakeet-v3-q4.'+[guid]::NewGuid().ToString('N')+'.download')
        [void][IO.Directory]::CreateDirectory($stage)
        $incomplete=Join-Path $stage ('encoder.onnx.'+[guid]::NewGuid().ToString('N')+'.download')
        $notOwned=Join-Path $stage ('personal.'+[guid]::NewGuid().ToString('N')+'.download')
        $vadPartial=Join-Path $custom ('silero_vad.onnx.'+[guid]::NewGuid().ToString('N')+'.download')
        foreach ($item in $incomplete,$notOwned,$vadPartial) { [IO.File]::WriteAllText($item,'partial') }
        $qwen=Join-Path $custom 'Qwen3-ASR-1.7B-Q8_0'
        $qstage=$qwen+'.'+[guid]::NewGuid().ToString('N')+'.download'
        [void][IO.Directory]::CreateDirectory($qwen)
        [void][IO.Directory]::CreateDirectory($qstage)
        $changedProjector=Join-Path $qwen 'mmproj-Qwen3-ASR-1.7B-BF16.gguf'
        $projectorPartial=Join-Path $qstage ('mmproj-Qwen3-ASR-1.7B-BF16.gguf.'+[guid]::NewGuid().ToString('N')+'.download')
        [IO.File]::WriteAllText($changedProjector,'personal')
        [IO.File]::WriteAllText($projectorPartial,'unfinished')
        $changed=Join-Path $asr 'encoder.onnx'
        [IO.File]::WriteAllText($changed,'changed')
        $tokenFixture=Join-Path $base 'w3\Parakeet-v3-q4\tokens.txt'
        $installedTokens=Join-Path $asr 'tokens.txt'
        if ([IO.File]::Exists($tokenFixture)) { [IO.File]::Copy($tokenFixture,$installedTokens) }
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
        Assert-FileState $incomplete $false
        Assert-FileState $vadPartial $false
        Assert-FileState $notOwned $true
        Assert-FileState $changedProjector $true
        Assert-FileState $projectorPartial $false
        Assert-FileState $changed $true
        Assert-FileState $installedTokens $false
        Assert-FileState $blob $false
        Assert-FileState $receipt $false
        foreach ($file in $others) { Assert-FileState $file $true }
        Assert-FileState $meeting (!($mask -band 1))
        Assert-FileState $dictation (!($mask -band 2))
        Assert-FileState $mic (!($mask -band 4))
        Assert-FileState $meta (!($mask -band 4))
        foreach ($file in $generated) { Assert-FileState $file $false }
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
        $expected=@(Get-ChildItem -LiteralPath $publish -File -Recurse -Force)
        if ($actual.Count+1 -ne $expected.Count -or $actual -notcontains (Join-Path $publish 'WhisperWindows.exe')) { throw 'Package list mismatch' }
        "PASS $($actual.Count) packaged files verified"
        $copy=Join-Path $root 'Full payload'
        $appdata=Join-Path $root 'Dummy profile'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $repo 'artifacts\WhisperWindows.zip'),$copy)
        $scriptCopy=Join-Path $copy 'Uninstall-WhisperWindows.ps1'
        Assert-WhisperUninstaller $scriptCopy (Join-Path $repo 'artifacts\Uninstall-WhisperWindows.ps1')
        $payload=Get-WhisperInstallPlan $copy $packageList $runtimeHashes
        if ($payload.Files.Count -ne $actual.Count) { throw 'Incomplete packaged uninstall plan' }
        Remove-WhisperContent (Get-WhisperDataPlan $appdata) @() $payload.Files $copy $appdata $payload.Paths
        Remove-WhisperFiles @($scriptCopy)
        Remove-WhisperEmptyDirectory $copy
        if ([IO.Directory]::Exists($copy)) { throw 'Full uninstall left a package folder' }
        'PASS full extracted payload uninstalled without remnants'

        # Reinstall into the same location. Simulate the older file list that
        # omitted the root license and every loose llama runtime file.
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $repo 'artifacts\WhisperWindows.zip'),$copy)
        $legacyList=(($packageList -split '\r?\n') | Where-Object { $_ -notmatch '^(LICENSE$|llama\\)' }) -join [Environment]::NewLine
        $oldFiles=@(Get-WhisperPackagePaths $copy $legacyList)
        if ($actual.Count - $oldFiles.Count -ne 25) { throw 'Invalid legacy list fixture' }
        $legacy=Get-WhisperInstallPlan $copy $legacyList $runtimeHashes
        if ($legacy.Files.Count -ne $actual.Count -or ($runtimeHashes -split '\r?\n').Count -ne 25) { throw 'Legacy runtime coverage missing' }
        Remove-WhisperContent (Get-WhisperDataPlan $appdata) @() $legacy.Files $copy $appdata $legacy.Paths
        Remove-WhisperFiles @($scriptCopy)
        Remove-WhisperEmptyDirectory $copy
        if ([IO.Directory]::Exists($copy)) { throw 'Legacy list left a package folder' }
        'PASS reinstall and legacy list cleanup of root LICENSE and 24 loose runtime files'
    }
} finally {
    $resolved=(Resolve-Path -LiteralPath $root).Path
    if ($resolved -ne $root -or !$resolved.StartsWith($base+'\uninstall-')) { throw 'Unexpected fixture path' }
    Assert-WhisperPath $resolved
    if (Get-ChildItem -LiteralPath $resolved -Recurse -Force -Attributes ReparsePoint) { throw 'Unexpected link in fixture' }
    Remove-Item -LiteralPath $resolved -Force -Recurse
}
