<#
.SYNOPSIS
Draws the app's icon, a dragonfly on a key, in every size that Windows wants, into src/Tombo.App/Assets.

.DESCRIPTION
The drawing is only in this script. It is this project's own: nothing in it comes from Corsair. Run it after changing it, and commit the images.
#>
[CmdletBinding()]
param([string]$Folder)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not $Folder) { $Folder = Join-Path $PSScriptRoot '..\src\Tombo.App\Assets' }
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

# A wing that starts at the body and points to an angle. It is widest near its end.
function Get-Wing([single]$X, [single]$Y, [single]$Length, [single]$Width, [single]$Angle) {
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $half = $Width / 2
    $path.AddBezier(0, 0, $Length * 0.35, -$half * 0.9, $Length * 0.6, -$half * 1.25, $Length * 0.86, -$half)
    $path.AddBezier($Length * 0.86, -$half, $Length * 1.06, -$half * 0.7, $Length * 1.04, $half * 0.75, $Length * 0.84, $half)
    $path.AddBezier($Length * 0.84, $half, $Length * 0.55, $half * 1.1, $Length * 0.3, $half * 0.5, 0, 0)
    $path.CloseFigure()
    $turn = [Drawing.Drawing2D.Matrix]::new()
    $turn.Translate($X, $Y)
    $turn.Rotate($Angle)
    $path.Transform($turn)
    $path
}

# Draws in a square of 256 by 256: a key, and on it a dragonfly (tombo in Japanese) with wings in the colours of the keyboard's light.
function Add-Drawing([Drawing.Graphics]$Graphics, [bool]$IsSmall) {
    $parts = @(, @('#27324A', (Get-RoundedShape 8 8 240 240 52)))
    if (-not $IsSmall) { $parts += , @('#34425F', (Get-RoundedShape 24 18 208 204 40)) } # the top of the key

    # Wider and without the finer parts in small sizes, or it would disappear.
    $length, $width, $body = if ($IsSmall) { 108, 50, 26 } else { 90, 36, 15 }
    $parts += , @('#FF4D6D', (Get-Wing 128 88 $length $width 197))
    $parts += , @('#9B5CFF', (Get-Wing 128 88 $length $width -17))
    $parts += , @('#FFB020', (Get-Wing 128 100 ($length * 0.9) $width 159))
    $parts += , @('#2EC4E6', (Get-Wing 128 100 ($length * 0.9) $width 21))
    $parts += , @('#FFFFFF', (Get-RoundedShape (128 - $body / 2) 66 $body 146 ($body / 2 - 0.1)))
    if (-not $IsSmall) {
        $parts += , @('#FFFFFF', (Get-RoundedShape 115 70 26 46 12.9))
        $parts += , @('#FFFFFF', (Get-RoundedShape 111 44 34 24 11.9))
    }
    else { $parts += , @('#FFFFFF', (Get-RoundedShape 106 34 44 38 18.9)) }

    foreach ($part in $parts) {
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
    Add-Drawing $graphics ($Key -le 32)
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
