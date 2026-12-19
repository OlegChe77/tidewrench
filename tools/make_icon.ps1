Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    $r = [single]($s * 0.22)
    $m = [single]($s * 0.04)
    $w = $s - 2 * $m
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $path.AddArc($m, $m, $d, $d, 180, 90); $path.AddArc($m + $w - $d, $m, $d, $d, 270, 90)
    $path.AddArc($m + $w - $d, $m + $w - $d, $d, $d, 0, 90); $path.AddArc($m, $m + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 0)), ([System.Drawing.PointF]::new($s, $s)), ([System.Drawing.Color]::FromArgb(255, 56, 189, 248)), ([System.Drawing.Color]::FromArgb(255, 37, 99, 235))
    $g.FillPath($br, $path)
    # white cross
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $a = [single]($s * 0.20); $t = [single]($s * 0.16); $c = $s / 2
    $g.FillRectangle($white, $c - $t / 2, $c - $a, $t, 2 * $a)
    $g.FillRectangle($white, $c - $a, $c - $t / 2, 2 * $a, $t)
    # pulse line
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 37, 99, 235)), ([single]($s * 0.035))
    $pen.LineJoin = 'Round'; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $pts = @(
        [System.Drawing.PointF]::new($c - $a * 0.95, $c), [System.Drawing.PointF]::new($c - $a * 0.35, $c),
        [System.Drawing.PointF]::new($c - $a * 0.15, $c - $a * 0.55), [System.Drawing.PointF]::new($c + $a * 0.15, $c + $a * 0.55),
        [System.Drawing.PointF]::new($c + $a * 0.35, $c), [System.Drawing.PointF]::new($c + $a * 0.95, $c))
    if ($s -ge 32) { $g.DrawLines($pen, $pts) }
    $g.Dispose()
    return $bmp
}
$sizes = 256, 64, 48, 32, 16
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Frame $s; $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $pngs += , $ms.ToArray(); $bmp.Dispose()
    if ($s -eq 256) { (New-Frame 256).Save((Join-Path $root 'tools\icon256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
}
$out = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $out
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
[System.IO.File]::WriteAllBytes((Join-Path $root 'app.ico'), $out.ToArray())
Write-Host "app.ico: $($out.Length) bytes"
