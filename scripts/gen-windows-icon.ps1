# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
# Builds packaging/windows/ilmenyx.ico from the approved PNG icons (packaging/linux/hicolor), without redrawing anything.
# 20 px has no approved drawing of its own: it is the simplified 24 px one scaled down.
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$repo = Split-Path -Parent $PSScriptRoot
$images = foreach ($size in 16, 20, 24, 32, 48, 64, 256) {
    $from = if ($size -eq 20) { 24 } else { $size }
    $file = Join-Path $repo "packaging\linux\hicolor\${from}x$from\apps\io.github.ilmenyx_technology.IlmenyxController.png"
    if ($size -eq 256) { , [IO.File]::ReadAllBytes($file); continue }
    $source = [Drawing.Image]::FromFile($file)
    $bitmap = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.CompositingMode = 'SourceCopy'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $wrap = New-Object Drawing.Imaging.ImageAttributes; $wrap.SetWrapMode('TileFlipXY')
    $g.DrawImage($source, (New-Object Drawing.Rectangle 0, 0, $size, $size), 0, 0, $from, $from, 'Pixel', $wrap)
    # Below 256 px: a 32-bit DIB (bottom-up BGRA, doubled height, then an empty AND mask), which every Windows icon reader understands.
    $out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
    $w.Write([int]40); $w.Write([int]$size); $w.Write([int]($size * 2)); $w.Write([int16]1); $w.Write([int16]32); foreach ($i in 1..6) { $w.Write([int]0) }
    for ($y = $size - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $size; $x++) { $w.Write([int]$bitmap.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ([Math]::Ceiling($size / 32) * 4 * $size)))
    , $out.ToArray()
    $g.Dispose(); $bitmap.Dispose(); $source.Dispose()
}
$sizes = 16, 20, 24, 32, 48, 64, 0 # 0 means 256
$ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
for ($i = 0; $i -lt $images.Count; $i++) {
    $w.Write([byte]$sizes[$i]); $w.Write([byte]$sizes[$i]); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$images[$i].Length); $w.Write([int]$offset); $offset += $images[$i].Length
}
foreach ($image in $images) { $w.Write([byte[]]$image) }
[IO.File]::WriteAllBytes((Join-Path $repo 'packaging\windows\ilmenyx.ico'), $ico.ToArray())
