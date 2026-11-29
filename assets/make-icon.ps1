# Writes peribolos.ico: the tray's green dot with a white ring (the enclosure), as PNG frames from
# 16 to 256 px. Run it from PowerShell 7 on Windows after changing the drawing; commit the .ico.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = foreach ($s in $sizes) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $m = $s / 16.0
    $fill = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(0x22, 0xC5, 0x5E))
    $g.FillEllipse($fill, 0.5 * $m, 0.5 * $m, 15 * $m, 15 * $m)
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, [Math]::Max(1.5, 1.6 * $m))
    $g.DrawEllipse($pen, 4.5 * $m, 4.5 * $m, 7 * $m, 7 * $m)
    $g.Dispose()
    $ms = [IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
$out = [IO.MemoryStream]::new()
$w = [IO.BinaryWriter]::new($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i] % 256   # 0 means 256
    $w.Write([byte]$s); $w.Write([byte]$s); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $w.Write($f) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'peribolos.ico'), $out.ToArray())
