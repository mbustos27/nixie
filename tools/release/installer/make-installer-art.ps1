<#
  Draws the installer's two pictures with System.Drawing (no stock art) and writes 24-bit BMPs, which is what Windows
  Installer shows:
    <Out>\Banner.bmp  493x58   the strip across the top of the middle pages: plain white (black text goes over its left
                               side), the tube's block at its right end
    <Out>\Dialog.bmp  493x312  the welcome and finish pages: the side panel on the left 164 px, the page plain white
  1.13 brand (the owner's "3 plus 4", 2026-12-09): no sunset any more. The side panel and the banner's block are the logo's
  own: the nixie tube on its warm charcoal plate in its amber glow, standing on one thin amber horizon line. They are drawn by
  tools\icons\make_icons.py from the logo's master (panel-dialog.png, panel-banner.png beside this script, committed with
  it). The page is plain white, as Windows' own dialogs are, so it meets Windows' button bar under it as one window.
  Usage: make-installer-art.ps1 -Out <folder>
#>
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
function C([int]$a, [int]$r, [int]$g, [int]$b) { [System.Drawing.Color]::FromArgb($a, $r, $g, $b) }
function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    return @($bmp, $g)
}
# a panel pixel for pixel, whatever DPI its file names (GDI+ would scale it to that)
function Copy-Panel($g, $image, [int]$x) {
    $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    $g.DrawImage($image, (New-Object System.Drawing.Rectangle $x, 0, $image.Width, $image.Height), 0, 0, $image.Width, $image.Height, [System.Drawing.GraphicsUnit]::Pixel)
}
function Read-Panel([string]$name) {
    $path = Join-Path $PSScriptRoot $name
    if (-not (Test-Path -LiteralPath $path)) { throw "no $name beside this script (tools\icons\make_icons.py writes it)" }
    return [System.Drawing.Image]::FromFile((Resolve-Path -LiteralPath $path).Path)
}
$Page = C 255 0xFF 0xFF 0xFF      # the page: plain white

# --- Dialog.bmp: the side panel at its own size (164 x 312), pixel for pixel, the page white beside it
$panel = Read-Panel 'panel-dialog.png'
if ($panel.Width -ne 164 -or $panel.Height -ne 312) { throw "panel-dialog.png is $($panel.Width)x$($panel.Height), not 164x312" }
$bmp, $g = New-Canvas 493 312
$g.Clear($Page)
Copy-Panel $g $panel 0
$g.Dispose(); $bmp.Save((Join-Path $Out 'Dialog.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp); $bmp.Dispose()

# --- Banner.bmp: white, the tube's block (80 x 58) at its right end
$block = Read-Panel 'panel-banner.png'
if ($block.Width -ne 80 -or $block.Height -ne 58) { throw "panel-banner.png is $($block.Width)x$($block.Height), not 80x58" }
$bmp, $g = New-Canvas 493 58
$g.Clear($Page)
Copy-Panel $g $block (493 - 80)
$g.Dispose(); $bmp.Save((Join-Path $Out 'Banner.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp); $bmp.Dispose()
$panel.Dispose(); $block.Dispose()
Write-Host "wrote $Out\Banner.bmp and $Out\Dialog.bmp"
