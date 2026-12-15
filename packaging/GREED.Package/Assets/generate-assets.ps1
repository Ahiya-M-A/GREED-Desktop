Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class GreedIconNativeMethods { [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr handle); }'

$assetDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
$background = [System.Drawing.Color]::FromArgb(255, 16, 18, 22)
$accent = [System.Drawing.Color]::FromArgb(255, 67, 221, 203)
$white = [System.Drawing.Color]::FromArgb(255, 241, 245, 249)
$muted = [System.Drawing.Color]::FromArgb(255, 148, 163, 184)

function New-GreedAsset([string]$name, [int]$width, [int]$height, [bool]$wide) {
    $bitmap = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $graphics.Clear($background)
    $scale = [Math]::Min($width, $height) / 150.0
    $markSize = [int](108 * $scale)
    $markFont = New-Object System.Drawing.Font('Segoe UI', [single](112 * $scale), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $markFormat = New-Object System.Drawing.StringFormat
    $markFormat.Alignment = [System.Drawing.StringAlignment]::Center
    $markFormat.LineAlignment = [System.Drawing.StringAlignment]::Center

    if ($wide) {
        $markFont.Dispose()
        $markFont = New-Object System.Drawing.Font('Segoe UI', [single](92 * $scale), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $markRectangle = New-Object System.Drawing.RectangleF([single](8 * $scale), [single](($height - 122 * $scale) / 2), [single](122 * $scale), [single](122 * $scale))
        $textX = 145 * $scale
        $wordFont = New-Object System.Drawing.Font('Segoe UI Semibold', [single](33 * $scale), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $tagFont = New-Object System.Drawing.Font('Segoe UI', [single](10 * $scale), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
        $graphics.DrawString('GREED', $wordFont, (New-Object System.Drawing.SolidBrush($white)), [single]$textX, [single](($height - 45 * $scale) / 2 - 5 * $scale))
        $graphics.DrawString('DEVICE CONNECTIVITY', $tagFont, (New-Object System.Drawing.SolidBrush($muted)), [single]$textX, [single](($height + 27 * $scale) / 2))
        $wordFont.Dispose()
        $tagFont.Dispose()
    } else {
        $markRectangle = New-Object System.Drawing.RectangleF([single](($width - $markSize) / 2), [single](($height - $markSize) / 2 - 4 * $scale), [single]$markSize, [single]$markSize)
    }

    $graphics.DrawString('G', $markFont, (New-Object System.Drawing.SolidBrush($accent)), $markRectangle, $markFormat)
    $barWidth = [single](27 * $scale)
    $barHeight = [single](7 * $scale)
    $barX = [single]($markRectangle.X + $markRectangle.Width * 0.52)
    $barY = [single]($markRectangle.Y + $markRectangle.Height * 0.54)
    $graphics.FillRectangle((New-Object System.Drawing.SolidBrush($background)), $barX, $barY, $barWidth, $barHeight)
    $graphics.FillRectangle((New-Object System.Drawing.SolidBrush($accent)), $barX, $barY, [single](22 * $scale), $barHeight)

    $bitmap.Save((Join-Path $assetDirectory $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $markFont.Dispose()
    $markFormat.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}

New-GreedAsset 'Square44x44Logo.png' 44 44 $false
New-GreedAsset 'Square150x150Logo.png' 150 150 $false
New-GreedAsset 'Square310x310Logo.png' 310 310 $false
New-GreedAsset 'Wide310x150Logo.png' 310 150 $true
New-GreedAsset 'StoreLogo.png' 50 50 $false

$iconSource = [System.Drawing.Bitmap]::FromFile((Join-Path $assetDirectory 'Square310x310Logo.png'))
$iconBitmap = New-Object System.Drawing.Bitmap(256, 256, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$iconGraphics = [System.Drawing.Graphics]::FromImage($iconBitmap)
$iconGraphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$iconGraphics.DrawImage($iconSource, 0, 0, 256, 256)
$iconGraphics.Dispose()
$iconHandle = $iconBitmap.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($iconHandle)
$iconStream = [System.IO.File]::Create((Join-Path $assetDirectory 'GREED.ico'))
$icon.Save($iconStream)
$iconStream.Dispose()
$icon.Dispose()
$iconBitmap.Dispose()
$iconSource.Dispose()
[void][GreedIconNativeMethods]::DestroyIcon($iconHandle)
