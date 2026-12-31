<#
.SYNOPSIS
Draws the app's icon, a key with coloured light under it, in every size that Windows wants, into src/Clipper.App/Assets.

.DESCRIPTION
The drawing is only in this script. It is this project's own: nothing in it comes from Corsair. Run it after changing it, and commit the images.
#>
[CmdletBinding()]
param([string]$Folder)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not $Folder) { $Folder = Join-Path $PSScriptRoot '..\src\Clipper.App\Assets' }
$Folder = (Resolve-Path $Folder).Path

function Get-RoundedShape([single]$X, [single]$Y, [single]$Width, [single]$Height, [single]$Radius) {
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $side = 2 * $Radius
    $path.AddArc($X, $Y, $side, $side, 180, 90)
    $path.AddArc($X + $Width - $side, $Y, $side, $side, 270, 90)
    $path.AddArc($X + $Width - $side, $Y + $Height - $side, $side, $side, 0, 90)
    $path.AddArc($X, $Y + $Height - $side, $side, $side, 90, 90)
    $path.CloseFigure()
    $path
}

# Draws in a square of 256 by 256.
function Add-Key([Drawing.Graphics]$Graphics, [bool]$IsSmall) {
    $light = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.RectangleF]::new(20, 160, 216, 80), [Drawing.Color]::Red, [Drawing.Color]::Blue, [single]0)
    $colours = [Drawing.Drawing2D.ColorBlend]::new(5)
    $colours.Colors = '#FF4D6D', '#FFB020', '#2ED9A3', '#3D8BFF', '#9B5CFF' | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_) }
    $colours.Positions = [single[]](0, 0.25, 0.5, 0.75, 1)
    $light.InterpolationColors = $colours
    $Graphics.FillPath($light, (Get-RoundedShape 20 168 216 64 30))

    # The mark on the key is bigger in small sizes, or it would disappear.
    $mark = if ($IsSmall) { Get-RoundedShape 88 114 80 22 11 } else { Get-RoundedShape 100 124 56 12 6 }
    foreach ($part in @('#4A5B7E', (Get-RoundedShape 20 24 216 182 40)), @('#7285AD', (Get-RoundedShape 46 38 164 128 28)), @('#FFFFFF', $mark)) {
        $brush = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($part[0]))
        $Graphics.FillPath($brush, $part[1])
        $brush.Dispose()
    }
}

# An image with the key in its middle. It is drawn four times as big and made smaller, which gives smoother edges.
function New-Image([int]$Width, [int]$Height, [int]$Key) {
    $big = [Drawing.Bitmap]::new($Key * 4, $Key * 4)
    $graphics = [Drawing.Graphics]::FromImage($big)
    $graphics.SmoothingMode = 'AntiAlias'
    $graphics.ScaleTransform($Key / 64, $Key / 64)
    Add-Key $graphics ($Key -le 32)
    $graphics.Dispose()

    $image = [Drawing.Bitmap]::new($Width, $Height)
    $graphics = [Drawing.Graphics]::FromImage($image)
    $graphics.InterpolationMode = 'HighQualityBicubic'
    $graphics.PixelOffsetMode = 'HighQuality'
    $edges = [Drawing.Imaging.ImageAttributes]::new()
    $edges.SetWrapMode('TileFlipXY')
    $graphics.DrawImage($big, [Drawing.Rectangle]::new([int](($Width - $Key) / 2), [int](($Height - $Key) / 2), $Key, $Key), 0, 0, $big.Width, $big.Height, 'Pixel', $edges)
    $graphics.Dispose()
    $big.Dispose()
    $image
}

function Save-Image([string]$Name, [int]$Width, [int]$Height, [int]$Key) {
    $image = New-Image $Width $Height $Key
    $image.Save((Join-Path $Folder $Name), [Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
}

# One entry of the .ico file: a PNG for the biggest, and rows of pixels from the bottom up for the others, which every program can read.
function Get-IconEntry([int]$Size) {
    $image = New-Image $Size $Size $Size
    $stream = [IO.MemoryStream]::new()
    if ($Size -ge 256) { $image.Save($stream, [Drawing.Imaging.ImageFormat]::Png) }
    else {
        $writer = [IO.BinaryWriter]::new($stream)
        foreach ($number in 40, $Size, (2 * $Size)) { $writer.Write([int]$number) }
        $writer.Write([int16]1); $writer.Write([int16]32)
        foreach ($number in 0, 0, 0, 0, 0, 0) { $writer.Write([int]$number) }
        for ($y = $Size - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $Size; $x++) { $writer.Write($image.GetPixel($x, $y).ToArgb()) } }
        $writer.Write([byte[]]::new([Math]::Ceiling($Size / 32) * 4 * $Size)) # the old mask, which isn't needed with transparency
    }
    $image.Dispose()
    , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$entries = @($sizes | ForEach-Object { , (Get-IconEntry $_) })
$file = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $Folder 'AppIcon.ico')))
foreach ($number in 0, 1, $sizes.Count) { $file.Write([int16]$number) }
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256) # 0 means 256
    $file.Write($side); $file.Write($side); $file.Write([int16]0)
    $file.Write([int16]1); $file.Write([int16]32); $file.Write([int]$entries[$i].Length); $file.Write([int]$offset)
    $offset += $entries[$i].Length
}
$entries | ForEach-Object { $file.Write([byte[]]$_) }
$file.Dispose()

Save-Image 'LockScreenLogo.scale-200.png' 48 48 48
Save-Image 'SplashScreen.scale-200.png' 1240 600 256
Save-Image 'Square150x150Logo.scale-200.png' 300 300 160
Save-Image 'Wide310x150Logo.scale-200.png' 620 300 160
Save-Image 'Square44x44Logo.scale-200.png' 88 88 88
Save-Image 'StoreLogo.png' 50 50 50
foreach ($size in 16, 24, 32, 48, 256) {
    foreach ($kind in 'unplated', 'lightunplated') { Save-Image "Square44x44Logo.targetsize-${size}_altform-$kind.png" $size $size $size }
}
