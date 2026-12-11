<#
.SYNOPSIS
  Generates PadForge branding assets from a square logo PNG:
  Assets\logo.png (256 px), Assets\logo-mark.png (letters only, for the title bar)
  and Assets\padforge.ico (16-256 px, PNG-compressed entries).
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\make-icons.ps1 -Source "E:\MaquettePadForge\logo.png"
#>
param(
    [Parameter(Mandatory)][string]$Source,
    # Letters area in the source image, as fractions of its size (x, y, width, height).
    [double[]]$MarkRect = @(0.07, 0.26, 0.90, 0.47)
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $PSScriptRoot '..\src\PadForge.App\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

$src = [System.Drawing.Image]::FromFile((Resolve-Path $Source))

function Resize([System.Drawing.Image]$img, [System.Drawing.Rectangle]$from, [int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($img, (New-Object System.Drawing.Rectangle 0, 0, $w, $h), $from, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $bmp
}

$full = New-Object System.Drawing.Rectangle 0, 0, $src.Width, $src.Height

# 1. square app logo
$logo = Resize $src $full 256 256
$logo.Save((Join-Path $assets 'logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$logo.Dispose()

# 2. letters only, black made transparent so it sits on the dark title bar
$mr = New-Object System.Drawing.Rectangle ([int]($src.Width * $MarkRect[0])), ([int]($src.Height * $MarkRect[1])), ([int]($src.Width * $MarkRect[2])), ([int]($src.Height * $MarkRect[3]))
$markH = 96
$markW = [int]($markH * $mr.Width / $mr.Height)
$mark = Resize $src $mr $markW $markH
for ($x = 0; $x -lt $mark.Width; $x++) {
    for ($y = 0; $y -lt $mark.Height; $y++) {
        $c = $mark.GetPixel($x, $y)
        $lum = [Math]::Max($c.R, [Math]::Max($c.G, $c.B))
        $mark.SetPixel($x, $y, [System.Drawing.Color]::FromArgb([int]($lum * $c.A / 255), $c.R, $c.G, $c.B))
    }
}
$mark.Save((Join-Path $assets 'logo-mark.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$mark.Dispose()

# 3. multi-size .ico (PNG entries, supported since Windows Vista)
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $b = Resize $src $full $s $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    , $ms.ToArray()
}
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $assets 'padforge.ico'), $out.ToArray())
$src.Dispose()

Get-ChildItem $assets | Select-Object Name, Length
