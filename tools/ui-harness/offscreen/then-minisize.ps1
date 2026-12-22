# Nixie 1.21 (mini player sizes): the window at real sizes, in the layout theme NIXIE_LAYOUT names.
#   run-offscreen.ps1 ... -Script season,play -Setting LayoutTheme=Editorial -Then offscreen\then-minisize.ps1   (a dev build)
#   $env:MINISIZE_CHOICE='Small'|'Medium'|'Large' (with -Setting MiniPlayerSize=<the same>): the first open is that preset
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls, paused, the keyboard on the player). Names here start with Ms121.
# What it asserts, with real window rectangles: the size key's stops (Small, Medium, Large, the dragged-to size, Small), the picture's
# shape at each, every bar button inside the window, big enough and not overlapping at every size (the least included), the seek slider
# and the time leaving in order (never clipped), Ctrl+Minus and Ctrl+Plus and the wheel, rapid pressing, a resize while paused and
# while playing (the video plays on), a scripted drag at 60 Hz with the UI's frame interval measured, Esc restoring the big window
# exactly and P again opening at the size and the corner it was left at, on the monitor it was left on, the size kept in the settings, Narrator names.
# Reads "[mini]" and "[harness]" lines of the app log. ASCII only.
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'chord-keys.ps1') }
$msTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$msLogs = Join-Path $DataDir 'Logs'
Add-Type -Namespace Ms121 -Name Win -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr h, int i);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr after, int x, int y, int w, int hh, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int cmd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr h);
public struct RECT { public int L, T, R, B; }
'@
function Ms121-Lines([string]$Pattern) {
    @(Get-ChildItem $msLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}
function Ms121-Rect { $r = New-Object Ms121.Win+RECT; [void][Ms121.Win]::GetWindowRect($script:hwnd, [ref]$r); [pscustomobject]@{ X = $r.L; Y = $r.T; W = $r.R - $r.L; H = $r.B - $r.T } }
function Ms121-Top { ([Ms121.Win]::GetWindowLong($script:hwnd, -20) -band 0x8) -ne 0 }
function Ms121-Gap { $l = @(Ms121-Lines '\[mini\] settled: .*gap (\d+)x(\d+)') | Select-Object -Last 1; if ($l -match 'gap (\d+)x(\d+)') { [pscustomobject]@{ W = [int]$Matches[1]; H = [int]$Matches[2] } } }
function Ms121-Scale { $l = @(Ms121-Lines '\[mini\] in: .*scale ([\d.]+)') | Select-Object -Last 1; if ($l -match 'scale ([\d.]+)\s*$' -or $l -match 'scale ([\d.]+)') { [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture) } else { 1.0 } }
function Ms121-Client { $r = Ms121-Rect; $g = Ms121-Gap; [pscustomobject]@{ W = $r.W - $g.W; H = $r.H - $g.H } }
# waits until the window's client is this many pixels wide (+-1) and has stayed so
function Ms121-WaitWidth([int]$Px) {
    [bool](Wait-Until { $c = Ms121-Client; [math]::Abs($c.W - $Px) -le 1 } -Seconds 6 -PollMs 150)
}
function Ms121-Epx([double]$Epx) { [int][math]::Round($Epx * $msScale) }
function Ms121-Bar {
    $names = 'MiniPlayPauseButton', 'MiniSizeButton', 'MiniRestoreButton', 'MiniCloseButton'
    $win = Ms121-Rect
    $out = @()
    foreach ($n in $names) { $e = Find-Ui -Id $n; if ($e) { $q = [OffscreenUi]::RectOf($e); $out += [pscustomobject]@{ Name = $n; L = $q.Left; T = $q.Top; R = $q.Right; B = $q.Bottom; W = $q.Right - $q.Left; H = $q.Bottom - $q.Top } } }
    [pscustomobject]@{ Win = $win; Buttons = $out; Seek = [bool](Find-Ui -Id 'MiniSeek'); Time = [bool](Find-Ui -Id 'MiniTime') }
}
# the bar's buttons: all four there, inside the window, at least 32 px each way, none over another
function Ms121-BarOk($Bar) {
    if ($Bar.Buttons.Count -ne 4) { return "only $($Bar.Buttons.Count) buttons" }
    foreach ($b in $Bar.Buttons) {
        if ($b.L -lt $Bar.Win.X -or $b.R -gt ($Bar.Win.X + $Bar.Win.W) -or $b.T -lt $Bar.Win.Y -or $b.B -gt ($Bar.Win.Y + $Bar.Win.H)) { return "$($b.Name) outside the window" }
        if ($b.W -lt 32 -or $b.H -lt 32) { return "$($b.Name) is $($b.W)x$($b.H)" }
    }
    for ($i = 0; $i -lt 4; $i++) { for ($j = $i + 1; $j -lt 4; $j++) {
            $a = $Bar.Buttons[$i]; $b = $Bar.Buttons[$j]
            if ($a.L -lt $b.R - 1 -and $b.L -lt $a.R - 1 -and $a.T -lt $b.B - 1 -and $b.T -lt $a.B - 1) { return "$($a.Name) overlaps $($b.Name)" }
        } }
    'ok'
}
# plays or pauses by what the bar's Play/Pause button says now (its name is the action it would take)
function Ms121-SetPlaying([bool]$On) {
    for ($i = 0; $i -lt 3; $i++) {
        $b = Find-Ui -Id 'MiniPlayPauseButton'
        if ($b -and (($b.Current.Name -eq 'Pause') -eq $On)) { return $true }
        Key 0x20; Start-Sleep -Milliseconds 800
    }
    $false
}
function Ms121-Value { $e = Find-Ui -Id 'MiniSeek'; if (-not $e) { return $null }
    try { ([System.Windows.Automation.RangeValuePattern]$e.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)).Current.Value } catch { $null } }
# the dev build's pointer hook (kind 16 a scripted drag, 17 Ctrl and the wheel): the message number is in the app log
$msMessage = 0
$msHook = @(Ms121-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($msHook -and $msHook -match 'message 0x([0-9A-F]+)\)') { $msMessage = [Convert]::ToUInt32($Matches[1], 16) }
function Ms121-Post([int]$Kind, [int]$High) { if ($msMessage) { [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$msMessage, [IntPtr][long]($Kind -bor (($High -band 0xFFFF) -shl 16)), [IntPtr]::Zero) } }
$msSettings = @(Get-ChildItem $DataDir -Recurse -Filter 'LocalSettings.json' -ErrorAction SilentlyContinue) | Select-Object -First 1
function Ms121-Kept { if ($msSettings) { try { (Get-Content -LiteralPath $msSettings.FullName -Raw | ConvertFrom-Json).MiniPlayerPlace } catch { $null } } }

Say "then-minisize: theme $msTheme"
$msBefore = Ms121-Rect
$msChoice = if ($env:MINISIZE_CHOICE) { $env:MINISIZE_CHOICE } else { 'RememberLast' }
$msFirst = switch ($msChoice) { 'Small' { 320 } 'Large' { 720 } default { 480 } }

# ---- in by P (keyboard first): the picture's shape and the size the choice says -------------------------------------------------
Key 0x50
$msIn = [bool](Wait-Until { Ms121-Top } -Seconds 8 -PollMs 200)
Check "121 $msTheme | P opens the mini player" $msIn
if (-not $msIn) { return }
Start-Sleep -Milliseconds 1000
$msScale = Ms121-Scale
$msGap = Ms121-Gap
Check "121 $msTheme | the first open is $msFirst epx wide at scale $msScale (Settings' choice $msChoice)" (Ms121-WaitWidth (Ms121-Epx $msFirst)) "client $((Ms121-Client).W) gap $($msGap.W)x$($msGap.H)"
$msC = Ms121-Client
Check "121 $msTheme | the picture is 16:9 ($($msC.W)x$($msC.H))" ([math]::Abs($msC.W / [double]$msC.H - 16 / 9) -lt 0.012) "ratio $([math]::Round($msC.W / [double]$msC.H, 4))"
Check "121 $msTheme | the bar's four buttons have names for Narrator" ((Find-Ui -Name 'Mini player size') -and (Find-Ui -Name 'Back to full') -and (Find-Ui -Name 'Close and go back') -and (Find-Ui -Id 'MiniPlayPauseButton'))

# ---- the size key: the stops, a real window each time ---------------------------------------------------------------------------
$msStops = @(320, 480, 720)
$msAt = [array]::IndexOf($msStops, $msFirst)
# mouse first: the bar's own size button is the same step as T (the bar is up: paused)
$msBtn0 = Find-Ui -Id 'MiniSizeButton'
if ($msBtn0) { [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($msBtn0)) }
$msAt = ($msAt + 1) % 3
Check "121 $msTheme | the bar's size button (mouse first) goes to $($msStops[$msAt]) epx like T does" (Ms121-WaitWidth (Ms121-Epx $msStops[$msAt])) "client $((Ms121-Client).W); button $(if ($msBtn0) { "enabled $($msBtn0.Current.IsEnabled) offscreen $($msBtn0.Current.IsOffscreen)" } else { 'not found' })"
for ($i = 1; $i -le 3; $i++) {
    CK-Key 'T'
    $want = $msStops[($msAt + $i) % 3]
    $ok = Ms121-WaitWidth (Ms121-Epx $want)
    Check "121 $msTheme | T goes to $want epx wide" $ok "client now $((Ms121-Client).W), wanted $(Ms121-Epx $want)"
    Start-Sleep -Milliseconds 400
    $bar = Ms121-Bar
    Check "121 $msTheme | at $want epx the bar's four buttons are inside the window, 32 px or more and apart" ((Ms121-BarOk $bar) -eq 'ok') (Ms121-BarOk $bar)
    $msW = $bar.Win
    Check "121 $msTheme | at $want epx the window is on screen and on top" ((Ms121-Top) -and $msW.X -ge 0 -and $msW.Y -ge 0) "rect $($msW | ConvertTo-Json -Compress)"
    if ($want -eq 320) { Shot "121-small-$msTheme"; Check "121 $msTheme | Small: the seek slider has room, the time is not shown" ($bar.Seek -and -not $bar.Time) "seek $($bar.Seek) time $($bar.Time)" }
    if ($want -eq 720) { Shot "121-large-$msTheme"; Check "121 $msTheme | Large: the seek slider and the time show" ($bar.Seek -and $bar.Time) "seek $($bar.Seek) time $($bar.Time)" }
}

# ---- the least: Ctrl+Minus down to 240 epx, the pieces leave in order and nothing clips ---------------------------------------------
for ($i = 0; $i -lt 12; $i++) { CK-Key 'Ctrl+-'; Start-Sleep -Milliseconds 120 }
$msLeast = Ms121-WaitWidth (Ms121-Epx 240)
Check "121 $msTheme | Ctrl+Minus steps down to the least, 240 epx" $msLeast "client $((Ms121-Client).W), wanted $(Ms121-Epx 240)"
Start-Sleep -Milliseconds 500
$bar = Ms121-Bar
Check "121 $msTheme | at the least the four buttons fit, inside, 32 px or more, none over another; the seek slider and the time are gone" ((Ms121-BarOk $bar) -eq 'ok' -and -not $bar.Seek -and -not $bar.Time) "$(Ms121-BarOk $bar) seek $($bar.Seek) time $($bar.Time)"
Shot "121-least-$msTheme"
CK-Key 'Ctrl+-'; Start-Sleep -Milliseconds 400
Check "121 $msTheme | one more Ctrl+Minus at the least changes nothing" ([math]::Abs((Ms121-Client).W - (Ms121-Epx 240)) -le 1)
CK-Key 'Ctrl+='; Start-Sleep -Milliseconds 600
Check "121 $msTheme | Ctrl+Plus steps back up" ((Ms121-Client).W -gt (Ms121-Epx 240) + 8) "client $((Ms121-Client).W)"
Ms121-Post 17 3; Start-Sleep -Milliseconds 700
$msAfterWheel = (Ms121-Client).W
Ms121-Post 17 (-3); Start-Sleep -Milliseconds 700
Check "121 $msTheme | three wheel notches up make it bigger, three down smaller again" ($msAfterWheel -gt (Ms121-Epx 240) + 40 -and (Ms121-Client).W -lt $msAfterWheel) "up $msAfterWheel then $((Ms121-Client).W)"

# ---- rapid pressing ends where the count says (no half state); the dragged-to or stepped-to size is the fourth stop ----------------------
CK-Key 'T'; Start-Sleep -Milliseconds 700   # a known stop first
$msKept = Ms121-Kept
$msStopPx = @($msStops | ForEach-Object { Ms121-Epx $_ })
if ($msKept -and $msKept.CustomWidthEpx -gt 0 -and ($msStops -notcontains [int]$msKept.CustomWidthEpx)) { $msStopPx += (Ms121-Epx $msKept.CustomWidthEpx) }
$msStart = (Ms121-Client).W
$msIdx = 0; for ($k = 0; $k -lt $msStopPx.Count; $k++) { if ([math]::Abs($msStopPx[$k] - $msStart) -le 1) { $msIdx = $k } }
for ($i = 0; $i -lt 7; $i++) { CK-Key 'T'; Start-Sleep -Milliseconds 30 }
Start-Sleep -Milliseconds 2500   # the presses queue: the end state is the one that stays
$msWantRapid = $msStopPx[($msIdx + 7) % $msStopPx.Count]
Check "121 $msTheme | T seven times quickly ends on the stop seven on ($msWantRapid px of $($msStopPx -join ', '))" (Ms121-WaitWidth $msWantRapid) "client $((Ms121-Client).W)"

# ---- a resize while playing: the video plays on; and while paused: it stays paused ----------------------------------------------------
if ((Ms121-Client).W -lt (Ms121-Epx 330)) { CK-Key 'T'; Start-Sleep -Milliseconds 700 }   # wide enough for the seek slider to be read
if ((Ms121-Client).W -lt (Ms121-Epx 330)) { CK-Key 'T'; Start-Sleep -Milliseconds 700 }
[void](Ms121-SetPlaying $false)
$msV1 = Ms121-Value
[void](Ms121-SetPlaying $true)
CK-Key 'T'; Start-Sleep -Seconds 3   # 480 or 320 to the next stop: wide enough for the seek slider
[void](Ms121-SetPlaying $false)
$msV2 = Ms121-Value
Check "121 $msTheme | resizing while it plays: the video plays on (seek $msV1 -> $msV2, window $((Ms121-Client).W) px)" ($null -ne $msV1 -and $null -ne $msV2 -and $msV2 -gt $msV1 + 1.0)
$msP1 = Ms121-Value; CK-Key 'Ctrl+-'; Start-Sleep -Seconds 2; $msP2 = Ms121-Value
Check "121 $msTheme | resizing while paused: it stays paused (seek $msP1 -> $msP2, window $((Ms121-Client).W) px)" ($null -ne $msP1 -and $null -ne $msP2 -and [math]::Abs($msP2 - $msP1) -lt 1.0)

# ---- a scripted drag: the corner 300 px out over 2 s at 60 Hz, measured -------------------------------------------------------------------
[void](Ms121-SetPlaying $true)   # a drag over moving video
$msDragFrom = (Ms121-Client).W
$msDragStart = Get-Date
Ms121-Post 16 200
$msDone = Wait-Until { @(Ms121-Lines '\[harness\] minidrag:' | Where-Object { $_ -match 'minidrag' }).Count -ge 1 } -Seconds 15 -PollMs 250
$msLine = @(Ms121-Lines '\[harness\] minidrag:') | Select-Object -Last 1
Check "121 $msTheme | the scripted drag ran and logged its numbers" ($msDone -and $msLine) "$msLine"
$msNumbers = $msLine -match '(\d+) steps in (\d+) ms.* UI frames (\d+), frame interval p50 ([\d.]+) / p95 ([\d.]+) / max ([\d.]+) ms, panel size changes (\d+), sizes sent to mpv (\d+)'
if (-not $msNumbers) { Check "121 $msTheme | the scripted drag's numbers could be read" $false "$msLine" }
else {
    $msSteps = [int]$Matches[1]; $msP95 = [double]$Matches[5]; $msMax = [double]$Matches[6]; $msPanel = [int]$Matches[7]; $msSent = [int]$Matches[8]
    Say "121 $msTheme | drag: $msSteps steps, UI frame interval p50 $($Matches[4]) p95 $msP95 max $msMax ms, panel changes $msPanel, sizes sent to mpv $msSent"
    Check "121 $msTheme | the drag's UI frames: p95 under 50 ms, none over 250 ms (p95 $msP95, max $msMax)" ($msP95 -lt 50 -and $msMax -lt 250)
    Check "121 $msTheme | the drag told mpv at most once per layout ($msSent sizes for $msPanel panel changes)" ($msSent -gt 0 -and $msSent -le $msPanel + 1)
}
$msDragTo = (Ms121-Client).W
Check "121 $msTheme | the drag made the window wider ($msDragFrom -> $msDragTo px), still 16:9" ($msDragTo -gt $msDragFrom + 20 -or $msDragTo -ge (Ms121-Epx 1200)) "$msDragFrom -> $msDragTo"
$msC = Ms121-Client
Check "121 $msTheme | after the drag the picture is 16:9" ([math]::Abs($msC.W / [double]$msC.H - 16 / 9) -lt 0.012) "ratio $([math]::Round($msC.W / [double]$msC.H, 4))"
Shot "121-dragged-$msTheme"
$msV3 = Ms121-Value; Start-Sleep -Seconds 2
Check "121 $msTheme | the video plays on after the drag" ((Ms121-Value) -gt $msV3 + 0.5) "$msV3 -> $(Ms121-Value)"
$msLog = @(Ms121-Lines '\[mini\] resize:') | Select-Object -Last 1
Check "121 $msTheme | the drag's own log line has the sizing messages, the intervals and the handler cost" ($msLog -match 'sizing messages in .* interval p50 .* handler mean .* us, panel size changes \d+, sizes sent to mpv \d+') "$msLog"

# ---- what is not the user's leaves the size and the place alone: pause, a new shape, Windows' own resize, a minimize ------------------------
Start-Sleep -Milliseconds 1300   # the drop's write is done
$msSettled = Ms121-Rect
$msSettledKept = (Ms121-Kept).LastWidthEpx
function Ms121-Same($A, $B) { $A.X -eq $B.X -and $A.Y -eq $B.Y -and $A.W -eq $B.W -and $A.H -eq $B.H }
[void](Ms121-SetPlaying $false); Start-Sleep -Milliseconds 500; [void](Ms121-SetPlaying $true); Start-Sleep -Milliseconds 700
Check "121 $msTheme | pause and play leave the window's size and place alone" (Ms121-Same $msSettled (Ms121-Rect)) "$($msSettled | ConvertTo-Json -Compress) -> $((Ms121-Rect) | ConvertTo-Json -Compress)"
Ms121-Post 19 23900   # a 2.39 video arrives
Start-Sleep -Milliseconds 1500
$msWide = Ms121-Client
Check "121 $msTheme | a video of another shape keeps the width and only the height follows ($($msSettled.W) px wide: $($msWide.W) x $($msWide.H))" ([math]::Abs($msWide.W - ($msSettled.W - (Ms121-Gap).W)) -le 1 -and [math]::Abs($msWide.W / [double]$msWide.H - 2.39) -lt 0.03) "client $($msWide.W)x$($msWide.H)"
Check "121 $msTheme | and the kept size did not change with it" ((Ms121-Kept).LastWidthEpx -eq $msSettledKept) "$((Ms121-Kept).LastWidthEpx) vs $msSettledKept"
Ms121-Post 19 17778   # back to 16:9
Start-Sleep -Milliseconds 1500
$msBack169 = Ms121-Rect
Check "121 $msTheme | the shape back to 16:9 gives the same window size again" ($msBack169.W -eq $msSettled.W -and $msBack169.H -eq $msSettled.H) "$($msBack169 | ConvertTo-Json -Compress)"
# Windows' own resize (Win+Arrow, snap layouts, "remember window locations"): half the screen is put back to the kept size, and never kept
$msWork = @(Ms121-Lines '\[mini\] in: .*work area (-?\d+),(-?\d+) (\d+)x(\d+)') | Select-Object -Last 1
if ($msWork -match 'work area (-?\d+),(-?\d+) (\d+)x(\d+)') { $msWx = [int]$Matches[1]; $msWy = [int]$Matches[2]; $msWw = [int]$Matches[3]; $msWh = [int]$Matches[4] } else { $msWx = 0; $msWy = 0; $msWw = 2560; $msWh = 1392 }
[void][Ms121.Win]::SetWindowPos($script:hwnd, [IntPtr]::Zero, $msWx, $msWy, [int]($msWw / 2), $msWh, 0x14)
Start-Sleep -Milliseconds 1800
$msAfterSnap = Ms121-Rect
Check "121 $msTheme | a window resized by Windows (half the screen) is put back to the kept size ($($msSettled.W)x$($msSettled.H))" ($msAfterSnap.W -eq $msSettled.W -and $msAfterSnap.H -eq $msSettled.H) "$($msAfterSnap | ConvertTo-Json -Compress)"
Check "121 $msTheme | and that resize was not kept as the size" ((Ms121-Kept).LastWidthEpx -eq $msSettledKept) "$((Ms121-Kept).LastWidthEpx) vs $msSettledKept"
# a minimize and a restore (the 160 x 28 icon is nobody's size)
[void][Ms121.Win]::ShowWindow($script:hwnd, 6)
Start-Sleep -Milliseconds 900
$msIcon = [Ms121.Win]::IsIconic($script:hwnd)
[void][Ms121.Win]::ShowWindow($script:hwnd, 9)
Start-Sleep -Milliseconds 1800
$msAfterMin = Ms121-Rect
Check "121 $msTheme | a minimize and a restore leave the size alone (was minimized: $msIcon)" ($msAfterMin.W -eq $msSettled.W -and $msAfterMin.H -eq $msSettled.H -and (Ms121-Kept).LastWidthEpx -eq $msSettledKept) "$($msAfterMin | ConvertTo-Json -Compress), kept $((Ms121-Kept).LastWidthEpx) vs $msSettledKept"
# a drop near the right edge snaps and stays there: the re-fit that follows does not pull it back, and the kept place is the snapped one
$msNow = Ms121-Rect
$msDx = ($msWx + $msWw - 6) - ($msNow.X + $msNow.W)
Ms121-Post 18 $msDx
Start-Sleep -Milliseconds 1200
$msSnapped = Ms121-Rect
Start-Sleep -Milliseconds 1500
$msStill = Ms121-Rect
Check "121 $msTheme | a drop near the screen's right edge snaps to it and the window stays there, same size" (($msSnapped.X + $msSnapped.W) -ge ($msWx + $msWw) -and (Ms121-Same $msSnapped $msStill) -and $msSnapped.W -eq $msSettled.W -and $msSnapped.H -eq $msSettled.H) "after drop $($msSnapped | ConvertTo-Json -Compress), later $($msStill | ConvertTo-Json -Compress)"
$msPlace = (Ms121-Kept).Entries | Select-Object -First 1
$msOff = ($msStill.X + $msStill.W) - ($msWx + $msWw)   # a drop at the right edge keeps its right side
Check "121 $msTheme | the kept place is the snapped one ($($msPlace.XEpx) epx from the right edge; window $msOff px)" ([bool]$msPlace -and $msPlace.AnchorRight -and [math]::Abs($msPlace.XEpx * $msScale - $msOff) -le 1.5) "kept $($msPlace | ConvertTo-Json -Compress)"
Check "121 $msTheme | and the snap did not change the kept size" ((Ms121-Kept).LastWidthEpx -eq $msSettledKept) "$((Ms121-Kept).LastWidthEpx) vs $msSettledKept"

# ---- out and in again: the exact big window; the size it was left at ----------------------------------------------------------------
Start-Sleep -Milliseconds 1200   # the size is kept a moment after the drop
$msLeft = (Ms121-Client).W
$msKeptBefore = Ms121-Kept
Key 0x1B
$msOut = [bool](Wait-Until { -not (Ms121-Top) } -Seconds 8 -PollMs 200)
Start-Sleep -Milliseconds 800
$msBack = Ms121-Rect
Check "121 $msTheme | Esc puts the big window back at its exact rectangle" ($msOut -and $msBack.W -eq $msBefore.W -and $msBack.H -eq $msBefore.H -and $msBack.X -eq $msBefore.X -and $msBack.Y -eq $msBefore.Y) "before $($msBefore | ConvertTo-Json -Compress) after $($msBack | ConvertTo-Json -Compress)"
Check "121 $msTheme | the size is kept in the settings (MiniPlayerPlace, $(if ($msKeptBefore) { $msKeptBefore.LastWidthEpx } else { 'none' }) epx)" ([bool]$msKeptBefore -and [math]::Abs($msKeptBefore.LastWidthEpx * $msScale - $msLeft) -le 1.5) "client was $msLeft px, kept $($msKeptBefore | ConvertTo-Json -Compress -Depth 4)"
Key 0x50
[void](Wait-Until { Ms121-Top } -Seconds 8 -PollMs 200)
Start-Sleep -Milliseconds 1000
Check "121 $msTheme | P again opens at the same size ($msLeft px)" ([math]::Abs((Ms121-Client).W - $msLeft) -le 1) "client $((Ms121-Client).W)"
# the bar's button again, in the window P just opened (paused: the bar is up)
[void](Ms121-SetPlaying $false)
$msBtn = Find-Ui -Id 'MiniSizeButton'
$msBeforeBtn = (Ms121-Client).W
if ($msBtn) { [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($msBtn)); [void](Wait-Until { (Ms121-Client).W -ne $msBeforeBtn } 5) }
Check "121 $msTheme | after P again the bar's size button still works ($msBeforeBtn -> $((Ms121-Client).W) px)" ([bool]$msBtn -and (Ms121-Client).W -ne $msBeforeBtn) "button $(if ($msBtn) { "enabled $($msBtn.Current.IsEnabled) offscreen $($msBtn.Current.IsOffscreen)" } else { 'not found' }); bar shown $([bool](Find-Ui -Id 'MiniSeek'))"
Start-Sleep -Milliseconds 900
$msBeforeT = (Ms121-Client).W
CK-Key 'T'; Start-Sleep -Milliseconds 900
Check "121 $msTheme | after P again T works too ($msBeforeT -> $((Ms121-Client).W) px)" ((Ms121-Client).W -ne $msBeforeT)
# T (above) changed the size at the right edge: Esc and P open it at that edge again, at the new size (the review of 1.21, Major 1)
$msEdge = Ms121-Rect
Key 0x1B; [void](Wait-Until { -not (Ms121-Top) } -Seconds 8 -PollMs 200); Start-Sleep -Milliseconds 700
Key 0x50; [void](Wait-Until { Ms121-Top } -Seconds 8 -PollMs 200); Start-Sleep -Milliseconds 1000
$msEdge2 = Ms121-Rect
Check "121 $msTheme | T, Esc, P: it opens at the same right edge and size" ((Ms121-Same $msEdge $msEdge2) -and ($msEdge2.X + $msEdge2.W) -eq ($msStill.X + $msStill.W)) "after T $($msEdge | ConvertTo-Json -Compress), after P $($msEdge2 | ConvertTo-Json -Compress), the drop's right side $($msStill.X + $msStill.W)"
# put on another monitor, it opens there again; the big window stays where it was
Add-Type -AssemblyName System.Windows.Forms
$msNext = [System.Windows.Forms.Screen]::AllScreens | Where-Object { $_.Bounds.X -eq ($msWx + $msWw) } | Select-Object -First 1
if (-not $msNext) { Say "121 $msTheme | NOT CHECKED: no monitor right of this one, so opening on the last monitor was not tried" }
else {
    Ms121-Post 18 1000; Start-Sleep -Milliseconds 1800
    $msFar = Ms121-Rect
    Key 0x1B; [void](Wait-Until { -not (Ms121-Top) } -Seconds 8 -PollMs 200); Start-Sleep -Milliseconds 900
    $msBig = Ms121-Rect
    Key 0x50; [void](Wait-Until { Ms121-Top } -Seconds 8 -PollMs 200); Start-Sleep -Milliseconds 1300
    $msFar2 = Ms121-Rect
    Check "121 $msTheme | left on another monitor, P opens it there again, and the big window came back to its own" ($msFar.X -ge $msNext.Bounds.X -and (Ms121-Same $msFar $msFar2) -and (Ms121-Same $msBig $msBefore)) "left $($msFar | ConvertTo-Json -Compress), opened $($msFar2 | ConvertTo-Json -Compress), big $($msBig | ConvertTo-Json -Compress)"
}
Key 0x1B; [void](Wait-Until { -not (Ms121-Top) } -Seconds 8 -PollMs 200); Start-Sleep -Milliseconds 700
$msBefore2 = Ms121-Rect
CK-Key 'T'; Start-Sleep -Milliseconds 500
$msAfter2 = Ms121-Rect
Check "121 $msTheme | a T in the full window changes nothing (not on top, same rectangle)" (-not (Ms121-Top) -and $msAfter2.W -eq $msBefore2.W -and $msAfter2.H -eq $msBefore2.H)
