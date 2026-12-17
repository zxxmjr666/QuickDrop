$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

# 1. Generate multi-size PNG-backed app.ico (32x32 & 256x256) if not exists
$icoPath = Join-Path $root "app.ico"
Add-Type -AssemblyName System.Drawing

function New-IconPngBytes([int]$sz) {
    $bmp = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($sz * 0.05)
    $w = [float]($sz - $pad * 2)
    $r = [float]($sz * 0.24)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)),
        (New-Object System.Drawing.PointF($sz, $sz)),
        [System.Drawing.Color]::FromArgb(255, 30, 64, 175),
        [System.Drawing.Color]::FromArgb(255, 59, 130, 246)
    )
    $g.FillPath($brush, $path)

    $pts = @(
        (New-Object System.Drawing.PointF(($sz * 0.56), ($sz * 0.16))),
        (New-Object System.Drawing.PointF(($sz * 0.28), ($sz * 0.54))),
        (New-Object System.Drawing.PointF(($sz * 0.48), ($sz * 0.54))),
        (New-Object System.Drawing.PointF(($sz * 0.42), ($sz * 0.84))),
        (New-Object System.Drawing.PointF(($sz * 0.72), ($sz * 0.44))),
        (New-Object System.Drawing.PointF(($sz * 0.52), ($sz * 0.44)))
    )
    $g.FillPolygon([System.Drawing.Brushes]::White, $pts)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    $brush.Dispose()
    $path.Dispose()
    $g.Dispose()
    $bmp.Dispose()
    return ,$bytes
}

$png32 = New-IconPngBytes 32
$png256 = New-IconPngBytes 256

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
# ICONDIR: Reserved(2)=0, Type(2)=1, Count(2)=2
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]2)

$offset1 = 6 + 16 * 2
$offset2 = $offset1 + $png32.Length

# Entry 1: 32x32
$bw.Write([byte]32); $bw.Write([byte]32); $bw.Write([byte]0); $bw.Write([byte]0)
$bw.Write([uint16]1); $bw.Write([uint16]32)
$bw.Write([uint32]$png32.Length); $bw.Write([uint32]$offset1)

# Entry 2: 256x256 (0 means 256 in ICO format)
$bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0)
$bw.Write([uint16]1); $bw.Write([uint16]32)
$bw.Write([uint32]$png256.Length); $bw.Write([uint32]$offset2)

$bw.Write($png32)
$bw.Write($png256)
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

# 2. Compile single-file native WPF executable
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
$wpf = Join-Path $fw "WPF"
$outExe = Join-Path $root "QuickDrop.exe"

$sources = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" | Select-Object -ExpandProperty FullName

& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    "/out:$outExe" `
    "/win32icon:$icoPath" `
    "/r:$wpf\PresentationFramework.dll" `
    "/r:$wpf\PresentationCore.dll" `
    "/r:$wpf\WindowsBase.dll" `
    "/r:$fw\System.Xaml.dll" `
    "/r:$fw\System.dll" `
    "/r:$fw\System.Core.dll" `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $outExe
Write-Output "SUCCESS: Built $($fi.FullName) ($([math]::Round($fi.Length / 1KB, 1)) KB)"
