# Nixie 1.12.3 (the buttons stream), the basics gate, class 6: the Skip pill's X. The owner (2026-12-06): "skip intro button needs an x
# to get rid of it". In the job's theme, on an episode of the fake server (its intro runs 0:10 to 0:40), paused in the intro:
#   mouse     a click on the X (in its margin, outside its circle: its target is 44 square) hides the pill and its X; nothing is
#             skipped (the time stays, no skip_segment reaches the backend) and the play state stays; a seek back within the intro,
#             and one out of it and back in, keep it hidden; S still skips; the next episode's intro shows its pill again. The X is
#             drawn beside the pill: right of it, not over it, in the window.
#   keyboard  Tab reaches the pill, then its X (named "Hide Skip intro"); Enter on the X hides it, the keyboard back on the player (K
#             still pauses and plays); Esc with the keyboard on the pill hides it and nothing else (the window stays as it was); in full
#             screen, Esc on the X hides it and full screen stays, the next Esc leaves full screen; Esc with the keyboard on the player
#             leaves the pill (Esc is the player's there).
#   pad       one D-pad Up from the player puts the keyboard on the pill and changes nothing else (the D-pad is the player's
#             arrows); Right reaches the X and A hides the pill; Down from the X gives the keyboard back to the player, the pill
#             staying; B with the pill focused hides it and the player stays; a second B, playing with the bars hidden and the
#             keyboard on the player, shows the bars and changes nothing else (1.14.5, BH-1123-m5: PlayerEscape.ForPad's rule; with
#             the bars up and the keyboard on the player B leaves: the part pad-leave, run last).
#   prompts   one rule for every prompt (the review's Minor 1): near the end, the Next prompt counting down with Keep watching beside
#             it, one D-pad Up from the player puts the keyboard on Next and changes nothing else (not the volume); Left reaches
#             Keep watching and stops there; Down gives the keyboard back, the prompts staying; A on Keep watching stops the
#             countdown (the same episode); Up again reaches Next, and A on it plays the next episode.
# Each case starts on the next episode, so its intro has its own pill. G4_PARTS picks parts: mouse, keyboard, pad, prompts, pad-leave.
#   run-gate.ps1 ... -Checks skip-hide      (manifest\buttons1123.psd1)
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then tools\gate\checks\6-skip-hide.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up). Names start with sh / SH-.

$script:g4DefaultId = 'skip-hide'
. (Join-Path $PSScriptRoot 'g4-common.ps1')
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-ConnectPipe
$shTheme = Get-GateTheme
Say "$(G4-Id): theme $shTheme, client $((G4-Client) -join ','), dpi $(G4-Dpi)"

$shPad = @{ A = 0xC3; B = 0xC4; Up = 0xCB; Down = 0xCC; Left = 0xCD; Right = 0xCE }
function SH-Vk([int]$Vk) {
    $t = [KeysMatrix]::FocusWindow($script:hwnd)
    if ($t -eq [IntPtr]::Zero -or [KeysMatrix]::ProcessOf($t) -ne [uint32]$script:ui.Id) { return $false }
    [KeysMatrix]::Key($t, $Vk, $false, $false, $false, $false)
}
function SH-Pill { Find-Ui -Id 'SkipSegmentButton' }
function SH-X { Find-Ui -Id 'SkipHideButton' }
function SH-Pos { $p = KM-Num 'time-pos'; if ($null -eq $p) { -1 } else { [math]::Round($p, 1) } }
function SH-Skips {
    $log = Join-Path $DataDir 'Logs\mpv-backend.log'
    if (-not (Test-Path -LiteralPath $log)) { return 0 }
    @(Get-Content -LiteralPath $log -Encoding utf8 | Where-Object { $_ -match '<- skip_segment \(id' }).Count
}
# mpv's title of what plays (the overlay's SubtitleText is not always in the tree: two sources gave two names for one episode)
function SH-Episode { $t = [KeysMatrix]::Get('media-title'); if ($t) { $t } else { $e = Find-Ui -Id 'SubtitleText' -OffscreenToo; if ($e) { $e.Current.Name } } }
function SH-InPlayer { [bool]((Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -or (Find-Ui -Id 'SeekBar' -OffscreenToo)) }
function SH-Gone { [bool](Wait-Until { if (-not (SH-Pill) -and -not (SH-X)) { $true } } -Seconds 2.5 -PollMs 100) }
function SH-State { [pscustomobject]@{ Pos = SH-Pos; Paused = KM-Bool 'pause'; Skips = SH-Skips; Full = (Get-WindowState $script:hwnd).FullScreen; Episode = SH-Episode } }
function SH-Desc($S) { "at $($S.Pos) s, paused $($S.Paused), $($S.Skips) skip_segment, full screen $($S.Full)" }

# the next episode (the media key), paused, in its intro (0:15) with its pill and X shown; true when they show
function SH-NextIntro([string]$Case) {
    $before = SH-Episode
    [void](SH-Vk 0xB0)
    $moved = Wait-Until { $e = SH-Episode; if ($e -and $e -ne $before) { $e } } -Seconds 20 -PollMs 250
    Start-Sleep -Milliseconds 1500
    KM-SetPaused $true
    SH-Intro $Case ([bool]$moved) "episode '$before' -> '$moved'"
}
# into the intro (the start, then three 5 s steps: 0:15), the pill and its X waited for
function SH-Intro([string]$Case, [bool]$Ok = $true, [string]$Detail = '') {
    KM-HomeKeyboard
    [void](KM-Press 'Home'); Start-Sleep -Milliseconds 500
    foreach ($i in 1..3) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 300 }
    $shown = Wait-Until { if ((SH-Pill) -and (SH-X)) { $true } } -Seconds 6 -PollMs 150
    $x = SH-X
    G4-Check $Case 'in the intro, the Skip pill shows with its X' ($Ok -and [bool]$shown) "$Detail; at $(SH-Pos) s; pill $([bool](SH-Pill)), X '$(if ($x) { $x.Current.Name })'"
    [bool]$shown
}
# the keyboard (or the D-pad) moved until it is on $Id: Tab (or the D-pad's way); what it went through
function SH-TabTo([string]$Id, [int]$Max = 24) {
    $seen = @()
    for ($i = 0; $i -lt $Max; $i++) {
        $f = KM-FocusName
        if ($f -eq $Id) { return @{ Ok = $true; Path = $seen } }
        [void](KM-Press 'Tab'); Start-Sleep -Milliseconds 250
        $seen += KM-FocusName
    }
    @{ Ok = ((KM-FocusName) -eq $Id); Path = $seen }
}
function SH-PadTo([string]$Id, [int]$Max = 14) {
    $seen = @()
    for ($i = 0; $i -lt $Max; $i++) {
        $f = KM-FocusName
        if ($f -eq $Id) { return @{ Ok = $true; Path = $seen } }
        # the prompts' row is above the bottom bar's controls, at its right: Up from the player reaches it (PlayerKeyRouter.PromptPad),
        # Right the X, Left comes back
        $dir = if ($f -eq 'SkipSegmentButton' -and $Id -eq 'SkipHideButton') { 'Right' } elseif ($f -eq 'SkipHideButton') { 'Left' } else { 'Up' }
        [void](SH-Vk $shPad[$dir]); Start-Sleep -Milliseconds 300
        $seen += "$dir>$(KM-FocusName)"
    }
    @{ Ok = ((KM-FocusName) -eq $Id); Path = $seen }
}
# hidden, nothing skipped, the play state kept: $B the state before
function SH-Hidden([string]$Case, [string]$How, $B, [switch]$KeepFull) {
    $gone = SH-Gone
    Start-Sleep -Milliseconds 300
    $a = SH-State
    $ok = $gone -and $a.Skips -eq $B.Skips -and [math]::Abs($a.Pos - $B.Pos) -lt 2 -and $a.Paused -eq $B.Paused -and $a.Episode -eq $B.Episode -and (SH-InPlayer)
    if ($KeepFull) { $ok = $ok -and $a.Full -eq $B.Full }
    G4-Check $Case "$How hides the pill and its X, and skips nothing (the time, the play state and the player stay)" $ok "gone $gone; before $(SH-Desc $B); after $(SH-Desc $a)"
    # the backend offers the intro on (about every 0.5 s): it stays hidden
    Start-Sleep -Milliseconds 2000
    G4-Check $Case 'it stays hidden while the intro is still offered' (-not (SH-Pill) -and -not (SH-X)) "at $(SH-Pos) s"
    $gone
}

G4-Part 'mouse' {
    # the first episode is the play step's: paused, its intro
    if (-not (SH-Intro 'mouse')) { Shot "skip-hide-$shTheme-mouse-no-pill"; throw 'no pill in the intro' }
    $pill = SH-Pill; $x = SH-X
    $pr = [OffscreenUi]::RectOf($pill); $xr = [OffscreenUi]::RectOf($x)
    $w = New-Object G4Win+RECT; [void][G4Win]::GetWindowRect($script:hwnd, [ref]$w)
    $beside = $xr.Left -ge $pr.Right - 0.5 -and ($xr.Top + $xr.Height / 2) -gt $pr.Top -and ($xr.Top + $xr.Height / 2) -lt $pr.Bottom -and $xr.Right -le $w.R -and $xr.Bottom -le $w.B -and $xr.Width -ge 24
    G4-Check 'mouse' "the X is drawn beside the pill: right of it, centred on it, not over it, in the window" $beside ("pill {0:N0},{1:N0} {2:N0}x{3:N0}; X {4:N0},{5:N0} {6:N0}x{7:N0}; window to {8},{9}" -f $pr.X, $pr.Y, $pr.Width, $pr.Height, $xr.X, $xr.Y, $xr.Width, $xr.Height, $w.R, $w.B)
    G4-Check 'mouse' "Narrator hears the X as 'Hide Skip intro'" ($x.Current.Name -eq 'Hide Skip intro') "'$($x.Current.Name)', help '$($x.Current.HelpText)'"
    # the review's Minor 3: the X's target is the Large 44 (its 32 circle 6 in from each side, the margin transparent and the X's)
    $scale = (G4-Dpi) / 96.0
    $wDip = [math]::Round($xr.Width / $scale, 1); $hDip = [math]::Round($xr.Height / $scale, 1)
    G4-Check 'mouse' "the X's target is 44 square (DESIGN.md's Large size on a media surface)" ([math]::Abs($wDip - 44) -le 1 -and [math]::Abs($hDip - 44) -le 1) "$wDip x $hDip DIP at $(G4-Dpi) dpi"
    Shot "skip-hide-$shTheme-pill"
    $b = SH-State
    # a click in the target's top right corner, 3 DIP in: outside the 32 circle, inside the 44 square
    $corner = @([int]($xr.Right - 3 * $scale), [int]($xr.Top + 3 * $scale))
    [void](KM-Click -At $corner)
    [void](SH-Hidden 'mouse' "a click in the X's margin, outside its circle" $b)
    Shot "skip-hide-$shTheme-hidden"

    # a seek back within the intro (to 0:15 again, from 0:20), then out of it (0:45) and back in (0:35): hidden all the while
    [void](KM-Press 'Right'); Start-Sleep -Milliseconds 400; [void](KM-Press 'Left')
    Start-Sleep -Milliseconds 2200
    G4-Check 'mouse' 'a seek back within the intro keeps it hidden' (-not (SH-Pill)) "at $(SH-Pos) s"
    foreach ($i in 1..6) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 250 }
    Start-Sleep -Milliseconds 1500
    $out = SH-Pos
    foreach ($i in 1..2) { [void](KM-Press 'Left'); Start-Sleep -Milliseconds 250 }
    Start-Sleep -Milliseconds 2200
    $in = SH-Pos
    G4-Check 'mouse' 'a seek out of the intro and back into it keeps it hidden' ($out -ge 40 -and $in -ge 10 -and $in -lt 40 -and -not (SH-Pill)) "out at $out s, back in at $in s; pill $([bool](SH-Pill))"
    $sk = SH-Skips
    [void](KM-Press 'S')
    $past = Wait-Until { if ((SH-Pos) -ge 39) { $true } } -Seconds 4 -PollMs 150
    G4-Check 'mouse' 'S still skips the hidden intro' ([bool]$past -and (SH-Skips) -gt $sk) "at $(SH-Pos) s; skip_segment $sk -> $(SH-Skips)"
    # the next segment: the next episode's intro has its own pill
    [void](SH-NextIntro 'mouse (next episode)')
}

G4-Part 'keyboard' {
    if (-not (SH-Pill)) { if (-not (SH-NextIntro 'keyboard')) { throw 'no pill' } }
    KM-HomeKeyboard
    $t = SH-TabTo 'SkipHideButton'
    $order = @($t.Path)
    $pillFirst = $order.IndexOf('SkipSegmentButton') -ge 0 -and $order.IndexOf('SkipSegmentButton') -lt $order.IndexOf('SkipHideButton')
    G4-Check 'keyboard' 'Tab reaches the pill, then its X' ($t.Ok -and $pillFirst) "Tab went: $($order -join ' > ')"
    Shot "skip-hide-$shTheme-keyboard-x"
    $b = SH-State
    [void](KM-Press 'Enter')
    [void](SH-Hidden 'keyboard' 'Enter on the X' $b)
    $f = KM-FocusName
    $p0 = KM-Bool 'pause'
    [void](KM-Press 'K')
    $toggled = Wait-Until { if ((KM-Bool 'pause') -ne $p0) { $true } } -Seconds 3 -PollMs 100
    KM-SetPaused $true
    G4-Check 'keyboard' 'the keyboard is back on the player: K pauses and plays' ([bool]$toggled -and $f -notin 'SkipHideButton', 'SkipSegmentButton') "focus after: $f"

    # Esc with the keyboard on the pill
    if (SH-NextIntro 'keyboard (Esc)') {
        KM-HomeKeyboard
        $t = SH-TabTo 'SkipSegmentButton'
        G4-Check 'keyboard (Esc)' 'Tab puts the keyboard on the pill' $t.Ok "Tab went: $(@($t.Path) -join ' > ')"
        $b = SH-State
        [void](KM-Press 'Esc')
        [void](SH-Hidden 'keyboard (Esc)' 'Esc on the pill' $b -KeepFull)
    }

    # in full screen: Esc on the X hides it and full screen stays; the next Esc leaves full screen
    if (SH-NextIntro 'keyboard (full screen)') {
        [void](KM-Press 'F')
        $full = Wait-WindowState $script:hwnd $true 6
        Start-Sleep -Milliseconds 1200
        KM-HomeKeyboard
        $t = SH-TabTo 'SkipHideButton'
        $b = SH-State
        [void](KM-Press 'Esc')
        [void](SH-Hidden 'keyboard (full screen)' 'Esc on the X in full screen' $b -KeepFull)
        G4-Check 'keyboard (full screen)' 'full screen stays after that Esc' ([bool]$full -and $t.Ok -and (Get-WindowState $script:hwnd).FullScreen) "full screen at first $([bool]$full); Tab $($t.Ok)"
        [void](KM-Press 'Esc')
        $left = Wait-WindowState $script:hwnd $false 6
        G4-Check 'keyboard (full screen)' 'the next Esc leaves full screen, the player staying' ([bool]$left -and (SH-InPlayer)) "windowed $([bool]$left)"
        KM-SetWindowed
    }

    # Esc with the keyboard on the player: the pill stays (Esc is the player's there)
    if (SH-NextIntro 'keyboard (player)') {
        KM-HomeKeyboard
        $f = KM-FocusName
        [void](KM-Press 'Esc')
        Start-Sleep -Milliseconds 1200
        G4-Check 'keyboard (player)' 'Esc with the keyboard on the player leaves the pill' ((SH-Pill) -and (SH-X) -and $f -notin 'SkipHideButton', 'SkipSegmentButton' -and (SH-InPlayer)) "focus $f; pill $([bool](SH-Pill))"
    }
}

# one D-pad press with the keyboard on the player: WinUI hands the player the D-pad as the arrows (seek, volume), so while the
# pill shows Up puts the keyboard on it (PlayerKeyRouter.PromptPad), and nothing else happens (no seek, no play or pause)
function SH-PadFromPlayer([string]$Case) {
    KM-HomeKeyboard
    $f0 = KM-FocusName; $b = SH-State
    [void](SH-Vk $shPad.Up); Start-Sleep -Milliseconds 400
    $f1 = KM-FocusName; $a = SH-State
    G4-Check $Case "one D-pad Up from the player puts the keyboard on the pill, and changes nothing else" ($f1 -eq 'SkipSegmentButton' -and [math]::Abs($a.Pos - $b.Pos) -lt 1 -and $a.Paused -eq $b.Paused) "from $f0 to $f1; before $(SH-Desc $b); after $(SH-Desc $a)"
}

G4-Part 'pad' {
    if (-not (SH-NextIntro 'pad')) { throw 'no pill' }
    SH-PadFromPlayer 'pad'
    $t = SH-PadTo 'SkipHideButton'
    G4-Check 'pad' "the D-pad reaches the pill's X" $t.Ok "went: $(@($t.Path) -join ', ')"
    Shot "skip-hide-$shTheme-pad-x"
    if ($t.Ok) {
        $b = SH-State
        [void](SH-Vk $shPad.A)
        [void](SH-Hidden 'pad' "A on the X" $b)
    }
    if (SH-NextIntro 'pad (B)') {
        SH-PadFromPlayer 'pad (B)'
        # the way out without a choice: Right to the X, then Down back to the player, the pill staying and nothing else changed
        $b = SH-State
        [void](SH-Vk $shPad.Right); Start-Sleep -Milliseconds 300
        $onX = KM-FocusName
        [void](SH-Vk $shPad.Down); Start-Sleep -Milliseconds 400
        $f = KM-FocusName; $a = SH-State
        G4-Check 'pad (B)' "Right reaches the X, and Down from it gives the keyboard back to the player, the pill staying, nothing else changed" ($onX -eq 'SkipHideButton' -and $f -notin 'SkipSegmentButton', 'SkipHideButton' -and (SH-Pill) -and [math]::Abs($a.Pos - $b.Pos) -lt 1 -and $a.Paused -eq $b.Paused -and $a.Skips -eq $b.Skips) "Right > $onX, Down > $f; before $(SH-Desc $b); after $(SH-Desc $a)"
        $t = SH-PadTo 'SkipSegmentButton'
        G4-Check 'pad (B)' 'the D-pad reaches the pill' $t.Ok "went: $(@($t.Path) -join ', ')"
        if ($t.Ok) {
            $b = SH-State
            [void](SH-Vk $shPad.B)
            [void](SH-Hidden 'pad (B)' 'B on the pill' $b -KeepFull)
            # Nixie 1.14.5 (BH-1123-m5): the second B by PlayerEscape.ForPad's rule, in a state made certain first: the keyboard on
            # the player, playing (paused, the bars stay up), in a window, the bars hidden: B shows them and the player stays as it
            # was. (With the bars up and the keyboard on the player B leaves the player, as its Back button does:
            # GamepadInPlayerTests; the row's old words said B never leaves, and it held only while the keyboard was on the bars.)
            KM-HomeKeyboard
            KM-SetPaused $false
            $hid = KM-WaitBarsHidden
            $f2 = KM-FocusName
            $b2 = SH-State
            [void](SH-Vk $shPad.B)
            $shown = [bool](Wait-Until { if (KM-Bars) { $true } } -Seconds 3 -PollMs 150)
            Start-Sleep -Milliseconds 500
            $a2 = SH-State
            G4-Check 'pad (B)' 'a second B, playing in a window with the bars hidden and the keyboard on the player: the bars show, and the player stays as it was' ($hid -and -not $b2.Full -and $shown -and (SH-InPlayer) -and $a2.Episode -eq $b2.Episode -and $a2.Full -eq $b2.Full -and $a2.Paused -eq $b2.Paused) "the bars hidden first $hid (the keyboard on $f2); shown after B $shown; before $(SH-Desc $b2); after $(SH-Desc $a2)"
            KM-SetPaused $true
        }
    }
    # for the record, not a check (1.12.2's SHORTCUTS.md calls B the player's Esc): B with the keyboard on the player in full screen
    KM-HomeKeyboard
    [void](KM-Press 'F')
    if (Wait-WindowState $script:hwnd $true 6) {
        Start-Sleep -Milliseconds 500
        [void](SH-Vk $shPad.B); Start-Sleep -Milliseconds 1200
        Say "$(G4-Id) [pad]: B with the keyboard on the player in full screen: full screen after it $((Get-WindowState $script:hwnd).FullScreen), the player $(SH-InPlayer)"
        KM-SetWindowed
    }
}

# the review's Minor 1: one rule for every prompt, with the Next prompt and Keep watching (or Watch credits) near the end (the fake
# server marks the last 40 s as credits; the countdown follows the position, so it waits while paused)
function SH-Shown([string]$Id) { $p = Find-Ui -Id $Id; if ($p -and -not $p.Current.IsOffscreen) { $p } }
function SH-Row { "Keep watching $([bool](SH-Shown 'CancelNextButton')), Next $([bool](SH-Shown 'NextPill'))" }
G4-Part 'prompts' {
    KM-SetWindowed
    KM-HomeKeyboard
    KM-SetPaused $true
    # 90 %, then 5 s steps, paused, until the Next prompt counts down with Keep watching beside it
    [void](KM-Press '9'); Start-Sleep -Milliseconds 700
    for ($i = 0; $i -lt 14 -and -not ((SH-Shown 'NextPill') -and (SH-Shown 'CancelNextButton')); $i++) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 400 }
    $shown = Wait-Until { if ((SH-Shown 'NextPill') -and (SH-Shown 'CancelNextButton')) { $true } } -Seconds 4 -PollMs 150
    $next = SH-Shown 'NextPill'
    G4-Check 'prompts' 'near the end the Next prompt counts down with Keep watching beside it' ([bool]$shown) "at $(SH-Pos) s of $(KM-Num 'duration'); $(SH-Row); Next '$(if ($next) { $next.Current.Name })'"
    if (-not $shown) { Shot "skip-hide-$shTheme-no-next"; throw 'no Next prompt' }

    KM-HomeKeyboard
    $f0 = KM-FocusName; $b = SH-State; $v0 = KM-Num 'volume'
    [void](SH-Vk $shPad.Up); Start-Sleep -Milliseconds 400
    $f1 = KM-FocusName; $a = SH-State; $v1 = KM-Num 'volume'
    G4-Check 'prompts' 'one D-pad Up from the player puts the keyboard on Next (the prompt nearest the right edge), and changes nothing else (not the volume)' ($f1 -eq 'NextPill' -and $v1 -eq $v0 -and [math]::Abs($a.Pos - $b.Pos) -lt 1 -and $a.Paused -eq $b.Paused) "from $f0 to $f1; volume $v0 -> $v1; before $(SH-Desc $b); after $(SH-Desc $a)"
    Shot "skip-hide-$shTheme-pad-next"
    [void](SH-Vk $shPad.Left); Start-Sleep -Milliseconds 350; $l1 = KM-FocusName
    [void](SH-Vk $shPad.Left); Start-Sleep -Milliseconds 350; $l2 = KM-FocusName
    G4-Check 'prompts' 'Left reaches Keep watching, and a second Left stays there' ($l1 -eq 'CancelNextButton' -and $l2 -eq 'CancelNextButton') "Left > $l1, Left > $l2"
    $b = SH-State
    [void](SH-Vk $shPad.Down); Start-Sleep -Milliseconds 400
    $f = KM-FocusName; $a = SH-State
    G4-Check 'prompts' 'Down gives the keyboard back to the player, the prompts staying, nothing else changed' ($f -notin 'CancelNextButton', 'NextPill' -and (SH-Shown 'NextPill') -and (SH-Shown 'CancelNextButton') -and [math]::Abs($a.Pos - $b.Pos) -lt 1 -and $a.Paused -eq $b.Paused) "focus $f; $(SH-Row); before $(SH-Desc $b); after $(SH-Desc $a)"

    # A on Keep watching: the countdown stops, the same episode stays, the Next prompt stays without it
    [void](SH-Vk $shPad.Up); Start-Sleep -Milliseconds 350
    [void](SH-Vk $shPad.Left); Start-Sleep -Milliseconds 350
    $on = KM-FocusName; $b = SH-State
    [void](SH-Vk $shPad.A)
    $stopped = Wait-Until { if (-not (SH-Shown 'CancelNextButton')) { $true } } -Seconds 3 -PollMs 100
    Start-Sleep -Milliseconds 500
    $a = SH-State
    G4-Check 'prompts' 'A on Keep watching stops the countdown: the same episode, the play state kept, the Next prompt staying' ($on -eq 'CancelNextButton' -and [bool]$stopped -and $a.Episode -eq $b.Episode -and $a.Paused -eq $b.Paused -and (SH-Shown 'NextPill')) "on $on; $(SH-Row); focus after $(KM-FocusName); before $(SH-Desc $b); after $(SH-Desc $a)"

    # the keyboard back on the player (Keep watching went with it): Up reaches Next, the one prompt left, and A plays the next episode
    [void](SH-Vk $shPad.Up); Start-Sleep -Milliseconds 400
    $on = KM-FocusName; $b = SH-State
    [void](SH-Vk $shPad.A)
    $moved = Wait-Until { $e = SH-Episode; if ($e -and $e -ne $b.Episode) { $e } } -Seconds 20 -PollMs 250
    G4-Check 'prompts' 'Up from the player reaches Next again, and A on it plays the next episode' ($on -eq 'NextPill' -and [bool]$moved) "on $on; '$($b.Episode)' -> '$moved'"
}

# Nixie 1.14.5 (the review of wip/1145-minors, Minor 6): the other half of ForPad's rule for 'pad (B)': in a window, the bars up
# (paused: they stay) and the keyboard on the player, B leaves the player, as its Back button does. Last, since it leaves the player.
G4-Part 'pad-leave' {
    KM-SetWindowed
    KM-SetPaused $true
    KM-HomeKeyboard
    $f = KM-FocusName; $bars = KM-Bars; $b = SH-State
    $since = Get-Epoch
    [void](SH-Vk $shPad.B)
    $left = [bool](Wait-Until { if (-not (SH-InPlayer)) { $true } } -Seconds 6 -PollMs 200)
    $said = @(G4-Log ($since - 1) '\[input\] the gamepad''s B leaves the player')
    G4-Check 'pad (B)' 'B, paused in a window with the bars up and the keyboard on the player: it leaves the player, as its Back button does' ($bars -and -not $b.Full -and $left -and $said.Count -ge 1) "the bars up $bars, the keyboard on $f, $(SH-Desc $b); the player left $left; the app's log: $($said.Count) line(s)"
}
