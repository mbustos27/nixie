# The basics gate (Nixie 1.23.12, class 5, owner titlepages12312): the title pages, as the person meets them, against the fake server
# (its silo-native profile or its Jellyfin one: the manifest's Env). Checked, as drawn:
#   1. a film with a resume point: marked watched by the keyboard, Play no longer says Resume and Play from start is gone;
#   2. the film, then an episode, played for a while and left: Play says Resume within 10 s and Play from start is there, with no R;
#   3. a show whose seasons the server refuses (503): the page says so and offers Try again; once the server answers, Enter on it shows
#      the seasons' episodes. Refused again, the keyboard stays on Try again; once they are in it is on an episode or a season, not Back;
#   4. a show that can't be loaded: no Play, and the keyboard on Try again, after another refusal too; once it loads, on Play;
#   5. in a narrow window nothing a person needs is pushed out: Classic's episode rows keep their menu button (900 wide), Editorial its
#      Cast & crew link (900), Drive-in's "Starring" stays beside the board (1280).
# TP_SHOTS=1 also takes every title page at 900, 1280 and 1600 wide (no check of its own).
# Dot-sourced by drive.ps1: every name here starts with tp / Tp-. ASCII only.
. (Join-Path $PSScriptRoot 'g3-common.ps1')
$tpId = if ($env:GATE_ID) { $env:GATE_ID } else { 'titlepages12312' }
$tpNative = $env:NIXIE_FAKE_PROFILE -eq 'silo-native'
$tpReal = $fixture.real_shape

function Tp-Rules([string]$Json) { [void](Invoke-WebRequest -Uri "$($script:serverUrl)/__harness/latency" -Method POST -UseBasicParsing -ContentType 'application/json' -Body $Json) }
function Tp-Position([string]$Id, [int]$Seconds) { [void](Invoke-WebRequest -Uri "$($script:serverUrl)/__harness/position" -Method POST -UseBasicParsing -ContentType 'application/json' -Body (@{ id = $Id; seconds = $Seconds } | ConvertTo-Json)) }
function Tp-Focus { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { ($f | ConvertFrom-Json).name } else { 'nothing' } }
function Tp-Of([string]$Type, [string]$Pattern) {
    @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq "ControlType.$Type" -and -not $_.Cached.IsOffscreen -and $_.Cached.Name -match $Pattern } catch { $false } })
}
# the page's own Play buttons, as named
function Tp-Play { (@(Tp-Of 'Button' '^(Play|Resume)\b' | ForEach-Object { $_.Cached.Name } | Where-Object { $_ -notmatch 'trailer' }) | Select-Object -First 4) -join ' | ' }
function Tp-Main { @(Tp-Of 'Button' '^(Play|Resume)( |$)' | Where-Object { $_.Cached.Name -notmatch 'trailer|start|beginning' }) | Select-Object -First 1 }
function Tp-Rect($e) { try { $r = $e.Current.BoundingRectangle; if (-not $r.IsEmpty -and -not [double]::IsInfinity($r.Width)) { return $r } } catch { }; $null }
function Tp-Size([int]$W, [int]$H) { [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, $W, $H); G3-Settle 2500 }
function Tp-Open([string]$Title) {
    $box = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
    [void][OffscreenUi]::SetFocus($box); G3-Settle 400
    Set-ElementValue $box $Title; G3-Settle 700
    [void][OffscreenUi]::SetFocus($box); G3-Settle 300
    Key 0x0D
    [void](G3-Wait { G3-OnResults } 15); G3-Settle 2000
    Open-Card $Title
}
# plays what the page shows for a while and comes back to it ($Shown); what Play says then, for up to 10 s
function Tp-PlayAndLeave([string]$What, [scriptblock]$Shown) {
    $p = Wait-Until { Tp-Main } -Seconds 10 -PollMs 300
    $before = Tp-Play
    if (-not $p) { G3-Check $tpId $What 'the page has Play' $false $before; return }
    [void](Invoke-Element $p)
    $on = Wait-Until { if ((Get-VideoWindow) -or (Find-Ui -Id 'PlayPauseButton' -OffscreenToo)) { $true } } -Seconds 45 -PollMs 250
    Start-Sleep -Seconds 40
    Key 0xA6
    $back = G3-Wait $Shown 20
    if (-not $back) { $b = Find-Ui -Id 'BackButton'; if ($b) { [void](Invoke-Element $b) }; $back = G3-Wait $Shown 15 }
    $said = Wait-Until { $s = Tp-Play; if ($s -match 'Resume' -and $s -match '(?i)from (the )?start|from (the )?beginning') { $s } } -Seconds 10 -PollMs 400
    $now = Tp-Play
    G3-Check $tpId $What 'stopped part way, the page offers Resume and Play from start, with no refresh' ([bool]$on -and $back -and [bool]$said) "before: $before; after: $now; the player opened: $([bool]$on); back on the page: $back"
    Shot (Safe-Name "$tpId-$g3Theme-$What-stopped")
}

Tp-Size 1600 900
$tpFilm = $fixture.movie.name

# ---- 1. marked watched ---------------------------------------------------------------------------------------------------------------------
Tp-Position $fixture.movie.id 90
Tp-Open $tpFilm; [void](G3-Wait { G3-OnItem $tpFilm } 25); G3-Settle 2500
$tp0 = Tp-Play
$tpW = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $tpFilm as watched", '')
if ($tpW) { [void][OffscreenUi]::SetFocus($tpW); G3-Settle 400; Key 0x20 }
$tpGone = Wait-Until { $s = Tp-Play; if ($s -and $s -notmatch 'Resume|(?i)from (the )?(start|beginning)') { $s } } -Seconds 6 -PollMs 300
G3-Check $tpId 'film' 'marked watched, the page offers Play alone' ($tp0 -match 'Resume' -and [bool]$tpGone) "before: $tp0; after: $(Tp-Play); the keyboard on: $(Tp-Focus)"
Shot (Safe-Name "$tpId-$g3Theme-film-watched")
$tpW = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $tpFilm as unwatched", '')
if ($tpW) { [void](Invoke-Element $tpW); G3-Settle 2000 }

# ---- 2. stopped part way -----------------------------------------------------------------------------------------------------------------
Tp-PlayAndLeave 'film' { G3-OnItem $tpFilm }
Tp-Position $tpReal.in_progress.id 60
$tpCard = G3-OpenInProgress $tpReal.series.name
$tpOnEp = { $s = Find-Ui -Id 'TrailSeason'; $s -and $s.Current.Name -eq "Go to Season $($tpReal.in_progress.season)" }
if ($tpCard -and (G3-Wait $tpOnEp 25)) {
    # from no resume point: watched and back, so what Play says next is this play's
    G3-Settle 2000
    foreach ($tpState in 'watched', 'unwatched') {
        $tpW = Wait-Until { @(Tp-Of 'Button' "^Mark .* as $tpState$" | Where-Object { $_.Cached.Name -match [regex]::Escape($tpReal.in_progress.name) }) | Select-Object -First 1 } -Seconds 8 -PollMs 300
        if ($tpW) { [void](Invoke-Element $tpW); G3-Settle 1500 }
    }
    G3-Check $tpId 'episode' 'marked and unmarked, the page offers Play alone' ((Tp-Play) -notmatch 'Resume') (Tp-Play)
    Tp-PlayAndLeave 'episode' $tpOnEp
}
else { G3-Check $tpId 'episode' 'the episode in progress opens from Home' $false "$tpCard" }

# ---- 3. the seasons refused --------------------------------------------------------------------------------------------------------------
$tpShow = $tpReal.series.name
Tp-Rules $(if ($tpNative) { '{"default":0,"rules":[["/catalog/series/[^/]+/seasons$","status:503"]]}' } else { '{"default":0,"rules":[["/Shows/[^/]+/Seasons","status:503"],["/Items\\?.*parentId","status:503"]]}' })
Tp-Open $tpShow
$tpTry = Wait-Until { Find-Ui -Name 'Try again' -Type 'Button' -OffscreenToo } -Seconds 40 -PollMs 500
$tpWords = (@(G3-Texts "^Couldn't load the seasons") | ForEach-Object { $_.Cached.Name }) -join ' | '
G3-Check $tpId 'seasons refused' 'the page says the seasons could not be loaded, and offers Try again' ([bool]$tpTry -and [bool]$tpWords) "words: '$tpWords'; Try again: $([bool]$tpTry)"
G3-Check $tpId 'seasons refused' 'no link to a season''s page while none is shown' (@(Tp-Of 'Hyperlink' 'details$').Count -eq 0) ''
if ($tpTry) {
    [void][OffscreenUi]::SetFocus($tpTry); G3-Settle 800
    Key 0x0D; G3-Settle $(if ($tpNative) { 5000 } else { 14000 })
    $tpAgain = [bool](Find-Ui -Name 'Try again' -Type 'Button' -OffscreenToo) -and @(G3-Texts "^Couldn't load the seasons").Count -gt 0
    G3-Check $tpId 'seasons refused' 'refused again, the words stay and so does the keyboard' ($tpAgain -and (Tp-Focus) -eq 'Try again') "words and Try again: $tpAgain; on: $(Tp-Focus)"
}
Shot (Safe-Name "$tpId-$g3Theme-seasons-refused")
Tp-Rules '{"default":0,"rules":[]}'
if ($tpTry) {
    Key 0x0D
    $tpIn = Wait-Until { if (-not @(G3-Texts "^Couldn't load the seasons").Count -and (@([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.Name -match '^Season \d+ details$' } catch { $false } }).Count)) { $true } } -Seconds 20 -PollMs 400
    G3-Check $tpId 'seasons refused' 'Try again (Enter) shows the seasons once the server answers' ([bool]$tpIn) "Play: $(Tp-Play)"
    G3-Settle 1500
    $tpAt = Tp-Focus
    G3-Check $tpId 'seasons refused' 'then the keyboard is on an episode or a season' ($tpAt -match '\bE\d+\b|^Season \d|(?i)episode \d' -and $tpAt -notmatch '^(Play|Resume)\b') "on: $tpAt"
    Shot (Safe-Name "$tpId-$g3Theme-seasons-back")
}

# ---- 4. a show that can't be loaded ------------------------------------------------------------------------------------------------------
$tpOther = if ($fixture.series.name -ne $tpShow) { $fixture.series.name } else { $tpShow }
Tp-Rules $(if ($tpNative) { '{"default":0,"rules":[["/catalog/items/[^/]+$","status:503"]]}' } else { '{"default":0,"rules":[["/Items/[0-9a-fA-F-]{32,36}$","status:503"]]}' })
Tp-Open $tpOther
$tpFail = Wait-Until { if (@(G3-Texts "^Couldn't load this series").Count) { $true } } -Seconds 60 -PollMs 500
G3-Settle 1500
$tpAt = Tp-Focus
G3-Check $tpId 'not loaded' 'the page shows its message and no Play' ([bool]$tpFail -and (Tp-Play) -eq '') "message: $([bool]$tpFail); Play: '$(Tp-Play)'"
G3-Check $tpId 'not loaded' 'the keyboard is on Try again' ($tpAt -eq 'Try again') "on: $tpAt"
Shot (Safe-Name "$tpId-$g3Theme-not-loaded")
if ($tpAt -eq 'Try again') {
    Key 0x0D; G3-Settle 1500
    [void](Wait-Until { if (@(G3-Texts "^Couldn't load this series").Count -and (Tp-Focus) -eq 'Try again') { $true } } -Seconds 60 -PollMs 500)
    G3-Check $tpId 'not loaded' 'refused again, the keyboard is on Try again' ((Tp-Focus) -eq 'Try again') "on: $(Tp-Focus)"
    Tp-Rules '{"default":0,"rules":[]}'
    Key 0x0D
    [void](Wait-Until { if ((Tp-Focus) -match '^(Play|Resume)\b') { $true } } -Seconds 25 -PollMs 400)
    G3-Check $tpId 'not loaded' 'once it loads, the keyboard is on Play' ((Tp-Focus) -match '^(Play|Resume)\b') "on: $(Tp-Focus)"
}
Tp-Rules '{"default":0,"rules":[]}'
G3-Back; G3-Settle 2500

# ---- 5. narrow windows ---------------------------------------------------------------------------------------------------------------------
if ($g3Theme -eq 'Classic') {
    $tpLong = $fixture.long_episode
    $tpSeries = if ($tpLong) { $fixture.series.name } else { $tpShow }
    Tp-Open $tpSeries; [void](G3-Wait { G3-OnSeries $tpSeries } 20); G3-Settle 2000
    $tpTab = G3-SeasonTab 1; if ($tpTab) { [void](Invoke-Element $tpTab); G3-Settle 2000 }
    Tp-Size 900 640
    $tpRight = (([System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)).Current.BoundingRectangle).Right
    $tpRows = 0; $tpBad = @(); $tpCut = 0
    foreach ($tpPage in 1..5) {
        Key 0x22; G3-Settle 1500
        $tpAll = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { -not $_.Cached.IsOffscreen -and $_.Cached.AutomationId -in 'TitleLink', 'MoreButton' } catch { $false } })
        $tpMenus = @($tpAll | Where-Object { $_.Cached.AutomationId -eq 'MoreButton' } | ForEach-Object { Tp-Rect $_ } | Where-Object { $_ })
        foreach ($tpT in @($tpAll | Where-Object { $_.Cached.AutomationId -eq 'TitleLink' })) {
            $r = Tp-Rect $tpT; if (-not $r -or $r.Height -lt 14) { continue }
            $tpRows++
            if ($r.Width -gt 380) { $tpCut++ }
            $m = @($tpMenus | Where-Object { [math]::Abs(($_.Y + $_.Height / 2) - ($r.Y + $r.Height / 2)) -lt 14 -and $_.Width -ge 24 -and $_.Left -ge $r.Right - 1 -and $_.Right -le $tpRight - 30 })
            if (-not $m.Count) { $tpBad += "$($tpT.Cached.Name) $([int]$r.X)+$([int]$r.Width)" }
        }
        if ($tpPage -in 2, 3) { Shot (Safe-Name "$tpId-$g3Theme-rows-900-$tpPage") }
    }
    G3-Check $tpId '900 wide' 'every episode row keeps its menu button in sight, a long title''s too' ($tpRows -gt 3 -and $tpCut -gt 0 -and $tpBad.Count -eq 0) "$tpRows rows looked at, $tpCut with a long title; without a menu button: $($tpBad -join '; ')"
    Tp-Size 1600 900
}
if ($g3Theme -eq 'Editorial') {
    Tp-Open $tpReal.film.name; [void](G3-Wait { G3-OnItem $tpReal.film.name } 20); Tp-Size 900 640
    $tpLink = Find-Ui -Name 'Cast and crew' -Type 'Hyperlink'
    $tpR = if ($tpLink) { Tp-Rect $tpLink }
    $tpWin = ([System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)).Current.BoundingRectangle
    G3-Check $tpId '900 wide' 'the Cast & crew link is in sight beside the names' ([bool]$tpR -and $tpR.Width -gt 60 -and $tpR.Right -le $tpWin.Right - 30) $(if ($tpR) { "$([int]$tpR.X)+$([int]$tpR.Width) in $([int]$tpWin.X)+$([int]$tpWin.Width)" } else { 'not in sight' })
    Shot (Safe-Name "$tpId-$g3Theme-film-900"); Tp-Size 1600 900
}
if ($g3Theme -eq 'DriveIn') {
    Tp-Open $tpReal.film.name; [void](G3-Wait { G3-OnItem $tpReal.film.name } 20); Tp-Size 1280 720
    $tpC = @(G3-Texts '^Starring') | Select-Object -First 1
    $tpR = if ($tpC) { Tp-Rect $tpC }
    # the board: three fifths of the window's inside from the page's margin (ItemStage)
    $tpWin = ([System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)).Current.BoundingRectangle
    $tpIn = $tpWin.Width - 16; $tpBoard = $tpWin.X + 8 + [math]::Round(40 + ($tpIn - 1100) * 56 / 820) + [math]::Round($tpIn * 0.6)
    G3-Check $tpId '1280 wide' 'Starring stays beside the board, its first name whole' ([bool]$tpR -and $tpR.Left -ge $tpBoard) $(if ($tpR) { "the names begin at $([int]$tpR.X), the board ends at $([int]$tpBoard)" } else { 'no Starring' })
    Shot (Safe-Name "$tpId-$g3Theme-film-1280"); Tp-Size 1600 900
}

if ($env:TP_SHOTS) {
    function Tp-Shots([string]$What) {
        foreach ($s in @(@(900, 640), @(1280, 720), @(1600, 900))) { Tp-Size $s[0] $s[1]; Shot (Safe-Name "$tpId-$g3Theme-page-$What-$($s[0])") }
        Tp-Size 900 640; Key 0x22; G3-Settle 1500; Shot (Safe-Name "$tpId-$g3Theme-page-$What-900-down"); Tp-Size 1600 900
    }
    Tp-Open $tpReal.film.name; [void](G3-Wait { G3-OnItem $tpReal.film.name } 20); G3-Settle 2000; Tp-Shots 'film'
    Tp-Open $tpShow; [void](G3-Wait { G3-OnSeries $tpShow } 20); G3-Settle 2000; Tp-Shots 'series'
    $tpL = Wait-Until { @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.Name -match '^Season \d+ details$' } catch { $false } }) | Select-Object -First 1 } -Seconds 8
    if ($tpL) { [void](Invoke-Element $tpL); G3-Settle 4000; Tp-Shots 'season' }
    if (G3-OpenInProgress $tpShow) { G3-Settle 4000; Tp-Shots 'episode' }
}
