param(
    [string]$OutPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "assets\BlueForge.ico")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$outDir = Split-Path -Parent $OutPath
if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

function New-RoundedRectPath {
    param([float]$x, [float]$y, [float]$w, [float]$h, [float]$r)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-IconPngBytes {
    param([int]$size)

    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$size
    $pad = if ($size -le 16) { 0.5 } else { $s * 0.04 }
    $rectSize = $s - ($pad * 2)
    $radius = $s * 0.22

    # Flat steel-teal rounded square (no gradient, no glow)
    $tileColor = [System.Drawing.Color]::FromArgb(255, 27, 108, 128) # #1B6C80
    $tileBrush = New-Object System.Drawing.SolidBrush($tileColor)
    $tilePath = New-RoundedRectPath -x $pad -y $pad -w $rectSize -h $rectSize -r $radius
    $g.FillPath($tileBrush, $tilePath)

    # Crisp geometric Bluetooth-forge rune
    $strokeWidth = [Math]::Max(1.4, $s * 0.088)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $strokeWidth)
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $cx = $s * 0.49
    $top = $s * 0.20
    $bot = $s * 0.80
    $mid = $s * 0.50
    $right = $s * 0.72
    $left = $s * 0.28
    $qTop = $s * 0.35
    $qBot = $s * 0.65

    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF($left, $qTop)),
        (New-Object System.Drawing.PointF($right, $qBot)),
        (New-Object System.Drawing.PointF($cx, $bot)),
        (New-Object System.Drawing.PointF($cx, $top)),
        (New-Object System.Drawing.PointF($right, $qTop)),
        (New-Object System.Drawing.PointF($left, $qBot))
    )
    $g.DrawLines($pen, $pts)

    $pen.Dispose()
    $tilePath.Dispose()
    $tileBrush.Dispose()
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return ,$bytes
}

$sizes = @(16, 32, 48, 256)
$frames = @()
foreach ($sz in $sizes) {
    $pngBytes = Render-IconPngBytes -size $sz
    $frames += [PSCustomObject]@{ Size = $sz; Bytes = $pngBytes }
}

$fs = [System.IO.File]::Create($OutPath)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR header
$bw.Write([uint16]0)            # Reserved
$bw.Write([uint16]1)            # Type: icon
$bw.Write([uint16]$frames.Count)

$offset = 6 + (16 * $frames.Count)
foreach ($f in $frames) {
    $dim = if ($f.Size -ge 256) { [byte]0 } else { [byte]$f.Size }
    $bw.Write($dim)              # Width
    $bw.Write($dim)              # Height
    $bw.Write([byte]0)           # Color count
    $bw.Write([byte]0)           # Reserved
    $bw.Write([uint16]1)         # Planes
    $bw.Write([uint16]32)        # BitCount
    $bw.Write([uint32]$f.Bytes.Length)
    $bw.Write([uint32]$offset)
    $offset += $f.Bytes.Length
}

foreach ($f in $frames) {
    $bw.Write($f.Bytes)
}

$bw.Flush()
$bw.Dispose()
$fs.Dispose()

$fi = Get-Item $OutPath
Write-Host ("Generated icon: {0} ({1:N1} KB)" -f $fi.FullName, ($fi.Length / 1KB))
