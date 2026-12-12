# Makes the image fixtures of Luno.Linux.Tests: the same 8 by 8 picture of
# four quadrants in the formats the decoder asks gdk-pixbuf for, and a
# picture with translucent pixels. Run on Windows, with System.Drawing:
#
#   powershell -File tools/gen/make_images.ps1
#
# What it writes is committed: a new picture needs this run again.
param([string]$Output = "$PSScriptRoot/../../tests/Luno.Linux.Tests/Images")

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force -Path $Output | Out-Null

$quadrants = New-Object System.Drawing.Bitmap 8, 8
for ($y = 0; $y -lt 8; $y++) {
    for ($x = 0; $x -lt 8; $x++) {
        $color = if ($y -lt 4) { if ($x -lt 4) { [System.Drawing.Color]::Red } else { [System.Drawing.Color]::Lime } }
                 else { if ($x -lt 4) { [System.Drawing.Color]::Blue } else { [System.Drawing.Color]::White } }
        $quadrants.SetPixel($x, $y, $color)
    }
}
# The JPEG is written as well as it can be: the decoder test allows for what the format loses.
$encoder = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$parameters = New-Object System.Drawing.Imaging.EncoderParameters 1
$parameters.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality, [long]100)
$quadrants.Save((Join-Path $Output 'quadrants.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
$quadrants.Save((Join-Path $Output 'quadrants.gif'), [System.Drawing.Imaging.ImageFormat]::Gif)
$quadrants.Save((Join-Path $Output 'quadrants.tif'), [System.Drawing.Imaging.ImageFormat]::Tiff)
$quadrants.Save((Join-Path $Output 'quadrants.jpg'), $encoder, $parameters)
$quadrants.Dispose()

# Four pixels: red at half opacity, green at none, blue at all, and a dark one at all.
$alpha = New-Object System.Drawing.Bitmap 4, 1, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$alpha.SetPixel(0, 0, [System.Drawing.Color]::FromArgb(128, 255, 0, 0))
$alpha.SetPixel(1, 0, [System.Drawing.Color]::FromArgb(0, 0, 255, 0))
$alpha.SetPixel(2, 0, [System.Drawing.Color]::FromArgb(255, 0, 0, 255))
$alpha.SetPixel(3, 0, [System.Drawing.Color]::FromArgb(255, 10, 20, 30))
$alpha.Save((Join-Path $Output 'alpha.tif'), [System.Drawing.Imaging.ImageFormat]::Tiff)
$alpha.Dispose()

Get-ChildItem $Output | ForEach-Object { "{0,-18} {1,5} bytes" -f $_.Name, $_.Length }
