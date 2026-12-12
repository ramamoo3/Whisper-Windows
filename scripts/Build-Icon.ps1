# Render vector artwork with WPF. No external tools or network access required.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assets = Join-Path $PSScriptRoot '..\src\WhisperWindows\Assets'
$source = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'WhisperMark.xaml')
function Render-WhisperMark([int]$size) {
    $visual = [Windows.Markup.XamlReader]::Parse($source)
    $visual.Measure([Windows.Size]::new($size,$size))
    $visual.Arrange([Windows.Rect]::new(0,0,$size,$size))
    $visual.UpdateLayout()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    try {
        $encoder.Save($stream)
        return ,$stream.ToArray()
    } finally { $stream.Dispose() }
}
$sizes = @(16,20,24,32,40,48,64,96,128,256)
$frames = @{}
foreach($size in $sizes) { $frames[$size] = Render-WhisperMark $size }
[IO.File]::WriteAllBytes((Join-Path $assets 'whisper-windows-neon.png'), (Render-WhisperMark 512))
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $assets 'whisper-windows-neon.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16*$sizes.Count
    foreach ($size in $sizes) {
        $writer.Write([byte]($size % 256))
        $writer.Write([byte]($size % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$frames[$size].Length)
        $writer.Write([int]$offset)
        $offset += $frames[$size].Length
    }
    foreach ($size in $sizes) { $writer.Write([byte[]]$frames[$size]) }
} finally { $writer.Dispose() }
