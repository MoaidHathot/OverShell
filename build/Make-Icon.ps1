<#
.SYNOPSIS
  Renders the OverShell application icon and packs it into src/OverShell.App/Assets/OverShell.ico.

.DESCRIPTION
  Orbit: a prompt inside an open O, with a single point of activity. Drawn
  with WPF geometry at every size (16, 20, 24, 32, 40, 48, 64, 128, 256) rather than
  scaled from one bitmap, so the small sizes stay crisp; the .ico stores the 256 px frame
  as PNG (Vista+ convention) and the rest as 32-bit BGRA bitmaps.

  The two paths and colours come from brand/orbit.svg. Run after changing the mark.
  Needs only PowerShell 7 with WPF (Windows).
#>
[CmdletBinding()]
param(
    [string] $Output = (Join-Path $PSScriptRoot '..\src\OverShell.App\Assets\OverShell.ico'),
    [string] $PreviewPng,
    [string] $PackagePng = (Join-Path $PSScriptRoot '..\brand\overshell.png')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$mark = ([xml](Get-Content (Join-Path $PSScriptRoot '../brand/orbit.svg') -Raw)).svg

function Draw-Mark([int] $size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 64, $size / 64))
    $dc.DrawRoundedRectangle($mark.rect.fill, $null, [Windows.Rect]::new(0, 0, 64, 64), $mark.rect.rx, $mark.rect.rx)
    foreach ($path in $mark.path) {
        $width = [double]$path.'stroke-width'
        if ($size -le 20) { $width += 0.8 }
        $pen = [Windows.Media.Pen]::new($path.stroke, $width)
        $pen.StartLineCap = $pen.EndLineCap = $pen.LineJoin = 'Round'
        $dc.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse($path.d))
    }
    $dot = $mark.circle
    $dc.DrawEllipse($dot.fill, $null, [Windows.Point]::new($dot.cx, $dot.cy), $dot.r, $dot.r)
    $dc.Pop()

    $dc.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    return $bitmap
}

function Encode-Png([Windows.Media.Imaging.BitmapSource] $bitmap) {
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $ms = [IO.MemoryStream]::new(); $encoder.Save($ms); return ,$ms.ToArray()
}

function Encode-Bmp32([Windows.Media.Imaging.BitmapSource] $bitmap) {
    # ICO "BMP" frame: BITMAPINFOHEADER with doubled height, bottom-up BGRA pixels, then a 1-bpp AND mask (all zero: alpha rules).
    $w = $bitmap.PixelWidth; $h = $bitmap.PixelHeight
    $converted = [Windows.Media.Imaging.FormatConvertedBitmap]::new($bitmap, [Windows.Media.PixelFormats]::Bgra32, $null, 0)
    $stride = $w * 4; $pixels = [byte[]]::new($stride * $h); $converted.CopyPixels($pixels, $stride, 0)
    $maskStride = [int]([Math]::Ceiling($w / 32.0) * 4)
    $ms = [IO.MemoryStream]::new(); $bw = [IO.BinaryWriter]::new($ms)
    $bw.Write([int32]40); $bw.Write([int32]$w); $bw.Write([int32]($h * 2)); $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int32]0); $bw.Write([int32]($stride * $h + $maskStride * $h)); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0)
    for ($y = $h - 1; $y -ge 0; $y--) { $bw.Write($pixels, $y * $stride, $stride) }
    $bw.Write([byte[]]::new($maskStride * $h))
    $bw.Flush(); return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($size in $sizes) {
    $bmp = Draw-Mark $size
    [byte[]] $data = if ($size -ge 256) { Encode-Png $bmp } else { Encode-Bmp32 $bmp }
    [pscustomobject]@{ Size = $size; Data = $data; Bitmap = $bmp }
}

New-Item -ItemType Directory -Force (Split-Path -Parent $Output) | Out-Null
$ms = [IO.MemoryStream]::new(); $bw = [IO.BinaryWriter]::new($ms)
$bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $dim = if ($f.Size -ge 256) { 0 } else { $f.Size }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int32]$f.Data.Length); $bw.Write([int32]$offset)
    $offset += $f.Data.Length
}
foreach ($f in $frames) { $bw.Write([byte[]]$f.Data) }
$bw.Flush(); [IO.File]::WriteAllBytes($Output, $ms.ToArray())
"wrote $Output ($([int]($ms.Length / 1KB)) KB, sizes $($sizes -join ', '))"
[IO.File]::WriteAllBytes($PackagePng, (Encode-Png (Draw-Mark 128)))

if ($PreviewPng) {
    # A contact sheet of every size on the chrome colour, for a look.
    $panel = [Windows.Controls.StackPanel]::new(); $panel.Orientation = 'Horizontal'; $panel.Background = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(0x30, 0x34, 0x3C))
    foreach ($f in $frames) { $img = [Windows.Controls.Image]::new(); $img.Source = $f.Bitmap; $img.Width = $f.Size; $img.Height = $f.Size; $img.Margin = '10'; $img.VerticalAlignment = 'Bottom'; [Windows.Media.RenderOptions]::SetBitmapScalingMode($img, 'NearestNeighbor'); $panel.Children.Add($img) | Out-Null }
    $panel.Measure([Windows.Size]::new(4000, 400)); $panel.Arrange([Windows.Rect]::new(0, 0, $panel.DesiredSize.Width, $panel.DesiredSize.Height)); $panel.UpdateLayout()
    $rtb = [Windows.Media.Imaging.RenderTargetBitmap]::new([int]$panel.ActualWidth, [int]$panel.ActualHeight, 96, 96, [Windows.Media.PixelFormats]::Pbgra32); $rtb.Render($panel)
    [IO.File]::WriteAllBytes($PreviewPng, (Encode-Png $rtb)); "preview $PreviewPng"
}
