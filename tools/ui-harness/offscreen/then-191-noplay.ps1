# Nixie 1.9.1 (leftovers): a Play that nothing can answer (silo profile, FAKESERVER_SILO='{"playback":"nocompat"}' or "unavailable"):
# the player page must say so in words, with a way back, and never sit black. Run after `-Script login,home,library,movie`; dot-sourced
# by drive.ps1; every name starts with np. NIXIE_LAYOUT names the theme for the check names.
# Nixie 1.12.2 (the black player page: 1.12.0's gate, Drive-in on a busy PC, a black page with no words, no Go back): looked at from
# the click on, not once after a fixed 8 s. Until the words, the page shows a waiting state (the loading screen: its Cancel), never
# a black page with neither; the words come within 8 s of the click (the old check's own wait) and stay; the title bar's Nixie
# button leads Home from the player page. The gate runs it with NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS (run_backend.py): the slow
# sample that let 1.12.0's error be followed by a stale "opening", made certain. The 1.12.2 review: the waiting state drawn on
# screen (its Cancel lit, not under the video), no control of the player in reach under it, and the keyboard on Go back with the words.
$npTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$npAt = Get-Epoch
$npLimit = 8   # seconds from the click to the words

function Np-Words {
    foreach ($w in @('no version', 'stream limit')) {
        $e = Find-Ui -Name $w -Contains
        if ($e) { return $e.Current.Name }
    }
    ''
}
# what the page shows now: 'words', 'waiting' (the loading screen with its Cancel), 'stopped' (its Go back, no words), 'controls'
# (the player's own bar, over a video that isn't there: 1.12.1 showed it for 2 s before it hid), 'movie' (the film's page, before
# the player page opened) or 'black' (none of them)
function Np-Look {
    if (Np-Words) { return 'words' }
    $c = [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Cancel')
    if ($c) { $script:npCancel = $c; return 'waiting' }
    if ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back')) { return 'stopped' }
    if (Find-Ui -Id 'PlayPauseButton' -Type 'Button') { return 'controls' }
    if (Find-Ui -Name 'Play' -Type 'Button' -Contains) { return 'movie' }
    'black'
}
# 1.12.2 (the review's nit 5): how much of an element's box is drawn on screen (% of it lit in a capture of the window; -1: unknown).
# The loading screen is in UI Automation also when the video is drawn over it (no Canvas.ZIndex): its Cancel is then black
function Np-Lit($Element) {
    try {
        $r = $Element.Current.BoundingRectangle
        $w = [OffscreenUi]::Root($script:hwnd, $script:ui.Id).Current.BoundingRectangle
        if ($r.IsEmpty -or $w.Width -lt 1 -or $w.Height -lt 1) { return -1 }
        [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, ($r.X - $w.X) / $w.Width, ($r.Y - $w.Y) / $w.Height, ($r.Right - $w.X) / $w.Width, ($r.Bottom - $w.Y) / $w.Height)
    }
    catch { -1 }
}
# from a click on Play: looks until the words show (or the limit); the looks in order (each change), and whether two looks in a row
# found the page black (one alone can be a page change between the looks). At each waiting look (1.12.2, the review's Minor 3 and
# nit 5): the Cancel drawn on screen (two looks in a row not drawn: hidden), and no control of the player in reach under it
function Np-Watch([double]$Seconds) {
    $from = Get-Epoch
    $seen = New-Object System.Collections.ArrayList
    $blackRun = 0; $black = $false; $waited = $false; $wordsAt = $null; $last = ''
    $hiddenRun = 0; $hidden = $false; $lits = New-Object System.Collections.ArrayList; $reach = ''
    while (((Get-Epoch) - $from) -lt $Seconds) {
        $look = Np-Look
        if ($look -ne $last) { [void]$seen.Add(('{0}@{1:0.0}s' -f $look, ((Get-Epoch) - $from))); $last = $look }
        if ($look -eq 'black') { $blackRun++; if ($blackRun -ge 2) { $black = $true } } else { $blackRun = 0 }
        if ($look -eq 'waiting') {
            $waited = $true
            $lit = Np-Lit $script:npCancel
            [void]$lits.Add($lit)
            if ($lit -ge 0 -and $lit -lt 2) { $hiddenRun++; if ($hiddenRun -ge 2) { $hidden = $true } } else { $hiddenRun = 0 }
            $under = Find-Ui -Id 'PlayPauseButton'
            if ($under -and -not $reach) { $reach = "PlayPauseButton '$($under.Current.Name)' (enabled $($under.Current.IsEnabled)) at $('{0:0.0}' -f ((Get-Epoch) - $from)) s" }
        }
        else { $hiddenRun = 0 }
        if ($look -eq 'words') { $wordsAt = (Get-Epoch) - $from; break }
        Start-Sleep -Milliseconds 120
    }
    [pscustomobject]@{ WordsAt = $wordsAt; Black = $black; Waited = $waited; Seen = ($seen -join ' > '); Hidden = $hidden; Lits = ($lits -join ','); Reach = $reach }
}
# the keyboard's element as the app's own UI reports it: its name, or ''
function Np-Focus {
    $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
    if ($f) { try { ($f | ConvertFrom-Json).name } catch { '' } } else { '' }
}

$npPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
if (-not $npPlay) { Check "191 $npTheme | noplay: the movie page has a Play button" $false; return }
[void](Invoke-Element $npPlay)
$npWatch = Np-Watch $npLimit
Say "noplay: what the page showed from the click: $($npWatch.Seen); the Cancel's box lit (%) at each waiting look: $($npWatch.Lits)"
Check "191 $npTheme | noplay: until the words, a waiting state (the loading screen and its Cancel), never a black page with neither" (-not $npWatch.Black) $npWatch.Seen
Check "191 $npTheme | noplay: the waiting state is drawn on screen, not under the video (its Cancel lit)" (-not $npWatch.Hidden) $(if ($npWatch.Waited) { "lit $($npWatch.Lits) %" } else { 'no waiting look (the words came first)' })
Check "191 $npTheme | noplay: under the loading screen no control of the player is in reach (Tab, Narrator)" (-not $npWatch.Reach) $(if ($npWatch.Reach) { $npWatch.Reach } else { 'none' })
$npWords = Np-Words
Check "191 $npTheme | noplay: the page says why nothing plays, within $npLimit s of the click" ([bool]$npWords -and $null -ne $npWatch.WordsAt) $(if ($null -ne $npWatch.WordsAt) { '{0} ({1:0.0} s)' -f $npWords, $npWatch.WordsAt } else { "none after $npLimit s: $($npWatch.Seen)" })
# 1.12.0's page dropped the words for a stale "opening" that came just after them: they must stay
Start-Sleep -Seconds 2
Capture-Page 'noplay'
$npStay = Np-Words
Check "191 $npTheme | noplay: the words stay (2 s later)" ([bool]$npStay) $npStay
$npBack = Find-Ui -Name 'Go back' -Type 'Button'
Check "191 $npTheme | noplay: a Go back button is there" ([bool]$npBack)
$npFocus = Np-Focus
Check "191 $npTheme | noplay: the keyboard is on Go back with the words" ($npFocus -eq 'Go back') "focus: '$npFocus'"
$npStarting = Find-Ui -Name 'Starting playback' -Contains
Check "191 $npTheme | noplay: not left on Starting playback" (-not $npStarting) $(if ($npStarting) { $npStarting.Current.Name })
$npLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
Say "noplay: middle lit $npLit %"
if ($npBack) { [void](Invoke-Element $npBack); Start-Sleep -Seconds 2 }
$npMovie = Find-Ui -Name 'Play' -Type 'Button' -Contains
Check "191 $npTheme | noplay: Go back returns to the movie page" ([bool]$npMovie)

# the way up from the player page, whatever it shows: the title bar's Nixie button (its wordmark) leads Home (rule: every page has
# a way up). Pressed as soon as the page shows the waiting state or the words, on a second Play (the page entered again)
if ($npMovie) {
    [void](Invoke-Element $npMovie)
    $npSecond = Wait-Until { $l = Np-Look; if ($l -in @('waiting', 'words', 'stopped')) { $l } } -Seconds $npLimit -PollMs 120
    $npMark = Find-Ui -Id 'Wordmark' -Type 'Button'
    Check "191 $npTheme | noplay: played again, the page shows a waiting state or the words (not black)" ([bool]$npSecond) $(if ($npSecond) { $npSecond } else { Np-Look })
    if ($npMark) {
        [void](Invoke-Element $npMark)
        $npHome = Wait-Until {
            $p = $null
            try { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id) } catch {}
            $npPane = [bool]($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu')))
            $rows = Find-Ui -Name 'Continue watching' -Contains -OffscreenToo
            if (-not $rows) { $rows = Find-Ui -Name 'Up next' -Contains -OffscreenToo }
            if (-not $rows) { $rows = Find-Ui -Name 'Coming up' -Contains -OffscreenToo }
            if (-not $rows) { $rows = Find-Ui -Name 'New in ' -Contains -OffscreenToo }
            if (-not $rows) { $rows = Find-Ui -Name 'New films' -Contains -OffscreenToo } # 1.13 (D1)
            if (-not $rows) { $rows = Find-Ui -Name 'New shows' -Contains -OffscreenToo }
            if ($npPane -and $rows -and -not [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back') -and -not [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Cancel')) { $rows.Current.Name }
        } -Seconds 15 -PollMs 200
        Check "191 $npTheme | noplay: the title bar's Nixie button leads Home from the player page" ([bool]$npHome) $(if ($npHome) { "Home, its row '$npHome'" } else { "still: $(Np-Look)" })
        Capture-Page 'noplay-home'
    }
    else { Check "191 $npTheme | noplay: the title bar's Nixie button leads Home from the player page" $false 'no Nixie button (Wordmark) in the title bar' }
}
