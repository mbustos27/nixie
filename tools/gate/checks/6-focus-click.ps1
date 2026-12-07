# Nixie 1.12.2 (focusclick), the basics gate, class 6: with another window in front, one click on a player control works.
# The owner (2026-12-06): "lets work on pausing from out of focus like clicking into on the pause button". A video plays in
# Nixie while another window is in front; the pointer comes over the player and clicks Pause once: that one click pauses and
# brings Nixie to the front, as in every video player. Each control alike: Play/Pause with the bars faded and with them shown,
# the seek bar, Next, the volume and full screen; the video itself (a click pauses, as when Nixie is in front; a double click
# is full screen, the play state as before). And never more: a cursor over the other window, where it covers the player,
# wakes nothing, and a hover alone takes no focus.
#   run-gate.ps1 ... -Checks focus-click      (manifest\f1122.psd1)
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then tools\gate\checks\6-focus-click.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up). Names start with fc / FC-.
#
# How, off-screen: the other window is a small Windows Forms window of the harness's own (no code compiled), topmost, at
# the player's left. The cursor is the dev build's pointer hook's kind 11: the place the player's heartbeat reads as the
# cursor (a private desktop has none of its own), with no XAML pointer event, as Nixie hears it in the background. A click is
# Windows' part first, played by the harness (the window brought to the front: WM_MOUSEACTIVATE answered MA_ACTIVATE), then
# the hook's press and release (posted clicks never reach WinUI off-screen). What a click reached: the hook's own line ("the
# press goes to ..."); what it did: mpv's state over the in-process core's pipe and the backend's log ("<- toggle_pause").
# The private desktop gives the other window no foreground of its own (GetForegroundWindow says none): "in the background" is
# Nixie not in front, as Nixie itself says it ("[harness] cursor at ..., Nixie in the background").
# Pen and touch: the hook has no device (the controls' code has none either); touch has no hover, so its first tap is the
# video's, as before. A real click on a window in the background is a hand check (docs: HANDOFF of wip/1122-focusclick).
# G4_PARTS picks parts: pause, play, video, double, seek, volume, fullscreen, other, next.

$script:g4DefaultId = 'focus-click'
. (Join-Path $PSScriptRoot 'g4-common.ps1')
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-ConnectPipe
$fcTheme = Get-GateTheme
Say "$(G4-Id): theme $fcTheme, client $((G4-Client) -join ','), dpi $(G4-Dpi)"

# ---- the other window ---------------------------------------------------------------------------------------------------
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$fcForm = New-Object System.Windows.Forms.Form
$fcForm.Text = 'focus-click: another window'
$fcForm.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
$fcForm.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedToolWindow
$fcForm.ShowInTaskbar = $false
$fcForm.TopMost = $true
$fcWin = New-Object G4Win+RECT; [void][G4Win]::GetWindowRect($script:hwnd, [ref]$fcWin)
$fcW = $fcWin.R - $fcWin.L; $fcH = $fcWin.B - $fcWin.T
# over the video at the player's left, clear of the bars and of every point clicked here (the video's middle is 50 %, 42 %)
$fcForm.Location = New-Object System.Drawing.Point([int]($fcWin.L + $fcW * 0.05), [int]($fcWin.T + $fcH * 0.30))
$fcForm.Size = New-Object System.Drawing.Size([int]($fcW * 0.18), [int]($fcH * 0.22))

function FC-Pump { [System.Windows.Forms.Application]::DoEvents() }
function FC-Sleep([int]$Ms) { $end = [DateTime]::UtcNow.AddMilliseconds($Ms); do { FC-Pump; Start-Sleep -Milliseconds 30 } while ([DateTime]::UtcNow -lt $end) }
function FC-Wait([scriptblock]$Test, [double]$Seconds = 3) {
    $end = [DateTime]::UtcNow.AddSeconds($Seconds)
    do { FC-Pump; $r = & $Test; if ($r) { return $r }; Start-Sleep -Milliseconds 80 } while ([DateTime]::UtcNow -lt $end)
    $null
}
function FC-Fg { [G4Win]::GetForegroundWindow() }
# the foreground given to a window of ours: straight, else with the harness's thread sharing Nixie's input state for the
# moment (KeysMatrix's Hold with no key held: the private desktop's foreground lock), as Windows gives it to a clicked window
function FC-Foreground([IntPtr]$Target) {
    [void][G4Win]::SetForegroundWindow($Target); FC-Sleep 250
    if ((FC-Fg) -ne $Target -and [KeysMatrix]::Hold($script:hwnd, $false, $false, $false)) {
        try { [void][G4Win]::SetForegroundWindow($Target); FC-Sleep 150 } finally { [KeysMatrix]::Release() }
        FC-Sleep 200
    }
    (FC-Fg) -eq $Target
}
# Nixie in the background: the other window shown and in front
function FC-Away {
    if (-not $fcForm.Visible) { $fcForm.Show() }
    FC-Pump
    $ok = FC-Foreground $fcForm.Handle
    if ($ok) { $fcForm.Activate() }
    FC-Sleep 150
    [pscustomobject]@{ Ok = (FC-Fg) -ne $script:hwnd -and (FC-Said 'in the background'); Detail = "the foreground $(FC-Fg) (the other window $($fcForm.Handle) $(if ($ok) { 'took it' } else { 'shown' }); Nixie $($script:hwnd))" }
}
# Nixie in front again (for the next case's set-up, which uses keys)
function FC-Front {
    if ($fcForm.Visible) { $fcForm.Hide() }
    FC-Pump
    [void](FC-Foreground $script:hwnd)
}

# ---- what the app and the backend say -------------------------------------------------------------------------------------
function FC-AppLog {
    # 1.12.2 devlogs: a detailed log (every harness run) ends each line with " {Class tN}"; dropped, as every reader does, so a
    # line's end ("Nixie in the background") is its own (the merge check with devlogs: 26 of 90 failed without it)
    $f = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($f) { @(Get-Content -LiteralPath $f.FullName -Encoding utf8 | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' }) } else { @() }
}
function FC-Presses { @(FC-AppLog | Where-Object { $_ -match '\[harness\] the press goes to ' } | ForEach-Object { ($_ -split '\[harness\] the press goes to ', 2)[1].Trim() }) }
function FC-Toggles {
    $log = Join-Path $DataDir 'Logs\mpv-backend.log'
    if (-not (Test-Path -LiteralPath $log)) { return 0 }
    @(Get-Content -LiteralPath $log -Encoding utf8 | Where-Object { $_ -match '<- toggle_pause \(id' }).Count
}
$script:fcCursor = @(0, 0)
function FC-Cursor([int[]]$At) { $script:fcCursor = $At; [void][G4Win]::Pointer($script:hwnd, 11, $At[0], $At[1], 0) }
# whether Nixie says it is $State ('active' or 'in the background'): the cursor set again where it is (no move), and the
# activation Nixie logs with it
function FC-Said([string]$State) {
    $n = @(FC-AppLog | Where-Object { $_ -match '\[harness\] cursor at ' }).Count
    [void][G4Win]::Pointer($script:hwnd, 11, $script:fcCursor[0], $script:fcCursor[1], 0)
    $line = FC-Wait { $l = @(FC-AppLog | Where-Object { $_ -match '\[harness\] cursor at ' }); if ($l.Count -gt $n) { $l[-1] } } 2
    [bool]($line -match "Nixie $State$")
}
function FC-Title { $t = Find-Ui -Id 'TitleText'; if ($t) { $t.Current.Name } else { [KeysMatrix]::Get('media-title') } }
function FC-State { [pscustomobject]@{ Paused = KM-Bool 'pause'; Pos = KM-Num 'time-pos'; Full = (Get-WindowState $script:hwnd).FullScreen; Toggles = FC-Toggles; Presses = @(FC-Presses).Count } }
function FC-Keyboard {
    $w = [KeysMatrix]::FocusWindow($script:hwnd)
    "$(KM-FocusName) (window $([KeysMatrix]::ClassOf($w)), process $([KeysMatrix]::ProcessOf($w)))"
}

# ---- where the controls are (the bars are up after the play step) ---------------------------------------------------------
KM-ShowBars
$fcAt = @{}
foreach ($id in 'PlayPauseButton', 'SeekBar', 'NextButton', 'VolumeButton', 'FullScreenButton') {
    $e = Find-Ui -Id $id
    if ($e) { $r = [OffscreenUi]::RectOf($e); $fcAt[$id] = @{ X = [int]$r.X; Y = [int]$r.Y; W = [int]$r.Width; H = [int]$r.Height } }
    G4-Check 'set-up' "the bars have $id" ([bool]$e) $(if ($e) { "at $($fcAt[$id].X),$($fcAt[$id].Y) $($fcAt[$id].W)x$($fcAt[$id].H)" } else { 'not found' })
}
function FC-Centre([string]$Id) { $r = $fcAt[$Id]; if ($r) { @([int]($r.X + $r.W / 2), [int]($r.Y + $r.H / 2)) } else { $null } }
$fcVideo = KM-VideoPoint
# where the cursor comes in from: over the video, right of its middle (clear of the other window, the bars and every target)
$fcEntry = @([int]($fcWin.L + $fcW * 0.75), [int]($fcWin.T + $fcH * 0.62))
$fcDuration = KM-Num 'duration'

# ---- one case: set up in front, Nixie sent to the background, the cursor comes, one click ---------------------------------
# $Paused: the state before; $BarsUp: the bars shown when the cursor comes (paused: they stay) or faded (playing, hidden);
# $Target: what the press must reach ('no control' for the video); $Effect { param($B, $A) ... } adds the case's own checks
function FC-Case([string]$Case, [int[]]$At, [string]$Target, [bool]$Paused, [bool]$BarsUp, [scriptblock]$Effect, [switch]$Double) {
    if (-not $At) { G4-Check $Case 'the control is in the bars' $false 'not found at the set-up'; return }
    FC-Front
    for ($i = 0; $i -lt 3 -and ((Find-Ui -Id 'MuteButton') -or (Find-Ui -Id 'VolumeSlider')); $i++) { [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 400 }
    KM-SetWindowed
    KM-SetPaused $Paused
    KM-HomeKeyboard      # the keyboard on the player (one left on a bar's control would hold the bars up)
    # the cursor resting over the video: still, it wakes nothing. Put there it moved, so its own wake comes at the next
    # heartbeat (250 ms): waited out first, or the bars' fade was read before it (the review's merge check, 2026-12-06)
    FC-Cursor $fcVideo; FC-Sleep 700
    if ($BarsUp) { KM-ShowBars; $pre = KM-Bars; $preWhat = 'the bars are up (paused)' }
    else { $pre = KM-OvWaitHidden 10; Start-Sleep -Milliseconds 500; $preWhat = 'the bars have faded (playing)' }
    G4-Check $Case $preWhat ([bool]$pre)
    $away = FC-Away
    G4-Check $Case 'Nixie is in the background, another window in front' $away.Ok $away.Detail
    $b = FC-State
    # the cursor comes over the player, to the control: no XAML pointer event, as Nixie hears it in the background
    FC-Cursor $fcEntry; FC-Sleep 350
    FC-Cursor @([int](($fcEntry[0] + $At[0]) / 2), [int](($fcEntry[1] + $At[1]) / 2)); FC-Sleep 300
    FC-Cursor $At
    $shown = [bool](FC-Wait { KM-Bars } 1.6)
    G4-Check $Case 'the cursor coming over Nixie in the background shows the bars' $shown "bars $shown, the foreground $(FC-Fg)"
    if (-not $shown) { Shot "fc-$Case-no-bars" }
    G4-Check $Case 'the cursor alone leaves Nixie in the background (no focus taken)' ((FC-Fg) -ne $script:hwnd -and (FC-Said 'in the background')) "the foreground $(FC-Fg)"
    # the click: Windows' part (the window brought to the front), then the press and release
    [void](FC-Foreground $script:hwnd)
    [void][G4Win]::Pointer($script:hwnd, $(if ($Double) { 2 } else { 1 }), $At[0], $At[1], 0)
    FC-Sleep $(if ($Double) { 1300 } else { 900 })
    $presses = @(FC-Presses)
    $went = if ($presses.Count -gt $b.Presses) { $presses[$b.Presses] } else { 'no press logged' }
    $reached = if ($Target -eq 'no control') { $went -like 'no control*' } else { $went -match "\b$Target\b" }
    G4-Check $Case "one click reaches $(if ($Target -eq 'no control') { 'the video' } else { $Target })" $reached $went
    $a = FC-Wait { $s = FC-State; if ($s.Toggles -ne $b.Toggles -or $s.Paused -ne $b.Paused -or $s.Full -ne $b.Full) { $s } } 1.5
    if (-not $a) { $a = FC-State }
    & $Effect $b $a
    # in front as Nixie itself says it (GetForegroundWindow says none on the private desktop); the keyboard in its window, on
    # the player or in what the click opened (the volume's flyout keeps it: KeepKeyboardAfterPointer)
    $front = FC-Said 'active'
    $keys = FC-Keyboard
    G4-Check $Case 'after the click Nixie is in front with the keyboard' ($front -and $keys -match "process $($script:ui.Id)\)") "front $front; keyboard $keys"
}
function FC-Toggled([string]$Case, $B, $A, [bool]$Paused) {
    G4-Check $Case "the play state reached the bridge and mpv: $(if ($Paused) { 'paused' } else { 'playing' })" ($A.Toggles -eq $B.Toggles + 1 -and $A.Paused -eq $Paused) "toggle_pause $($B.Toggles) -> $($A.Toggles); paused $($B.Paused) -> $($A.Paused)"
}
function FC-Untouched([string]$Case, $B, $A) {
    G4-Check $Case 'it neither paused nor played (no toggle_pause)' ($A.Toggles -eq $B.Toggles -and $A.Paused -eq $B.Paused) "toggle_pause $($B.Toggles) -> $($A.Toggles); paused $($B.Paused) -> $($A.Paused)"
}

# ---- the cases -------------------------------------------------------------------------------------------------------------
G4-Part 'pause' {
    FC-Case 'pause, bars faded' (FC-Centre 'PlayPauseButton') 'PlayPauseButton' $false $false { param($B, $A) FC-Toggled 'pause, bars faded' $B $A $true }
}
G4-Part 'play' {
    FC-Case 'play, bars up' (FC-Centre 'PlayPauseButton') 'PlayPauseButton' $true $true { param($B, $A) FC-Toggled 'play, bars up' $B $A $false }
}
G4-Part 'video' {
    # the video, not a control: it pauses, as a click on it does with Nixie in front (mpv and VLC don't pause on a click at
    # all, MPC-HC does: they differ, so the video keeps what it did; HANDOFF)
    FC-Case 'video' $fcVideo 'no control' $false $false { param($B, $A) FC-Toggled 'video' $B $A $true }
}
G4-Part 'double' {
    FC-Case 'video, double click' $fcVideo 'no control' $false $false {
        param($B, $A)
        $full = Wait-WindowState $script:hwnd $true 6
        $now = KM-Bool 'pause'
        G4-Check 'video, double click' 'a double click is full screen, playing as before (its first click never pauses twice)' ($full.FullScreen -and -not $now) "full screen $($full.FullScreen), paused $now (before: $($B.Paused))"
    } -Double
    FC-Front; KM-SetWindowed
}
G4-Part 'seek' {
    $r = $fcAt['SeekBar']
    $at = if ($r) { @([int]($r.X + $r.W * 0.3), [int]($r.Y + $r.H / 2)) } else { $null }
    FC-Case 'seek bar' $at 'SeekBar' $false $false {
        param($B, $A)
        $pos = $null; $want = if ($fcDuration) { $fcDuration * 0.3 } else { $null }
        $ok = [bool](FC-Wait { $script:fcPos = KM-Num 'time-pos'; $want -and $null -ne $script:fcPos -and [math]::Abs($script:fcPos - $want) -le [math]::Max(8, $fcDuration * 0.06) } 3)
        G4-Check 'seek bar' 'the click seeks to where it landed' $ok ("at {0:0.0} s, wanted about {1:0.0} s of {2:0.0}; before {3:0.0}" -f $script:fcPos, $want, $fcDuration, $B.Pos)
        FC-Untouched 'seek bar' $B $A
    }
}
G4-Part 'volume' {
    FC-Case 'volume' (FC-Centre 'VolumeButton') 'VolumeButton' $false $false {
        param($B, $A)
        $open = [bool](FC-Wait { (Find-Ui -Id 'VolumeSlider') -or (Find-Ui -Id 'MuteButton') } 2)
        G4-Check 'volume' 'the volume opens (its slider shows)' $open
        FC-Untouched 'volume' $B $A
    }
    FC-Front; [void](KM-Press 'Esc')
}
G4-Part 'fullscreen' {
    FC-Case 'full screen' (FC-Centre 'FullScreenButton') 'FullScreenButton' $false $false {
        param($B, $A)
        $full = Wait-WindowState $script:hwnd $true 6
        G4-Check 'full screen' 'the window goes full screen' $full.FullScreen
        FC-Untouched 'full screen' $B $A
    }
    FC-Front; KM-SetWindowed
}
G4-Part 'other' {
    # the other window over the player: a cursor over it is the other window's, never Nixie's (no bars, no focus)
    FC-Front; KM-SetWindowed; KM-SetPaused $false
    KM-HomeKeyboard
    FC-Cursor $fcVideo; FC-Sleep 700   # its own wake (a move) at the next heartbeat, before the fade is waited for
    $hidden = KM-OvWaitHidden 10; Start-Sleep -Milliseconds 500
    G4-Check 'other window' 'the bars have faded (playing)' $hidden
    $away = FC-Away
    G4-Check 'other window' 'Nixie is in the background, another window in front' $away.Ok $away.Detail
    $f = $fcForm.Bounds
    $probe = try { $e = [System.Windows.Automation.AutomationElement]::FromPoint((New-Object System.Windows.Point(($f.X + $f.Width * 0.5), ($f.Y + $f.Height * 0.5)))); "$($e.Current.ControlType.ProgrammaticName) '$($e.Current.Name)' process $($e.Current.ProcessId)" } catch { $_.Exception.Message }
    Say "$(G4-Id): the other window: visible $($fcForm.Visible), topmost $($fcForm.TopMost), at $($f.X),$($f.Y) $($f.Width)x$($f.Height); UI Automation at its middle: $probe (Nixie $($script:ui.Id), the harness $PID)"
    FC-Cursor @([int]($f.X + $f.Width * 0.3), [int]($f.Y + $f.Height * 0.5)); FC-Sleep 350
    FC-Cursor @([int]($f.X + $f.Width * 0.7), [int]($f.Y + $f.Height * 0.6))
    $woke = [bool](FC-Wait { KM-Bars } 1.6)
    G4-Check 'other window' 'a cursor over the other window, where it covers the player, wakes no bars' (-not $woke) "bars $woke"
    G4-Check 'other window' 'and Nixie stays in the background' ((FC-Fg) -ne $script:hwnd -and (FC-Said 'in the background')) "the foreground $(FC-Fg)"
}
G4-Part 'next' {
    # last: the next episode plays from here
    $title = FC-Title
    FC-Case 'next' (FC-Centre 'NextButton') 'NextButton' $false $false {
        param($B, $A)
        KM-ConnectPipe
        $now = FC-Wait { $t = FC-Title; if ($t -and $t -ne $title) { $t } } 20
        G4-Check 'next' 'the next episode starts' ([bool]$now) "before '$title', now '$(FC-Title)'"
        G4-Check 'next' 'it sent no toggle_pause' ((FC-Toggles) -eq $B.Toggles) "toggle_pause $($B.Toggles) -> $(FC-Toggles)"
    }
}

[void][G4Win]::Pointer($script:hwnd, 11, 0, 0, 1)   # the cursor given back to GetCursorPos
FC-Front
$fcForm.Dispose()
