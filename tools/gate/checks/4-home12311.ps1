# The basics gate (Nixie 1.23.11, class 4, owner home12311): Home's rows on a native Silo sign-in, as drawn and as the keyboard
# finds them. Against the fake server's silo-native profile only (never a real server). Checked, in the job's theme:
#   1. Control: Home opened again with a slow answer that changes nothing keeps the keyboard on the card it was on.
#   2. A film is started elsewhere, so the slow answer puts a new card at the front of Continue watching: the keyboard stays on
#      the same title (by name), and Right from there goes one card on. (1.23.10 and before: every card was made again for any
#      difference; the keyboard landed on another title, and Classic scrolled there by itself.) The same with an episode; then
#      the film, the second card now with the keyboard on it, is played on elsewhere: it moves to the front with its new
#      progress (its spoken name says so), and the keyboard is still on it.
#      Then (the release review, H1) with the keyboard on the row's first card: its title is played on and another card comes
#      in ahead of it in the same answer; the keyboard stays on the title.
#   3. Silo refuses Home's rows (500) on a visit: Home says "Some of Home couldn't be loaded" over the saved cards. A visit
#      after the first wait (15 s) asks again, is refused again, and says so again; the wait is 30 s now.
#   4. Silo answers again; Home opened again at once: it still says so, in the refused load's own words (the read is not asked
#      again before its wait),
#      and never "Nothing to continue or up next" or "Nothing to watch yet". (Before: the warning was gone, and with nothing
#      saved Home said "Nothing to continue or up next" over a failed read for five minutes.)
#   5. Home opened again after the wait: the rows are asked again, the warning is gone and Continue watching shows.
#   6. (1.23.12, the 1.23.11 review's H7) refused again, Home left with the warning and Back to it after its wait: the rows are asked
#      again and the warning is gone. (It stayed: only opening Home from the top bar asked again.)
#   7. (1.23.12, H5) a favorite made on a film's page, Back to Home, and Home opened again: Back's refresh is the one read; the visit asks
#      nothing. (Back told the mark again to Home's cards, which counted as a new change: every row was read twice.)
#   8. (1.23.12) Home left while its refresh behind Back was on its way, a card of the row going to another place: Back shows the row as
#      it is now, the keyboard on the title it was on, and the arrow goes to the next one. (Back showed an older Home's row, and asked
#      nothing.)
# Editorial (1.23.12) shows these titles as its "Up next" lines, one under the other: Down in place of Right.
# Answers and refusals are waited for in the fake's request log, never for a fixed time (1.23.12, the review's H8).
# Dot-sourced by drive.ps1: every name here starts with hm / Hm. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')        # G2-Theme
$hmId = if ($env:GATE_ID) { $env:GATE_ID } else { 'home12311' }
$hmTheme = G2-Theme
# the row the titles under way are in: Cinematic shows them at the front of its one "Up next" shelf
$hmHead = if ($hmTheme -eq 'Cinematic') { 'Up next' } else { 'Continue watching' }
# Drive-in's screen and Editorial's tile show the newest title under way, and their rows leave it out
$hmFeatures = $hmTheme -in @('DriveIn', 'Editorial')
$hmNext = if ($hmTheme -eq 'Editorial') { 0x28 } else { 0x27 }   # Down, Right
$hmDelay = 10000   # how late the row's answer comes, when a visit has it late
function Hm-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $hmId, $hmTheme, $What) $Ok $Detail }
function Hm-Focus { $f = Focused-Element; if ($f) { "$($f.name) [$($f.type)]" } else { '(none)' } }
function Hm-Rules($Rules) { [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = $Rules }) }
$hmBtn = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$hmLi = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
$hmAny = New-Object System.Windows.Automation.OrCondition($hmBtn, $hmLi)
# the row's cards: buttons or list items as tall as a card, just under the heading, left to right
function Hm-Cards {
    if ($hmTheme -eq 'Editorial') {
        $list = Find-Ui -Id 'UpNextList'
        if (-not $list) { return @() }
        return @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $hmBtn) | Where-Object { -not $_.Current.BoundingRectangle.IsEmpty } | Sort-Object { $_.Current.BoundingRectangle.Top })
    }
    $h = Find-Ui -Name $hmHead -Type 'Text' -OffscreenToo
    if (-not $h) { return @() }
    $r = [OffscreenUi]::RectOf($h)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $hmAny) | Where-Object {
        $c = $_.Current.BoundingRectangle; -not $c.IsEmpty -and $c.Height -gt 130 -and $c.Width -gt 110 -and $c.Top -ge ($r.Top - 5) -and $c.Top -lt ($r.Bottom + 90) } | Sort-Object { $_.Current.BoundingRectangle.Left })
}
# Home's saved page is asked again at its next visit (a mark elsewhere, as any change is)
function Hm-Stale { [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $script:hmCid; favorite = $false } }); Start-Sleep -Seconds 1 }
function Hm-Sees {
    $o = [ordered]@{}
    foreach ($t in @('Some of Home', 'Nothing to continue or up next', 'Nothing to watch yet', "Can't reach", 'had a problem', "this PC's connection")) { $o[$t] = [bool](Find-Ui -Name $t -Contains -OffscreenToo) }
    $o['cards'] = @(Hm-Cards).Count
    $o
}
function Hm-Said($o) { ($o.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join '; ' }
function Hm-Asks($Mark, [string]$Path = 'home/sections') { @(Get-Requests $Mark | Where-Object { "$($_.path)" -match $Path }) }
function Hm-HomeAsks($Mark) { @(Hm-Asks $Mark).Count }
# the row's own read answered after $Mark (the fake logs a request once it has answered), and 1.5 s more with no other read of Home
function Hm-Answered($Mark, [int]$Seconds = 60) {
    $end = (Get-Date).AddSeconds($Seconds); $n = -1; $since = Get-Date
    while ((Get-Date) -lt $end) {
        $now = Hm-HomeAsks $Mark
        if ($now -ne $n) { $n = $now; $since = Get-Date }
        if (@(Hm-Asks $Mark 'home/sections/\d+/items').Count -gt 0 -and ((Get-Date) - $since).TotalSeconds -ge 1.5) { return $true }
        Start-Sleep -Milliseconds 250
    }
    $false
}
# Home's read refused after $Mark: when (the PC's time), $null when it never was; then Home's warning, waited for
function Hm-Refused($Mark) {
    $r = Wait-Until { @(Hm-Asks $Mark | Where-Object { [int]$_.status -eq 500 }) | Select-Object -Last 1 } -Seconds 30 -PollMs 250
    if (-not $r) { return $null }
    $at = Get-Date
    [void](Wait-Ui -Name 'Some of Home' -Contains -OffscreenToo -Seconds 15)
    $at
}
function Hm-WaitPast($At, [int]$Seconds) { while (((Get-Date) - $At).TotalSeconds -lt $Seconds) { Start-Sleep -Milliseconds 250 } }
# the row's cards once there are $Least of them, the same ones at two looks (a page just shown lays its row out more than once)
function Hm-CardsShown([int]$Least = 1, [double]$Seconds = 20) {
    $end = (Get-Date).AddSeconds($Seconds); $was = ''; $cards = @()
    while ((Get-Date) -lt $end) {
        $cards = @(Hm-Cards)
        $names = try { @($cards | ForEach-Object { $_.Current.Name }) -join '|' } catch { '' }
        if ($cards.Count -ge $Least -and $names -and $names -eq $was) { break }
        $was = $names; Start-Sleep -Milliseconds 300
    }
    $cards
}
function Hm-Late { Hm-Rules @(, @('home/sections/\d+/items', $hmDelay)) }
# a name's title: Editorial's episode lines say the episode after the show's name
function Hm-Is([string]$Title, [string]$On) { $Title -eq $On -or $Title.StartsWith("$On ") }

function Hm-Title([string]$Focus) { ($Focus -split ',')[0].Trim() }
# One visit: Home's saved row shows, the keyboard goes to its second card, and the answer comes later ($hmDelay).
#   $Id / $Seconds: a film or an episode played elsewhere to there before the visit ('' = nothing changes)
#   $On: the title the second card must be (the card that moves); '' = any
function Hm-Visit([string]$Label, [string]$Id = '', [int]$Seconds = 0, [string]$On = '') {
    Open-Nav 'Settings'; Start-Sleep -Seconds 2
    if ($Id) { [void](Invoke-Server '/__harness/position' 'POST' @{ id = $Id; seconds = $Seconds }) }
    Hm-Stale
    Hm-Late
    $mark = Get-Mark
    Open-Nav 'Home'
    $cards = @(Hm-CardsShown 3); $n0 = $cards.Count
    if ($n0 -lt 3) { Hm-Check "${Label}: the saved row has cards" $false "$n0 cards"; Shot "hm-$Label-nocards"; Hm-Rules @(); return }
    [void][OffscreenUi]::SetFocus($cards[0]); Start-Sleep -Milliseconds 300; Key $hmNext; Start-Sleep -Milliseconds 500
    $before = Hm-Focus; $first = $cards[0].Current.Name
    $early = @(Hm-Asks $mark 'home/sections/\d+/items').Count -eq 0
    Shot "hm-$Label-before"
    Hm-Check "${Label}: the row was read before the answer, and the answer came (the check itself)" ((Hm-Answered $mark) -and $early) "before it: $early"
    $after = Hm-Focus; $now = @(Hm-Cards)
    Shot "hm-$Label-after"
    $names = @($now | ForEach-Object { Hm-Title $_.Current.Name })
    $at = [array]::IndexOf($names, (Hm-Title $after))
    Hm-Check "${Label}: the keyboard was on a card before the answer" ($before -notmatch '\(none\)|Back|Settings') (Hm-Title $before)
    if ($On) { Hm-Check "${Label}: the keyboard was on the title that is about to move" (Hm-Is (Hm-Title $before) $On) (Hm-Title $before) }
    Hm-Check "${Label}: the row changed as set up" (($now.Count -gt 0 -and $now[0].Current.Name -ne $first) -eq [bool]$Id) "$n0 -> $($now.Count) cards"
    Hm-Check "${Label}: the keyboard is on the same title after the answer" ((Hm-Title $before) -eq (Hm-Title $after) -and $at -ge 0) "before: $(Hm-Title $before); after: $(Hm-Title $after), card $($at + 1) of $($now.Count)"
    if ($On) {
        Hm-Check "${Label}: the title moved to the front, the keyboard with it" ($at -eq 0) "card $($at + 1)"
        # the card is the same one, with the new position: its spoken name says how far along it is now
        Hm-Check "${Label}: the card says its new progress" ($after -ne $before -and $after -match 'watched| left') "before: $($before -replace '^[^,]*,', ''); after: $($after -replace '^[^,]*,', '')"
    }
    Key $hmNext; Start-Sleep -Milliseconds 600; $arrow = Hm-Focus
    if ($at -ge 0 -and $at + 1 -lt $names.Count) { Hm-Check "${Label}: the arrow from there goes to the next title" ((Hm-Title $arrow) -eq $names[$at + 1]) "now: $(Hm-Title $arrow); the next card: $($names[$at + 1])" }
    Hm-Rules @()
}

$script:hmCid = [regex]::Match((Get-Content -LiteralPath (Join-Path $Out 'server\requests.jsonl') -Raw -Encoding utf8), 'movie-tmdb-\d+').Value
if (-not $script:hmCid) { Hm-Check 'a title of the fake Silo is known (from its request log)' $false ''; return }
[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Seconds 3
Hm-Stale

# ---- 1 and 2. the keyboard in the row when a slow answer comes -------------------------------------------------------------
Hm-Visit 'nothing changed'
Hm-Visit 'a card added' $fixture.movie.id 120
if (-not $fixture.episode.id) { Hm-Check 'the fixture has an episode to play elsewhere' $false ''; return }
Hm-Visit 'another card added' $fixture.episode.id 100
# the film is the row's second card now: played on elsewhere, it moves to the front with a new position, the keyboard on it.
# Drive-in's row leaves out what its screen features (the newest titles under way; Editorial's its tile's), so the film is not in the
# row there: the visit still checks that the keyboard stays on the title it was on
if ($hmFeatures) { Hm-Visit 'a title played on elsewhere' $fixture.movie.id 300 }
else { Hm-Visit 'the card under the keyboard moved' $fixture.movie.id 300 $fixture.movie.name }

# ---- 2b. (the release review, H1) the card under the keyboard has new progress AND a card comes in ahead of it, in one answer ----
# The keyboard is on the row's first card this time. Its title is played on elsewhere, then other titles after it, so the answer
# puts a card before it: the keyboard stays on the title (it went to the card that came in, and Enter acted on that one).
#   Classic and Cinematic: the row leads with the film; the film is played on, then the episode (the second card moves ahead).
#   Drive-in and Editorial: the row leaves out the title the screen features (the film), so the row leads with the episode; the episode is
#   played on, then the film, then a third title, which shows in the row ahead of the episode until the screen takes it.
function Hm-First([string]$Label, $Plays, [string]$On) {
    Open-Nav 'Settings'; Start-Sleep -Seconds 2
    foreach ($p in $Plays) { [void](Invoke-Server '/__harness/position' 'POST' @{ id = $p[0]; seconds = $p[1] }); Start-Sleep -Milliseconds 300 }
    Hm-Stale
    Hm-Late
    $mark = Get-Mark
    Open-Nav 'Home'
    $cards = @(Hm-CardsShown 3); $n0 = $cards.Count
    if ($n0 -lt 3) { Hm-Check "${Label}: the saved row has cards" $false "$n0 cards"; Shot "hm-$Label-nocards"; Hm-Rules @(); return }
    [void][OffscreenUi]::SetFocus($cards[0]); Start-Sleep -Milliseconds 500
    $before = Hm-Focus
    $early = @(Hm-Asks $mark 'home/sections/\d+/items').Count -eq 0
    Shot "hm-$Label-before"
    Hm-Check "${Label}: the row was read before the answer, and the answer came (the check itself)" ((Hm-Answered $mark) -and $early) "before it: $early"
    $after = Hm-Focus; $now = @(Hm-Cards)
    Shot "hm-$Label-after"
    $names = @($now | ForEach-Object { Hm-Title $_.Current.Name })
    $at = [array]::IndexOf($names, (Hm-Title $after))
    Hm-Check "${Label}: the keyboard was on the row's first card, the title played on" (Hm-Is (Hm-Title $before) $On) (Hm-Title $before)
    Hm-Check "${Label}: the keyboard is on the same title after the answer" ((Hm-Title $before) -eq (Hm-Title $after) -and $at -ge 0) "before: $(Hm-Title $before); after: $(Hm-Title $after), card $($at + 1) of $($now.Count)"
    Hm-Check "${Label}: a card came in ahead of it" ($at -ge 1) "card $($at + 1); the row now leads with: $($names[0])"
    Hm-Check "${Label}: the card says its new progress" ($after -ne $before -and $after -match 'watched| left') "before: $($before -replace '^[^,]*,', ''); after: $($after -replace '^[^,]*,', '')"
    Key $hmNext; Start-Sleep -Milliseconds 600; $arrow = Hm-Focus
    if ($at -ge 0 -and $at + 1 -lt $names.Count) { Hm-Check "${Label}: the arrow from there goes to the next title" ((Hm-Title $arrow) -eq $names[$at + 1]) "now: $(Hm-Title $arrow); the next card: $($names[$at + 1])" }
    Hm-Rules @()
}
$hmEp = if ($fixture.series.name) { "$($fixture.series.name)" } else { '' }
if ($hmFeatures) {
    if (-not $fixture.documentary.id) { Hm-Check 'the fixture has a third title to start elsewhere' $false '' }
    else { Hm-First 'played on, and a card ahead' @(@($fixture.episode.id, 200), @($fixture.movie.id, 400), @($fixture.documentary.id, 60)) $hmEp }
}
else { Hm-First 'played on, and a card ahead' @(@($fixture.movie.id, 400), @($fixture.episode.id, 200)) $fixture.movie.name }

# ---- 3. Silo refuses Home's rows, twice (the wait before a visit asks again is 15 s after the first, 30 s after the second) --
Open-Nav 'Settings'; Start-Sleep -Seconds 2
Hm-Stale
Hm-Rules @(, @('home/sections', 'status:500'))
$hmMark = Get-Mark
Open-Nav 'Home'
$hmAt = Hm-Refused $hmMark
if (-not $hmAt) { Hm-Check 'refused: Home asked for its rows (the check itself)' $false 'no refused home/sections request in 30 s'; return }
$hm1 = Hm-Sees; Shot 'hm-refused'
Hm-Check 'refused: Home says a part of it failed' ($hm1['Some of Home'] -or $hm1["Can't reach"]) (Hm-Said $hm1)
Hm-Check 'refused: the saved cards stay' ($hm1['cards'] -gt 0) (Hm-Said $hm1)
Open-Nav 'Settings'
Hm-WaitPast $hmAt 17
$hmMark = Get-Mark
Open-Nav 'Home'
$hmAt = Hm-Refused $hmMark
$hm1b = Hm-Sees
Hm-Check 'refused again after the first wait: the rows were asked again' ((Hm-HomeAsks $hmMark) -gt 0) "$(Hm-HomeAsks $hmMark) home/sections requests"
if (-not $hmAt) { return }
Hm-Check 'refused again after the first wait: Home still says a part of it failed, over the saved cards' (($hm1b['Some of Home'] -or $hm1b["Can't reach"]) -and $hm1b['cards'] -gt 0) (Hm-Said $hm1b)

# ---- 4. healthy again, Home opened again at once (well inside the 30 s wait) ---------------------------------------------------
Hm-Rules @()
Open-Nav 'Settings'; [void](Wait-Until { -not (Find-Ui -Name 'Some of Home' -Contains) } -Seconds 10 -PollMs 150)
$hmMark = Get-Mark
Open-Nav 'Home'
$hmWaited = ((Get-Date) - $hmAt).TotalSeconds   # when Home was opened: what it asks, it asks then
[void](Hm-CardsShown); [void](Wait-Ui -Name 'Some of Home' -Contains -OffscreenToo -Seconds 8); Start-Sleep -Seconds 1
$hm2 = Hm-Sees; Shot 'hm-again'
Hm-Check 'again at once: the visit came inside the wait (the check itself)' ($hmWaited -lt 29) ('{0:0} s after the second refusal' -f $hmWaited)
Hm-Check 'again at once: Home still says a part of it failed' ($hm2['Some of Home'] -or $hm2["Can't reach"]) (Hm-Said $hm2)
Hm-Check 'again at once: in the refusal''s own words (Silo had a problem), never this PC''s connection' ($hm2['had a problem'] -and -not $hm2["this PC's connection"]) (Hm-Said $hm2)
Hm-Check 'again at once: never says there is nothing' (-not $hm2['Nothing to continue or up next'] -and -not $hm2['Nothing to watch yet']) (Hm-Said $hm2)
Hm-Check 'again at once: the rows are not asked again before their wait' ((Hm-HomeAsks $hmMark) -eq 0) "$(Hm-HomeAsks $hmMark) home/sections requests"

# ---- 5. after the wait --------------------------------------------------------------------------------------------------------
Open-Nav 'Settings'
Hm-WaitPast $hmAt 33
$hmMark = Get-Mark
Open-Nav 'Home'; [void](Hm-Answered $hmMark 20); [void](Hm-CardsShown)
$hm3 = Hm-Sees; Shot 'hm-later'
Hm-Check 'after the wait: the rows are asked again' ((Hm-HomeAsks $hmMark) -gt 0) "$(Hm-HomeAsks $hmMark) home/sections requests"
Hm-Check 'after the wait: the warning is gone' (-not $hm3['Some of Home'] -and -not $hm3["Can't reach"]) (Hm-Said $hm3)
Hm-Check 'after the wait: Continue watching shows, and nothing says it is empty' ($hm3['cards'] -gt 0 -and -not $hm3['Nothing to continue or up next']) (Hm-Said $hm3)

# ---- 6. (1.23.12, H7) Back to a Home that shows the warning, after its wait ----------------------------------------------------
Open-Nav 'Settings'; Start-Sleep -Seconds 1
Hm-Stale
Hm-Rules @(, @('home/sections', 'status:500'))
$hmMark = Get-Mark
Open-Nav 'Home'
$hmAt = Hm-Refused $hmMark
Start-Sleep -Seconds 1; Shot 'hm-refused-again'   # (the page may still be laying itself out as the warning comes)
Hm-Check 'Back after the wait: Home had the warning when it was left' ($null -ne $hmAt -and [bool](Find-Ui -Name 'Some of Home' -Contains -OffscreenToo)) ''
Hm-Rules @()
if ($hmAt) {
    Open-Nav 'Settings'
    Hm-WaitPast $hmAt 17
    $hmMark = Get-Mark
    Key 0xA6   # the Back key
    [void](Hm-CardsShown); [void](Hm-Answered $hmMark 12)
    $hm4 = Hm-Sees; Shot 'hm-back-later'
    Hm-Check 'Back after the wait: the rows are asked again' ((Hm-HomeAsks $hmMark) -gt 0) "$(Hm-HomeAsks $hmMark) home/sections requests"
    Hm-Check 'Back after the wait: the warning is gone, the cards show' (-not $hm4['Some of Home'] -and -not $hm4["Can't reach"] -and $hm4['cards'] -gt 0) (Hm-Said $hm4)
}

# ---- 7. (1.23.12, H5) a favorite made on a film's page, Back to Home, Home again: one read of Home, not two ---------------------
Open-Library $fixture.movie.library
# any film on the library's first screen (its order is Silo's)
$hmFilm = Wait-Until { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $hmAny) | Where-Object { $c = $_.Current.BoundingRectangle; -not $c.IsEmpty -and $c.Height -gt 170 -and $c.Width -gt 100 -and $c.Width -lt 420 -and $_.Current.Name -match ', (19|20)\d\d' }) | Select-Object -First 1 } -Seconds 25 -PollMs 300
$hmFilm = if ($hmFilm) { Hm-Title $hmFilm.Current.Name } else { '' }
$hmFav = $null
if ($hmFilm) {
    Start-Sleep -Seconds 1; Open-Card $hmFilm
    # the film's page: its name is the page's heading, and one button is its favorite
    $hmFav = Wait-Until { $f = Find-Ui -Name "Add $hmFilm to favorites" -Type 'Button'; if (-not $f) { $f = Find-Ui -Name "Remove $hmFilm from favorites" -Type 'Button' }; $f } -Seconds 20 -PollMs 200
}
Hm-Check 'a favorite, then Back: the film page has its favorite button (the check itself)' ([bool]$hmFav) $hmFilm
if ($hmFav) {
    [void](Invoke-Element $hmFav); Start-Sleep -Seconds 2   # (the server's own word of it comes now too, before Back)
    $hmMark = Get-Mark
    Key 0xA6; Start-Sleep -Seconds 2; Key 0xA6
    $hmRead = Hm-Answered $hmMark 20
    Hm-Check 'a favorite, then Back: Home is read again behind what it shows' $hmRead "$(Hm-HomeAsks $hmMark) home/sections requests"
    Open-Nav 'Settings'; Start-Sleep -Seconds 1
    $hmMark = Get-Mark
    Open-Nav 'Home'; [void](Hm-CardsShown); Start-Sleep -Seconds 3
    Hm-Check 'a favorite, then Back: Home opened again asks nothing more' ((Hm-HomeAsks $hmMark) -eq 0) "$(Hm-HomeAsks $hmMark) home/sections requests"
}

# ---- 8. (1.23.12) Home left while its refresh is on its way: a card in the row goes to another place -----------------------------------------
# Home is left while its refresh behind Back is on its way, with the keyboard on the row's second card. That title was played on
# elsewhere: it leads the row now (in Drive-in and Editorial the featured title was played after it, so the screen keeps that one).
$hmMoves = if ($hmFeatures) { @(@($fixture.episode.id, 300), @($fixture.documentary.id, 120)) } else { , @(, @($fixture.movie.id, 500)) }
$hmMover = if ($hmFeatures) { $hmEp } else { $fixture.movie.name }
Open-Nav 'Settings'; Start-Sleep -Seconds 1
foreach ($p in $hmMoves) { [void](Invoke-Server '/__harness/position' 'POST' @{ id = $p[0]; seconds = $p[1] }); Start-Sleep -Milliseconds 300 }
Hm-Stale
Hm-Late
$hmMark = Get-Mark
Key 0xA6
$hmCards = @(Hm-CardsShown 3)
if ($hmCards.Count -lt 3) { Hm-Check 'changed while Home was left: the row has cards' $false "$($hmCards.Count) cards" }
else {
    [void][OffscreenUi]::SetFocus($hmCards[0]); Start-Sleep -Milliseconds 300; Key $hmNext; Start-Sleep -Milliseconds 500
    $hmBefore = Hm-Focus
    Shot 'hm-away-before'
    Open-Nav 'Settings'
    $hmEarly = @(Hm-Asks $hmMark 'home/sections/\d+/items').Count -eq 0
    Hm-Check 'changed while Home was left: Home was left before the answer, and it came (the check itself)' ((Hm-Answered $hmMark) -and $hmEarly) "before it: $hmEarly"
    Hm-Rules @()
    Key 0xA6
    [void](Hm-CardsShown 3)
    [void](Wait-Until { $c = @(Hm-Cards); $c.Count -ge 3 -and (Hm-Is (Hm-Title $c[0].Current.Name) $hmMover) } -Seconds 12 -PollMs 300); Start-Sleep -Seconds 2
    $hmAfter = Hm-Focus; $hmNames = @(Hm-Cards | ForEach-Object { Hm-Title $_.Current.Name }); $hmN = [array]::IndexOf($hmNames, (Hm-Title $hmAfter))
    Shot 'hm-away-after'
    Hm-Check 'changed while Home was left: the keyboard was on the title that moved' (Hm-Is (Hm-Title $hmBefore) $hmMover) (Hm-Title $hmBefore)
    Hm-Check 'changed while Home was left: the title leads the row, each title once' ($hmNames.Count -ge 3 -and (Hm-Is $hmNames[0] $hmMover) -and @($hmNames | Select-Object -Unique).Count -eq $hmNames.Count) ($hmNames -join ' | ')
    Hm-Check 'changed while Home was left: Back puts the keyboard on the same title' ((Hm-Title $hmBefore) -eq (Hm-Title $hmAfter)) "before: $(Hm-Title $hmBefore); after: $(Hm-Title $hmAfter), card $($hmN + 1) of $($hmNames.Count)"
    Key $hmNext; Start-Sleep -Milliseconds 600; $hmArrow = Hm-Focus
    if ($hmN -ge 0 -and $hmN + 1 -lt $hmNames.Count) { Hm-Check 'changed while Home was left: the arrow from there goes to the next title' ((Hm-Title $hmArrow) -eq $hmNames[$hmN + 1]) "now: $(Hm-Title $hmArrow); the next card: $($hmNames[$hmN + 1])" }
}
Hm-Rules @()
