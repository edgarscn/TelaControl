param(
    [string]$OutputPath = (Join-Path $PSScriptRoot "app.ico")
)

Add-Type -AssemblyName System.Drawing

$size = 64
$bmp = New-Object System.Drawing.Bitmap($size, $size)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# Background rounded square
$bgPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = 14
$bgPath.AddArc(2, 2, $r, $r, 180, 90)
$bgPath.AddArc($size - $r - 2, 2, $r, $r, 270, 90)
$bgPath.AddArc($size - $r - 2, $size - $r - 2, $r, $r, 0, 90)
$bgPath.AddArc(2, $size - $r - 2, $r, $r, 90, 90)
$bgPath.CloseFigure()

$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point($size, $size)),
    [System.Drawing.Color]::FromArgb(255, 24, 32, 48),
    [System.Drawing.Color]::FromArgb(255, 13, 17, 28)
)
$g.FillPath($bgBrush, $bgPath)

# Monitor screen with warm-to-cool color temperature gradient
$screenRect = New-Object System.Drawing.Rectangle(10, 13, 44, 29)
$gradBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(10, 13)),
    (New-Object System.Drawing.Point(54, 42)),
    [System.Drawing.Color]::FromArgb(255, 255, 152, 56),
    [System.Drawing.Color]::FromArgb(255, 56, 189, 248)
)
$g.FillRectangle($gradBrush, $screenRect)

$framePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 226, 232, 240), 2.8)
$g.DrawRectangle($framePen, $screenRect)

# Monitor stand
$standBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 148, 163, 184))
$g.FillRectangle($standBrush, 28, 43, 8, 6)
$g.FillRectangle($standBrush, 20, 49, 24, 4)

# Sun / Kelvin highlight dot
$sunBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 255, 255, 255))
$g.FillEllipse($sunBrush, 17, 20, 10, 10)

# Write valid PNG-embedded ICO file
$pngStream = New-Object System.IO.MemoryStream
$bmp.Save($pngStream, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $pngStream.ToArray()

$fs = [System.IO.File]::Create($OutputPath)
$bw = New-Object System.IO.BinaryWriter($fs)
# ICONDIR
$bw.Write([UInt16]0)        # Reserved
$bw.Write([UInt16]1)        # Type: ICO
$bw.Write([UInt16]1)        # Count: 1
# ICONDIRENTRY
$bw.Write([Byte]$size)      # Width
$bw.Write([Byte]$size)      # Height
$bw.Write([Byte]0)          # ColorCount
$bw.Write([Byte]0)          # Reserved
$bw.Write([UInt16]1)        # Planes
$bw.Write([UInt16]32)       # BitCount
$bw.Write([UInt32]$pngBytes.Length)
$bw.Write([UInt32]22)       # Offset
$bw.Write($pngBytes)
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

$pngStream.Dispose()
$sunBrush.Dispose()
$standBrush.Dispose()
$framePen.Dispose()
$gradBrush.Dispose()
$bgBrush.Dispose()
$bgPath.Dispose()
$g.Dispose()
$bmp.Dispose()

Write-Host "Icon created: $OutputPath"
