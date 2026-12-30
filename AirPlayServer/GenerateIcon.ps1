# Renders BrandMark from Brand.xaml (made by scripts/brand.py) as aloe.ico and
# as the icon of the iPhone app.
param(
    [string]$IconPath = (Join-Path $PSScriptRoot 'aloe.ico'),
    [string]$PhoneIconPath = (Join-Path $PSScriptRoot '..\ios\App\Assets.xcassets\AppIcon.appiconset\AppIcon.png')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$reader = [System.Xml.XmlReader]::Create((Join-Path $PSScriptRoot 'Brand.xaml'))
$mark = [System.Windows.Markup.XamlReader]::Load($reader)['BrandMark']
$reader.Close()

# Corners as in the app: large at the upper left and lower right. iOS cuts its
# own corners and wants no transparency.
function New-Frame([int]$Size, [bool]$Rounded) {
    $visual = [System.Windows.Media.DrawingVisual]::new()
    $context = $visual.RenderOpen()
    $area = [System.Windows.Rect]::new(0, 0, $Size, $Size)
    if ($Rounded) {
        $context.PushClip([System.Windows.Media.RectangleGeometry]::new($area, $Size * 0.22, $Size * 0.22))
    }
    $context.DrawImage($mark, $area)
    $context.Close()
    $bitmap = [System.Windows.Media.Imaging.RenderTargetBitmap]::new($Size, $Size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $source = $bitmap
    if (-not $Rounded) {
        $source = [System.Windows.Media.Imaging.FormatConvertedBitmap]::new($bitmap, [System.Windows.Media.PixelFormats]::Bgr24, $null, 0)
    }
    $encoder = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($source))
    $stream = [System.IO.MemoryStream]::new()
    $encoder.Save($stream)
    return , $stream.ToArray()
}

[System.IO.File]::WriteAllBytes($PhoneIconPath, (New-Frame 1024 $false))

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$frames = foreach ($size in $sizes) { [PSCustomObject]@{ Size = $size; Bytes = New-Frame $size $true } }
$stream = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($stream)
$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$frames.Count)
[UInt32]$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $dimension = [byte]($frame.Size % 256)
    $writer.Write($dimension)
    $writer.Write($dimension)
    $writer.Write([UInt16]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$frame.Bytes.Length)
    $writer.Write($offset)
    $offset += [UInt32]$frame.Bytes.Length
}
foreach ($frame in $frames) {
    $writer.Write([byte[]]$frame.Bytes)
}
$writer.Flush()
[System.IO.File]::WriteAllBytes($IconPath, $stream.ToArray())
Get-Item -LiteralPath $IconPath, $PhoneIconPath | Select-Object Name, Length
