$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'artifacts\Preview\WhisperWindows.exe'
if (!(Test-Path -LiteralPath $app)) { throw 'Publish artifacts\Preview first.' }
Start-Process -FilePath $app -WorkingDirectory $root
