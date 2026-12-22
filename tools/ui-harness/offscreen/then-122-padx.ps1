# Nixie 1.22: a gamepad's X turns subtitles on or off in the player, as C does. On screen, in the layout theme NIXIE_LAYOUT names
# (Classic, Cinematic), against the fake server's usual test video (subtitles English and Spanish in the file, French beside it):
#   $env:NIXIE_LAYOUT='Classic'
#   run-offscreen.ps1 -DataDir <a new folder> ... -Script season,play -NoA11y -Then offscreen\then-122-padx.ps1
# What is checked: X with the keyboard on the video and on a bar's button shows "Subtitles: English" and then "Subtitles: off",
# and mpv's own track comes and goes with it; X and C share one state; a held X acts once; with the Audio and subtitles menu
# (Cinematic: its panel) open and the keyboard in it, X changes nothing, says nothing and the menu stays; once B has closed it X
# works again; and the count of presses a gamepad now needs to turn subtitles on (it was 14 and B).
# X is sent as the key the gamepad produces (VK_GAMEPAD_X, 0xC5), posted to the app's focus window as the D-pad is in the other
# checks: SendInput and a real controller's own input path (Windows.Gaming.Input to XAML) are not exercised here.
# The video is paused throughout. Names start with PX / px. ASCII only.

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$pxTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $PSScriptRoot 'then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null

$pxPad = @{ X = 0xC5; A = 0xC3; B = 0xC4; Up = 0xCB; Down = 0xCC; Left = 0xCD; Right = 0xCE }
$script:pxPresses = 0
function PX-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "122 pad X $pxTheme | $What" $Ok $Detail }
# one press of a gamepad button, to the window that has the keyboard (a flyout's own when a menu is open); -Repeat: held
function PX-Pad([string]$Button, [switch]$Repeat) {
    $target = [KeysMatrix]::FocusWindow($script:hwnd)
    if ($target -eq [IntPtr]::Zero -or [KeysMatrix]::ProcessOf($target) -ne [uint32]$script:ui.Id) { return $false }
    $script:pxPresses++
    [KeysMatrix]::Key($target, $pxPad[$Button], $false, $false, $false, [bool]$Repeat)
}
# the subtitle mpv shows: @{ Sid; Lang; Title }, Sid 'no' with none
function PX-Showing {
    $v = [KeysMatrix]::Get('sid')
    if (-not $v -or $v -in @('no', 'false')) { return @{ Sid = 'no'; Lang = ''; Title = '' } }
    @{ Sid = $v; Lang = "$([KeysMatrix]::Get('current-tracks/sub/lang'))"; Title = "$([KeysMatrix]::Get('current-tracks/sub/title'))" }
}
function PX-Text($S) { if ($S.Sid -eq 'no') { 'mpv: no subtitles' } else { "mpv: sid $($S.Sid) '$($S.Title)' $($S.Lang)" } }
function PX-WaitShowing([scriptblock]$Is, [double]$Seconds = 6) {
    $got = Wait-Until { $s = PX-Showing; if (& $Is $s) { $s } } -Seconds $Seconds -PollMs 150
    if ($got) { $got } else { PX-Showing }
}
# the line over the video once it reads as $Pattern, else $null ($script:pxLineSeen: what it read; it shows for 1.5 s)
function PX-Line([string]$Pattern, [double]$Seconds = 2.5) {
    $script:pxLineSeen = ''
    $hit = Wait-Until {
        $l = Find-Ui -Id 'ToastLabel'
        if ($l) { $script:pxLineSeen = [string]$l.Current.Name; if ($script:pxLineSeen -match $Pattern) { $script:pxLineSeen } }
    } -Seconds $Seconds -PollMs 60
    if ($hit) { $hit } else { $null }
}
function PX-Focus { $f = KM-Focus; if ($f) { if ($f.automationId) { "$($f.automationId)" } else { "$($f.type) '$($f.name)'" } } else { 'nothing' } }
function PX-MenuOpen { [bool]((Find-Ui -Id 'SubtitleTracks') -or (Find-Ui -Id 'TracksSubtitlesHeading')) }
# the bar's Audio and subtitles button as Narrator reads it: 'On' or 'Off'
function PX-ButtonState {
    $b = Find-Ui -Id 'TracksButton'
    if (-not $b) { KM-ShowBars; $b = Wait-Until { Find-Ui -Id 'TracksButton' } -Seconds 3 -PollMs 100 }
    if (-not $b) { return 'no button' }
    $p = $null
    if ($b.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { "$($p.Current.ToggleState)" } else { 'no toggle state' }
}
# X once: the line it shows (the picture taken while it shows), then what mpv has
function PX-PressX([string]$Shot, [string]$Line, [scriptblock]$Is) {
    [void](PX-Pad 'X')
    $said = PX-Line $Line
    Start-Sleep -Milliseconds 400
    Shot $Shot
    $now = PX-WaitShowing $Is
    @{ Said = $said; Seen = $script:pxLineSeen; Now = $now; Ok = [bool]$said -and [bool](& $Is $now) }
}
$pxOn = { param($s) $s.Sid -ne 'no' -and $s.Lang -eq 'eng' }
$pxOff = { param($s) $s.Sid -eq 'no' }

# ---- the player ready: its pipe, windowed, paused, subtitles off, the keyboard on the video --------------------------------------
$script:page = 'player'
[void](Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 40 -PollMs 200)
KM-ConnectPipe
[void](Wait-Until { if ($null -ne (KM-Num 'time-pos')) { $true } } -Seconds 20 -PollMs 300)
KM-SetWindowed
KM-SetPaused $true
KM-HomeKeyboard
Start-Sleep -Milliseconds 800
for ($pxI = 0; $pxI -lt 2 -and (PX-Showing).Sid -ne 'no'; $pxI++) { [void](KM-Press 'C'); [void](PX-WaitShowing $pxOff 4); Start-Sleep -Milliseconds 1800 }
$pxStart = PX-Showing
PX-Check 'the check starts with subtitles off' ($pxStart.Sid -eq 'no') (PX-Text $pxStart)

# ---- X with the keyboard on the video, then on a bar's button ---------------------------------------------------------------------
foreach ($pxWhere in 'the video', 'a bar button') {
    KM-HomeKeyboard
    Start-Sleep -Milliseconds 400
    if ($pxWhere -eq 'a bar button') {
        # the D-pad from the player shows the bars and puts the keyboard on Play/Pause
        [void](PX-Pad 'Right'); Start-Sleep -Milliseconds 500
    }
    $pxFrom = PX-Focus
    $pxTag = if ($pxWhere -eq 'the video') { 'video' } else { 'bar' }
    if ($pxWhere -eq 'a bar button') { PX-Check 'the D-pad put the keyboard on a button of the bars' ($pxFrom -match 'Button') "the keyboard is on $pxFrom" }
    $script:pxPresses = 0
    $pxR = PX-PressX "padx-$pxTheme-$pxTag-1-on" '^Subtitles: (?!off)' $pxOn
    $pxOnePress = $script:pxPresses
    PX-Check "X on ${pxWhere}: subtitles come on, in mpv too" ([bool](& $pxOn $pxR.Now)) "the keyboard was on $pxFrom; $(PX-Text $pxR.Now)"
    PX-Check "X on ${pxWhere}: the line over the video says Subtitles: English" ($pxR.Seen -eq 'Subtitles: English') "on screen: '$($pxR.Seen)'"
    PX-Check "X on ${pxWhere}: one press" ($pxOnePress -eq 1) "$pxOnePress"
    $pxState = PX-ButtonState
    PX-Check "X on ${pxWhere}: the bar's button reads on" ($pxState -eq 'On') $pxState
    PX-Check "X on ${pxWhere}: the keyboard stays where it was" ((PX-Focus) -eq $pxFrom) "from $pxFrom to $(PX-Focus)"
    Start-Sleep -Milliseconds 1700
    $pxR = PX-PressX "padx-$pxTheme-$pxTag-2-off" '^Subtitles: off' $pxOff
    PX-Check "X again on ${pxWhere}: subtitles go, in mpv too" ([bool](& $pxOff $pxR.Now)) (PX-Text $pxR.Now)
    PX-Check "X again on ${pxWhere}: the line says Subtitles: off" ($pxR.Seen -eq 'Subtitles: off') "on screen: '$($pxR.Seen)'"
    $pxState = PX-ButtonState
    PX-Check "X again on ${pxWhere}: the bar's button reads off" ($pxState -eq 'Off') $pxState
    Start-Sleep -Milliseconds 1700
}
$timings["padx_presses_to_turn_subtitles_on_$pxTheme"] = 1

# ---- X and C are one switch ---------------------------------------------------------------------------------------------------------
KM-HomeKeyboard
Start-Sleep -Milliseconds 400
[void](KM-Press 'C')
$pxC = PX-WaitShowing $pxOn
Start-Sleep -Milliseconds 1700
$pxR = PX-PressX "padx-$pxTheme-mixed-off" '^Subtitles: off' $pxOff
PX-Check 'C turns them on, X turns the same ones off' ([bool](& $pxOn $pxC) -and $pxR.Ok) "after C: $(PX-Text $pxC); after X: '$($pxR.Seen)', $(PX-Text $pxR.Now)"
Start-Sleep -Milliseconds 1700

# ---- a held X acts once ----------------------------------------------------------------------------------------------------------------
[void](PX-Pad 'X')
$pxHeld = PX-WaitShowing $pxOn
for ($pxI = 0; $pxI -lt 6; $pxI++) { [void](PX-Pad 'X' -Repeat); Start-Sleep -Milliseconds 60 }
Start-Sleep -Milliseconds 1200
$pxAfter = PX-Showing
PX-Check 'a held X turns subtitles on once (six repeats change nothing more)' ([bool](& $pxOn $pxHeld) -and $pxAfter.Sid -eq $pxHeld.Sid) "after the press: $(PX-Text $pxHeld); after the repeats: $(PX-Text $pxAfter)"
Start-Sleep -Milliseconds 800

# ---- in the open menu (Cinematic: its panel) X does nothing, with subtitles on and with them off ------------------------------------
foreach ($pxState in 'on', 'off') {
    $pxWant = if ($pxState -eq 'on') { $pxOn } else { $pxOff }
    KM-HomeKeyboard
    Start-Sleep -Milliseconds 400
    if (-not (& $pxWant (PX-Showing))) { [void](KM-Press 'C'); [void](PX-WaitShowing $pxWant); Start-Sleep -Milliseconds 1800 }
    $pxBefore = PX-Showing
    KM-ShowBars
    $pxButton = Find-Ui -Id 'TracksButton'
    if (-not $pxButton) { PX-Check "subtitles ${pxState}: the Audio and subtitles button is there" $false ''; continue }
    [void](Invoke-Element $pxButton)
    $pxOpened = [bool](Wait-Until { if (PX-MenuOpen) { $true } } -Seconds 5 -PollMs 150)
    Start-Sleep -Milliseconds 700
    # the keyboard into its lists, as a gamepad would move it
    [void](PX-Pad 'Down'); Start-Sleep -Milliseconds 400
    $pxIn = PX-Focus
    PX-Check "subtitles ${pxState}: the menu is open with the keyboard in it" ($pxOpened -and $pxIn -ne 'nothing') "the keyboard is on $pxIn"
    [void](PX-Pad 'X')
    $pxSaid = PX-Line '^Subtitles: ' 1.6
    Shot "padx-$pxTheme-menu-$pxState"
    $pxNow = PX-Showing
    PX-Check "subtitles ${pxState}: X in the open menu changes nothing in mpv" ($pxNow.Sid -eq $pxBefore.Sid) "before: $(PX-Text $pxBefore); after: $(PX-Text $pxNow)"
    PX-Check "subtitles ${pxState}: X in the open menu shows no line" (-not $pxSaid) "on screen: '$($script:pxLineSeen)'"
    PX-Check "subtitles ${pxState}: the menu stays open, the keyboard where it was" ((PX-MenuOpen) -and (PX-Focus) -eq $pxIn) "open: $(PX-MenuOpen); the keyboard is on $(PX-Focus)"
    # the way out: B closes it, and X is the player's again
    for ($pxI = 0; $pxI -lt 3 -and (PX-MenuOpen); $pxI++) { [void](PX-Pad 'B'); Start-Sleep -Milliseconds 600 }
    PX-Check "subtitles ${pxState}: B closes the menu" (-not (PX-MenuOpen)) "the keyboard is on $(PX-Focus)"
    Start-Sleep -Milliseconds 500
    $pxFlip = if ($pxState -eq 'on') { $pxOff } else { $pxOn }
    $pxR = PX-PressX "padx-$pxTheme-after-menu-$pxState" '^Subtitles: ' $pxFlip
    PX-Check "subtitles ${pxState}: with the menu closed X works again" $pxR.Ok "the keyboard was on $(PX-Focus); on screen: '$($pxR.Seen)'; $(PX-Text $pxR.Now)"
    Start-Sleep -Milliseconds 1700
}

[KeysMatrix]::Close()
