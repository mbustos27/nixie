# Nixie 1.13 habits (the owner, 2026-12-06: "let's work on making ease of use features toggleable, such as double click to full
# screen"), the basics gate, class 6: the player with every habit of Settings > Playback's "In the player" turned off (the manifest's
# Settings: PlayerDoubleClickFullScreen, PlayerClickPauses, MouseWheelVolume, PlayerHideControls and PlayerHideCursor all false).
# In the job's theme, at 1280 x 720, on an episode of the fake server, playing:
#   settings  the player page says which habits are off (its "[player] habits: off: ..." line), so the switches reached it.
#   bars      the bars stay up and drawn while playing, held by nothing (no pause, no menu, the keyboard on the player, not on them),
#             7 s after the last input (more than the 3 s they waited before, and the 5 s choice), windowed and in full screen;
#             the mouse pointer stays (the overlay as the player logs it: "pointer arrow").
#   pad       the way out of bars that stay: a D-pad press puts the keyboard on the bars, and B takes it off and hides them; the
#             pointer still stays; a pointer move shows them again, and they stay again.
#   click     a click on the video, playing and then paused, sends no play or pause and changes neither; the bars show; the app
#             says why in its log. A click on Play/Pause still pauses (one play or pause). The bars hidden, a double click whose
#             second press lands on Play/Pause (come under the pointer with the first) plays or pauses nothing either.
#   double    a double click on the video, windowed and in full screen, changes neither full screen nor the play state; F still
#             goes full screen and Esc leaves it.
#   wheel     the wheel over the video, up and down, leaves mpv's volume as it was; Down and Up still change it.
# The play and pause commands are counted where they land (the backend's log), mpv's state is read over its IPC pipe, the bars
# through UI Automation and Play/Pause's fill as drawn (then-keys-matrix's KM-Overlay), the pointer from the overlay's log line
# (the dev build's pointer hook, kind 13: logged, nothing moved). Clicks are the dev build's pointer hook (posted clicks never reach
# WinUI off-screen); the wheel is a posted WM_MOUSEWHEEL, which WinUI takes.
#   run-gate.ps1 ... -Checks player-habits-off -Themes Classic      (manifest\habits113.psd1)
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then tools\gate\checks\6-habits.ps1 -Setting PlayerClickPauses=false ...
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up). Names start with hb / HB-.
# G4_PARTS picks parts: settings, bars, pad, click, double, wheel.

$script:g4DefaultId = 'player-habits-off'
. (Join-Path $PSScriptRoot 'g4-common.ps1')
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-ConnectPipe
$hbTheme = Get-GateTheme
$hbBackendLog = Join-Path $DataDir 'Logs\mpv-backend.log'
$hbPad = @{ A = 0xC3; B = 0xC4; Right = 0xCE }
# longer than the bars ever waited by default (3 s) and than the 5 s choice
$hbIdle = 7

# the play and pause commands the backend has taken so far (its log: "bridge: <- toggle_pause (id 87)")
function HB-Sent { @(Select-String -LiteralPath $hbBackendLog -Pattern '<- (toggle_pause|pause|unpause) \(id' -ErrorAction SilentlyContinue).Count }
function HB-Full { (Get-WindowState $script:hwnd).FullScreen }
function HB-Vk([int]$Vk) {
    $t = [KeysMatrix]::FocusWindow($script:hwnd)
    if ($t -eq [IntPtr]::Zero -or [KeysMatrix]::ProcessOf($t) -ne [uint32]$script:ui.Id) { return $false }
    [void][KeysMatrix]::Key($t, $Vk, $false, $false, $false, $false)
    Start-Sleep -Milliseconds 500
    $true
}
# the overlay as the player logs it now, nothing moved (the pointer hook's kind 13): visible, what holds the bars, the pointer drawn
function HB-Overlay {
    $since = Get-Epoch
    $p = KM-VideoPoint
    [void][KeysMatrix]::Pointer($script:hwnd, 13, $p[0], $p[1], 0)
    $line = Wait-Until { @(G4-Log $since '\[harness\] overlay ') | Select-Object -Last 1 } -Seconds 4 -PollMs 150
    if ($line -match 'controls visible (\w+), held by ([^,]+), cursor hidden (\w+); pointer (\w+)') {
        [pscustomobject]@{ Visible = $Matches[1] -eq 'True'; HeldBy = $Matches[2]; Pointer = $Matches[4]; Line = "visible $($Matches[1]), held by $($Matches[2]), pointer $($Matches[4])" }
    }
    else { [pscustomobject]@{ Visible = $null; HeldBy = $null; Pointer = $null; Line = "no overlay line ($line)" } }
}
# playing, windowed (or in full screen), the bars up, the keyboard on the player itself (not on a bar: that holds them)
function HB-Ready([bool]$Full = $false) {
    KM-SetWindowed
    KM-SetPaused $false
    KM-HomeKeyboard
    if ($Full) { [void](KM-Press 'F'); [void](Wait-WindowState $script:hwnd $true 6); Start-Sleep -Milliseconds 800; KM-HomeKeyboard }
    Start-Sleep -Milliseconds 300
}
# the bars after $hbIdle s with no input at all: still there to UI Automation, drawn, held by nothing, the pointer an arrow
function HB-StayCase([string]$Case) {
    Start-Sleep -Seconds $hbIdle
    $o = HB-Overlay
    $s = KM-Overlay
    $playing = -not (KM-Bool 'pause')
    $ok = $s.Ui -and $s.Drawn -and $o.Visible -eq $true -and $o.HeldBy -eq 'nothing' -and $o.Pointer -eq 'arrow' -and $playing
    G4-Check $Case "the bars stay up and drawn $hbIdle s after the last input, held by nothing, the pointer shown" $ok "in UI Automation $($s.Ui), drawn $($s.Drawn) ($($s.Colour)); overlay: $($o.Line); playing $playing; full $(HB-Full)"
}

$hbSize = Set-GateSize '1280x720'
Say "$(G4-Id): theme $hbTheme, $(Format-GateSize $hbSize)"

G4-Part 'settings' {
    $line = @(G4-Log 0 '\[player\] habits: ') | Select-Object -Last 1
    $want = 'off: double-click for full screen, click to pause, the wheel for the volume, the bars hiding by themselves, the pointer hiding with the bars'
    G4-Check 'settings' 'the player page took every habit off from Settings' ([bool]($line -and $line.Contains($want))) "$(if ($line) { ($line -split '\] ', 2)[-1] } else { 'no [player] habits line' })"
}

G4-Part 'bars' {
    HB-Ready
    HB-StayCase 'windowed, playing'
    HB-Ready -Full $true
    HB-StayCase 'full screen, playing'
    KM-SetWindowed
}

G4-Part 'pad' {
    HB-Ready
    # a D-pad press from the player: the bars, the keyboard on Play/Pause; B takes it off them and they hide
    [void](HB-Vk $hbPad.Right)
    $on = KM-FocusName
    [void](HB-Vk $hbPad.B)
    $hidden = KM-WaitBarsHidden
    Start-Sleep -Milliseconds 700
    $o = HB-Overlay
    $s = KM-Overlay
    G4-Check 'B, the way out' 'with the keyboard on the bars, B hides them and the pointer stays' ($on -eq 'PlayPauseButton' -and $hidden -and -not $s.Ui -and $o.Visible -eq $false -and $o.Pointer -eq 'arrow') "the D-pad put the keyboard on $on; hidden $hidden (in UI Automation $($s.Ui), drawn $($s.Drawn)); overlay: $($o.Line); playing $(-not (KM-Bool 'pause'))"
    KM-OvMove
    $back = KM-OvWaitDrawn
    G4-Check 'B, the way out' 'a pointer move shows them again' ($back.Ui -and $back.Drawn) "in UI Automation $($back.Ui), drawn $($back.Drawn)"
    KM-HomeKeyboard
    HB-StayCase 'after B and a move'
}

G4-Part 'click' {
    foreach ($hbPaused in @($false, $true)) {
        $case = if ($hbPaused) { 'a click on the video, paused' } else { 'a click on the video, playing' }
        HB-Ready
        KM-SetPaused $hbPaused
        Start-Sleep -Milliseconds 400
        $c0 = HB-Sent; $p0 = KM-Bool 'pause'; $since = Get-Epoch
        [void](KM-Click -At (KM-VideoPoint))
        Start-Sleep -Milliseconds 1200
        $c1 = HB-Sent; $p1 = KM-Bool 'pause'
        $said = @(G4-Log $since 'a click on the video: no play or pause').Count
        G4-Check $case 'no play or pause: nothing sent, mpv as it was, the bars shown, the log says why' ($c1 -eq $c0 -and $p1 -eq $p0 -and (KM-Bars) -and $said -ge 1) "sent $($c1 - $c0); mpv paused $p0 -> $p1; bars $(KM-Bars); log lines $said"
    }
    HB-Ready
    $c0 = HB-Sent; $p0 = KM-Bool 'pause'
    [void](KM-Click 'PlayPauseButton')
    [void](Wait-Until { if ((KM-Bool 'pause') -ne $p0) { $true } } -Seconds 3 -PollMs 100)
    Start-Sleep -Milliseconds 800
    $c1 = HB-Sent; $p1 = KM-Bool 'pause'
    G4-Check 'a click on Play/Pause' 'still pauses: one play or pause' ($c1 - $c0 -eq 1 -and $p1 -ne $p0) "sent $($c1 - $c0); mpv paused $p0 -> $p1"
    KM-SetPaused $false
    # the review of wip/113-habits (Minor 1): the bars hidden (B, the D-pad on them), a double click where Play/Pause comes back:
    # its first press is the video's (it only shows the bars), the second lands on Play/Pause, come under the pointer. Before the
    # fix that second press paused (the one-gesture rule of 1.12.4 knew no first press)
    HB-Ready
    $hbAt = if (($hbButton = Find-Ui -Id 'PlayPauseButton')) { KM-Centre $hbButton } else { $null }
    [void](HB-Vk $hbPad.Right)
    [void](HB-Vk $hbPad.B)
    $hbHid = KM-WaitBarsHidden
    $c0 = HB-Sent; $p0 = KM-Bool 'pause'; $f0 = HB-Full; $since = Get-Epoch
    if ($hbAt -and $hbHid) { [void][KeysMatrix]::Pointer($script:hwnd, 2, $hbAt[0], $hbAt[1], 0) }
    Start-Sleep -Milliseconds 1500
    $c1 = HB-Sent; $p1 = KM-Bool 'pause'; $f1 = HB-Full
    $second = @(G4-Log $since 'the second click of a double click on Play/Pause').Count
    G4-Check 'a double click whose second press lands on Play/Pause (the bars hidden)' 'no play or pause, full screen as it was, the bars shown' ([bool]$hbAt -and $hbHid -and $c1 -eq $c0 -and $p1 -eq $p0 -and $f1 -eq $f0 -and (KM-Bars) -and $second -ge 1) "Play/Pause at $($hbAt -join ','); hidden first $hbHid; sent $($c1 - $c0); mpv paused $p0 -> $p1; full $f0 -> $f1; bars $(KM-Bars); its log lines $second"
    KM-SetPaused $false
}

G4-Part 'double' {
    foreach ($hbFull in @($false, $true)) {
        $case = if ($hbFull) { 'a double click on the video, full screen' } else { 'a double click on the video, windowed' }
        HB-Ready -Full $hbFull
        $f0 = HB-Full; $c0 = HB-Sent; $p0 = KM-Bool 'pause'
        [void](KM-Click -At (KM-VideoPoint) -Double)
        Start-Sleep -Milliseconds 1500
        $f1 = HB-Full; $c1 = HB-Sent; $p1 = KM-Bool 'pause'
        G4-Check $case 'full screen and the play state stay as they were, nothing sent' ($f0 -eq $hbFull -and $f1 -eq $f0 -and $c1 -eq $c0 -and $p1 -eq $p0) "full $f0 -> $f1; sent $($c1 - $c0); mpv paused $p0 -> $p1"
    }
    KM-SetWindowed
    HB-Ready
    [void](KM-Press 'F')
    $in = (Wait-WindowState $script:hwnd $true 6).FullScreen
    Start-Sleep -Milliseconds 600
    [void](KM-Press 'Esc')
    $out = -not (Wait-WindowState $script:hwnd $false 6).FullScreen
    G4-Check 'F and Esc' 'F still goes full screen, Esc leaves it' ($in -and $out) "full screen after F $in; windowed after Esc $out"
}

G4-Part 'wheel' {
    HB-Ready
    $v0 = KM-Num 'volume'
    KM-Wheel 120; KM-Wheel 120; KM-Wheel -360
    Start-Sleep -Milliseconds 800
    $v1 = KM-Num 'volume'
    G4-Check 'the wheel over the video' 'leaves the volume as it was' ($null -ne $v0 -and $v1 -eq $v0) "volume $v0 -> $v1"
    [void](KM-Press 'Down'); Start-Sleep -Milliseconds 700
    $v2 = KM-Num 'volume'
    [void](KM-Press 'Up'); Start-Sleep -Milliseconds 700
    $v3 = KM-Num 'volume'
    G4-Check 'Down and Up' 'still change the volume' ($v2 -lt $v1 -and $v3 -gt $v2) "volume $v1 -> $v2 (Down) -> $v3 (Up)"
}

KM-SetWindowed
