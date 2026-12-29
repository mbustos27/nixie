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
# Dot-sourced by drive.ps1: every name here starts with hm / Hm. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')        # G2-Theme
$hmId = if ($env:GATE_ID) { $env:GATE_ID } else { 'home12311' }
$hmTheme = G2-Theme
# the row the titles under way are in: Cinematic shows them at the front of its one "Up next" shelf
$hmHead = if ($hmTheme -eq 'Cinematic') { 'Up next' } else { 'Continue watching' }
function Hm-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $hmId, $hmTheme, $What) $Ok $Detail }
function Hm-Focus { $f = Focused-Element; if ($f) { "$($f.name) [$($f.type)]" } else { '(none)' } }
function Hm-Rules($Rules) { [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = $Rules }) }
$hmBtn = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$hmLi = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
$hmAny = New-Object System.Windows.Automation.OrCondition($hmBtn, $hmLi)
# the row's cards: buttons or list items as tall as a card, just under the heading, left to right
function Hm-Cards {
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
function Hm-HomeAsks($Mark) { @(Get-Requests $Mark | Where-Object { "$($_.path)" -match 'home/sections' }).Count }

function Hm-Title([string]$Focus) { ($Focus -split ',')[0].Trim() }
# One visit: Home's saved row shows, the keyboard goes to its second card, and the answer comes 5 s later.
#   $Id / $Seconds: a film or an episode played elsewhere to there before the visit ('' = nothing changes)
#   $On: the title the second card must be (the card that moves); '' = any
function Hm-Visit([string]$Label, [string]$Id = '', [int]$Seconds = 0, [string]$On = '') {
    Open-Nav 'Settings'; Start-Sleep -Seconds 2
    if ($Id) { [void](Invoke-Server '/__harness/position' 'POST' @{ id = $Id; seconds = $Seconds }) }
    Hm-Stale
    Hm-Rules @(, @('home/sections', 5000))
    Open-Nav 'Home'; Start-Sleep -Milliseconds 1800
    $cards = @(Hm-Cards); $n0 = $cards.Count
    if ($n0 -lt 3) { Hm-Check "${Label}: the saved row has cards" $false "$n0 cards"; Shot "hm-$Label-nocards"; Hm-Rules @(); return }
    [void][OffscreenUi]::SetFocus($cards[0]); Start-Sleep -Milliseconds 300; Key 0x27; Start-Sleep -Milliseconds 500
    $before = Hm-Focus; $first = $cards[0].Current.Name
    Shot "hm-$Label-before"
    Start-Sleep -Seconds 14
    $after = Hm-Focus; $now = @(Hm-Cards)
    Shot "hm-$Label-after"
    $names = @($now | ForEach-Object { Hm-Title $_.Current.Name })
    $at = [array]::IndexOf($names, (Hm-Title $after))
    Hm-Check "${Label}: the keyboard was on a card before the answer" ($before -notmatch '\(none\)|Back|Settings') (Hm-Title $before)
    if ($On) { Hm-Check "${Label}: the keyboard was on the title that is about to move" ((Hm-Title $before) -eq $On) (Hm-Title $before) }
    Hm-Check "${Label}: the row changed as set up" (($now.Count -gt 0 -and $now[0].Current.Name -ne $first) -eq [bool]$Id) "$n0 -> $($now.Count) cards"
    Hm-Check "${Label}: the keyboard is on the same title after the answer" ((Hm-Title $before) -eq (Hm-Title $after) -and $at -ge 0) "before: $(Hm-Title $before); after: $(Hm-Title $after), card $($at + 1) of $($now.Count)"
    if ($On) {
        Hm-Check "${Label}: the title moved to the front, the keyboard with it" ($at -eq 0) "card $($at + 1)"
        # the card is the same one, with the new position: its spoken name says how far along it is now
        Hm-Check "${Label}: the card says its new progress" ($after -ne $before -and $after -match 'watched') "before: $($before -replace '^[^,]*,', ''); after: $($after -replace '^[^,]*,', '')"
    }
    Key 0x27; Start-Sleep -Milliseconds 600; $arrow = Hm-Focus
    if ($at -ge 0 -and $at + 1 -lt $names.Count) { Hm-Check "${Label}: Right from there goes to the next title" ((Hm-Title $arrow) -eq $names[$at + 1]) "now: $(Hm-Title $arrow); the next card: $($names[$at + 1])" }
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
# Drive-in's row leaves out what its screen features (the newest titles under way), so the film is not in the row there: the
# visit still checks that the keyboard stays on the title it was on
if ($hmTheme -eq 'DriveIn') { Hm-Visit 'a title played on elsewhere' $fixture.movie.id 300 }
else { Hm-Visit 'the card under the keyboard moved' $fixture.movie.id 300 $fixture.movie.name }

# ---- 2b. (the release review, H1) the card under the keyboard has new progress AND a card comes in ahead of it, in one answer ----
# The keyboard is on the row's first card this time. Its title is played on elsewhere, then other titles after it, so the answer
# puts a card before it: the keyboard stays on the title (it went to the card that came in, and Enter acted on that one).
#   Classic and Cinematic: the row leads with the film; the film is played on, then the episode (the second card moves ahead).
#   Drive-in: its row leaves out the title its screen features (the film), so the row leads with the episode; the episode is
#   played on, then the film, then a third title, which shows in the row ahead of the episode until the screen takes it.
function Hm-First([string]$Label, $Plays, [string]$On) {
    Open-Nav 'Settings'; Start-Sleep -Seconds 2
    foreach ($p in $Plays) { [void](Invoke-Server '/__harness/position' 'POST' @{ id = $p[0]; seconds = $p[1] }); Start-Sleep -Milliseconds 300 }
    Hm-Stale
    Hm-Rules @(, @('home/sections', 5000))
    Open-Nav 'Home'; Start-Sleep -Milliseconds 1800
    $cards = @(Hm-Cards); $n0 = $cards.Count
    if ($n0 -lt 3) { Hm-Check "${Label}: the saved row has cards" $false "$n0 cards"; Shot "hm-$Label-nocards"; Hm-Rules @(); return }
    [void][OffscreenUi]::SetFocus($cards[0]); Start-Sleep -Milliseconds 500
    $before = Hm-Focus
    Shot "hm-$Label-before"
    Start-Sleep -Seconds 14
    $after = Hm-Focus; $now = @(Hm-Cards)
    Shot "hm-$Label-after"
    $names = @($now | ForEach-Object { Hm-Title $_.Current.Name })
    $at = [array]::IndexOf($names, (Hm-Title $after))
    Hm-Check "${Label}: the keyboard was on the row's first card, the title played on" ((Hm-Title $before) -eq $On) (Hm-Title $before)
    Hm-Check "${Label}: the keyboard is on the same title after the answer" ((Hm-Title $before) -eq (Hm-Title $after) -and $at -ge 0) "before: $(Hm-Title $before); after: $(Hm-Title $after), card $($at + 1) of $($now.Count)"
    Hm-Check "${Label}: a card came in ahead of it" ($at -ge 1) "card $($at + 1); the row now leads with: $($names[0])"
    Hm-Check "${Label}: the card says its new progress" ($after -ne $before -and $after -match 'watched') "before: $($before -replace '^[^,]*,', ''); after: $($after -replace '^[^,]*,', '')"
    Key 0x27; Start-Sleep -Milliseconds 600; $arrow = Hm-Focus
    if ($at -ge 0 -and $at + 1 -lt $names.Count) { Hm-Check "${Label}: Right from there goes to the next title" ((Hm-Title $arrow) -eq $names[$at + 1]) "now: $(Hm-Title $arrow); the next card: $($names[$at + 1])" }
    Hm-Rules @()
}
$hmEp = if ($fixture.series.name) { "$($fixture.series.name)" } else { '' }
if ($hmTheme -eq 'DriveIn') {
    if (-not $fixture.documentary.id) { Hm-Check 'the fixture has a third title to start elsewhere' $false '' }
    else { Hm-First 'played on, and a card ahead' @(@($fixture.episode.id, 200), @($fixture.movie.id, 400), @($fixture.documentary.id, 60)) $hmEp }
}
else { Hm-First 'played on, and a card ahead' @(@($fixture.movie.id, 400), @($fixture.episode.id, 200)) $fixture.movie.name }

# ---- 3. Silo refuses Home's rows, twice (the wait before a visit asks again is 15 s after the first, 30 s after the second) --
Open-Nav 'Settings'; Start-Sleep -Seconds 2
Hm-Stale
Hm-Rules @(, @('home/sections', 'status:500'))
Open-Nav 'Home'; Start-Sleep -Seconds 5
$hmAt = Get-Date
$hm1 = Hm-Sees; Shot 'hm-refused'
Hm-Check 'refused: Home says a part of it failed' ($hm1['Some of Home'] -or $hm1["Can't reach"]) (Hm-Said $hm1)
Hm-Check 'refused: the saved cards stay' ($hm1['cards'] -gt 0) (Hm-Said $hm1)
Open-Nav 'Settings'
while (((Get-Date) - $hmAt).TotalSeconds -lt 17) { Start-Sleep -Milliseconds 500 }
$hmMark = Get-Mark
Open-Nav 'Home'; Start-Sleep -Seconds 5
$hmAt = Get-Date
$hm1b = Hm-Sees
Hm-Check 'refused again after the first wait: the rows were asked again' ((Hm-HomeAsks $hmMark) -gt 0) "$(Hm-HomeAsks $hmMark) home/sections requests"
Hm-Check 'refused again after the first wait: Home still says a part of it failed, over the saved cards' (($hm1b['Some of Home'] -or $hm1b["Can't reach"]) -and $hm1b['cards'] -gt 0) (Hm-Said $hm1b)

# ---- 4. healthy again, Home opened again at once (well inside the 30 s wait) ---------------------------------------------------
Hm-Rules @()
Open-Nav 'Settings'; Start-Sleep -Seconds 1
$hmMark = Get-Mark
Open-Nav 'Home'; Start-Sleep -Seconds 4
$hmWaited = ((Get-Date) - $hmAt).TotalSeconds
$hm2 = Hm-Sees; Shot 'hm-again'
Hm-Check 'again at once: the visit came inside the wait (the check itself)' ($hmWaited -lt 26) ('{0:0} s after the second refusal' -f $hmWaited)
Hm-Check 'again at once: Home still says a part of it failed' ($hm2['Some of Home'] -or $hm2["Can't reach"]) (Hm-Said $hm2)
Hm-Check 'again at once: in the refusal''s own words (Silo had a problem), never this PC''s connection' ($hm2['had a problem'] -and -not $hm2["this PC's connection"]) (Hm-Said $hm2)
Hm-Check 'again at once: never says there is nothing' (-not $hm2['Nothing to continue or up next'] -and -not $hm2['Nothing to watch yet']) (Hm-Said $hm2)
Hm-Check 'again at once: the rows are not asked again before their wait' ((Hm-HomeAsks $hmMark) -eq 0) "$(Hm-HomeAsks $hmMark) home/sections requests"

# ---- 5. after the wait --------------------------------------------------------------------------------------------------------
Open-Nav 'Settings'
while (((Get-Date) - $hmAt).TotalSeconds -lt 33) { Start-Sleep -Milliseconds 500 }
$hmMark = Get-Mark
Open-Nav 'Home'; Start-Sleep -Seconds 8
$hm3 = Hm-Sees; Shot 'hm-later'
Hm-Check 'after the wait: the rows are asked again' ((Hm-HomeAsks $hmMark) -gt 0) "$(Hm-HomeAsks $hmMark) home/sections requests"
Hm-Check 'after the wait: the warning is gone' (-not $hm3['Some of Home'] -and -not $hm3["Can't reach"]) (Hm-Said $hm3)
Hm-Check 'after the wait: Continue watching shows, and nothing says it is empty' ($hm3['cards'] -gt 0 -and -not $hm3['Nothing to continue or up next']) (Hm-Said $hm3)
