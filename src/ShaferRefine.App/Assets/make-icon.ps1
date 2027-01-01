# make-icon.ps1 — draws the application icon: icon.png (256 px), icon.ico (the exe, the window, the installer and
# shortcuts) and icon.icns (a macOS app, later).
#
# The picture is refinement: one lens, drawn solid in its refined form, with the Shafer form it started from as a
# dashed outline, bringing parallel rays to one bright point. Teal and gold, unlike Shafer's Simple Lens Design's
# navy icon. Run it again only to change the picture; the outputs are committed.
#
#   pwsh src/ShaferRefine.App/Assets/make-icon.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Draw-Icon([int]$Size) {
    $bmp = New-Object System.Drawing.Bitmap $Size, $Size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $Size / 256.0
    function P([double]$x, [double]$y) { New-Object System.Drawing.PointF ([float]($x * $s)), ([float]($y * $s)) }

    # Rounded square background, deep teal.
    $r = 48 * $s; $m = 8 * $s; $w = $Size - 2 * $m
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($m + $w - 2 * $r, $m, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($m + $w - 2 * $r, $m + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($m, $m + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (P 0 0), (P 256 256), ([System.Drawing.Color]::FromArgb(255, 14, 92, 100)), ([System.Drawing.Color]::FromArgb(255, 6, 34, 44))
    $g.FillPath($bg, $path)
    $g.SetClip($path)

    $cy = 128.0; $lx = 96.0; $fx = 206.0

    # The rays: parallel from the left, through the lens, to one point. Drawn first, so the lens sits on them.
    # Fewer, relatively wider rays when small, so they stay lines instead of a smear.
    $heights = if ($Size -lt 40) { @(-56, 0, 56) } else { @(-60, -30, 0, 30, 60) }
    $ray = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(240, 255, 200, 80)), ([float][Math]::Max(5 * $s, 1.3))
    $ray.StartCap = 'Round'
    foreach ($h in $heights) {
        $g.DrawLine($ray, (P 18 ($cy + $h)), (P $lx ($cy + $h)))
        $g.DrawLine($ray, (P $lx ($cy + $h)), (P $fx $cy))
    }

    # The Shafer form: a dashed outline, thinner and more bent, a little ahead of the refined lens.
    $ghost = New-Object System.Drawing.Drawing2D.GraphicsPath
    $ghost.AddBezier((P ($lx - 8) ($cy - 84)), (P ($lx - 44) ($cy - 40)), (P ($lx - 44) ($cy + 40)), (P ($lx - 8) ($cy + 84)))
    $ghost.AddBezier((P ($lx - 8) ($cy + 84)), (P ($lx + 4) ($cy + 40)), (P ($lx + 4) ($cy - 40)), (P ($lx - 8) ($cy - 84)))
    $ghost.CloseFigure()
    $dash = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200, 220, 245, 245)), ([float](3.5 * $s))
    $dash.DashPattern = [float[]](2.5, 2)
    if ($Size -ge 48) { $g.DrawPath($dash, $ghost) }

    # The refined lens: biconvex, solid.
    $lens = New-Object System.Drawing.Drawing2D.GraphicsPath
    $lens.AddBezier((P $lx ($cy - 86)), (P ($lx - 30) ($cy - 44)), (P ($lx - 30) ($cy + 44)), (P $lx ($cy + 86)))
    $lens.AddBezier((P $lx ($cy + 86)), (P ($lx + 30) ($cy + 44)), (P ($lx + 30) ($cy - 44)), (P $lx ($cy - 86)))
    $lens.CloseFigure()
    $glass = New-Object System.Drawing.Drawing2D.LinearGradientBrush (P ($lx - 24) 0), (P ($lx + 24) 0), ([System.Drawing.Color]::FromArgb(245, 196, 240, 240)), ([System.Drawing.Color]::FromArgb(245, 110, 200, 210))
    $g.FillPath($glass, $lens)
    $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 240, 252, 252)), ([float][Math]::Max(3.5 * $s, 1.0))), $lens)

    # The focus: a glow and a bright point.
    foreach ($k in @(@(34, 50), @(22, 90), @(13, 160))) {
        $rr = $k[0]
        $glow = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($k[1], 255, 214, 110))
        $g.FillEllipse($glow, [float](($fx - $rr) * $s), [float](($cy - $rr) * $s), [float](2 * $rr * $s), [float](2 * $rr * $s))
    }
    $dot = [Math]::Max(8 * $s, 1.5)
    $g.FillEllipse([System.Drawing.Brushes]::White, [float]($fx * $s - $dot), [float]($cy * $s - $dot), [float](2 * $dot), [float](2 * $dot))

    $g.Dispose()
    return $bmp
}

function Png-Bytes([int]$Size) {
    $bmp = Draw-Icon $Size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

[System.IO.File]::WriteAllBytes((Join-Path $Here 'icon.png'), (Png-Bytes 256))

# icon.ico: a directory of PNG images (Windows Vista and later read PNG entries).
$sizes = 16, 24, 32, 48, 64, 128, 256
$images = $sizes | ForEach-Object { , (Png-Bytes $_) }
$ico = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $ico
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$images[$i].Length); $bw.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $Here 'icon.ico'), $ico.ToArray())

# icon.icns (macOS: the .app bundle, built by the release scripts): big-endian chunks of PNG images.
function BE32([int]$v) { $b = [BitConverter]::GetBytes([uint32]$v); [Array]::Reverse($b); return , $b }
$chunks = @(('icp4', 16), ('icp5', 32), ('icp6', 64), ('ic07', 128), ('ic08', 256), ('ic09', 512), ('ic10', 1024))
$body = New-Object System.IO.MemoryStream
foreach ($c in $chunks) {
    $png = Png-Bytes $c[1]
    $body.Write([System.Text.Encoding]::ASCII.GetBytes($c[0]), 0, 4)
    $body.Write((BE32 ($png.Length + 8)), 0, 4)
    $body.Write($png, 0, $png.Length)
}
$icns = New-Object System.IO.MemoryStream
$icns.Write([System.Text.Encoding]::ASCII.GetBytes('icns'), 0, 4)
$icns.Write((BE32 ($body.Length + 8)), 0, 4)
$body.WriteTo($icns)
[System.IO.File]::WriteAllBytes((Join-Path $Here 'icon.icns'), $icns.ToArray())

Write-Host "Wrote icon.png, icon.ico and icon.icns in $Here"
