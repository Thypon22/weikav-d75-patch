# Generates Assets\BetterD75.ico (multi-size, PNG frames) and Assets\BetterD75.png.
# Shield shape: violet left half, black right half, "B75" in white.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\Assets'))
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null

$violet = [System.Drawing.Color]::FromArgb(255, 124, 58, 237)
$dark   = [System.Drawing.Color]::FromArgb(255, 18, 18, 20)

function New-IconBitmap([int]$size) {
    $k = $size / 128.0
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'
    $pt = { param($x, $y) New-Object System.Drawing.PointF ([float]($x * $k)), ([float]($y * $k)) }
    $left  = [System.Drawing.PointF[]]@((& $pt 64 1), (& $pt 1 30), (& $pt 15 105), (& $pt 64 127))
    $right = [System.Drawing.PointF[]]@((& $pt 64 1), (& $pt 127 30), (& $pt 113 105), (& $pt 64 127))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $violet), $left)
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $dark), $right)

    # "B75" centred, as large as fits
    $family = New-Object System.Drawing.FontFamily 'Arial Black'
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $fmt = [System.Drawing.StringFormat]::GenericTypographic
    $path.AddString('B75', $family, [int][System.Drawing.FontStyle]::Regular, [float]100, (New-Object System.Drawing.PointF 0, 0), $fmt)
    $bounds = $path.GetBounds()
    $targetW = 94 * $k
    $s = $targetW / $bounds.Width
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate([float](64 * $k), [float](66 * $k))
    $m.Scale([float]$s, [float]$s)
    $m.Translate([float](-($bounds.X + $bounds.Width / 2)), [float](-($bounds.Y + $bounds.Height / 2)))
    $path.Transform($m)
    # soft shadow like the original lettering
    $shadow = $path.Clone(); $sm = New-Object System.Drawing.Drawing2D.Matrix; $sm.Translate([float](2 * $k), [float](2 * $k)); $shadow.Transform($sm)
    if ($size -ge 32) { $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(110, 0, 0, 0))), $shadow) }
    $g.FillPath([System.Drawing.Brushes]::White, $path)
    $g.Dispose()
    $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = foreach ($sz in $sizes) {
    $b = New-IconBitmap $sz
    $ms = New-Object IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($sz -eq 256) { $b.Save((Join-Path $OutDir 'BetterD75.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    , $ms.ToArray()
}

$ico = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $frames[$i].Length
    $w.Write([byte]($sz % 256)); $w.Write([byte]($sz % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($f in $frames) { $w.Write($f) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $OutDir 'BetterD75.ico'), $ico.ToArray())
"Icon written to $OutDir"
