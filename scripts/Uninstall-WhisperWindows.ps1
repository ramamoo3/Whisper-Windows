# Per-user removal. Build-Setup embeds the package file list below.
# No administrator access, wildcard deletes, recursive deletes or external model library operations.
param([switch]$Silent,[ValidateRange(0,2147483647)][int]$WaitForExit=0)
$packageList = @'
__WHISPER_PACKAGE_FILES__
'@
$runtimeHashes = @'
__WHISPER_RUNTIME_HASHES__
'@

$script:WhisperProgress = $null
function Show-WhisperProgress([string]$Text) {
    if (!$script:WhisperProgress) {
        $form = [Windows.Forms.Form]::new()
        $form.Text = 'Uninstall Whisper Windows'
        $form.StartPosition = 'CenterScreen'
        $form.FormBorderStyle = 'FixedDialog'
        $form.ControlBox = $false
        $form.ClientSize = [Drawing.Size]::new(420,110)
        $form.Font = [Drawing.Font]::new('Segoe UI',10)
        $label = [Windows.Forms.Label]::new()
        $label.SetBounds(22,19,380,42)
        $bar = [Windows.Forms.ProgressBar]::new()
        $bar.SetBounds(22,69,376,14)
        $bar.Style = 'Marquee'
        $form.Controls.AddRange(@($label,$bar))
        $script:WhisperProgress = @{Form=$form;Label=$label}
        $form.Show()
    }
    $script:WhisperProgress.Label.Text = $Text
    [Windows.Forms.Application]::DoEvents()
}

function Close-WhisperProgress {
    if ($script:WhisperProgress) {
        $script:WhisperProgress.Form.Dispose()
        $script:WhisperProgress = $null
    }
}

function Get-WhisperDigest([string]$File) {
    if (!$script:WhisperProgress) {
        return (Get-FileHash -LiteralPath $File -Algorithm SHA256 -ErrorAction Stop).Hash
    }
    # Keep the marquee and the window alive while verifying multi-GB weights.
    $stream=[IO.File]::OpenRead($File)
    $sha=$null
    try {
        $sha=[Security.Cryptography.SHA256]::Create()
        $buffer=[byte[]]::new([int][Math]::Min([long]4194304,[Math]::Max([long]1,$stream.Length)))
        while (($read=$stream.Read($buffer,0,$buffer.Length)) -gt 0) {
            [void]$sha.TransformBlock($buffer,0,$read,$buffer,0)
            [Windows.Forms.Application]::DoEvents()
        }
        [void]$sha.TransformFinalBlock($buffer,0,0)
        return [BitConverter]::ToString($sha.Hash).Replace('-','')
    } finally {
        if ($sha) { $sha.Dispose() }
        $stream.Dispose()
    }
}

function Test-WhisperStartup([string]$Command,[string]$Executable) {
    $value=$Command.Trim()
    return $value -eq $Executable -or $value -eq ('"'+$Executable+'"') -or
        $value -eq ('"'+$Executable+'" --background')
}

function Get-WhisperFileStamp([string]$Path) {
    $item = [IO.FileInfo]::new($Path)
    if (!$item.Exists -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return $null }
    return "$($item.Length)-$($item.CreationTimeUtc.Ticks)-$($item.LastWriteTimeUtc.Ticks)"
}

function Test-WhisperRunning {
    return $null -ne (Get-Process -Name WhisperWindows -ErrorAction SilentlyContinue)
}

function Wait-WhisperShutdown([int]$RequestedProcess,[switch]$Quiet) {
    if ($RequestedProcess -gt 0) {
        # The in-app action starts this script and then closes gracefully.
        $target=Get-Process -Id $RequestedProcess -ErrorAction SilentlyContinue
        if ($target -and $target.ProcessName -eq 'WhisperWindows') {
            # Only a successfully started script asks the parent to exit.
            # A missing handshake from an older caller is harmless.
            $ready=$null
            try {
                if ([Threading.EventWaitHandle]::TryOpenExisting('Local\WhisperWindows.UninstallReady.'+$RequestedProcess,[ref]$ready)) {
                    [void]$ready.Set()
                }
            } catch [UnauthorizedAccessException] { }
            finally { if ($ready) { $ready.Dispose() } }
            if (!$Quiet) { Show-WhisperProgress 'Waiting for Whisper Windows to close...' }
            try {
                for ($i=0; $i -lt 150 -and !$target.WaitForExit(200); $i++) {
                    if (!$Quiet) { [Windows.Forms.Application]::DoEvents() }
                }
            } finally { $target.Dispose(); Close-WhisperProgress }
        }
    } elseif (Test-WhisperRunning) {
        if (!$Quiet -and [Windows.Forms.MessageBox]::Show(
            'Close Whisper Windows to continue? Save any unsaved dictations and finish recording first.',
            'Uninstall Whisper Windows','YesNo','Question','Button2') -ne 'Yes') { return $false }
        $evt = $null
        if ([Threading.EventWaitHandle]::TryOpenExisting('Local\WhisperWindows.Shutdown',[ref]$evt)) {
            try { [void]$evt.Set() } finally { $evt.Dispose() }
            if (!$Quiet) { Show-WhisperProgress 'Waiting for Whisper Windows to close...' }
            try {
                for ($i=0; $i -lt 75 -and (Test-WhisperRunning); $i++) {
                    if (!$Quiet) { [Windows.Forms.Application]::DoEvents() }
                    Start-Sleep -Milliseconds 200
                }
            } finally { Close-WhisperProgress }
        }
    }
    if (Test-WhisperRunning) { throw 'Whisper Windows is still open. Finish recording and quit it from the notification area. Then try Uninstall again.' }
    return $true
}

function Assert-WhisperPath([string]$Path) {
    if (![IO.Path]::IsPathRooted($Path) -or $Path -notmatch '^[a-zA-Z]:[\\/]' -or $Path.Substring(2).Contains(':')) {
        throw "Only absolute local paths are supported: $Path"
    }
    $current = [IO.Path]::GetFullPath($Path)
    while ($current) {
        if (([IO.Directory]::Exists($current) -or [IO.File]::Exists($current)) -and
            ([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Skipped linked path: $current"
        }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

# An old standalone script may omit files added by a newer installer.
# Never execute the installed script or trust a different package list.
function Assert-WhisperUninstaller([string]$Installed,[string]$Running) {
    Assert-WhisperPath $Installed
    if (![IO.File]::Exists($Installed)) {
        throw 'The installed uninstaller is missing. Back up the app folder outside Programs before reinstalling.'
    }
    if (![string]::Equals($Installed,$Running,[StringComparison]::OrdinalIgnoreCase) -and
        (Get-FileHash -LiteralPath $Installed -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $Running -Algorithm SHA256).Hash) {
        throw 'This script differs from the installed version. Use Windows Settings > Apps > Installed apps > Whisper Windows > Uninstall.'
    }
}

function Get-WhisperPackagePaths([string]$Install, [string]$List, [switch]$IncludeMissing) {
    Assert-WhisperPath $Install
    $prefix = [IO.Path]::GetFullPath($Install).TrimEnd('\') + '\'
    foreach ($relative in ($List -split '\r?\n')) {
        if (!$relative) { continue }
        if ($relative -eq '__WHISPER_PACKAGE_FILES__' -or [IO.Path]::IsPathRooted($relative) -or
            $relative -match '(^|[\\/])\.\.?([\\/]|$)|:') { throw 'Use the packaged uninstaller.' }
        $file = [IO.Path]::GetFullPath([IO.Path]::Combine($prefix,$relative))
        if (!$file.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected package path.' }
        if ($IncludeMissing -or [IO.File]::Exists($file)) { Assert-WhisperPath $file; $file }
    }
}

function Get-WhisperInstallPlan([string]$Install, [string]$List, [string]$Runtime) {
    # Also plan missing paths so a retry can remove empty package directories.
    $paths = @{}
    foreach ($path in Get-WhisperPackagePaths $Install $List -IncludeMissing) { $paths[$path] = [IO.File]::Exists($path) }
    if (!$paths.ContainsKey([IO.Path]::Combine($Install,'WhisperWindows.exe')) -or
        $paths.ContainsKey([IO.Path]::Combine($Install,'Uninstall-WhisperWindows.ps1'))) {
        throw 'Invalid application file list. Use the packaged uninstaller.'
    }
    # Cover older lists that predate the loose runtime. Never infer ownership
    # from the extension or from membership in the llama directory.
    foreach ($line in ($Runtime -split '\r?\n')) {
        if ($line -notmatch '^([0-9a-f]{64}) (LICENSE|llama\\[^\\/:]+)$') { throw 'Invalid runtime file list.' }
        $digest = $Matches[1]
        $path = Get-WhisperPackagePaths $Install $Matches[2] -IncludeMissing
        $paths[$path] = [IO.File]::Exists($path) -and (Get-WhisperDigest $path) -eq $digest
    }
    return @{ Files = @($paths.Keys | Where-Object { $paths[$_] }); Paths = @($paths.Keys) }
}

function Get-WhisperDataPlan([string]$Data,[switch]$PersonalOnly) {
    Assert-WhisperPath $Data
    $default = [IO.Path]::Combine($Data,'Notes')
    $folders = @($default)
    $settings = [IO.Path]::Combine($Data,'settings.json')
    $config = $null
    $warnings = @()
    if ([IO.File]::Exists($settings)) {
        Assert-WhisperPath $settings
        try {
            $config = Get-Content -LiteralPath $settings -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
            if ($config.Folder) {
                Assert-WhisperPath $config.Folder
                $custom = [IO.Path]::GetFullPath($config.Folder)
                if ($custom.TrimEnd('\') -notin $folders) { $folders += $custom }
            }
        } catch { $warnings += 'Custom notes location unavailable or unsafe. Its files will be kept.' }
    }
    $plan = @{ Meeting=@(); Dictation=@(); Audio=@(); AudioMetadata=@(); Models=@(); ModelDirs=@(); Settings=@(); Folders=$folders }
    foreach ($name in 'settings.json','settings.json.tmp','settings.lastgood.json','settings.json.corrupt.bak','logs\app.log','logs\app.log.old') {
        $file = [IO.Path]::Combine($Data,$name)
        if ([IO.File]::Exists($file)) { Assert-WhisperPath $file; $plan.Settings += $file }
    }
    if ([IO.Directory]::Exists($Data)) {
        foreach ($file in [IO.Directory]::EnumerateFiles($Data,'settings.*.tmp')) {
            if ([IO.Path]::GetFileName($file) -match '^settings(\.lastgood)?\.json\.[a-f0-9]{32}\.tmp$') {
                Assert-WhisperPath $file
                $plan.Settings += $file
            }
        }
    }
    foreach ($folder in $folders) {
        try {
            Assert-WhisperPath $folder
            if (![IO.Directory]::Exists($folder)) { continue }
            foreach ($file in [IO.Directory]::EnumerateFiles($folder,'Whisper *.md')) {
                if ([IO.Path]::GetFileName($file) -match '^Whisper (Meeting|Dictation) \d{4}-\d\d-\d\d \d\d-\d\d-\d\d [0-9a-f]{32}\.md$') {
                    $kind = $Matches[1]
                    if (!([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint)) { $plan[$kind] += $file }
                }
            }
        } catch { $warnings += "Some notes could not be checked in $folder." }
    }
    $folder = [IO.Path]::Combine($Data,'Temp')
    Assert-WhisperPath $folder
    if ([IO.Directory]::Exists($folder)) {
        foreach ($file in [IO.Directory]::EnumerateFiles($folder)) {
            $name = [IO.Path]::GetFileName($file)
            if ([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint) { continue }
            if ($name -cmatch '^WhisperUpdate-[a-f0-9]{32}\.exe(\.part)?$') { $plan.Models += $file }
            if ($name -match '^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}\.pcm$') {
                $plan.Audio += $file
                $meta = $file + '.meta.json'
                if ([IO.File]::Exists($meta)) { Assert-WhisperPath $meta; $plan.AudioMetadata += $meta }
            }
        }
    }
    # A user can edit a note while the dialog is open or while large weights
    # are being verified. A changed selection needs fresh confirmation.
    $plan.PersonalStamps=@{}
    foreach ($file in $plan.Meeting + $plan.Dictation + $plan.Audio + $plan.AudioMetadata) {
        $plan.PersonalStamps[$file]=Get-WhisperFileStamp $file
    }
    $plan.Warnings=$warnings
    if ($config.ModelFolder -is [string] -and $config.ModelFolder) {
        try {
            Assert-WhisperPath $config.ModelFolder
            $modelFolder=[IO.Path]::GetFullPath($config.ModelFolder).TrimEnd('\')
            if ([IO.Path]::GetFileName($modelFolder) -eq 'Whisper Windows Models') { $plan.CustomModels=$modelFolder }
        } catch { $plan.Warnings += 'Custom model location unavailable or unsafe. Its files will be kept.' }
    }
    if (!$PersonalOnly) { Add-WhisperModels $plan $Data }
    return $plan
}

function Add-WhisperModels($Plan,[string]$Data) {
    $warnings=$Plan.Warnings
    $modelRoots=@([IO.Path]::Combine($Data,'Models'))
    if ($Plan.CustomModels) { $modelRoots += $Plan.CustomModels }
    $hashes = @{
        'ggml-large-v3-turbo-q5_0.bin'='394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2'
        'thewhisper-large-v3-turbo-q5_0.bin'='fee6d43e3197c50f5561dd01fac580cf4636f22da77139cdfdc3abffa27d89d3'
        'ggml-small.en.bin'='c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d'
        'ggml-base.en.bin'='a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002'
        'ggml-base.bin'='60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe'
        'ggml-tiny.bin'='be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21'
        'ggml-tiny.en.bin'='921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f'
        'wespeaker_en_voxceleb_resnet34.onnx'='6928c40c3b5c695352998c261cb6f2250c4e52a991e324c0f63c2e10fe7c31f8'
        '3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx'='98daf9bcf1c8abf3db374fec4c27a5eda7c58705bb3f180d057b085a72a88bb5'
        'pyannote-segmentation-3.0.onnx'='220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079'
        'silero_vad.onnx'='f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31'
    }
    # Only exact meeting model assets belong to us. A damaged or partial
    # installation must not prevent cleanup of its other verified members.
    $qwenFiles=@{
        'Qwen3-ASR-1.7B-Q8_0.gguf'='cd5f5ce9d7c9c03ff47d54d7f2726e63a39e61e3001640c5d08b6e4d3aed1e6d'
        'mmproj-Qwen3-ASR-1.7B-BF16.gguf'='bcce9cc8214aa8b853e379df109f9c809d65857e2f20e26603d600a89f0e0ec2'
    }
    $cohereLargeFiles=@{
        'cohere-transcribe-2.0-Q8_0.gguf'='5f116bff673ecc27741874ee67d1a21e81afac19ea6bdf0444a49d91dbf1077b'
        'mmproj-cohere-transcribe-2.0-Q8_0.gguf'='0e454afa0be67a1bd0b9bd9ee04ddd3edaec613a0ba709d0ef9b067000b94a7a'
    }
    $cohereFiles=@{
        'decoder.onnx'='0550d6079c2e8e8dcf459efc915d31592a711d627bf4e480d1ae7bb74d160a4f'
        'decoder.onnx.data'='edcf36a57a2e885e1c1b0af3748481a068bc768226ec23b06d9307e14482a866'
        'encoder.onnx'='c4ef6ee9a3f15c99b3ee709de848e1336fc1cc4d64480ab2edae7abecf9bf76c'
        'encoder.onnx.data'='3598ea22525ec29c7a4f59b13833fd98c68efb9df9cb84702de1c848307ddece'
        'LICENSE'='cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30'
        'NOTICE.md'='032d6b7202b96d6f708662346551715ecb09d52557b560efaf6a09ece9ff9701'
        'tokens.txt'='21ab6cd6f8e45f78021764f2e904e66434ff3a82508463a7f0a218eada320899'
    }
    $tinyFiles=@{
        'en-ru-uk.tzf.gz'='5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53'
        'en-es-it-pt.tzf.gz'='7f2dcfcf16abd076769291aff538afa48ae08697c1ec69b90c7b9896f28b2e20'
        'fr-de.tzf.gz'='bad824503ae2250abab9004e36e863746e540209e01200a2294314e185a6b226'
        'LICENSE'='58d1e17ffe5109a7ae296caafcadfdbe6a7d176f0bc4ab01e12a689b0499d8bd'
    }
    $parakeetFiles=@{
        'encoder.onnx'='7ba528101e57769816216e35cbb3fb4fdeaac18b01eed54cc4e97d8fc01e43b5'
        'decoder.int8.onnx'='0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5'
        'joiner.int8.onnx'='cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98'
        'tokens.txt'='d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d'
    }
    foreach ($rootPath in $modelRoots) {
        try {
            Assert-WhisperPath $rootPath
            if (![IO.Directory]::Exists($rootPath)) { continue }
            $plan.ModelDirs += $rootPath
            foreach ($file in [IO.Directory]::EnumerateFiles($rootPath)) {
                $leaf=[IO.Path]::GetFileName($file)
                if ([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint) { continue }
                if ($hashes.ContainsKey($leaf)) {
                    if ((Get-WhisperDigest $file) -eq $hashes[$leaf]) { $plan.Models += $file }
                } elseif ($leaf -match '^(.+)\.([a-f0-9]{32}\.download|part)$' -and $hashes.ContainsKey($Matches[1])) {
                    $plan.Models += $file
                } elseif ($rootPath -ne $Plan.CustomModels -and $leaf -match '^(.+)\.download$' -and $hashes.ContainsKey($Matches[1])) {
                    $plan.Models += $file
                }
            }
            foreach ($dir in [IO.Directory]::EnumerateDirectories($rootPath)) {
                $modelName=[IO.Path]::GetFileName($dir)
                if ($modelName -match '^Parakeet-v3-q4(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$parakeetFiles }
                elseif ($modelName -match '^Qwen3-ASR-1\.7B-Q8_0(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$qwenFiles }
                elseif ($modelName -match '^Cohere-2-Nano-int8(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$cohereFiles }
                elseif ($modelName -match '^TinyASR-int4(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$tinyFiles }
                elseif ($modelName -match '^Cohere-Transcribe-2-Q8_0(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$cohereLargeFiles }
                else { continue }
                Assert-WhisperPath $dir
                $plan.ModelDirs+=$dir
                if ($dir.EndsWith('.download')) {
                    foreach ($partial in [IO.Directory]::EnumerateFiles($dir,'*.download')) {
                        if ([IO.Path]::GetFileName($partial) -match '^(.+)\.[a-f0-9]{32}\.download$' -and $meetingFiles.ContainsKey($Matches[1])) {
                            Assert-WhisperPath $partial
                            $plan.Models+=$partial
                        }
                    }
                }
                foreach ($key in $meetingFiles.Keys) {
                    $member=[IO.Path]::Combine($dir,$key)
                    Assert-WhisperPath $member
                    if ($dir.EndsWith('.download') -and [IO.File]::Exists($member+'.part')) {
                        Assert-WhisperPath ($member+'.part')
                        $plan.Models+=($member+'.part')
                    }
                    if ([IO.File]::Exists($member) -and (Get-WhisperDigest $member) -eq $meetingFiles[$key]) {
                        $plan.Models+=$member
                    }
                }
            }
        } catch { $warnings+='Changed or linked meeting models will be kept.' }
    }
    # Older releases kept app-owned runtime files directly under app data.
    $roots=@([IO.Path]::Combine($Data,'LocalOllama'),[IO.Path]::Combine($Data,'LocalSummaries'),
             [IO.Path]::Combine($Data,'Models','LocalSummaries'))
    if ($Plan.CustomModels) { $roots += [IO.Path]::Combine($Plan.CustomModels,'LocalSummaries') }
    foreach ($privateRoot in $roots) {
        try { Assert-WhisperPath $privateRoot } catch { $warnings += 'Linked summary folder kept.'; continue }
        if ([IO.Directory]::Exists($privateRoot)) {
            Assert-WhisperPath $privateRoot
            $plan.ModelDirs += $privateRoot
            foreach ($folder in [IO.Directory]::EnumerateDirectories($privateRoot)) {
                $id = [IO.Path]::GetFileName($folder)
                if ($id -notmatch '^([a-f0-9]{32}|runtime-v0\.40\.22)$') { continue }
                try {
                    $manifest = [IO.Path]::Combine($folder,'whisper-owned.json')
                    Assert-WhisperPath $manifest
                    if (![IO.File]::Exists($manifest)) { continue }
                    $receipt = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
                    if ($id -like 'runtime-*') { if ($receipt.Tag -ne $id) { continue } }
                    elseif ($receipt.Tag -notin @("llama.cpp $([char]183) Gemma 4 E2B","llama.cpp $([char]183) Qwen3 4B Instruct 2507","llama.cpp $([char]183) LokalBot v4 4B","llama.cpp $([char]183) Granite 4.1 8B","llama.cpp $([char]183) LFM3 1.7B","llama.cpp $([char]183) Qwen 3.5 2B","llama.cpp $([char]183) Qwen 3.5 4B","llama.cpp $([char]183) Qwen 3.5 9B",
                        "llama.cpp $([char]183) Gemma 4 E4B QAT Q4_0","llama.cpp $([char]183) Gemma 4 12B QAT Q4_0",
                        "llama.cpp $([char]183) Qwen 3.5 9B Q6_K","llama.cpp $([char]183) Qwen 3.5 9B Q8_0",
                        "llama.cpp $([char]183) Gemma 4 12B UD-Q4_K_XL",'qwen3.5:4b','granite3.3:2b','lfm3:1.7b','granite4.1:3b','granite4.1:8b','qwen3.5:9b','qwen3.5:2b','granite4:3b','phi4-mini:3.8b','gemma4:e2b','gemma','qwen2.5:3b','gemma3:1b')) { continue }
                    $owned = @()
                    $parents = @($folder)
                    foreach ($asset in $receipt.Files) {
                        $file = Get-WhisperPackagePaths $folder $asset.File
                        if (!$file -or $file -is [array]) { throw 'Invalid file' }
                        $item = [IO.FileInfo]::new($file)
                        if ($item.Length -ne $asset.Size -or $item.LastWriteTimeUtc.Ticks -ne $asset.Modified) { throw 'Changed file' }
                        if ($asset.PSObject.Properties['Sha256'] -and $asset.Sha256) {
                            if ((Get-WhisperDigest $file) -ne $asset.Sha256) { throw 'Changed file' }
                        }
                        $owned += $file
                        $dir = $item.DirectoryName
                        while ($dir -and $dir.StartsWith($folder+'\',[StringComparison]::OrdinalIgnoreCase)) {
                            $parents += $dir
                            $dir = [IO.Path]::GetDirectoryName($dir)
                        }
                    }
                    $plan.Models += $owned + @($manifest)
                    $plan.ModelDirs += $parents
                } catch { $warnings += 'Changed or unverified private summary files will be kept.' }
            }
        }
    }
    $plan.Warnings=$warnings
}

function Remove-WhisperFiles([string[]]$Files) {
    foreach ($file in $Files) {
        if ($script:WhisperProgress) { [Windows.Forms.Application]::DoEvents() }
        Assert-WhisperPath $file
        if ([IO.File]::Exists($file)) { Remove-Item -LiteralPath $file -Force -ErrorAction Stop }
    }
}

function Remove-WhisperEmptyDirectory([string]$Path) {
    if (![IO.Directory]::Exists($Path)) { return }
    Assert-WhisperPath $Path
    if (![IO.Directory]::GetFileSystemEntries($Path).Length) { [IO.Directory]::Delete($Path,$false) }
}

function Remove-WhisperContent($Plan,[string[]]$Selected,[string[]]$Package,[string]$Install,[string]$Data,[string[]]$DirectoryPaths=$Package) {
    $personal=@()
    foreach ($kind in 'Meeting','Dictation','Audio') {
        if ($Selected -contains $kind) { $personal+=$Plan[$kind] }
    }
    if ($Selected -contains 'Audio') { $personal+=$Plan.AudioMetadata }
    foreach ($file in $personal) {
        Assert-WhisperPath $file
        if (!$Plan.PersonalStamps[$file] -or (Get-WhisperFileStamp $file) -ne $Plan.PersonalStamps[$file]) {
            throw 'A selected note or recording changed. Review the files and try uninstalling again.'
        }
    }
    # Retry only packaged files, never user data or models. Keep the uninstaller
    # registered if Windows still has a runtime file open.
    for ($attempt=0; $attempt -lt 4; $attempt++) {
        try {
            Remove-WhisperFiles $Package
            $left = @($Package | Where-Object { [IO.File]::Exists($_) })
            if (!$left.Count) { break }
            throw "Could not remove $($left[0])"
        } catch {
            if ($attempt -eq 3) { throw }
            Start-Sleep -Milliseconds 350
        }
    }
    # A failed package retry must not have removed personal content or models.
    Remove-WhisperFiles $Plan.Models
    foreach ($dir in ($Plan.ModelDirs | Sort-Object Length -Descending)) { Remove-WhisperEmptyDirectory $dir }
    foreach ($file in $personal) {
        if ((Get-WhisperFileStamp $file) -eq $Plan.PersonalStamps[$file]) { Remove-WhisperFiles @($file) }
        else { $Plan.Warnings += 'A personal file changed during uninstall and was left in place.' }
    }
    Remove-WhisperFiles $Plan.Settings
    $dirs = @{}
    foreach ($file in $DirectoryPaths) {
        $dir = [IO.Path]::GetDirectoryName($file)
        while ($dir -and $dir.StartsWith($Install+'\',[StringComparison]::OrdinalIgnoreCase)) {
            $dirs[$dir] = $true
            $dir = [IO.Path]::GetDirectoryName($dir)
        }
    }
    foreach ($dir in ($dirs.Keys | Sort-Object Length -Descending)) { Remove-WhisperEmptyDirectory $dir }
    foreach ($sub in 'Models','Temp','Notes','logs') { Remove-WhisperEmptyDirectory ([IO.Path]::Combine($Data,$sub)) }
    Remove-WhisperEmptyDirectory $Data
}

function New-WhisperRemovalDialog($Plan) {
    $form = [Windows.Forms.Form]::new()
    $form.Text = 'Uninstall Whisper Windows'
    $form.StartPosition = 'CenterScreen'
    $form.AutoScaleMode = 'Font'
    $form.Font = [Drawing.Font]::new('Segoe UI',10)
    $form.ClientSize = [Drawing.Size]::new(570,480)
    $form.FormBorderStyle = 'FixedDialog'
    $form.MaximizeBox = $false
    $form.MinimizeBox = $false
    $info = [Windows.Forms.Label]::new()
    $info.SetBounds(22,16,525,92)
    $info.Text = "This removes the app, settings, startup entry and verified speech, speaker and summary downloads.`n`nKeep your personal files by leaving these boxes unchecked."
    $form.Controls.Add($info)
    $checks = @{}
    $y = 108
    foreach ($kind in 'Meeting','Dictation','Audio') {
        $check = [Windows.Forms.CheckBox]::new()
        $label = @{Meeting='meeting notes, memos and transcripts';Dictation='saved dictations';Audio='remaining temporary recordings'}[$kind]
        $check.Text = "Permanently delete $label ($($Plan[$kind].Count))"
        $check.Enabled = $Plan[$kind].Count -gt 0
        $check.SetBounds(22,$y,530,31)
        $checks[$kind] = $check
        $form.Controls.Add($check)
        $y += 33
    }
    $details = [Windows.Forms.TextBox]::new()
    $details.SetBounds(22,219,525,185)
    $details.ReadOnly = $true
    $details.Multiline = $true
    $details.ScrollBars = 'Vertical'
    $details.Lines = @('Notes folders checked') + $Plan.Folders + $Plan.Warnings +
        @('','Recordings include their recovery metadata.','Personal files found') + $Plan.Meeting + $Plan.Dictation + $Plan.Audio + $Plan.AudioMetadata
    $form.Controls.Add($details)
    $cancel = [Windows.Forms.Button]::new()
    $cancel.Text = 'Cancel'
    $cancel.DialogResult = 'Cancel'
    $cancel.SetBounds(288,423,120,36)
    $remove = [Windows.Forms.Button]::new()
    $remove.Text = 'Uninstall'
    $remove.DialogResult = 'OK'
    $remove.SetBounds(420,423,127,36)
    $form.Controls.AddRange(@($cancel,$remove))
    $form.CancelButton = $cancel
    $form.AcceptButton = $cancel
    $form.ActiveControl = $cancel
    return @{ Form=$form; Checks=$checks; Remove=$remove }
}

function Confirm-WhisperRemoval($Plan) {
    $dialog=New-WhisperRemovalDialog $Plan
    $form=$dialog.Form
    $checks=$dialog.Checks
    try {
        if ($form.ShowDialog() -ne 'OK') { return }
        $selected = @($checks.Keys | Where-Object { $checks[$_].Checked })
        if ($selected.Count) {
            $count = 0
            foreach ($kind in $selected) { $count += $Plan[$kind].Count }
            if ([Windows.Forms.MessageBox]::Show("Permanently delete $count selected personal files and uninstall? This cannot be undone.",$form.Text,'YesNo','Warning','Button2') -ne 'Yes') { return }
        }
        return @{ Delete=$selected }
    } finally { $form.Dispose() }
}

# Dot sourcing loads the same planning and removal functions for isolated tests.
if ($MyInvocation.InvocationName -eq '.') { return }
$ErrorActionPreference = 'Stop'
if (!$Silent) {
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.Application]::EnableVisualStyles()
}
$title = 'Whisper Windows'
$mutex = [Threading.Mutex]::new($false,'Local\WhisperWindows.Setup')
$locked = $false
$exitCode = 0
try {
    try { $locked = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Setup is already running.' }
    $local = [Environment]::GetFolderPath('LocalApplicationData')
    $install = [IO.Path]::Combine($local,'Programs',$title)
    $data = [IO.Path]::Combine($local,$title)
    $exe = [IO.Path]::Combine($install,'WhisperWindows.exe')
    $scriptFile = [IO.Path]::Combine($install,'Uninstall-WhisperWindows.ps1')
    if (![IO.File]::Exists($exe) -and ![IO.File]::Exists($scriptFile)) { throw 'No Whisper Windows installation was found.' }
    Assert-WhisperUninstaller $scriptFile $PSCommandPath
    if (!(Wait-WhisperShutdown $WaitForExit -Quiet:$Silent)) { return }
    $plan = Get-WhisperDataPlan $data -PersonalOnly
    $answer = if ($Silent) { @{ Delete = @() } } else { Confirm-WhisperRemoval $plan }
    if (!$answer) { return }
    if (!$Silent) { Show-WhisperProgress 'Verifying downloaded models and application files...' }
    Add-WhisperModels $plan $data
    $package = Get-WhisperInstallPlan $install $packageList $runtimeHashes
    if (Test-WhisperRunning) { throw 'Quit Whisper Windows before uninstalling.' }
    if (!$Silent) { Show-WhisperProgress 'Removing Whisper Windows...' }
    Set-Location -LiteralPath $local
    [Environment]::CurrentDirectory = $local
    Remove-WhisperContent $plan $answer.Delete $package.Files $install $data $package.Paths
    $shell = $null
    foreach ($entry in @(
        @{ Link = [IO.Path]::Combine([Environment]::GetFolderPath('Programs'),"$title.lnk"); Strict = $true },
        @{ Link = [IO.Path]::Combine([Environment]::GetFolderPath('DesktopDirectory'),"$title.lnk"); Strict = $false }
    )) {
        try {
            if ([IO.File]::Exists($entry.Link) -and !([IO.File]::GetAttributes($entry.Link) -band [IO.FileAttributes]::ReparsePoint)) {
                if ($null -eq $shell) { $shell = New-Object -ComObject WScript.Shell }
                if ($shell.CreateShortcut($entry.Link).TargetPath -ieq $exe) {
                    if ($entry.Strict) { Remove-WhisperFiles @($entry.Link) }
                    else { [IO.File]::Delete($entry.Link) }
                }
            }
        } catch {
            # WScript.Shell can be unavailable on managed PCs. Keep an
            # unverified shortcut instead of blocking registry cleanup.
            $plan.Warnings += 'A shortcut could not be verified and was left in place.'
        }
    }
    $run = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run',$true)
    if ($run) {
        try { if (Test-WhisperStartup ([string]$run.GetValue($title)) $exe) { $run.DeleteValue($title,$false) } }
        finally { $run.Dispose() }
    }
    # Retain the registered retry path while any packaged file is locked.
    Remove-WhisperFiles @($scriptFile)
    $key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\WhisperWindows'
    if ([Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$key",'InstallLocation','') -eq $install) {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($key,$false)
    }
    Remove-WhisperEmptyDirectory $install
    Close-WhisperProgress
    if (!$Silent) {
        $message = 'Whisper Windows was removed. Unselected personal files and unrelated files were left in place.'
        if ($plan.Warnings.Count) { $message += "`n`n" + (($plan.Warnings | Select-Object -Unique) -join "`n") }
        if ([IO.Directory]::Exists($install)) {
            $message += "`n`nFiles or folders remain here. Review them before reinstalling.`n$install"
        }
        [void][Windows.Forms.MessageBox]::Show($message,$title)
    }
} catch {
    $exitCode = 1
    Close-WhisperProgress
    if ($Silent) { [Console]::Error.WriteLine($_.Exception.Message) }
    else { [void][Windows.Forms.MessageBox]::Show("Uninstall did not finish.`n$($_.Exception.Message)",$title,'OK','Warning') }
} finally {
    Close-WhisperProgress
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
if ($exitCode) { exit $exitCode }
