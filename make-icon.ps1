# Draws an FPV quadcopter icon and packs it into fpv.ico (PNG entries 16..256 px)
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot 'fpv.ico'

function New-DroneBitmap([int]$S) {
    $bmp = New-Object System.Drawing.Bitmap $S, $S, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $S / 256.0
    function P([double]$v) { [single]($v * $k) }

    # background: rounded square, deep night gradient
    $r = P 52
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $w = P 248; $o = P 4
    $path.AddArc($o, $o, $r, $r, 180, 90); $path.AddArc($o + $w - $r, $o, $r, $r, 270, 90)
    $path.AddArc($o + $w - $r, $o + $w - $r, $r, $r, 0, 90); $path.AddArc($o, $o + $w - $r, $r, $r, 90, 90); $path.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $S, $S), ([System.Drawing.Color]::FromArgb(255, 18, 24, 48)), ([System.Drawing.Color]::FromArgb(255, 58, 16, 72))
    $g.FillPath($bg, $path)
    if ($S -ge 48) {
        $glow = New-Object System.Drawing.Drawing2D.PathGradientBrush $path
        $glow.CenterColor = [System.Drawing.Color]::FromArgb(70, 0, 200, 255); $glow.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 0, 0, 0))
        $g.FillPath($glow, $path)
    }

    $c = 128; $arm = 66
    $pts = @(@(($c - $arm), ($c - $arm)), @(($c + $arm), ($c - $arm)), @(($c - $arm), ($c + $arm)), @(($c + $arm), ($c + $arm)))

    # arms (X frame)
    $armPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 210, 216, 230)), (P 15)
    $armPen.StartCap = 'Round'; $armPen.EndCap = 'Round'
    $g.DrawLine($armPen, (P $pts[0][0]), (P $pts[0][1]), (P $pts[3][0]), (P $pts[3][1]))
    $g.DrawLine($armPen, (P $pts[1][0]), (P $pts[1][1]), (P $pts[2][0]), (P $pts[2][1]))

    # spinning props: translucent discs + bright rim + motor hub
    $pr = 46
    foreach ($p in $pts) {
        $x = $p[0]; $y = $p[1]
        $disc = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(90, 0, 220, 255))
        $g.FillEllipse($disc, (P ($x - $pr)), (P ($y - $pr)), (P (2 * $pr)), (P (2 * $pr)))
        $rim = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0, 235, 255)), ([Math]::Max(1, (P 5)))
        $g.DrawEllipse($rim, (P ($x - $pr)), (P ($y - $pr)), (P (2 * $pr)), (P (2 * $pr)))
        if ($S -ge 32) {
            $blade = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(150, 255, 255, 255)), (P 7)
            $blade.StartCap = 'Round'; $blade.EndCap = 'Round'
            $g.DrawLine($blade, (P ($x - 36)), (P ($y + 10)), (P ($x + 36)), (P ($y - 10)))
        }
        $hub = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 40, 44, 60))
        $g.FillEllipse($hub, (P ($x - 11)), (P ($y - 11)), (P 22), (P 22))
    }

    # body + FPV camera (orange)
    $bw = 58; $bh = 74
    $body = New-Object System.Drawing.Drawing2D.GraphicsPath
    $br = P 20; $bx = P ($c - $bw / 2); $by = P ($c - $bh / 2); $bwp = P $bw; $bhp = P $bh
    $body.AddArc($bx, $by, $br, $br, 180, 90); $body.AddArc($bx + $bwp - $br, $by, $br, $br, 270, 90)
    $body.AddArc($bx + $bwp - $br, $by + $bhp - $br, $br, $br, 0, 90); $body.AddArc($bx, $by + $bhp - $br, $br, $br, 90, 90); $body.CloseFigure()
    $bodyBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, $by), (New-Object System.Drawing.PointF 0, ($by + $bhp)), ([System.Drawing.Color]::FromArgb(255, 255, 140, 30)), ([System.Drawing.Color]::FromArgb(255, 230, 70, 20))
    $g.FillPath($bodyBrush, $body)
    $lens = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 15, 18, 30))
    $g.FillEllipse($lens, (P ($c - 15)), (P ($c - 30)), (P 30), (P 30))
    if ($S -ge 32) {
        $shine = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0, 235, 255))
        $g.FillEllipse($shine, (P ($c - 6)), (P ($c - 22)), (P 9), (P 9))
    }

    # "FPV" label on big sizes
    if ($S -ge 64) {
        $font = New-Object System.Drawing.Font 'Segoe UI', (P 17), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
        $rect = New-Object System.Drawing.RectangleF (P ($c - 30)), (P ($c + 4)), (P 60), (P 28)
        $g.DrawString('FPV', $font, [System.Drawing.Brushes]::White, $rect, $sf)
    }
    $g.Dispose()
    return $bmp
}

$sizes = 256, 64, 48, 32, 24, 16
$pngs = foreach ($s in $sizes) { $b = New-DroneBitmap $s; $ms = New-Object System.IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); if ($s -eq 256) { $b.Save((Join-Path $PSScriptRoot 'fpv-preview.png')) }; $b.Dispose(); , $ms.ToArray() }

$fs = [System.IO.File]::Create($out); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $pngs[$i]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$d.Length); $bw.Write([uint32]$offset); $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Close()
"icon: $out"
