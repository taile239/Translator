<#
.SYNOPSIS
  Draws the app icon (white translate glyph on the accent-blue rounded square) and writes Translator.ico.
.DESCRIPTION
  Uses only System.Drawing (part of .NET Framework). Small sizes are stored as 32-bit bitmaps,
  256 px as PNG, which is what Windows expects in an .ico file.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
#>
param([string]$Out = (Join-Path $PSScriptRoot '..\Translator.ico'), [string]$PreviewDir)

Add-Type -AssemblyName System.Drawing
$accent = [System.Drawing.Color]::FromArgb(255, 0x00, 0x5F, 0xB8)

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded square background
    $r = [Math]::Max(2.0, $size * 0.22); $d = 2 * $r; $w = $size - 0.5
    $bg = New-Object System.Drawing.Drawing2D.GraphicsPath
    $bg.AddArc(0.25, 0.25, $d, $d, 180, 90); $bg.AddArc($w - $d, 0.25, $d, $d, 270, 90)
    $bg.AddArc($w - $d, $w - $d, $d, $d, 0, 90); $bg.AddArc(0.25, $w - $d, $d, $d, 90, 90); $bg.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush $accent), $bg)

    # Translate glyph (same path as the title bar icon), drawn in a 24-unit box and centered
    $glyph = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glyph.StartFigure(); $glyph.AddLine(4, 5, 13, 5)
    $glyph.StartFigure(); $glyph.AddLine(8.5, 3, 8.5, 5)
    $glyph.StartFigure(); $glyph.AddBezier(6, 5, 7, 8.5, 9.5, 11, 13, 12.5)
    $glyph.StartFigure(); $glyph.AddBezier(11, 5, 10, 9, 7, 12, 4, 13.5)
    $glyph.StartFigure(); $glyph.AddLines([System.Drawing.PointF[]]@((New-Object System.Drawing.PointF 13, 21), (New-Object System.Drawing.PointF 17, 12), (New-Object System.Drawing.PointF 21, 21)))
    $glyph.StartFigure(); $glyph.AddLine(14.5, 18, 19.5, 18)
    $scale = $size / 24.0 * 0.74
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate($size / 2.0, $size / 2.0); $m.Scale($scale, $scale); $m.Translate(-12.5, -12)
    $glyph.Transform($m)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([Math]::Max(1.25, 2.1 * $scale))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawPath($pen, $glyph)
    $g.Dispose()
    return $bmp
}

# 32-bit DIB entry: BITMAPINFOHEADER + bottom-up BGRA rows + empty AND mask
function Get-DibBytes($bmp) {
    $s = $bmp.Width
    $ms = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$s); $bw.Write([int]($s * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) { $c = $bmp.GetPixel($x, $y); $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A) } }
    $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
    $bw.Write((New-Object byte[] ($maskRow * $s)))
    $bw.Flush(); return , $ms.ToArray()   # leading comma: return the byte[] as one object, not unrolled
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    if ($PreviewDir) { $bmp.Save((Join-Path $PreviewDir "icon-$s.png")) }
    if ($s -eq 256) { $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bytes = $ms.ToArray() }
    else { $bytes = Get-DibBytes $bmp }
    $images += , @($s, $bytes)
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create($Out); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $s = $img[0]; $len = $img[1].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]$len); $bw.Write([int]$offset)
    $offset += $len
}
foreach ($img in $images) { $bw.Write($img[1]) }
$bw.Close()
"Wrote $((Resolve-Path $Out).Path) ($((Get-Item $Out).Length) bytes, sizes: $($sizes -join ', '))"
