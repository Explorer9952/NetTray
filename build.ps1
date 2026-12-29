$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $scriptDir

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Compiler not found: $csc"
}

Add-Type -AssemblyName System.Drawing

function New-IconPngBytes {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = $s * 0.06
    $rectSize = $s - $pad * 2.0
    $r = $s * 0.22
    $d = $r * 2.0

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $rectSize - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $rectSize - $d, $pad + $rectSize - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $rectSize - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rectF = New-Object System.Drawing.RectangleF($pad, $pad, $rectSize, $rectSize)
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rectF,
        [System.Drawing.Color]::FromArgb(255, 18, 92, 134),
        [System.Drawing.Color]::FromArgb(255, 12, 54, 88),
        [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
    $g.FillPath($bgBrush, $path)

    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 255, 255, 255), [Math]::Max(1.0, $s * 0.04))
    $g.DrawPath($borderPen, $path)

    $cx = $s * 0.50
    $topY = $s * 0.30
    $botY = $s * 0.69
    $leftX = $s * 0.29
    $rightX = $s * 0.71
    $midY = $s * 0.50
    $lineW = [Math]::Max(1.3, $s * 0.085)

    $linePen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $lineW)
    $linePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $linePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($linePen, $cx, $topY, $cx, $midY)
    $g.DrawLine($linePen, $leftX, $midY, $rightX, $midY)
    $g.DrawLine($linePen, $leftX, $midY, $leftX, $botY)
    $g.DrawLine($linePen, $rightX, $midY, $rightX, $botY)

    $nodeR = $s * 0.12
    $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 86, 224, 210))
    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillEllipse($accentBrush, $cx - $nodeR, $topY - $nodeR, $nodeR * 2.0, $nodeR * 2.0)
    $g.FillEllipse($whiteBrush, $leftX - $nodeR, $botY - $nodeR, $nodeR * 2.0, $nodeR * 2.0)
    $g.FillEllipse($whiteBrush, $rightX - $nodeR, $botY - $nodeR, $nodeR * 2.0, $nodeR * 2.0)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()

    $ms.Dispose()
    $accentBrush.Dispose()
    $whiteBrush.Dispose()
    $linePen.Dispose()
    $borderPen.Dispose()
    $bgBrush.Dispose()
    $path.Dispose()
    $g.Dispose()
    $bmp.Dispose()

    return ,$bytes
}

function Write-MultiResIco {
    param([string]$OutPath, [int[]]$Sizes)

    $images = @()
    foreach ($sz in $Sizes) {
        $images += [pscustomobject]@{
            Size = $sz
            Data = (New-IconPngBytes -Size $sz)
        }
    }

    $fs = [System.IO.File]::Create($OutPath)
    $bw = New-Object System.IO.BinaryWriter($fs)

    # ICONDIR header
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$images.Count)

    $offset = 6 + (16 * $images.Count)
    foreach ($img in $images) {
        $dim = if ($img.Size -ge 256) { [byte]0 } else { [byte]$img.Size }
        $bw.Write($dim)                 # Width
        $bw.Write($dim)                 # Height
        $bw.Write([byte]0)              # ColorCount
        $bw.Write([byte]0)              # Reserved
        $bw.Write([uint16]1)            # Planes
        $bw.Write([uint16]32)           # BitCount
        $bw.Write([uint32]$img.Data.Length)
        $bw.Write([uint32]$offset)
        $offset += $img.Data.Length
    }

    foreach ($img in $images) {
        $bw.Write([byte[]]$img.Data)
    }

    $bw.Flush()
    $bw.Dispose()
    $fs.Dispose()
}

$icoPath = Join-Path $scriptDir "app.ico"
Write-MultiResIco -OutPath $icoPath -Sizes @(16, 32, 48)
Write-Host "Generated icon: $icoPath"

$outExe = Join-Path $scriptDir "NetTray.exe"
$csFiles = Get-ChildItem -Path $scriptDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/platform:anycpu",
    "/utf8output",
    "/out:$outExe",
    "/win32manifest:app.manifest",
    "/win32icon:app.ico",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Management.dll",
    "/r:System.Web.Extensions.dll"
) + $csFiles

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $outExe
Write-Host "Build succeeded: $($fi.FullName) ($($fi.Length) bytes)"
