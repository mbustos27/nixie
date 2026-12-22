# Nixie 1.22 (accessibility audit, PL-1): the player's seek bar became a SpokenTimeSlider (a Slider whose automation peer says the
# time). This proves on screen that it looks as the plain Slider did, in the layout theme NIXIE_LAYOUT names, and reads what a
# screen reader is told. Run it twice per theme, on the build before the change and on the build after, into one folder:
#   $env:NIXIE_LAYOUT = '<Classic|DriveIn|Cinematic|Editorial>'
#   $env:A11Y_SEEK_SHOTS = '<a folder both runs share>'; $env:A11Y_SEEK_LABEL = 'before'   (then 'after')
#   run-offscreen.ps1 ... -Script season,play -Then offscreen\then-122-seekshots.ps1
# Each run saves <theme>-<label>-seek.png (the bar at rest, at 60%) and <theme>-<label>-seek-focus.png (with the keyboard on it),
# cut from the window's picture at the bar's own rectangle plus 12 px around, and <theme>-<label>-seek.txt (its size and what
# UI Automation says). The 'after' run compares with the 'before' files when they are there:
#   - the same rectangle size, to the pixel;
#   - at most 1% of the pixels differ by more than 24 in a channel, at rest and focused (the video behind the bar is paused at
#     the same frame in both; the allowance is for its compression, not for a restyle: a lost fill or thumb is 5% and more);
#   - 'after' only: the bar's text value is a time in words ("... of ..."), not a number.
# Dot-sourced by drive.ps1 after the play step. Every name starts with sk / Sk. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
Add-Type -AssemblyName System.Drawing
$skTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$skLabel = if ($env:A11Y_SEEK_LABEL) { $env:A11Y_SEEK_LABEL } else { 'after' }
$skDir = $env:A11Y_SEEK_SHOTS
if (-not $skDir) { throw 'A11Y_SEEK_SHOTS is not set: a folder the before and the after run share' }
New-Item -ItemType Directory -Force $skDir | Out-Null
function Sk-Path([string]$Label, [string]$Part) { Join-Path $skDir ("{0}-{1}-{2}" -f $skTheme.ToLowerInvariant(), $Label, $Part) }
function Sk-Bar { $b = Find-Ui -Id 'SeekBar'; if (-not $b) { $b = Find-Ui -Name 'Seek' -Type 'Slider' }; $b }
# the bar's rectangle plus 12 px around, cut from a picture of the window, saved as $File; the rectangle "WxH"
function Sk-Cut([string]$ShotName, [string]$File) {
    $bar = Sk-Bar
    if (-not $bar) { return $null }
    Shot $ShotName
    if (-not $shots.ContainsKey($ShotName)) { return $null }
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
    $r = [OffscreenUi]::RectOf($bar)
    $whole = [System.Drawing.Bitmap]::FromFile($shots[$ShotName])
    try {
        $x = [Math]::Max(0, [int]($r.X - $win.X) - 12); $y = [Math]::Max(0, [int]($r.Y - $win.Y) - 12)
        $w = [Math]::Min($whole.Width - $x, [int]$r.Width + 24); $h = [Math]::Min($whole.Height - $y, [int]$r.Height + 24)
        $cut = $whole.Clone((New-Object System.Drawing.Rectangle $x, $y, $w, $h), $whole.PixelFormat)
        try { $cut.Save($File, [System.Drawing.Imaging.ImageFormat]::Png) } finally { $cut.Dispose() }
    } finally { $whole.Dispose() }
    "{0}x{1}" -f [int]$r.Width, [int]$r.Height
}
# the share of pixels (0..1) that differ by more than $Tolerance in a channel; -1 when the pictures differ in size
function Sk-Differ([string]$A, [string]$B, [int]$Tolerance = 24) {
    $a = [System.Drawing.Bitmap]::FromFile($A); $b = [System.Drawing.Bitmap]::FromFile($B)
    try {
        if ($a.Width -ne $b.Width -or $a.Height -ne $b.Height) { return -1 }
        $n = 0
        for ($y = 0; $y -lt $a.Height; $y++) {
            for ($x = 0; $x -lt $a.Width; $x++) {
                $p = $a.GetPixel($x, $y); $q = $b.GetPixel($x, $y)
                if ([Math]::Abs($p.R - $q.R) -gt $Tolerance -or [Math]::Abs($p.G - $q.G) -gt $Tolerance -or [Math]::Abs($p.B - $q.B) -gt $Tolerance) { $n++ }
            }
        }
        $n / [double]($a.Width * $a.Height)
    } finally { $a.Dispose(); $b.Dispose() }
}

$skBar = Wait-Until { Sk-Bar } -Seconds 15 -PollMs 200
Check "seek122 $skTheme $skLabel | the seek bar is there, a slider named Seek" ($skBar -and $skBar.Current.Name -eq 'Seek' -and $skBar.Current.ControlType -eq [System.Windows.Automation.ControlType]::Slider) "$(if ($skBar) { "$($skBar.Current.Name), $($skBar.Current.ControlType.ProgrammaticName), class $($skBar.Current.ClassName)" })"
if ($skBar) {
    # paused, at 60%: the same frame behind the bar in both runs
    $skPause = Find-Ui -Id 'PlayPauseButton'
    if ($skPause -and $skPause.Current.Name -like 'Pause*') { [void](Invoke-Element $skPause); Start-Sleep -Milliseconds 600 }
    $skRange = $null
    if ($skBar.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$skRange) -and $skRange.Current.Maximum -gt 0) {
        try { $skRange.SetValue([Math]::Floor($skRange.Current.Maximum * 0.6)) } catch { Say "seek bar: SetValue refused ($($_.Exception.Message))" }
    }
    Check "seek122 $skTheme $skLabel | the bar still takes its number (the range value), for tools that set it" ([bool]$skRange -and $skRange.Current.Value -gt 0) "$(if ($skRange) { "$($skRange.Current.Value) of $($skRange.Current.Maximum)" })"
    Start-Sleep -Milliseconds 1500
    $skSize = Sk-Cut "seek122-$skLabel-rest" (Sk-Path $skLabel 'seek.png')
    [void][OffscreenUi]::SetFocus((Sk-Bar)); Start-Sleep -Milliseconds 700
    $skFocused = Focused-Element
    $skSizeFocus = Sk-Cut "seek122-$skLabel-focus" (Sk-Path $skLabel 'seek-focus.png')
    $skText = $null; $skValue = ''
    if ((Sk-Bar).TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$skText)) { $skValue = $skText.Current.Value }
    [IO.File]::WriteAllLines((Sk-Path $skLabel 'seek.txt'), @("size=$skSize", "focused=$(if ($skFocused) { $skFocused.name })", "class=$((Sk-Bar).Current.ClassName)", "value=$skValue"))
    Check "seek122 $skTheme $skLabel | the bar's picture is saved, at rest and with the keyboard on it" ([bool]$skSize -and [bool]$skSizeFocus -and (Test-Path -LiteralPath (Sk-Path $skLabel 'seek.png'))) "$skSize"
    Check "seek122 $skTheme $skLabel | the keyboard can be put on the bar" ($skFocused -and $skFocused.name -eq 'Seek') "$(if ($skFocused) { $skFocused.name } else { 'nothing' })"

    if ($skLabel -eq 'after') {
        Check "seek122 $skTheme after | a screen reader is told a time in words, not a number" ($skValue -match '^\d+ (hour|minute|second)s?( \d+ (minute|second)s?)*( of \d+ (hour|minute|second)s?.*)?$' -and $skValue -notmatch '^\d+(\.\d+)?$') "'$skValue'"
        Check "seek122 $skTheme after | with the length" ($skValue -like '* of *') "'$skValue'"
        if (Test-Path -LiteralPath (Sk-Path 'before' 'seek.txt')) {
            $skWas = @{}; Get-Content -LiteralPath (Sk-Path 'before' 'seek.txt') | ForEach-Object { $k, $v = $_ -split '=', 2; $skWas[$k] = $v }
            Check "seek122 $skTheme | the bar is the size it was, to the pixel" ($skWas['size'] -eq $skSize) "before $($skWas['size']), after $skSize"
            Check "seek122 $skTheme | UI Automation's class name is the one it was (the harness and tools find it as before)" ($skWas['class'] -eq (Sk-Bar).Current.ClassName) "before $($skWas['class']), after $((Sk-Bar).Current.ClassName)"
            foreach ($skPart in 'seek.png', 'seek-focus.png') {
                $skShare = Sk-Differ (Sk-Path 'before' $skPart) (Sk-Path 'after' $skPart)
                Check "seek122 $skTheme | $skPart looks as it did (at most 1% of its pixels differ)" ($skShare -ge 0 -and $skShare -le 0.01) "$(if ($skShare -lt 0) { 'the pictures differ in size' } else { '{0:P2} differ' -f $skShare })"
            }
        } else {
            Check "seek122 $skTheme | a 'before' run to compare with" $false "no $(Sk-Path 'before' 'seek.txt'): run the build before the change with A11Y_SEEK_LABEL=before first"
        }
    }
}
