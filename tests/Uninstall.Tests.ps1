# Uses synthetic files only. No real application, profile, shell shortcuts or registry access.
param([switch]$Dialog)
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
    $target=Join-Path $root 'Whisper Windows\WhisperWindows.exe'
    if (!(Test-WhisperStartup ('"'+$target+'" --background') $target) -or
        !(Test-WhisperStartup ('"'+$target+'"') $target) -or
        !(Test-WhisperStartup $target $target) -or
        (Test-WhisperStartup ('"'+$target+'" --other') $target) -or
        (Test-WhisperStartup ($target+'.backup') $target)) { throw 'Incorrect startup ownership' }
    & {
        # Fake process discovery. Never signal an actual running installation.
        function Get-Process { param([int]$Id,[string]$Name,[string]$ErrorAction) return $null }
        if (!(Wait-WhisperShutdown 123 -Quiet)) { throw 'Already exited parent did not proceed' }
        function Test-WhisperRunning { return $true }
        try { Wait-WhisperShutdown 123 -Quiet; throw 'Allowed a running app' }
        catch { if ($_.Exception.Message -notlike 'Whisper Windows is still open*') {throw} }
    }
    'PASS sign-in ownership, in-app exit handoff and running-app protection'
    & {
        # Use this test's PID for an isolated event, with a mock app that
        # exits immediately. No installed app or real shutdown event is used.
        function Get-Process {
            param([int]$Id,[string]$Name,[string]$ErrorAction)
            if ($Id -eq $PID) {
                $mock=[pscustomobject]@{ProcessName='WhisperWindows'}
                $mock | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value {return $true}
                $mock | Add-Member -MemberType ScriptMethod -Name Dispose -Value {}
                return $mock
            }
        }
        $signal=[Threading.EventWaitHandle]::new($false,'AutoReset',('Local\WhisperWindows.UninstallReady.'+$PID))
        try {
            if (!(Wait-WhisperShutdown $PID -Quiet) -or !$signal.WaitOne(0)) { throw 'Missing ready signal for in-app uninstall' }
        } finally { $signal.Dispose() }
        if (!(Wait-WhisperShutdown $PID -Quiet)) { throw 'Legacy caller without signal failed' }
    }
    'PASS in-app readiness event and fallback for callers without an event'
    $tiny=Join-Path $base 'pc-guide-models\ggml-tiny.bin'
    $multilingual=Join-Path $base 'pc-guide-models\ggml-base.bin'
    $defaultData=Join-Path $root 'Default speech'
    $modelDir=[IO.Directory]::CreateDirectory((Join-Path $defaultData 'Models')).FullName
    foreach ($sample in $tiny,$multilingual) {
        if (![IO.File]::Exists($sample)) {continue}
        $localCopy=Join-Path $modelDir ([IO.Path]::GetFileName($sample))
        [IO.File]::Copy($sample,$localCopy)
        $prompt=Get-WhisperDataPlan $defaultData -PersonalOnly
        if ($prompt.Models.Count) { throw 'Personal file prompt performed model verification' }
        Add-WhisperModels $prompt $defaultData
        if ($prompt.Models -notcontains $localCopy) { throw 'Verified multilingual model missed' }
        Remove-WhisperFiles $prompt.Models
        Assert-FileState $localCopy $false
        Assert-FileState $sample $true
        'PASS verified default model cleanup for '+[IO.Path]::GetFileName($sample)
    }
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
        $personal=Join-Path $data ('Notes\Whisper Meeting 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($personal))
        [IO.File]::WriteAllText($personal,'keep until package is removable')
        $snapshot=Get-WhisperDataPlan $data
        [IO.File]::AppendAllText($personal,' - edited')
        try {
            Remove-WhisperContent $snapshot @('Meeting') $repair.Files $install $data $repair.Paths
            throw 'Removed an edited note'
        } catch { if ($_.Exception.Message -notlike 'A selected note or recording changed*') {throw} }
        Assert-FileState $license $true
        Assert-FileState $personal $true
        $failed=$false
        try { Remove-WhisperContent (Get-WhisperDataPlan $data) @('Meeting') $repair.Files $install $data $repair.Paths }
        catch { $failed=$true }
        if (!$failed) { throw 'Locked package reported success' }
        Assert-FileState $scriptFile $true
        Assert-FileState $personal $true
        'PASS modified personal files abort removal and package locks preserve notes'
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
        $generated+=@($updater+'.part')
        $meeting=Join-Path $shared ('Whisper Meeting 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        $dictation=Join-Path $data ('Notes\Whisper Dictation 2026-12-11 10-00-00 '+[guid]::NewGuid().ToString('N')+'.md')
        $others=@((Join-Path $install 'user.txt'),(Join-Path $shared 'Whisper Meeting personal.md'),
            (Join-Path $shared 'recording.wav'),(Join-Path $data 'Temp\personal.pcm'),(Join-Path $data 'Models\other.bin'))
        $others+=@((Join-Path $data 'settings.personal.tmp'),(Join-Path $data 'logs\personal.log'),(Join-Path $data 'Models\personal.bin.part'),
            (Join-Path $data 'Models\ggml-base.bin'),(Join-Path $data 'Models\ggml-tiny.bin'),(Join-Path $data 'Temp\WhisperUpdate-personal.exe.part'))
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
        $nano=Join-Path $custom 'Cohere-2-Nano-int8'
        $nanoStage=$nano+'.'+[guid]::NewGuid().ToString('N')+'.download'
        [void][IO.Directory]::CreateDirectory($nano)
        [void][IO.Directory]::CreateDirectory($nanoStage)
        $nanoChanged=Join-Path $nano 'encoder.onnx.data'
        $nanoPartial=Join-Path $nanoStage ('decoder.onnx.data.'+[guid]::NewGuid().ToString('N')+'.download')
        $nanoUnknown=Join-Path $nanoStage ('notes.'+[guid]::NewGuid().ToString('N')+'.download')
        foreach ($item in $nanoChanged,$nanoPartial,$nanoUnknown) { [IO.File]::WriteAllText($item,'unverified') }
        $noticeFixture=Join-Path $base 'w3\Cohere-2-Nano-int8\NOTICE.md'
        $nanoNotice=Join-Path $nano 'NOTICE.md'
        if ([IO.File]::Exists($noticeFixture)) { [IO.File]::Copy($noticeFixture,$nanoNotice) }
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
        $plan=Get-WhisperDataPlan $data -PersonalOnly
        Add-WhisperModels $plan $data
        if ($plan.Meeting.Count -ne 1 -or $plan.Dictation.Count -ne 1 -or $plan.Audio.Count -ne 1) { throw 'Incorrect personal file count' }
        if ($mask -eq 0 -and $Dialog) {
            Add-Type -AssemblyName System.Windows.Forms
            [Windows.Forms.Application]::EnableVisualStyles()
            $view=New-WhisperRemovalDialog $plan
            $form=$view.Form
            try {
                $form.ShowInTaskbar=$false
                $form.StartPosition='Manual'
                $form.Location=[Drawing.Point]::new(-28000,-28000)
                $form.Opacity=0
                $form.Show()
                [Windows.Forms.Application]::DoEvents()
                if ($form.CancelButton -ne $form.AcceptButton -or $form.CancelButton.DialogResult -ne 'Cancel' -or
                    $view.Remove.DialogResult -ne 'OK' -or $view.Checks.Count -ne 3) { throw 'Unsafe dialog defaults' }
                foreach ($check in $view.Checks.Values) {
                    if ($check.Checked -or !$check.Enabled -or !$check.Visible) { throw 'Unexpected retention choice' }
                }
                $image=[Drawing.Bitmap]::new($form.Width,$form.Height)
                try {
                    $form.DrawToBitmap($image,[Drawing.Rectangle]::new(0,0,$image.Width,$image.Height))
                    $image.Save((Join-Path $base 'uninstall-dialog.png'),[Drawing.Imaging.ImageFormat]::Png)
                } finally { $image.Dispose() }
                foreach ($control in $form.Controls) {
                    if ($control.Bounds.Right -gt $form.ClientSize.Width -or $control.Bounds.Bottom -gt $form.ClientSize.Height) {
                        throw 'Uninstall dialog overflow'
                    }
                }
                $view.Remove.PerformClick()
                if ($form.DialogResult -ne 'OK') { throw 'Uninstall action did not return OK' }
                # Drive the same chunked verifier used by visible progress.
                $script:WhisperProgress=@{Form=$form}
                $large=Join-Path $root 'fixture.bin'
                [IO.File]::WriteAllBytes($large,[byte[]]::new(4194571))
                if ((Get-WhisperDigest $large) -ne (Get-FileHash -LiteralPath $large).Hash) { throw 'Chunked hash mismatch' }
                'PASS offscreen dialog layout, default Cancel, opt-in deletion and chunked file verification'
            } finally { $script:WhisperProgress=$null; $form.Dispose() }
        }
        $selection=@()
        if ($mask -band 1) { $selection+='Meeting' }
        if ($mask -band 2) { $selection+='Dictation' }
        if ($mask -band 4) { $selection+='Audio' }
        Remove-WhisperContent $plan $selection $package $install $data
        foreach ($file in $exe,$dll,$settings,$partial,$updater) { Assert-FileState $file $false }
        foreach ($file in $tokens,$voice,$fast,$seg) { Assert-FileState $file $true }
        Assert-FileState $unverified $true
        Assert-FileState $incomplete $false
        Assert-FileState $vadPartial $false
        Assert-FileState $notOwned $true
        Assert-FileState $changedProjector $true
        Assert-FileState $nanoChanged $true
        Assert-FileState $nanoUnknown $true
        Assert-FileState $nanoPartial $false
        Assert-FileState $nanoNotice $false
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
