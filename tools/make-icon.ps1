# Renders the app icon (vector, via WPF) to Assets\app.ico (16-256 px) and Assets\logo.png.
# Run from Windows PowerShell 5.1:  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $root 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function C([string]$hex, [byte]$a = 255) {
    $c = [Windows.Media.ColorConverter]::ConvertFromString($hex)
    [Windows.Media.Color]::FromArgb($a, $c.R, $c.G, $c.B)
}

function Draw-Icon([Windows.Media.DrawingContext]$dc) {
    # background: rounded square, slate gradient
    # Graphite theme colours (keep in step with Themes.cs: GradA, GradB, Accent)
    $bg = New-Object Windows.Media.LinearGradientBrush((C '#475569'), (C '#64748B'), (New-Object Windows.Point 0, 0), (New-Object Windows.Point 1, 1))
    $dc.DrawRoundedRectangle($bg, $null, (New-Object Windows.Rect 8, 8, 240, 240), 56, 56)
    # soft top highlight
    $hl = New-Object Windows.Media.LinearGradientBrush((C '#FFFFFF' 60), (C '#FFFFFF' 0), 90)
    $dc.DrawRoundedRectangle($hl, $null, (New-Object Windows.Rect 8, 8, 240, 120), 56, 56)

    # mini treemap tiles
    $tiles = @(
        @(52, 52, 86, 152, '#FFFFFF', 250),
        @(148, 52, 56, 84, '#FFFFFF', 190),
        @(148, 146, 56, 58, '#FBBF24', 255)   # amber accent = "the big thing you're looking for"
    )
    foreach ($t in $tiles) {
        $b = New-Object Windows.Media.SolidColorBrush((C $t[4] $t[5]))
        $dc.DrawRoundedRectangle($b, $null, (New-Object Windows.Rect $t[0], $t[1], $t[2], $t[3]), 14, 14)
    }
    # usage lines on the big tile
    $line = New-Object Windows.Media.SolidColorBrush((C '#0284C7' 150))
    $dc.DrawRoundedRectangle($line, $null, (New-Object Windows.Rect 68, 160, 54, 10), 5, 5)
    $dc.DrawRoundedRectangle($line, $null, (New-Object Windows.Rect 68, 178, 34, 10), 5, 5)
}

function Render-Png([int]$size) {
    $dv = New-Object Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 256.0), ($size / 256.0)))
    Draw-Icon $dc
    $dc.Pop()
    $dc.Close()
    $rtb = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $ms = New-Object IO.MemoryStream
    $enc.Save($ms)
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) { , (Render-Png $s) }

# ICO container with PNG-compressed frames
$ms = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $assets 'app.ico'), $ms.ToArray())
[IO.File]::WriteAllBytes((Join-Path $assets 'logo.png'), $pngs[-1])
"Wrote $assets\app.ico and logo.png"
