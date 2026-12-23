# Per-user removal. Build-Setup embeds the package file list below.
# No administrator access, wildcard deletes, recursive deletes or external model library operations.
param([switch]$Silent)
$packageList = @'
__WHISPER_PACKAGE_FILES__
'@
$runtimeHashes = @'
__WHISPER_RUNTIME_HASHES__
'@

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
        $paths[$path] = [IO.File]::Exists($path) -and (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash -eq $digest
    }
    return @{ Files = @($paths.Keys | Where-Object { $paths[$_] }); Paths = @($paths.Keys) }
}

function Get-WhisperDataPlan([string]$Data) {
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
    foreach ($sub in 'Models','Temp') {
        $folder = [IO.Path]::Combine($Data,$sub)
        Assert-WhisperPath $folder
        if (![IO.Directory]::Exists($folder)) { continue }
        foreach ($file in [IO.Directory]::EnumerateFiles($folder)) {
            $name = [IO.Path]::GetFileName($file)
            if ([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint) { continue }
            if ($sub -eq 'Models' -and $name -match '^(ggml-(large-v3-turbo-q5_0|small\.en|base\.en|tiny\.en)\.bin|wespeaker_en_voxceleb_resnet34\.onnx|3dspeaker_speech_campplus_sv_en_voxceleb_16k\.onnx|pyannote-segmentation-3\.0\.onnx)((\.[a-f0-9]{32})?\.download|\.part)?$') {
                $plan.Models += $file
            }
            if ($sub -eq 'Temp' -and $name -cmatch '^WhisperUpdate-[a-f0-9]{32}\.exe$') { $plan.Models += $file }
            if ($sub -eq 'Temp' -and $name -match '^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}\.pcm$') {
                $plan.Audio += $file
                $meta = $file + '.meta.json'
                if ([IO.File]::Exists($meta)) { Assert-WhisperPath $meta; $plan.AudioMetadata += $meta }
            }
        }
    }
    if ($config.ModelFolder -and [IO.Path]::GetFileName($config.ModelFolder) -eq 'Whisper Windows Models') {
        try {
            Assert-WhisperPath $config.ModelFolder
            if ([IO.Directory]::Exists($config.ModelFolder)) {
                $plan.ModelDirs += $config.ModelFolder
                $hashes = @{
                    'ggml-large-v3-turbo-q5_0.bin'='394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2'
                    'ggml-small.en.bin'='c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d'
                    'ggml-base.en.bin'='a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002'
                    'ggml-tiny.en.bin'='921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f'
                    'wespeaker_en_voxceleb_resnet34.onnx'='6928c40c3b5c695352998c261cb6f2250c4e52a991e324c0f63c2e10fe7c31f8'
                    '3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx'='98daf9bcf1c8abf3db374fec4c27a5eda7c58705bb3f180d057b085a72a88bb5'
                    'pyannote-segmentation-3.0.onnx'='220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079'
                }
                foreach ($partial in [IO.Directory]::EnumerateFiles($config.ModelFolder,'*.download')) {
                    $leaf = [IO.Path]::GetFileName($partial)
                    if ($leaf -match '^(.+)\.[0-9a-f]{32}\.download$' -and $hashes.ContainsKey($Matches[1])) {
                        Assert-WhisperPath $partial
                        $plan.Models += $partial
                    }
                }
                foreach ($name in $hashes.Keys) {
                    $file = [IO.Path]::Combine($config.ModelFolder,$name)
                    if ([IO.File]::Exists($file+'.part')) { Assert-WhisperPath ($file+'.part'); $plan.Models += ($file+'.part') }
                    if (![IO.File]::Exists($file)) { continue }
                    Assert-WhisperPath $file
                    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -eq $hashes[$name]) { $plan.Models += $file }
                }
            }
        } catch { $warnings += 'Could not verify some custom models. Unverified files will be kept.' }
    }
    # Only exact meeting model assets belong to us. A damaged or partial
    # installation must not prevent cleanup of its other verified members.
    $qwenFiles=@{
        'Qwen3-ASR-1.7B-Q8_0.gguf'='cd5f5ce9d7c9c03ff47d54d7f2726e63a39e61e3001640c5d08b6e4d3aed1e6d'
        'mmproj-Qwen3-ASR-1.7B-BF16.gguf'='bcce9cc8214aa8b853e379df109f9c809d65857e2f20e26603d600a89f0e0ec2'
    }
    $parakeetFiles=@{
        'encoder.onnx'='7ba528101e57769816216e35cbb3fb4fdeaac18b01eed54cc4e97d8fc01e43b5'
        'decoder.int8.onnx'='0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5'
        'joiner.int8.onnx'='cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98'
        'tokens.txt'='d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d'
    }
    $modelRoots=@([IO.Path]::Combine($Data,'Models'))
    if ($config.ModelFolder -and [IO.Path]::GetFileName($config.ModelFolder) -eq 'Whisper Windows Models') {
        $modelRoots+=$config.ModelFolder
    }
    foreach ($rootPath in $modelRoots) {
        try {
            Assert-WhisperPath $rootPath
            if (![IO.Directory]::Exists($rootPath)) { continue }
            $vad=[IO.Path]::Combine($rootPath,'silero_vad.onnx')
            Assert-WhisperPath $vad
            if ([IO.File]::Exists($vad+'.part')) { Assert-WhisperPath ($vad+'.part'); $plan.Models += ($vad+'.part') }
            if ([IO.File]::Exists($vad) -and (Get-FileHash -LiteralPath $vad -Algorithm SHA256).Hash -eq 'f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31') {
                $plan.Models+=$vad
            }
            foreach ($partial in [IO.Directory]::EnumerateFiles($rootPath,'silero_vad.onnx.*.download')) {
                if ([IO.Path]::GetFileName($partial) -match '^silero_vad\.onnx\.[a-f0-9]{32}\.download$') {
                    Assert-WhisperPath $partial
                    $plan.Models+=$partial
                }
            }
            foreach ($dir in [IO.Directory]::EnumerateDirectories($rootPath)) {
                $modelName=[IO.Path]::GetFileName($dir)
                if ($modelName -match '^Parakeet-v3-q4(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$parakeetFiles }
                elseif ($modelName -match '^Qwen3-ASR-1\.7B-Q8_0(\.[a-f0-9]{32}\.download)?$') { $meetingFiles=$qwenFiles }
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
                    if ([IO.File]::Exists($member) -and (Get-FileHash -LiteralPath $member -Algorithm SHA256).Hash -eq $meetingFiles[$key]) {
                        $plan.Models+=$member
                    }
                }
            }
        } catch { $warnings+='Changed or linked meeting models will be kept.' }
    }
    # Older releases kept app-owned runtime files directly under app data.
    $roots=@([IO.Path]::Combine($Data,'LocalOllama'),[IO.Path]::Combine($Data,'LocalSummaries'),
             [IO.Path]::Combine($Data,'Models','LocalSummaries'))
    if ($config.ModelFolder -and [IO.Path]::GetFileName($config.ModelFolder) -eq 'Whisper Windows Models') {
        $roots += [IO.Path]::Combine($config.ModelFolder,'LocalSummaries')
    }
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
                            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $asset.Sha256) { throw 'Changed file' }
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
    return $plan
}

function Remove-WhisperFiles([string[]]$Files) {
    foreach ($file in $Files) {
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
    foreach ($kind in 'Meeting','Dictation','Audio') {
        if ($Selected -contains $kind) { Remove-WhisperFiles $Plan[$kind] }
    }
    if ($Selected -contains 'Audio') { Remove-WhisperFiles $Plan.AudioMetadata }
    Remove-WhisperFiles $Plan.Models
    foreach ($dir in ($Plan.ModelDirs | Sort-Object Length -Descending)) { Remove-WhisperEmptyDirectory $dir }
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

function Confirm-WhisperRemoval($Plan) {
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
    $info.Text = "Remove Whisper Windows, its settings, startup entry and local speech and speaker models. Private summary downloads will be removed. Other apps and their models are untouched.`n`nKeep your files by leaving the following boxes unchecked."
    $form.Controls.Add($info)
    $checks = @{}
    $y = 108
    foreach ($kind in 'Meeting','Dictation','Audio') {
        $check = [Windows.Forms.CheckBox]::new()
        $label = @{Meeting='Meeting notes and transcripts';Dictation='Saved quick dictations';Audio='Remaining temporary audio files'}[$kind]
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
    $details.Lines = @('Notes folders checked (other folders are left alone):') + $Plan.Folders + $Plan.Warnings +
        @('','Recordings include their recovery metadata. Personal files:') + $Plan.Meeting + $Plan.Dictation + $Plan.Audio + $Plan.AudioMetadata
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
    if ($Silent -and (Get-Process -Name WhisperWindows -ErrorAction SilentlyContinue)) {
        $evt = $null
        if ([Threading.EventWaitHandle]::TryOpenExisting('Local\WhisperWindows.Shutdown',[ref]$evt)) {
            try { [void]$evt.Set() } finally { $evt.Dispose() }
            for ($i=0; $i -lt 30 -and (Get-Process -Name WhisperWindows -ErrorAction SilentlyContinue); $i++) {
                Start-Sleep -Milliseconds 200
            }
        }
    }
    if (Get-Process -Name WhisperWindows -ErrorAction SilentlyContinue) { throw 'Quit Whisper Windows from the system tray first. Save any session dictations you want to keep.' }
    $plan = Get-WhisperDataPlan $data
    $answer = if ($Silent) { @{ Delete = @() } } else { Confirm-WhisperRemoval $plan }
    if (!$answer) { return }
    if (Get-Process -Name WhisperWindows -ErrorAction SilentlyContinue) { throw 'Quit Whisper Windows before uninstalling.' }
    $package = Get-WhisperInstallPlan $install $packageList $runtimeHashes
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
        } catch { if ($entry.Strict) { throw } }
    }
    $run = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run',$true)
    if ($run) {
        try { if (([string]$run.GetValue($title)).Trim('"') -eq $exe) { $run.DeleteValue($title,$false) } }
        finally { $run.Dispose() }
    }
    # Retain the registered retry path while any packaged file is locked.
    Remove-WhisperFiles @($scriptFile)
    $key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\WhisperWindows'
    if ([Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$key",'InstallLocation','') -eq $install) {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($key,$false)
    }
    Remove-WhisperEmptyDirectory $install
    if (!$Silent) {
        $message = 'Whisper Windows was removed. Unselected personal files and unrelated files were left in place.'
        if ([IO.Directory]::Exists($install)) {
            $message += "`n`nFiles or folders remain here. Review them before reinstalling.`n$install"
        }
        [void][Windows.Forms.MessageBox]::Show($message,$title)
    }
} catch {
    $exitCode = 1
    if ($Silent) { [Console]::Error.WriteLine($_.Exception.Message) }
    else { [void][Windows.Forms.MessageBox]::Show("Uninstall did not finish.`n$($_.Exception.Message)",$title,'OK','Warning') }
} finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
if ($exitCode) { exit $exitCode }
