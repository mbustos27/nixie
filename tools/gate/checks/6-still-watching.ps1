# The basics gate (Nixie 1.15, the still stream): "Still watching?". The dev build is given lowered limits (NIXIE_STILL_LIMITS =
# "2,3600,8": 2 episodes in a row, an hour, an 8 s prompt; a release package never reads it). S1 E1 plays (the first played never
# asks), S1 E2 starts by itself and, at its end, the question takes the Next pill's place: Continue and Stop, the video held on its
# last picture, no third episode started. What the user sees is asserted: the prompt's own buttons and names, the pill gone, the
# answer's effect. Parts, in this order (the last one leaves the player for the next episode's page):
#   continue   a gamepad's A on Continue plays S1 E3 at once; the count starts again
#   press      a key during S1 E2 resets the count: its end shows the Next countdown and plays S1 E3, no question
#   unanswered nobody answers: after the 8 s the player is gone, S1 E3's page is up with Play focused, nothing was started
#   run-offscreen.ps1 ... -Then tools\gate\checks\6-still-watching.ps1   (manifest\still115.psd1)
# Dot-sourced by drive.ps1 after the sign-in. Every name here starts with sw / Sw-. ASCII only.

$script:g4DefaultId = 'still-watching'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

function Sw-Bar([string]$Id) {
    $e = Find-Ui -Id $Id
    if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }
    $e
}
function Sw-Episode { $e = Sw-Bar 'SubtitleText'; if ($e) { $e.Current.Name } else { '' } }
function Sw-Pos { KM-Num 'time-pos' }
function Sw-Pill { $p = Find-Ui -Id 'NextPill'; if ($p -and -not $p.Current.IsOffscreen) { $p } }
function Sw-Continue { $b = Find-Ui -Id 'ContinueButton'; if ($b -and -not $b.Current.IsOffscreen) { $b } }
function Sw-Stop { $b = Find-Ui -Id 'StopButton'; if ($b -and -not $b.Current.IsOffscreen) { $b } }
# a seek over mpv's own IPC pipe (a key would be a press, and a press is what the rule counts: the episodes must run with none)
function Sw-Seek([double]$To) {
    $pipe = $null
    foreach ($f in @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)) {
        $m = Select-String -LiteralPath $f.FullName -Pattern 'IPC pipe (fluentfin-mpv-[0-9a-f-]+)' | Select-Object -Last 1
        if ($m) { $pipe = $m.Matches[0].Groups[1].Value; break }
    }
    if (-not $pipe) { throw 'no mpv IPC pipe in the log' }
    $c = New-Object System.IO.Pipes.NamedPipeClientStream('.', $pipe, [System.IO.Pipes.PipeDirection]::InOut)
    try {
        $c.Connect(3000)
        $w = New-Object System.IO.StreamWriter($c, (New-Object System.Text.UTF8Encoding($false)))
        $w.NewLine = "`n"; $w.AutoFlush = $true
        $w.WriteLine("{`"command`":[`"seek`",$($To.ToString([Globalization.CultureInfo]::InvariantCulture)),`"absolute`"]}")
        $w.WriteLine('{"command":["set_property","pause",false]}')
        Start-Sleep -Milliseconds 400
    }
    finally { $c.Dispose() }
}
function Sw-NearEnd([int]$Before) {
    [void](Wait-Until { if ($null -ne (Sw-Pos)) { $true } } -Seconds 5)
    Sw-Seek ($swE1.runtime - 40 - $Before)
}
# the question is up and the video has stopped on its last picture (the count runs): what the viewer answers
function Sw-Asking { [bool](Wait-Until { if ((KM-Bool 'pause') -and (Sw-Continue)) { $true } } -Seconds 80 -PollMs 300) }
function Sw-On([string]$Name, [int]$Seconds = 25) {
    [bool](Wait-Until { $t = Sw-Episode; if ($t -like "*$Name") { $t } } -Seconds $Seconds -PollMs 250)
}
# S1 E1 playing again from wherever the last part left it (Shift+P walks back; each press is a press, so the count is 1 again)
function Sw-First {
    for ($i = 0; $i -lt 3 -and -not ((Sw-Episode) -like "*$($swE1.name)"); $i++) {
        [void](KM-Press 'Shift+P')
        [void](Wait-Until { $t = Sw-Episode; if ($t -and $t -ne $script:swLast) { $t } } -Seconds 15 -PollMs 300)
        Start-Sleep -Seconds 2
    }
}

$swSeries = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
$swEps = @($swSeries.episodes | Where-Object { $_.season -eq 1 } | Sort-Object index)
$swE1 = $swEps[0]; $swE2 = $swEps[1]; $swE3 = $swEps[2]
Say "$(G4-Id): S1 E1 '$($swE1.name)', E2 '$($swE2.name)', E3 '$($swE3.name)', $([int]$swE1.runtime) s each"
Step-Season $false
Step-Play
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
$kmKeys['PadA'] = 0xC3
$kmKeys['PadB'] = 0xC4
KM-SetWindowed
KM-HomeKeyboard

# S1 E1 to its end (no press: the first played never asks), S1 E2 started by itself, and S1 E2 near its own end
function Sw-ToTheQuestion {
    Sw-First
    Sw-NearEnd 6
    $first = Wait-Until { Sw-Pill } -Seconds 20 -PollMs 200
    $second = Sw-On $swE2.name 25
    $script:swFirstPill = [bool]$first
    $script:swSecond = $second
    if ($second) { Sw-NearEnd 6 }
}

G4-Part 'continue' {
    KM-Ready $true
    Sw-ToTheQuestion
    G4-Check 'first' 'the first episode played shows the Next countdown, never the question, and S1 E2 starts by itself' ($script:swFirstPill -and $script:swSecond) "pill $($script:swFirstPill), second started $($script:swSecond)"
    $ask = Wait-Until { Sw-Continue } -Seconds 25 -PollMs 200
    $stop = Sw-Stop
    $pill = Sw-Pill
    G4-Check 'question' 'at S1 E2''s end the question is up with Continue and Stop, named for Narrator, and the Next pill is gone' `
        ([bool]$ask -and [bool]$stop -and -not $pill -and $ask.Current.Name -eq 'Continue watching' -and $stop.Current.Name -eq 'Stop watching') `
        "Continue '$(if ($ask) { $ask.Current.Name })', Stop '$(if ($stop) { $stop.Current.Name })', pill $([bool]$pill)"
    $keptPlaying = -not (KM-Bool 'pause')
    $asking = Sw-Asking
    Start-Sleep -Milliseconds 800
    $ask = Sw-Continue
    G4-Check 'question' 'the episode plays on under the question, then waits on its last picture with the keyboard on Continue' `
        ($keptPlaying -and $asking -and $ask.Current.HasKeyboardFocus) "kept playing $keptPlaying, asking $asking, focus on Continue $(if ($ask) { $ask.Current.HasKeyboardFocus })"
    Shot 'still-watching-question'
    [void](KM-Press 'PadA')
    $third = Sw-On $swE3.name 15
    G4-Check 'PadA' 'a gamepad''s A on Continue plays S1 E3 at once, and the question is gone' ($third -and -not (Sw-Continue)) "shown '$(Sw-Episode)'"
}

G4-Part 'press' {
    KM-Ready $true
    Sw-First
    Sw-NearEnd 6
    [void](Wait-Until { Sw-Pill } -Seconds 20 -PollMs 200)
    $second = Sw-On $swE2.name 25
    Start-Sleep -Seconds 2
    [void](KM-Press 'Right') # a press during S1 E2: the count starts over
    Sw-NearEnd 6
    $pill = Wait-Until { Sw-Pill } -Seconds 20 -PollMs 200
    Start-Sleep -Milliseconds 600
    G4-Check 'press' 'after a key during S1 E2 its end shows the Next countdown and no question' ($second -and [bool]$pill -and -not (Sw-Continue)) "second $second, pill $([bool]$pill), question $([bool](Sw-Continue))"
    $third = Sw-On $swE3.name 25
    G4-Check 'press' 'and S1 E3 starts by itself' $third "shown '$(Sw-Episode)'"
}

# 1.15 bug hunt (BH-115 M2, M3): an answer by a press or a key does only that: it plays S1 E3 (not paused, not skipped past), and the
# keyboard goes back to the player, so the bars hide by themselves (they were held by the keyboard on the Back button)
function Sw-OnThird([string]$Case, [string]$What) {
    $third = Sw-On $swE3.name 15
    Start-Sleep -Seconds 3
    G4-Check $Case $What ($third -and -not (Sw-Continue) -and -not (KM-Bool 'pause') -and (Sw-Episode) -like "*$($swE3.name)") "shown '$(Sw-Episode)', paused $(KM-Bool 'pause')"
}
G4-Part 'click' {
    KM-Ready $true; Sw-ToTheQuestion
    [void](Sw-Asking)
    [void](KM-Click -At (KM-VideoPoint))
    Sw-OnThird 'click' 'a click on the video while it asks plays S1 E3 and nothing else (it does not start paused)'
}
G4-Part 'playclick' {
    KM-Ready $true; Sw-ToTheQuestion
    [void](Sw-Asking)
    [void](KM-Click -Id 'PlayPauseButton')
    Sw-OnThird 'playclick' 'a click on the Play button while it asks plays S1 E3 and nothing else'
}
G4-Part 'seekclick' {
    KM-Ready $true; Sw-ToTheQuestion
    [void](Sw-Asking)
    # the bar is up a moment after the video has stopped: waited for (looked for once, it was sometimes not there yet)
    $bar = Wait-Until { Find-Ui -Id 'SeekBar' } -Seconds 5 -PollMs 100
    if ($bar) { [void](KM-Click -At (KM-Centre $bar)) } else { Say 'seekclick: no seek bar within 5 s of the question' }
    Sw-OnThird 'seekclick' 'a click on the seek bar while it asks plays S1 E3 from its start (no seek, not on to S1 E4)'
}
G4-Part 'spacebars' {
    KM-Ready $true; Sw-ToTheQuestion
    [void](Sw-Asking)
    [void](KM-Press 'Space')
    [void](Sw-On $swE3.name 15)
    Start-Sleep -Seconds 2
    $focus = KM-FocusName
    $hid = KM-WaitBarsHidden
    KM-OvMove
    $back = [bool](Wait-Until { if (KM-Bars) { $true } } -Seconds 3 -PollMs 200)
    G4-Check 'spacebars' 'after Space answered, the keyboard is on the player (not on Back), the bars hide by themselves and a pointer move brings them back' ($hid -and $back -and $focus -ne 'BackButton') "focus $focus, bars hid $hid, back on a move $back"
}
G4-Part 'escpill' {
    KM-Ready $true; Sw-ToTheQuestion
    $up = [bool](Wait-Until { Sw-Stop } -Seconds 10 -PollMs 100)
    [void](KM-Press 'Esc')
    Start-Sleep -Seconds 2
    G4-Check 'escpill' 'Esc while the question waits (the episode still plays) is not its Stop: the player stays' ($up -and [bool](Find-Ui -Id 'PlayPauseButton') -and -not (Find-Ui -Id 'PlayButton')) "question up $up, player there $([bool](Find-Ui -Id 'PlayPauseButton'))"
}
# the two that end it leave the player: each is the run's last (G4_PARTS names it)
G4-Part 'esc' {
    KM-Ready $true; Sw-ToTheQuestion
    [void](Sw-Asking)
    [void](KM-Press 'Esc')
    $ep = Wait-Until { $b = Find-Ui -Id 'PlayButton'; if ($b -and -not $b.Current.IsOffscreen) { $b } } -Seconds 4 -PollMs 200
    G4-Check 'esc' 'Esc while it asks is its Stop, within 4 s (not the question''s own 8 s clock): the player is gone and the next episode''s page is up' ([bool]$ep -and -not (Find-Ui -Id 'ContinueButton')) "play $([bool]$ep)"
}
G4-Part 'padb' {
    KM-Ready $true; Sw-ToTheQuestion
    [void](Sw-Asking)
    [void](KM-Press 'PadB')
    $ep = Wait-Until { $b = Find-Ui -Id 'PlayButton'; if ($b -and -not $b.Current.IsOffscreen) { $b } } -Seconds 4 -PollMs 200
    G4-Check 'padb' 'a gamepad''s B while it asks is its Stop, within 4 s (not the question''s own 8 s clock): the player is gone and the next episode''s page is up' ([bool]$ep -and -not (Find-Ui -Id 'ContinueButton')) "play $([bool]$ep)"
}

G4-Part 'unanswered' {
    KM-Ready $true
    Sw-First
    Sw-NearEnd 6
    [void](Wait-Until { Sw-Pill } -Seconds 20 -PollMs 200)
    [void](Sw-On $swE2.name 25)
    Sw-NearEnd 6
    $ask = Wait-Until { Sw-Continue } -Seconds 25 -PollMs 200
    $asking = Sw-Asking
    $play = Wait-Until { $b = Find-Ui -Id 'PlayButton'; if ($b -and -not $b.Current.IsOffscreen) { $b } } -Seconds 25 -PollMs 300
    # focus lands once the page has settled (ItemPagePlace); a few seconds are its own
    [void](Wait-Until { $b = Find-Ui -Id 'PlayButton'; if ($b -and $b.Current.HasKeyboardFocus) { $true } } -Seconds 6 -PollMs 300)
    $play = Find-Ui -Id 'PlayButton'
    # Editorial's episode page puts the keyboard on its "Cast & crew" link on arrival (any arrival, not this one: noted for the item pages' owner);
    # the keyboard is on the page there, which is what a screen saver or standby needs
    $swFocusElsewhereOk = ((Get-GateTheme) -eq 'Editorial') -and [bool](KM-Focus)
    $gone = -not (Find-Ui -Id 'PlayPauseButton') -and -not (Find-Ui -Id 'ContinueButton')
    G4-Check 'unanswered' 'with no answer the player ends: the next episode''s page is up, Play is there with the keyboard, and the player is gone' `
        ([bool]$ask -and $asking -and $gone -and [bool]$play -and ($play.Current.HasKeyboardFocus -or $swFocusElsewhereOk)) `
        "question $([bool]$ask), player gone $gone, Play $([bool]$play), focus on Play $(if ($play) { $play.Current.HasKeyboardFocus }), keyboard on $(KM-FocusName)"
    Shot 'still-watching-stopped'
}

[KeysMatrix]::Close()
