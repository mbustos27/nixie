<#
.SYNOPSIS
  Nixie 1.12.3 (the owner: "make these consistent make it the first one"): the player's Back 10 and Forward 10 icons, drawn
  in the line of the bar's first button (Previous, Segoe Fluent Icons E892 at 20): one 1.5 line, round ends, and the same
  ink box (about 16.5 x 18.2 in the 20 box). The font's line is 1.25 at 20 (1 per 16), but its text rendering draws it about
  1.55 wide (the gate's player-buttons check measures Previous's at 1.55 DIP); a geometry is drawn at its own width, so 1.5
  matches what the eye sees (1.25 measured 1.32: lighter than Previous).

.DESCRIPTION
  The strokes below (a circular arrow, its head, and "10") are widened with WPF's geometry (a 1.5 pen, round caps and joins)
  and printed as filled outlines in the path mini-language, for a PathIcon in ui\FluentFin\Controls\MpvPlayerControls.xaml
  (a PathIcon fills with the button's Foreground, as a FontIcon does, in every state). Back is the circular arrow turning
  left, its head at the top pointing left; Forward is the same arrow mirrored. The digits are never mirrored.

  Run it after changing a stroke, with -Write to put the two outlines into MpvPlayerControls.xaml (the Data of the PathIcons
  named SkipBackIcon and SkipForwardIcon). PlayerSeekIconTests reads the XAML's numbers: the ink box and that the digits are
  the same, unmirrored, in both.

.EXAMPLE
  powershell -NoProfile -File tools\icons\player-seek-icons.ps1 -Write
#>
[CmdletBinding()]
param([double]$Stroke = 1.5, [switch]$Write)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$inv = [Globalization.CultureInfo]::InvariantCulture

# the 20 x 20 box. The circle: centre (10, 10.85), radius 7.5; Forward's arrow runs clockwise from 55 degrees past 12 o'clock
# round to 12 o'clock, its head there pointing right (the clockwise tangent at the top)
$cx = 10.0; $cy = 10.85; $r = 7.5; $gap = 55.0; $arm = 1.7
$a = $gap * [math]::PI / 180
$sx = $cx + $r * [math]::Sin($a); $sy = $cy - $r * [math]::Cos($a)
$top = $cy - $r
function F([double]$v) { $v.ToString('0.###', $inv) }
$arc = "M $(F $sx),$(F $sy) A $(F $r),$(F $r) 0 1 1 $(F $cx),$(F $top)"
$head = "M $(F ($cx - $arm)),$(F ($top - $arm)) L $(F ($cx + 0.25)),$(F $top) L $(F ($cx - $arm)),$(F ($top + $arm))"
# "10" in the circle: the 1's stem at x 7.5 (on a pixel's middle at 100 %), its flag, and the 0 as an ellipse; 6.6 high
$dTop = $cy - 3.3; $dBottom = $cy + 3.3
$stem = 7.5
$one = "M $(F ($stem - 1.4)),$(F ($dTop + 1.3)) L $(F $stem),$(F $dTop) L $(F $stem),$(F $dBottom)"
$zx = $stem + 4.15
$zero = "M $(F $zx),$(F $dTop) A 1.8,3.3 0 1 1 $(F $zx),$(F $dBottom) A 1.8,3.3 0 1 1 $(F $zx),$(F $dTop) Z"

$pen = New-Object System.Windows.Media.Pen ([System.Windows.Media.Brushes]::Black), $Stroke
$pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'

function Outline([string[]]$strokes, [bool]$mirror) {
    $group = New-Object System.Windows.Media.GeometryGroup
    foreach ($s in $strokes) {
        $g = [System.Windows.Media.Geometry]::Parse($s).Clone()
        if ($mirror) { $g.Transform = New-Object System.Windows.Media.MatrixTransform (-1), 0, 0, 1, 20, 0 }
        $group.Children.Add($g.GetWidenedPathGeometry($pen, 0.04, 'Absolute'))
    }
    $group.FillRule = 'Nonzero'
    $o = $group.GetOutlinedPathGeometry(0.04, 'Absolute')
    $o
}

function Get-PathData([System.Windows.Media.PathGeometry]$g) {
    # the mini-language with 2 decimals (WPF prints 15 digits; a hundredth of a pixel is nothing at 20)
    $text = $g.ToString($inv)
    [regex]::Replace($text, '-?\d+\.\d+(E-?\d+)?', { param($m) ([double]::Parse($m.Value, $inv)).ToString('0.##', $inv) })
}

$digits = Outline @($one, $zero) $false
$out = @{}
foreach ($side in @(@{ Name = 'Back'; Mirror = $true }, @{ Name = 'Forward'; Mirror = $false })) {
    $arrow = Outline @($arc, $head) $side.Mirror
    $all = New-Object System.Windows.Media.PathGeometry
    $all.FillRule = 'Nonzero'
    foreach ($f in $arrow.Figures) { $all.Figures.Add($f.Clone()) }
    foreach ($f in $digits.Figures) { $all.Figures.Add($f.Clone()) }
    $b = $all.Bounds
    Write-Output ("{0}: ink {1} x {2} at ({3}, {4})" -f $side.Name, (F $b.Width), (F $b.Height), (F $b.X), (F $b.Y))
    $out[$side.Name] = Get-PathData $all
    Write-Output ("{0}Data: {1}" -f $side.Name, $out[$side.Name])
}

if ($Write) {
    $xaml = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\ui\FluentFin\Controls\MpvPlayerControls.xaml'))
    $text = [IO.File]::ReadAllText($xaml)
    foreach ($pair in @(@('SkipBackIcon', $out['Back']), @('SkipForwardIcon', $out['Forward']))) {
        $pattern = '(x:Name="' + $pair[0] + '"[^>]*?\sData=")[^"]*(")'
        if (-not [regex]::IsMatch($text, $pattern)) { throw "no PathIcon named $($pair[0]) with a Data in $xaml" }
        $data = $pair[1]
        $text = [regex]::Replace($text, $pattern, { param($m) $m.Groups[1].Value + $data + $m.Groups[2].Value })
    }
    [IO.File]::WriteAllText($xaml, $text, (New-Object Text.UTF8Encoding $false))
    Write-Output "written: $xaml"
}
