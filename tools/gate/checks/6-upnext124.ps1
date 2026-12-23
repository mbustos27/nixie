# The basics gate (Nixie 1.23.1, the owner: "really work on the up next on drive in"): Up next in the player. Near an episode's end the
# shared Next prompt shows (Keep watching, Next episode in N); in Drive-in a marquee stands over it: UP NEXT, what plays next, and the
# seconds before it starts in nixie tubes. What the viewer sees, in the theme the run is in:
#   board    S1 E1 near its end, the keyboard first (no pointer yet): Drive-in's board names S1 E2 and counts with the prompt, inside
#            the window, over the buttons and clear of them and of the seek bar; paused, the count holds and says so. Any other theme:
#            no board, the same prompt. Then Esc stops the countdown: the board stays without its tubes, Keep watching goes; a second
#            Esc leaves the player where it is.
#   ways     the other ways out and on, each on an episode of its own: a gamepad's B, a click on Keep watching, a click on the prompt
#            (it plays the next episode and the board goes), and the mini player (no board, back in full it stands again).
#   finale   the season's last episode: the board names the next season's first (S2 E1).
#   last     the show's last episode: no prompt and no board, through to the end.
#   sizes    1280 x 800 and 2560 x 1392: the board inside the window; 620 x 560: the prompt alone.
#   themes   (dev build) the next layout theme mid-countdown and round again: the board goes with Drive-in and comes back with it.
#   run-gate.ps1 ... -Checks upnext124        (manifest\upnext124.psd1)
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\6-upnext124.ps1
# Against the fake server only. Dot-sourced by drive.ps1 after the sign-in (Nixie's controls, the default; a dev build: the pointer
# hook). Every name here starts with un / Un-. ASCII only.

$script:g4DefaultId = 'upnext124'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

$unDriveIn = (Get-GateTheme) -eq 'DriveIn'
function Un-Bar([string]$Id) {
    $e = Find-Ui -Id $Id
    if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }
    $e
}
function Un-Episode { $e = Un-Bar 'SubtitleText'; if ($e) { $e.Current.Name } else { '' } }
function Un-Pos { KM-Num 'time-pos' }
function Un-Shown([string]$Id) { $e = Find-Ui -Id $Id; if ($e -and -not $e.Current.IsOffscreen) { $e } }
function Un-Rect($Element) { if ($Element) { [OffscreenUi]::RectOf($Element) } }
function Un-Apart($A, $B) { -not $A -or -not $B -or $A.X + $A.Width -le $B.X -or $B.X + $B.Width -le $A.X -or $A.Y + $A.Height -le $B.Y -or $B.Y + $B.Height -le $A.Y }
# what the board shows now: its three texts (null when it does not stand), as Narrator reads them
function Un-Board {
    $h = Un-Shown 'UpNextHeading'
    if (-not $h) { return $null }
    $t = Un-Shown 'UpNextTitle'; $c = Un-Shown 'UpNextCount'
    [pscustomobject]@{ Heading = $h.Current.Name; Title = $(if ($t) { $t.Current.Name } else { '' }); Count = $(if ($c) { $c.Current.Name } else { '' })
        HeadingRect = Un-Rect $h; TitleRect = Un-Rect $t; CountRect = Un-Rect $c }
}
function Un-Text($B) { if ($B) { "board '$($B.Heading)' / '$($B.Title)' / '$($B.Count)'" } else { 'no board' } }
# $Before seconds before the credits (the fake marks the last 40 s), playing: digit 9 (90 %), then 5 s steps
function Un-NearEnd([int]$Before) {
    KM-SetPaused $true
    [void](KM-Press '9'); Start-Sleep -Milliseconds 700
    [void](Wait-Until { if ($null -ne (Un-Pos)) { $true } } -Seconds 3)
    $want = $unRuntime - 40 - $Before
    for ($i = 0; $i -lt 12 -and (Un-Pos) -lt $want - 3; $i++) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 300 }
    KM-SetPaused $false
}
# the countdown running: the prompt named "Next episode in N...", then held (paused) so what shows can be read
function Un-Countdown([switch]$Hold) {
    $p = Wait-Until { $x = Un-Shown 'NextPill'; if ($x -and $x.Current.Name -match '^Next episode in \d+') { $x } } -Seconds 25 -PollMs 120
    if ($p -and $Hold) { KM-SetPaused $true; Start-Sleep -Milliseconds 500 }
    $p
}
function Un-PlayRow($Episode) {
    $row = Wait-Until { Find-Ui -Name $Episode.name -Type 'ListItem' -Contains -OffscreenToo } -Seconds 15 -PollMs 200
    if (-not $row) { throw "no row for S$($Episode.season) E$($Episode.index) on the season's page" }
    [void](Invoke-Element $row)
    $script:page = 'player'
    $on = Wait-Until { $t = Un-Episode; if ($t -like "*$($Episode.name)") { $t } } -Seconds 40 -PollMs 300
    if (-not $on) { throw "S$($Episode.season) E$($Episode.index) did not start (shown '$(Un-Episode)')" }
    Start-Sleep -Seconds 3
}
function Un-NextEpisode($Episode) {
    [void](KM-Press 'Shift+N')
    $on = Wait-Until { $t = Un-Episode; if ($t -like "*$($Episode.name)") { $t } } -Seconds 25 -PollMs 300
    if (-not $on) { throw "Shift+N did not reach S$($Episode.season) E$($Episode.index) (shown '$(Un-Episode)')" }
    Start-Sleep -Seconds 3
}
# the board is inside the window, over the prompt's buttons and clear of them, and its title and tubes do not meet
function Un-Placed([string]$Case, $B) {
    $c = G4-Client
    $pill = Un-Rect (Un-Shown 'NextPill'); $keep = Un-Rect (Un-Shown 'CancelNextButton'); $seek = Un-Rect (Un-Shown 'SeekBar')
    $parts = @($B.HeadingRect, $B.TitleRect, $B.CountRect | Where-Object { $_ })
    $inside = -not @($parts | Where-Object { $_.X -lt $c[0] + 8 -or $_.Y -lt $c[1] + 40 -or $_.X + $_.Width -gt $c[0] + $c[2] - 8 -or $_.Y + $_.Height -gt $c[1] + $c[3] - 8 })
    $over = $pill -and -not @($parts | Where-Object { $_.Y + $_.Height -gt $pill.Y })
    $clear = -not @($parts | Where-Object { -not (Un-Apart $_ $pill) -or -not (Un-Apart $_ $keep) -or -not (Un-Apart $_ $seek) })
    G4-Check $Case 'the board is inside the window, over the prompt''s buttons, clear of them and of the seek bar, and its title and tubes do not meet' `
        ($inside -and $over -and $clear -and (Un-Apart $B.TitleRect $B.CountRect) -and (Un-Apart $B.HeadingRect $B.CountRect)) `
        "client $($c -join ','); title $($B.TitleRect); count $($B.CountRect); prompt $pill; seek bar $seek; inside $inside, over $over, clear $clear"
}

# ---- the start: the series not watched, its first season's page, S1 E1 playing ----------------------------------------------
$unSeries = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
$unAll = @($unSeries.episodes | Sort-Object season, index)
$unS1 = @($unAll | Where-Object { $_.season -eq 1 })
$unRuntime = $unS1[0].runtime
$unLastSeason = ($unAll | ForEach-Object { $_.season } | Measure-Object -Maximum).Maximum
Say "$(G4-Id): $($unAll.Count) episodes in $unLastSeason seasons, $($unS1.Count) in season 1, $([int]$unRuntime) s each; theme $(Get-GateTheme)"
if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native' -and $script:page -notin 'series', 'season') {
    # a native Silo sorts its Shows without the leading article, so the series is not among the first cards: its letter first
    Open-Library $fixture.series.library
    $unLetter = Wait-Until { Find-Ui -Name 'Jump to S' -Type 'Button' } -Seconds 20 -PollMs 250
    if ($unLetter) { Say "$(G4-Id): the letter S ($(Invoke-Element $unLetter))"; Start-Sleep -Seconds 3 }
    $script:page = "library:$($fixture.series.library)"
}
Step-Season $false
if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native') {
    # the row itself, not Step-Play: its check reads a Jellyfin's playback reports, and a native Silo is told in its own protocol
    $unRow = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 200
    if (-not $unRow) { throw 'no row for the first episode on the season''s page' }
    [void](Invoke-Element $unRow)
    $script:page = 'player'
    [void](Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 40 -PollMs 300)
    Start-Sleep -Seconds 5
}
else { Step-Play }
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
$kmKeys['PadB'] = 0xC4
$kmKeys['P'] = 0x50
KM-SetWindowed
[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 1200

# ---- board: the keyboard first (Step-Play left it on Play/Pause; no pointer has touched the player yet) ------------------------
G4-Part 'board' {
    Un-NearEnd 5
    $pill = Un-Countdown
    $was = if ($pill) { $pill.Current.Name } else { '' }
    $b = Un-Board
    Shot "$(G4-Id)-countdown"
    $want = if ($was -match '^Next episode in \d+: (.+)$') { $Matches[1] } else { '' }
    G4-Check 'S1 E1' 'near the end the shared prompt counts down and is named with what plays next (S1 E2)' ($was -match '^Next episode in \d+: S1 E2 ' -and $want -like "*$($unS1[1].name)") "prompt '$was'"
    if ($unDriveIn) {
        G4-Check 'S1 E1' 'Drive-in: the Up next board stands over the prompt and names the same episode' ([bool]$b -and $b.Heading -eq 'Up next' -and $b.Title -eq $want -and $want) (Un-Text $b)
        $left = if ($b -and $b.Count -match '^Starts in (\d+) seconds?$') { [int]$Matches[1] } else { -1 }
        $said = if ($was -match ' in (\d+)') { [int]$Matches[1] } else { -9 }
        G4-Check 'S1 E1' 'its tubes count the seconds the prompt counts' ($left -ge 0 -and [math]::Abs($left - $said) -le 2) "tubes '$(if ($b) { $b.Count })', prompt '$was'"
        if ($b) { Un-Placed 'S1 E1' $b }
        # the count holds while the video is paused, and the board says so
        KM-SetPaused $true; Start-Sleep -Milliseconds 700
        $held = Un-Board
        Shot "$(G4-Id)-paused"
        G4-Check 'S1 E1' 'paused, the count holds and the tubes say so' ([bool]$held -and $held.Count -match '^Paused, \d+ seconds? before it starts$') (Un-Text $held)
        KM-SetPaused $false; Start-Sleep -Milliseconds 400
    }
    else {
        G4-Check 'S1 E1' "$(Get-GateTheme): no board, the prompt as it was" (-not $b -and [bool](Un-Shown 'CancelNextButton')) (Un-Text $b)
    }
    # Esc stops the countdown; the board stays, without its tubes
    [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 900
    KM-SetPaused $true
    $pill = Un-Shown 'NextPill'; $name = if ($pill) { $pill.Current.Name } else { '' }
    $b = Un-Board
    Shot "$(G4-Id)-stopped"
    G4-Check 'Esc' 'Esc stops the countdown: the prompt says Next episode with no count and Keep watching goes' ($name -match '^Next episode\b' -and $name -notmatch '\bin \d+' -and -not (Un-Shown 'CancelNextButton')) "prompt '$name'"
    if ($unDriveIn) { G4-Check 'Esc' 'the board stays, still naming S1 E2, with no tubes' ([bool]$b -and $b.Title -like "*$($unS1[1].name)" -and -not $b.Count) (Un-Text $b) }
    # a second Esc (a double press): the player stays where it is, the same episode
    [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 900
    G4-Check 'Esc' 'a second Esc leaves the player where it is, on the same episode' ((Un-Episode) -like "*$($unS1[0].name)" -and [bool](Un-Bar 'PlayPauseButton')) "shown '$(Un-Episode)'; keyboard on $(KM-FocusName)"
    KM-SetPaused $false
}

# ---- ways: each on an episode of its own (a stop holds for its episode) ---------------------------------------------------------
G4-Part 'ways' {
    # a gamepad's B, on S1 E2
    Un-NextEpisode $unS1[1]
    KM-Ready $true
    Un-NearEnd 5
    $pill = Un-Countdown
    [void](KM-Press 'PadB'); Start-Sleep -Milliseconds 900
    KM-SetPaused $true
    $pill = Un-Shown 'NextPill'; $name = if ($pill) { $pill.Current.Name } else { '' }
    $b = Un-Board
    G4-Check 'gamepad B' 'a gamepad''s B stops the countdown, and the player stays' ($name -match '^Next episode\b' -and $name -notmatch '\bin \d+' -and -not (Un-Shown 'CancelNextButton') -and [bool](Un-Bar 'PlayPauseButton')) "prompt '$name'"
    if ($unDriveIn) { G4-Check 'gamepad B' 'the board stays, with no tubes' ([bool]$b -and -not $b.Count -and $b.Title -like "*$($unS1[2].name)") (Un-Text $b) }

    # a click on Keep watching, on S1 E3 (in its credits: Watch credits); 12 s on, the same episode still plays
    Un-NextEpisode $unS1[2]
    KM-Ready $true
    Un-NearEnd 5
    $pill = Un-Countdown
    $clicked = KM-Click 'CancelNextButton'
    Start-Sleep -Milliseconds 600
    $pill = Un-Shown 'NextPill'; $name = if ($pill) { $pill.Current.Name } else { '' }
    $b = Un-Board
    G4-Check 'click' 'a click on Watch credits stops the countdown' ($clicked -and $name -match '^Next episode\b' -and $name -notmatch '\bin \d+' -and -not (Un-Shown 'CancelNextButton')) "prompt '$name'"
    if ($unDriveIn) { G4-Check 'click' 'the board stays, with no tubes' ([bool]$b -and -not $b.Count) (Un-Text $b) }
    Start-Sleep -Seconds 12
    G4-Check 'click' '12 s on, the same episode still plays: nothing started by itself' ((Un-Episode) -like "*$($unS1[2].name)") "shown '$(Un-Episode)'"

    # the mini player hides the prompt and the board; back in full they stand again (S1 E4, the countdown held)
    Un-NextEpisode $unS1[3]
    KM-Ready $true
    Un-NearEnd 5
    $pill = Un-Countdown -Hold
    $before = Un-Board
    [void](KM-Press 'P'); Start-Sleep -Seconds 2
    $mini = Un-Board; $miniPill = Un-Shown 'NextPill'
    [void](KM-Press 'P'); Start-Sleep -Seconds 2
    $back = Un-Board; $backPill = Un-Shown 'NextPill'
    G4-Check 'mini' 'the mini player shows neither the prompt nor a board; back in full the prompt is there again' (-not $mini -and -not $miniPill -and [bool]$backPill) "mini: $(Un-Text $mini), prompt $([bool]$miniPill); full: prompt $([bool]$backPill)"
    if ($unDriveIn) { G4-Check 'mini' 'and the board stands again, as before' ([bool]$before -and [bool]$back -and $back.Title -eq $before.Title) "before $(Un-Text $before); after $(Un-Text $back)" }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 1200

    # a click on the prompt plays the next episode now, and the board goes with the prompt
    KM-SetPaused $false
    $pill = Un-Countdown
    $clicked = KM-Click 'NextPill'
    $on = Wait-Until { $t = Un-Episode; if ($t -like "*$($unS1[4].name)") { $t } } -Seconds 20 -PollMs 300
    Start-Sleep -Seconds 2
    $b = Un-Board
    G4-Check 'play now' 'a click on the prompt plays the next episode, and neither the prompt nor a board is left over it' ($clicked -and [bool]$on -and -not $b -and -not (Un-Shown 'NextPill')) "shown '$(Un-Episode)'; $(Un-Text $b)"
}

# ---- finale: the season's last episode names the next season's first ---------------------------------------------------------
G4-Part 'finale' {
    $last = $unS1[-1]
    $first = @($unAll | Where-Object { $_.season -eq 2 })[0]
    for ($i = 0; $i -lt 12 -and (Un-Episode) -notlike "*$($last.name)"; $i++) {
        [void](KM-Press 'Shift+N')
        $at = Un-Episode
        [void](Wait-Until { $t = Un-Episode; if ($t -and $t -ne $at) { $t } } -Seconds 20 -PollMs 300)
        Start-Sleep -Seconds 2
    }
    if ((Un-Episode) -notlike "*$($last.name)") { throw "S1 E$($last.index) was not reached (shown '$(Un-Episode)')" }
    KM-Ready $true
    Un-NearEnd 5
    $pill = Un-Countdown -Hold
    $was = if ($pill) { $pill.Current.Name } else { '' }
    $b = Un-Board
    Shot "$(G4-Id)-finale"
    G4-Check 'finale' 'at the season''s last episode the prompt names the next season''s first (S2 E1)' ($was -match '^Next episode in \d+: S2 E1 ' -and $was -like "*$($first.name)") "prompt '$was'"
    if ($unDriveIn) {
        G4-Check 'finale' 'and so does the board' ([bool]$b -and $b.Title -like 'S2 E1 *' -and $b.Title -like "*$($first.name)") (Un-Text $b)
        if ($b) { Un-Placed 'finale' $b }
    }
}

# ---- sizes: on the finale's held countdown ------------------------------------------------------------------------------------
G4-Part 'sizes' {
    $small = $null
    foreach ($size in @(@(1280, 800), @(2560, 1392), @(620, 560))) {
        [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, $size[0], $size[1]); Start-Sleep -Milliseconds 1800
        $b = Un-Board; $pill = Un-Shown 'NextPill'
        Shot "$(G4-Id)-$($size[0])"
        # Nixie 1.23.1 (the owner: "scale the board on large screens"): in a 2560 x 1392 player the board's words are larger than at
        # 1280 x 800 (by the player's height over 1080: about 1.25), when the window really is that large here
        if ($unDriveIn -and $b -and $size[0] -eq 1280) { $small = $b.HeadingRect.Height }
        if ($unDriveIn -and $b -and $size[0] -eq 2560 -and $small) {
            if ((G4-Client)[3] -lt 1300 * (G4-Dpi) / 96.0) { Say "$(G4-Id): the window does not reach 2560 x 1392 here (client $((G4-Client) -join ',')): the larger board is DriveInPlayerUpNextTests' alone" }
            else { G4-Check '2560 x 1392' 'the board shows larger than at 1280 x 800 (it grows with a large player)' ($b.HeadingRect.Height -ge 1.15 * $small) "heading $([int]$b.HeadingRect.Height) px high, $([int]$small) at 1280 x 800" }
        }
        if ($size[0] -lt 640) {
            if ((G4-Client)[2] -ge 640) { Say "$(G4-Id): the window does not go under 640 wide here (client $((G4-Client)[2])): the small-player case is DriveInPlayerUpNextTests' alone"; continue }
            G4-Check "$($size[0]) x $($size[1])" 'a player too small for a board shows the prompt alone' ([bool]$pill -and -not $b) "prompt $([bool]$pill); $(Un-Text $b)"
        }
        elseif ($unDriveIn) {
            G4-Check "$($size[0]) x $($size[1])" 'the board stands with the prompt' ([bool]$pill -and [bool]$b) (Un-Text $b)
            if ($b) { Un-Placed "$($size[0]) x $($size[1])" $b }
        }
        else { G4-Check "$($size[0]) x $($size[1])" "$(Get-GateTheme): no board, the prompt as it was" ([bool]$pill -and -not $b) (Un-Text $b) }
    }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 1500
}

# ---- themes: the next layout theme mid-countdown, and round again (the dev build's hook) ----------------------------------------
G4-Part 'themes' {
    $start = [bool](Un-Board)
    $seen = @()
    for ($i = 1; $i -le 4; $i++) {
        $p = KM-VideoPoint
        [void][G4Win]::Pointer($script:hwnd, 6, $p[0], $p[1], 0)
        Start-Sleep -Seconds 3
        $seen += [bool](Un-Board)
        if ($i -eq 1) { Shot "$(G4-Id)-next-theme" }
    }
    $pill = Un-Shown 'NextPill'
    # the four themes in turn, back where it began: only Drive-in has the board, and the prompt is there in each
    G4-Check 'theme switch' 'through the four layout themes and back: the board stands in Drive-in only, and stands again there' `
        ($seen[3] -eq $start -and @($seen | Where-Object { $_ }).Count -eq 1 -and [bool]$pill) "began $start; after each switch: $($seen -join ', '); prompt $([bool]$pill)"
}

# ---- last: the show's last episode has nothing next: no prompt, no board, to its end -----------------------------------------
G4-Part 'last' {
    $end = $unAll[-1]
    # away from the player, every episode but the last marked watched: Play starts the last one
    KM-SetPaused $false
    Key 0xA6
    [void](Wait-Until { Find-EpisodeRow } -Seconds 15 -PollMs 200)
    $script:page = 'season'
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $true })
    [void](Invoke-Server '/__harness/played' 'POST' @{ id = $end.id; played = $false })
    Start-Sleep -Seconds 3
    $play = Wait-Ui -Id 'PlayButton' -Seconds 6
    if ($play) {
        [void](Invoke-Element $play)
        $script:page = 'player'
        [void](Wait-Until { $t = Un-Episode; if ($t) { $t } } -Seconds 40 -PollMs 300)
        Start-Sleep -Seconds 3
    }
    else { Un-PlayRow $unS1[-1] }   # a page with no Play of its own: from the season's last row, on with Next
    for ($i = 0; $i -lt 26 -and (Un-Episode) -notlike "*$($end.name)"; $i++) {
        $at = Un-Episode
        [void](KM-Press 'Shift+N')
        [void](Wait-Until { $t = Un-Episode; if ($t -and $t -ne $at) { $t } } -Seconds 15 -PollMs 300)
        Start-Sleep -Seconds 1
    }
    if ((Un-Episode) -notlike "*$($end.name)") { throw "the last episode was not reached (shown '$(Un-Episode)')" }
    Start-Sleep -Seconds 3
    KM-Ready $true
    Un-NearEnd 5
    $sawPill = $false; $sawBoard = $false
    $until = (Get-Date).AddSeconds(22)
    while ((Get-Date) -lt $until) {
        if (Un-Shown 'NextPill') { $sawPill = $true }
        if (Un-Board) { $sawBoard = $true }
        Start-Sleep -Milliseconds 700
    }
    Shot "$(G4-Id)-last"
    G4-Check 'last episode' "S$($end.season) E$($end.index), the show's last: through its credits no prompt and no board ever show" (-not $sawPill -and -not $sawBoard) "prompt seen $sawPill, board seen $sawBoard"
}

# ---- series: what a show's Play names is what its list marks and what plays (Nixie 1.23.1: one rule, ItemPlay.StartIndex) ----------
# From the player back to the season's page, then the series' page. With S1 E3 part watched and E1, E2 never marked, Play said
# "Play S1 E1" beside E3's time left and E3's "Up next", and started E1.
# (the page asks the server again first, R: a change made on another device, as the harness makes it, is not pushed into an
# open page's Play label)
function Un-PlayName([string]$Like, [double]$Seconds = 15) {
    Key 0x52; Start-Sleep -Seconds 2
    $b = Wait-Until { $x = Find-Ui -Id 'PlayButton'; if ($x -and $x.Current.Name -match $Like) { $x } } -Seconds $Seconds -PollMs 250
    if (-not $b) { $b = Find-Ui -Id 'PlayButton' }
    if ($b) { $b.Current.Name } else { '' }
}
function Un-Row($Episode) {
    $r = Find-Ui -Name $Episode.name -Type 'ListItem' -Contains -OffscreenToo
    if (-not $r) { $r = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, '', $Episode.name) }
    if ($r) { $r.Current.Name } else { '' }
}
function Un-LeftSaid { $e = Find-Ui -Name 'left' -Contains; if ($e -and -not $e.Current.IsOffscreen -and $e.Current.Name -match '^\d+ (minutes?|hours?)\b.* left$') { $e.Current.Name } else { '' } }
G4-Part 'series' {
    KM-SetPaused $false
    Key 0xA6
    [void](Wait-Until { Find-EpisodeRow } -Seconds 15 -PollMs 200)
    $script:page = 'season'
    $e3 = $unS1[2]
    $at = [int]($unRuntime * 0.4)
    $minutes = [int][math]::Ceiling(($unRuntime - $at) / 60)
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
    $none = Un-PlayName '^Play S1 E1\b'
    G4-Check 'nothing watched' 'the season''s page: Play names the first episode (Play S1 E1)' ($none -match '^Play S1 E1\b') "Play is named '$none'"
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $e3.id; seconds = $at })
    $season = Un-PlayName '^Resume S1 E3\b'
    Shot "$(G4-Id)-season-resume"
    G4-Check 'E3 in progress' 'the season''s page: Play names the episode in progress (Resume S1 E3), not the first never marked' ($season -match '^Resume S1 E3\b') "Play is named '$season'"
    G4-Check 'E3 in progress' 'the season''s page marks that episode Up next, and no other' ((Un-Row $e3) -match ', up next$' -and (Un-Row $unS1[0]) -notmatch 'up next') "E3 row '$(Un-Row $e3)'; E1 row '$(Un-Row $unS1[0])'"
    # the series' page
    Key 0xA6
    [void](Wait-Until { Find-Ui -Name "$($fixture.season.name) details" -Type 'Hyperlink' -OffscreenToo } -Seconds 15 -PollMs 200)
    $script:page = 'series'
    $name = Un-PlayName '^Resume S1 E3\b'
    Start-Sleep -Milliseconds 800
    $left = Un-LeftSaid
    Shot "$(G4-Id)-series-resume"
    G4-Check 'E3 in progress' 'the series'' page: Play names the episode in progress (Resume S1 E3)' ($name -match '^Resume S1 E3\b') "Play is named '$name'"
    G4-Check 'E3 in progress' 'its list marks that episode Up next, and no other' ((Un-Row $e3) -match ', up next$' -and (Un-Row $unS1[0]) -notmatch 'up next') "E3 row '$(Un-Row $e3)'; E1 row '$(Un-Row $unS1[0])'"
    if ($unDriveIn) { G4-Check 'E3 in progress' "Drive-in: the time left beside Play is that episode's ($minutes minutes left)" ($left -eq "$minutes minutes left") "said '$left'" }
    # Play resumes it where it was
    $play = Find-Ui -Id 'PlayButton'
    if ($play) { [void](Invoke-Element $play) }
    $script:page = 'player'
    $on = Wait-Until { $t = Un-Episode; if ($t) { $t } } -Seconds 40 -PollMs 300
    $pos = Wait-Until { $p = Un-Pos; if ($null -ne $p -and $p -gt 1) { $p } } -Seconds 15 -PollMs 300
    KM-SetPaused $true
    Shot "$(G4-Id)-series-played"
    G4-Check 'E3 in progress' 'Play starts that episode, at its point' ($on -like "*$($e3.name)" -and $pos -ge $at - 12 -and $pos -le $at + 40) "shown '$on' at $([int]$pos) s (its point: $at s)"
    KM-SetPaused $false
    Key 0xA6
    [void](Wait-Until { Find-Ui -Name "$($fixture.season.name) details" -Type 'Hyperlink' -OffscreenToo } -Seconds 15 -PollMs 200)
    $script:page = 'series'
    Start-Sleep -Seconds 2
    # the last one watched finished: the next one, with no time left beside it
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
    foreach ($e in $unS1[0..2]) { [void](Invoke-Server '/__harness/played' 'POST' @{ id = $e.id; played = $true }) }
    $name = Un-PlayName '^Play S1 E4\b'
    Start-Sleep -Milliseconds 800
    G4-Check 'E1 to E3 watched' 'Play names the next one (Play S1 E4), marks it, and no time left stands beside it' ($name -match '^Play S1 E4\b' -and (Un-Row $unS1[3]) -match ', up next$' -and -not (Un-LeftSaid)) "Play is named '$name'; E4 row '$(Un-Row $unS1[3])'; left '$(Un-LeftSaid)'"
    # one watched further on: Play goes on from there, the gap behind it does not pull it back
    [void](Invoke-Server '/__harness/played' 'POST' @{ id = $unS1[5].id; played = $true })
    $name = Un-PlayName '^Play S1 E7\b'
    G4-Check 'E6 watched too' 'Play goes on after the last one watched (Play S1 E7), not back to the gap (E4)' ($name -match '^Play S1 E7\b') "Play is named '$name'"
    # everything watched, then nothing
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $true })
    $name = Un-PlayName '^Play from the start\b'
    $marked = @($unS1 | Where-Object { (Un-Row $_) -match 'up next' }).Count
    G4-Check 'all watched' 'Play says Play from the start, and no episode is marked Up next' ($name -match '^Play from the start\b' -and $marked -eq 0) "Play is named '$name'; $marked marked"
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
    $name = Un-PlayName '^Play S1 E1\b'
    G4-Check 'nothing watched' 'the series'' page: Play names the first episode again (Play S1 E1)' ($name -match '^Play S1 E1\b') "Play is named '$name'"
    # two in progress: the one played last, whichever comes first in the list. A Silo's episode rows carry no dates, so there
    # its own answer for the series decides (play_content_id); it was the first of them in order on every server
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $unS1[1].id; seconds = $at }); Start-Sleep -Milliseconds 1500
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $unS1[4].id; seconds = $at })
    $name = Un-PlayName '^Resume S1 E5\b'
    G4-Check 'E2, then E5 in progress' 'Play names the one played last (Resume S1 E5) and marks it, not E2' ($name -match '^Resume S1 E5\b' -and (Un-Row $unS1[4]) -match ', up next$' -and (Un-Row $unS1[1]) -notmatch 'up next') "Play is named '$name'; E5 row '$(Un-Row $unS1[4])'; E2 row '$(Un-Row $unS1[1])'"
    Start-Sleep -Milliseconds 1500
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $unS1[1].id; seconds = $at + 20 })
    $name = Un-PlayName '^Resume S1 E2\b'
    Shot "$(G4-Id)-series-two"
    G4-Check 'E2 played again after E5' 'Play names E2 now (Resume S1 E2) and marks it, not E5' ($name -match '^Resume S1 E2\b' -and (Un-Row $unS1[1]) -match ', up next$' -and (Un-Row $unS1[4]) -notmatch 'up next') "Play is named '$name'; E2 row '$(Un-Row $unS1[1])'; E5 row '$(Un-Row $unS1[4])'"
    # a show watched to its end, one episode being watched again (a server that keeps it watched with its point): Resume, never
    # "Play from the start" (the fake's native Silo rows drop a watched episode's point, so not there)
    if ($env:NIXIE_FAKE_PROFILE -ne 'silo-native') {
        [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $true })
        [void](Invoke-Server '/__harness/position' 'POST' @{ id = $e3.id; seconds = $at })
        $name = Un-PlayName '^Resume S1 E3\b'
        G4-Check 'all watched, E3 being watched again' 'Play says Resume S1 E3, not Play from the start' ($name -match '^Resume S1 E3\b') "Play is named '$name'"
    }
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
    $name = Un-PlayName '^Play S1 E1\b'
}

# ---- long: a next episode with a really long name (FAKESERVER_LONG_EPISODE: S1 E6), at 1280 x 800, 1920 x 1080 and 2560 x 1392 ----
G4-Part 'long' {
    $long = $fixture.long_episode
    if (-not $long) { Say "$(G4-Id): no long episode in this fixture (FAKESERVER_LONG_EPISODE): skipped"; return }
    if ($script:page -ne 'series') { throw 'the long part follows the series part (on the series'' page)' }
    # S1 E5 in progress near its end, so Play resumes it; E6 (the long name) is next
    $e5 = $unS1[4]
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $e5.id; seconds = [int]($unRuntime * 0.5) })
    $name = Un-PlayName '^Resume S1 E5\b'
    $play = Find-Ui -Id 'PlayButton'
    if ($play) { [void](Invoke-Element $play) }
    $script:page = 'player'
    $on = Wait-Until { $t = Un-Episode; if ($t -like "*$($e5.name)") { $t } } -Seconds 40 -PollMs 300
    if (-not $on) { throw "S1 E5 did not start from Play (named '$name'; shown '$(Un-Episode)')" }
    Start-Sleep -Seconds 3
    KM-Ready $true
    Un-NearEnd 5
    $pill = Un-Countdown -Hold
    foreach ($size in @(@(1920, 1080), @(1280, 800), @(2560, 1392))) {
        [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, $size[0], $size[1]); Start-Sleep -Milliseconds 1800
        $b = Un-Board; $pill = Un-Shown 'NextPill'
        Shot "$(G4-Id)-long-$($size[0])"
        $case = "long name, $($size[0]) x $($size[1])"
        G4-Check $case 'the prompt stands, inside the window' ([bool]$pill -and (Un-Rect $pill).X -ge (G4-Client)[0] -and (Un-Rect $pill).X + (Un-Rect $pill).Width -le (G4-Client)[0] + (G4-Client)[2]) "prompt $(Un-Rect $pill); client $((G4-Client) -join ',')"
        if ($unDriveIn) {
            G4-Check $case 'the board names the whole long name to Narrator' ([bool]$b -and $b.Title -like "S1 E6 *" -and $b.Title -like "*$($long.name)") (Un-Text $b)
            if ($b) {
                Un-Placed $case $b
                # two lines at most: the title is no taller than two of its lines (29 px each at the drawn size; the board grows
                # with the player: x min(w/1920, h/1080) from 1920 x 1080 up) and no wider than the board's most (480)
                $c = G4-Client
                $dpi = (G4-Dpi) / 96.0
                $zoom = [math]::Max(1.0, [math]::Min(2.0, [math]::Min($c[2] / $dpi / 1920.0, $c[3] / $dpi / 1080.0))) * $dpi
                G4-Check $case 'the long name is cut to two lines of the board, not run past it' ($b.TitleRect.Height -le 2 * 29 * $zoom + 6 -and $b.TitleRect.Width -le 480 * $zoom) "title $($b.TitleRect); zoom $([math]::Round($zoom, 2))"
            }
        }
    }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 1500
    KM-SetPaused $false
}

# ---- home: Drive-in's UP NEXT board on Home grows with a large window (Nixie 1.23.1), and stays inside it ---------------------------
G4-Part 'home' {
    if (-not $unDriveIn) { return }
    if ($script:page -eq 'player') {
        KM-SetPaused $false
        Key 0xA6
        [void](Wait-Until { Find-Ui -Id 'PlayButton' } -Seconds 15 -PollMs 200)
    }
    Open-Nav 'Home'
    $script:page = 'home'
    $seen = @{}
    foreach ($size in @(@(1920, 1080), @(1280, 800), @(2560, 1392))) {
        [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, $size[0], $size[1]); Start-Sleep -Milliseconds 2500
        $h = Wait-Until { $x = Find-Ui -Name 'Up next' -Type 'Text'; if ($x -and -not $x.Current.IsOffscreen) { $x } } -Seconds 20 -PollMs 300
        Shot "$(G4-Id)-home-$($size[0])"
        $r = Un-Rect $h; $c = G4-Client
        $seen[$size[0]] = $r
        G4-Check "Home, $($size[0]) x $($size[1])" 'the UP NEXT board stands, inside the window' ([bool]$r -and $r.X -ge $c[0] -and $r.X + $r.Width -le $c[0] + $c[2] - 8 -and $r.Y -ge $c[1]) "heading $r; client $($c -join ',')"
        # the entry of the episode with the really long name (it is up next after the long part): its name ends inside its entry
        # (cut with an ellipsis), not under the entry's edge
        if ($fixture.long_episode) {
            $entry = Find-Ui -Name $fixture.long_episode.name -Type 'Button' -Contains
            $text = Find-Ui -Name $fixture.long_episode.name -Type 'Text'
            if ($entry -and $text) {
                $er = Un-Rect $entry; $tr = Un-Rect $text
                G4-Check "Home, $($size[0]) x $($size[1])" 'the long episode name ends inside its entry on the board' ($tr.X + $tr.Width -le $er.X + $er.Width - 8 -and $tr.Width -gt 20) "name $tr; entry $er"
            }
            else { Say "$(G4-Id): Home at $($size[0]): the long episode's entry $([bool]$entry) or its text $([bool]$text) is not on the board: not checked here" }
        }
    }
    if ($seen[2560] -and $seen[1920]) {
        if ((G4-Client)[2] -lt 2400 * (G4-Dpi) / 96.0) { Say "$(G4-Id): the window does not reach 2560 wide here (client $((G4-Client) -join ',')): the larger sign is DriveInThemeTests' alone" }
        else { G4-Check 'Home, 2560 x 1392' 'the board shows larger than at 1920 x 1080 (about a third)' ($seen[2560].Height -ge 1.2 * $seen[1920].Height) "heading $([int]$seen[2560].Height) px high, $([int]$seen[1920].Height) at 1920" }
    }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 1200
}

[KeysMatrix]::Close()
