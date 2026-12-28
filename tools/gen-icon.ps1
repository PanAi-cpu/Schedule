param([Parameter(Mandatory=$true)][string]$OutPath)
# Generates a multi-size PNG-compressed .ico (app + tray icon). ASCII only for Windows PowerShell 5.1.
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $w = [float]($s - 1)
    $r = [float]($s * 0.24)
    $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($w - $d, 0, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90)
    $path.AddArc(0, $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rect = New-Object System.Drawing.RectangleF(0, 0, $w, $w)
    $c1 = [System.Drawing.Color]::FromArgb(255, 0x0C, 0xA9, 0xBF)
    $c2 = [System.Drawing.Color]::FromArgb(255, 0x0A, 0x27, 0x66)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $c1, $c2, 55.0)
    $g.FillPath($brush, $path)

    $cx = [float]($s * 0.5); $cy = [float]($s * 0.5)
    $rad = [float]($s * 0.30)
    $penW = [float][Math]::Max(1.3, $s * 0.075)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    # A single ice-blue marker at two o'clock stays legible at tray size.
    $g.DrawArc($pen, [float]($cx - $rad), [float]($cy - $rad), [float]($rad * 2), [float]($rad * 2), [float](-10), [float]290)
    $ice = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0x85, 0xF8, 0xFF))
    $dot = [float]($s * 0.066)
    $g.FillEllipse($ice, [float]($cx + $rad * 0.707 - $dot), [float]($cy - $rad * 0.707 - $dot), [float](2 * $dot), [float](2 * $dot))
    $ice.Dispose()

    # minute hand to 12 o'clock, hour hand towards 4 o'clock
    $g.DrawLine($pen, $cx, $cy, $cx, [float]($cy - $rad * 0.62))
    $a = 2 * [Math]::PI / 3
    $hx = [float]($cx + [Math]::Sin($a) * $rad * 0.45)
    $hy = [float]($cy - [Math]::Cos($a) * $rad * 0.45)
    $g.DrawLine($pen, $cx, $cy, $hx, $hy)

    $pen.Dispose(); $brush.Dispose(); $path.Dispose()
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return $ms.ToArray()
}

$entries = New-Object System.Collections.ArrayList
foreach ($s in $sizes) { [void]$entries.Add(@($s, (New-IconPng $s))) }

$dir = Split-Path -Parent $OutPath
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }

$fs = [System.IO.File]::Create($OutPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $s = [int]$e[0]; $data = [byte[]]$e[1]
    $dim = [byte]$(if ($s -ge 256) { 0 } else { $s })
    $bw.Write($dim); $bw.Write($dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($e in $entries) { $bw.Write([byte[]]$e[1]) }
$bw.Close()
Write-Output ("icon written: {0} ({1} bytes)" -f $OutPath, (Get-Item $OutPath).Length)
