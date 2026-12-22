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
    if (-not $shots.Contains($ShotName)) { return $null }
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
    # (PowerShell's names take no case: the pictures need names of their own, not the parameters')
    $one = [System.Drawing.Bitmap]::FromFile($A); $two = [System.Drawing.Bitmap]::FromFile($B)
    try {
        if ($one.Width -ne $two.Width -or $one.Height -ne $two.Height) { return -1 }
        $n = 0
        for ($y = 0; $y -lt $one.Height; $y++) {
            for ($x = 0; $x -lt $one.Width; $x++) {
                $p = $one.GetPixel($x, $y); $q = $two.GetPixel($x, $y)
                if ([Math]::Abs($p.R - $q.R) -gt $Tolerance -or [Math]::Abs($p.G - $q.G) -gt $Tolerance -or [Math]::Abs($p.B - $q.B) -gt $Tolerance) { $n++ }
            }
        }
        $n / [double]($one.Width * $one.Height)
    } finally { $one.Dispose(); $two.Dispose() }
}

# ---- the bars whole and at rest before a picture is taken (2026-12-22). They come in with a 220 ms fade and a 12 px slide
# (MpvPlayerControls.ConfigureFade); a picture taken a little short of the end shows the whole bottom bar a part of a pixel low
# and a touch dim: Drive-in, 2 runs of 8 with the new slider and 0 of 7 with the old, every layout number the same in both.
# So the check asks the app, not a clock: the dev build's hook (HarnessPointer, Overlay = 13, a read that moves nothing) logs
# "[harness] overlay ... bottom Visible WxH opacity 1 (compositor 1) ...", the opacity as the compositor holds it.
$skLogDir = Join-Path $DataDir 'Logs'
function Sk-Log([string]$Pattern) {
    @(Get-ChildItem $skLogDir -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern } })
}
$skHookMessage = 0
$skHookLine = @(Sk-Log '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($skHookLine -and $skHookLine -match 'message 0x([0-9A-F]+)\)') { $skHookMessage = [Convert]::ToUInt32($Matches[1], 16) }
# waits (at most $Seconds) until both bars read whole; what it read last, and how long it took
function Sk-Settled([double]$Seconds = 6) {
    $bar = Sk-Bar
    if (-not $bar -or -not $skHookMessage) { return [pscustomobject]@{ Ok = $false; Ms = 0; Read = 'no hook' } }
    $r = [OffscreenUi]::RectOf($bar)
    $x = [int]($r.X + $r.Width * 0.5); $y = [int]($r.Y + $r.Height / 2)
    $from = Get-Date; $read = 'nothing read'
    do {
        $had = @(Sk-Log '\[harness\] overlay ').Count
        [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$skHookMessage, [IntPtr][long]13, [IntPtr][long](($x -band 0xFFFF) -bor (($y -band 0xFFFF) -shl 16)))
        $line = Wait-Until { $l = @(Sk-Log '\[harness\] overlay '); if ($l.Count -gt $had) { $l[-1] } } -Seconds 2 -PollMs 80
        if ($line) {
            $top = if ($line -match 'top (\w+) \d+x\d+ opacity ([\d.]+) \(compositor ([\d.]+)\)') { "$($Matches[1]) $($Matches[2])/$($Matches[3])" } else { '?' }
            $bottom = if ($line -match 'bottom (\w+) \d+x\d+ opacity ([\d.]+) \(compositor ([\d.]+)\)') { "$($Matches[1]) $($Matches[2])/$($Matches[3])" } else { '?' }
            $read = "top $top, bottom $bottom"
            if ($top -eq 'Visible 1/1' -and $bottom -eq 'Visible 1/1') { return [pscustomobject]@{ Ok = $true; Ms = [int]((Get-Date) - $from).TotalMilliseconds; Read = $read } }
        }
        Start-Sleep -Milliseconds 120
    } while (((Get-Date) - $from).TotalSeconds -lt $Seconds)
    [pscustomobject]@{ Ok = $false; Ms = [int]((Get-Date) - $from).TotalMilliseconds; Read = $read }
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
    $skRest = Sk-Settled
    Check "seek122 $skTheme $skLabel | the bars are whole and at rest before the pictures (asked of the app)" $skRest.Ok "after $($skRest.Ms) ms: $($skRest.Read) (visibility opacity/compositor's)"
    $skSize = Sk-Cut "seek122-$skLabel-rest" (Sk-Path $skLabel 'seek.png')
    [void][OffscreenUi]::SetFocus((Sk-Bar)); Start-Sleep -Milliseconds 700
    $skFocused = Focused-Element
    [void](Sk-Settled)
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

# ---- more than the picture (the coordinator, 2026-12-22): what UI Automation says at the start, the middle and the end; the arrow
# keys; a hover and a drag (the dev build's pointer hook, as then-115-bar.ps1); the chapter marks (in the whole-window picture);
# and the mini player's bar. Everything is written to <theme>-<label>-seek.txt, and the 'after' run compares it with 'before'.
$skFacts = New-Object System.Collections.Specialized.OrderedDictionary
function Sk-Note([string]$Key, $Value) { $skFacts[$Key] = "$Value"; Say "seek122 $skTheme $skLabel | $Key = $Value" }
function Sk-Range($Bar) { $p = $null; if ($Bar -and $Bar.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$p)) { $p } }
function Sk-Words($Bar) { $p = $null; if ($Bar -and $Bar.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) { $p.Current.Value } else { '(no Value pattern)' } }
# what a screen reader is given for the element, on one line
function Sk-Told($Bar) {
    if (-not $Bar) { return 'no bar' }
    $c = $Bar.Current; $r = Sk-Range $Bar
    "name '$($c.Name)' | type $($c.LocalizedControlType) | value '$(Sk-Words $Bar)' | range $(if ($r) { "$($r.Current.Value) in $($r.Current.Minimum)..$($r.Current.Maximum), step $($r.Current.SmallChange)/$($r.Current.LargeChange), read-only $($r.Current.IsReadOnly)" } else { 'none' }) | item status '$($c.ItemStatus)' | help '$($c.HelpText)' | class $($c.ClassName)"
}
function Sk-Whole([string]$ShotName, [string]$Part) {
    Shot $ShotName
    if ($shots.Contains($ShotName)) { Copy-Item -LiteralPath $shots[$ShotName] -Destination (Sk-Path $skLabel $Part) -Force }
}
# the bar's rectangle plus 12 px, cut from a picture of the window (any bar: the mini player's too)
function Sk-CutOf($Bar, [string]$ShotName, [string]$File) {
    if (-not $Bar) { return $null }
    Shot $ShotName
    if (-not $shots.Contains($ShotName)) { return $null }
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
    $r = [OffscreenUi]::RectOf($Bar)
    $whole = [System.Drawing.Bitmap]::FromFile($shots[$ShotName])
    try {
        $x = [Math]::Max(0, [int]($r.X - $win.X) - 12); $y = [Math]::Max(0, [int]($r.Y - $win.Y) - 12)
        $w = [Math]::Min($whole.Width - $x, [int]$r.Width + 24); $h = [Math]::Min($whole.Height - $y, [int]$r.Height + 24)
        if ($w -le 0 -or $h -le 0) { return $null }
        $cut = $whole.Clone((New-Object System.Drawing.Rectangle $x, $y, $w, $h), $whole.PixelFormat)
        try { $cut.Save($File, [System.Drawing.Imaging.ImageFormat]::Png) } finally { $cut.Dispose() }
    } finally { $whole.Dispose() }
    "{0}x{1}" -f [int]$r.Width, [int]$r.Height
}
$skTime = '^\d+ (hour|minute|second)s?( \d+ (minute|second)s?)* of \d+ (hour|minute|second)s?( \d+ (minute|second)s?)*$'

if (Sk-Bar) {
    Sk-Whole "seek122-$skLabel-player" 'player.png'
    $skChapters = Find-Ui -Id 'ChaptersButton'
    Sk-Note 'chapters' $(if ($skChapters) { $skChapters.Current.Name } else { 'no Chapters button' })

    # ---- the start, the middle, a minute before the end (the end itself leaves the player, and the credits before it offer the next episode)
    $skR = Sk-Range (Sk-Bar)
    $skMax = if ($skR) { [double]$skR.Current.Maximum } else { 0 }
    Sk-Note 'length' $skMax
    foreach ($skAt in @(@('start', 0), @('middle', [Math]::Floor($skMax / 2)), @('end', [Math]::Max(0, $skMax - 60)))) {
        try { (Sk-Range (Sk-Bar)).SetValue([double]$skAt[1]) } catch { Say "seek bar: SetValue $($skAt[1]) refused ($($_.Exception.Message))" }
        Start-Sleep -Milliseconds 1500
        Sk-Note "told-$($skAt[0])" (Sk-Told (Sk-Bar))
        $skSaid = Sk-Words (Sk-Bar)
        if ($skLabel -eq 'after') {
            Check "seek122 $skTheme after | at the $($skAt[0]) ($($skAt[1]) s of $skMax): the value is a time in words with the length" ($skSaid -match $skTime) "'$skSaid'"
        }
        Check "seek122 $skTheme $skLabel | at the $($skAt[0]): the number is still there for tools (range value $($skAt[1]))" ([Math]::Abs((Sk-Range (Sk-Bar)).Current.Value - [double]$skAt[1]) -le 2) "$((Sk-Range (Sk-Bar)).Current.Value)"
    }
    try { (Sk-Range (Sk-Bar)).SetValue([Math]::Floor($skMax * 0.5)) } catch { }
    Start-Sleep -Milliseconds 1200

    # ---- Right and Left with the keyboard on the bar
    # (a value set through UI Automation moves the bar's thumb and not the video; the first Right brings the bar back to the
    # video's own place, and the steps are counted from there)
    [void][OffscreenUi]::SetFocus((Sk-Bar)); Start-Sleep -Milliseconds 500
    Key 0x27; Start-Sleep -Milliseconds 1500
    $skV0 = (Sk-Range (Sk-Bar)).Current.Value
    Key 0x27; Start-Sleep -Milliseconds 1300
    $skV1 = (Sk-Range (Sk-Bar)).Current.Value
    Key 0x25; Start-Sleep -Milliseconds 1300
    Key 0x25; Start-Sleep -Milliseconds 1300
    $skV2 = (Sk-Range (Sk-Bar)).Current.Value
    Sk-Note 'arrow-right' ([Math]::Round($skV1 - $skV0))
    Sk-Note 'arrow-left-twice' ([Math]::Round($skV2 - $skV1))
    Sk-Note 'told-after-arrows' (Sk-Told (Sk-Bar))
    Check "seek122 $skTheme $skLabel | Right moves later and Left earlier" ($skV1 -gt $skV0 -and $skV2 -lt $skV1) "from ${skV0}: Right $skV1, Left twice $skV2"
    $skStill = Focused-Element
    Check "seek122 $skTheme $skLabel | the keyboard is still on the bar after the arrows" ($skStill -and $skStill.name -eq 'Seek') "$(if ($skStill) { $skStill.name } else { 'nothing' })"

    # ---- a hover and a drag, through the dev build's pointer hook (HarnessPointer, Preview = 15: 1 hover, 2 thumb held, 3 leave)
    $skLogs = Join-Path $DataDir 'Logs'
    function Sk-Lines([string]$Pattern) {
        @(Get-ChildItem $skLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
                Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern } })
    }
    $skMessage = 0
    $skHook = @(Sk-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
    if ($skHook -and $skHook -match 'message 0x([0-9A-F]+)\)') { $skMessage = [Convert]::ToUInt32($Matches[1], 16) }
    function Sk-Point([int]$High, [double]$Fraction) {
        $seek = Sk-Bar
        if (-not $seek -or -not $skMessage) { return '' }
        $r = [OffscreenUi]::RectOf($seek)
        $x = [int]($r.X + $r.Width * $Fraction); $y = [int]($r.Y + $r.Height / 2)
        $had = @(Sk-Lines '\[harness\] preview: ').Count
        [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$skMessage, [IntPtr][long](15 -bor (($High -band 0x7FFF) -shl 16)), [IntPtr][long](($x -band 0xFFFF) -bor (($y -band 0xFFFF) -shl 16)))
        $script:skGot = ''
        [void](Wait-Until { $l = @(Sk-Lines '\[harness\] preview: '); if ($l.Count -gt $had) { $script:skGot = $l[-1]; $true } } -Seconds 5 -PollMs 100)
        ($script:skGot -replace '^.*\[harness\] preview: ', '')
    }
    Check "seek122 $skTheme $skLabel | the dev build's pointer hook is listening" ($skMessage -ne 0) "message $skMessage"
    if ($skMessage) {
        $skHover = Sk-Point 1 0.40
        # a probe build (a scratch patch, never committed) logs the bars' layout numbers with each hook call; any other build logs none
        $skLayout = @(Sk-Lines '\[harness\] layout: ') | Select-Object -Last 1
        Sk-Note 'layout' $(if ($skLayout) { $skLayout -replace '^.*\[harness\] layout: ', '' } else { 'none' })
        Start-Sleep -Milliseconds 500
        Sk-Whole "seek122-$skLabel-hover" 'hover.png'
        Sk-Note 'hover' ($skHover -replace 'box=\S+ ', '')
        Check "seek122 $skTheme $skLabel | hover: the preview shows a time" ($skHover -match "shown=True time='\d+:\d\d") "$skHover"
        [void](Sk-Point 3 0.40)
        $skDrag = Sk-Point 2 0.30
        Start-Sleep -Milliseconds 500
        $skDragRest = Sk-Settled
        Sk-Note 'bars-before-the-drag-picture' "after $($skDragRest.Ms) ms: $($skDragRest.Read)"
        Sk-Whole "seek122-$skLabel-drag" 'drag.png'
        $skDragCut = Sk-CutOf (Sk-Bar) "seek122-$skLabel-dragbar" (Sk-Path $skLabel 'seek-drag.png')
        Sk-Note 'drag' ($skDrag -replace 'box=\S+ ', '')
        Sk-Note 'told-while-dragging' (Sk-Told (Sk-Bar))
        Check "seek122 $skTheme $skLabel | drag: the thumb is held and the preview shows a time" ($skDrag -match "shown=True time='\d+:\d\d" -and $skDrag -match 'pressed=True') "$skDrag"
        $skLeave = Sk-Point 3 0.30
        Start-Sleep -Milliseconds 900
        Sk-Note 'after-drag-value' ([Math]::Round((Sk-Range (Sk-Bar)).Current.Value))
        Check "seek122 $skTheme $skLabel | the pointer leaves: the preview is gone and the thumb let go" ($skLeave -match 'shown=False' -and $skLeave -match 'pressed=False') "$skLeave"
    }

    # ---- the mini player's bar (P; back with its own button)
    Key 0x50
    $skMini = Wait-Until { Find-Ui -Id 'MiniSeek' } -Seconds 10 -PollMs 200
    Check "seek122 $skTheme $skLabel | P: the mini player's seek bar is there, a slider named Seek" ($skMini -and $skMini.Current.Name -eq 'Seek' -and $skMini.Current.ControlType -eq [System.Windows.Automation.ControlType]::Slider) "$(if ($skMini) { Sk-Told $skMini } else { 'no MiniSeek' })"
    if ($skMini) {
        Start-Sleep -Milliseconds 1200
        Sk-Whole "seek122-$skLabel-miniwin" 'mini-window.png'
        $skMiniSize = Sk-CutOf (Find-Ui -Id 'MiniSeek') "seek122-$skLabel-mini" (Sk-Path $skLabel 'mini.png')
        Sk-Note 'mini-size' $skMiniSize
        Sk-Note 'mini-told' (Sk-Told (Find-Ui -Id 'MiniSeek'))
        [void][OffscreenUi]::SetFocus((Find-Ui -Id 'MiniSeek')); Start-Sleep -Milliseconds 700
        $skMiniFocus = Focused-Element
        [void](Sk-CutOf (Find-Ui -Id 'MiniSeek') "seek122-$skLabel-minifocus" (Sk-Path $skLabel 'mini-focus.png'))
        $skM0 = (Sk-Range (Find-Ui -Id 'MiniSeek')).Current.Value
        Key 0x27; Start-Sleep -Milliseconds 1300
        $skM1 = (Sk-Range (Find-Ui -Id 'MiniSeek')).Current.Value
        Sk-Note 'mini-focused' $(if ($skMiniFocus) { $skMiniFocus.name } else { 'nothing' })
        Sk-Note 'mini-arrow-right' ([Math]::Round($skM1 - $skM0))
        Sk-Note 'mini-told-after-arrow' (Sk-Told (Find-Ui -Id 'MiniSeek'))
        Check "seek122 $skTheme $skLabel | mini: the bar's picture is saved" ([bool]$skMiniSize) "$skMiniSize"
        if ($skLabel -eq 'after') {
            $skMiniSaid = Sk-Words (Find-Ui -Id 'MiniSeek')
            Check "seek122 $skTheme after | mini: the value is a time in words with the length" ($skMiniSaid -match $skTime) "'$skMiniSaid'"
        }
        $skBack = Find-Ui -Id 'MiniRestoreButton'
        if ($skBack) { [void](Invoke-Element $skBack) }
        $skBackOk = [bool](Wait-Until { -not (Find-Ui -Id 'MiniSeek') } -Seconds 8 -PollMs 200)
        Check "seek122 $skTheme $skLabel | back from the mini player" $skBackOk ''
    }

    [IO.File]::WriteAllLines((Sk-Path $skLabel 'more.txt'), @($skFacts.Keys | ForEach-Object { "$_=$($skFacts[$_])" }))

    if ($skLabel -eq 'after' -and (Test-Path -LiteralPath (Sk-Path 'before' 'more.txt'))) {
        $skWas = @{}; Get-Content -LiteralPath (Sk-Path 'before' 'more.txt') | ForEach-Object { $k, $v = $_ -split '=', 2; $skWas[$k] = $v }
        foreach ($skKey in 'length', 'chapters', 'arrow-right', 'arrow-left-twice', 'after-drag-value', 'mini-size', 'mini-arrow-right', 'mini-focused') {
            Check "seek122 $skTheme | '$skKey' is what it was" ($skWas[$skKey] -eq $skFacts[$skKey]) "before '$($skWas[$skKey])', after '$($skFacts[$skKey])'"
        }
        foreach ($skKey in 'hover', 'drag') {
            # the preview's own facts (shown, time, picture, opacity, radius, pressed), without the player's size
            $skA = ($skWas[$skKey] -replace 'player=\S+ ?', ''); $skB = ($skFacts[$skKey] -replace 'player=\S+ ?', '')
            Check "seek122 $skTheme | the $skKey preview is what it was" ($skA -eq $skB) "before '$skA', after '$skB'"
        }
        foreach ($skPart in 'seek-drag.png', 'mini.png', 'mini-focus.png') {
            if ((Test-Path -LiteralPath (Sk-Path 'before' $skPart)) -and (Test-Path -LiteralPath (Sk-Path 'after' $skPart))) {
                $skShare = Sk-Differ (Sk-Path 'before' $skPart) (Sk-Path 'after' $skPart)
                Check "seek122 $skTheme | $skPart looks as it did (at most 1% of its pixels differ)" ($skShare -ge 0 -and $skShare -le 0.01) "$(if ($skShare -lt 0) { 'the pictures differ in size' } else { '{0:P2} differ' -f $skShare })"
            } else {
                Check "seek122 $skTheme | ${skPart}: both pictures to compare" $false 'one is missing'
            }
        }
    }
}
