# The basics gate (Nixie 1.13, the qol stream): what the user sees of the quality-of-life batch, in the job's theme, against the fake
# server only (never a real server nor the local Silo QA server). GATE_QOL names the job's case:
#   menus   (#8, #27) the big series' page (FAKESERVER_BIG_SERIES: seasons of 13): a season that isn't the one shown says how much of it is
#           watched in its Narrator name ("0 of 13 watched"; Editorial: "Not started"); its own menu (the menu key) has Mark as watched and
#           no Play; Mark as watched marks that season alone on the server, its name says all of it is watched, and nothing else happens
#           (the page stays, the season shown stays, no other mark); Mark as unwatched takes it back. Then Movies in List view (the themes
#           whose list rows are LibraryListRow: Classic, Drive-in, Cinematic): the film's row has the card's menu, and its Mark as watched
#           marks the film alone, its row says so, and Movies stays in List view.
#           On Silo (NIXIE_FAKE_PROFILE=silo-native GATE_SILO_MODE=password -Before 2-silo111-add.ps1): the season part, the big series
#           opened by search (Silo's Shows sort it far down), the marks Silo's own (POST and DELETE /api/v2/watched/season-...), and
#           the run's zero-Jellyfin check; the list part is left to the Jellyfin run (the same row and menu, Silo's mark is the season's).
#   reach   (the short way up, left by 1.12.3's clicks stream) from Movies' grid: Up reaches a section in at most 4 presses, one more Up is
#           Sort, and Right along the toolbar reaches Filter and View; Editorial: Right from the last section goes on to a genre chip, and
#           Up from a genre chip is Sort. Nothing opens.
#   far     (#4) Movies: the grid's last cards (End, then Left twice), a card opened, the Back key: the same card has the keyboard, on
#           screen, within 3 s; Home: a card of its lowest row the same way.
#   search  (#11) a search run (/, words, Enter), then Back: Down in the empty box opens the recent searches ("Recent search: sunny") with
#           "Clear recent searches" last; Down and Enter on the search opens its results again; Up and Enter on Clear empties them (the list
#           shuts, the keyboard stays in the box, the page stays), and Down then opens nothing.
#   settings (#14) Settings (Ctrl+,): "countdown" typed in Find a setting leaves the Next episode countdown and hides Glass; words nothing has
#           say "No settings match"; Esc empties the box and every setting shows again; "accent" and "double-click" find the other 1.13
#           streams' Accent color and In the player (the 1.13 integration); leaving and coming back finds it empty.
#   hints   (#21) on Home, a gamepad's D-pad shows the footer's hints (A Select, Y Search, Menu More options), drawn on screen; a keyboard key
#           hides them; the gamepad again shows them. Classic: in a 1280 x 800 window, with Home's notice up (Continue watching's first card
#           removed), they add X Undo and are drawn above the notice, clear of its Undo; X undoes it and they drop the X. On a film's page
#           B Back joins them.
#   GATE_QOL=menus|reach|far|search|settings|hints; run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-qol113.ps1
# Dot-sourced by drive.ps1: every name here starts with qg / Qg-. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\chord-keys.ps1') }
if (-not (Get-Command SrRows -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\search-common.ps1') }
$qgCase = if ($env:GATE_QOL) { $env:GATE_QOL } else { 'menus' }
$qgId = if ($env:GATE_ID) { $env:GATE_ID } else { "qol-$qgCase" }
$qgTheme = G2-Theme
$qgSilo = $env:NIXIE_FAKE_PROFILE -eq 'silo-native'
if ($qgSilo) { . (Join-Path $PSScriptRoot 'silo111-common.ps1') }
$qgVk = @{ Enter = 0x0D; Apps = 0x5D; Esc = 0x1B; End = 0x23; Left = 0x25; BackKey = 0xA6; PadUp = 0xCB; PadDown = 0xCC; PadLeft = 0xCD; PadRight = 0xCE }

function Qg-Check([string]$Part, [string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $qgId, $Part, $What) $Ok $Detail }
function Qg-Focus {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    foreach ($e in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $c))) {
        try { $k = $e.Cached; if ($k.HasKeyboardFocus -and $k.ControlType -ne [System.Windows.Automation.ControlType]::Window) { return [pscustomobject]@{ id = $k.AutomationId; name = $k.Name; type = $k.ControlType.ProgrammaticName -replace '^ControlType\.', ''; el = $e } } } catch { }
    }
    [pscustomobject]@{ id = ''; name = ''; type = 'nothing'; el = $null }
}
function Qg-Desc($f) { if ($f.id) { "$($f.type) #$($f.id) '$($f.name)'" } else { "$($f.type) '$($f.name)'" } }
# the watched marks sent since a mark: Jellyfin's PlayedItems, or Silo's own watched/{id}
function Qg-Played([object]$Mark) { $r = if ($qgSilo) { 'native-watched' } else { 'played' }; @(Get-Requests $Mark | Where-Object { $_.route -eq $r }) }
function Qg-Library {
    Open-Library $fixture.movie.library
    [void](Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 30 -PollMs 200)
    Start-Sleep -Milliseconds 800
}
function Qg-OnLibrary { [bool](Find-Ui -Id 'SortButton') -and [bool](Find-MediaCard $fixture.movie.name) }
# a menu item of the open menu, by its name
function Qg-MenuItem([string]$Name) {
    Wait-Until { $i = G2-PopupItem $Name; if (-not $i) { $i = @(G2-MenuItems | Where-Object { try { $_.Current.Name -eq $Name } catch { $false } })[0] }; $i } -Seconds 5 -PollMs 150
}
# the menu key on an element: the menu's entries ($null: none opened)
function Qg-OpenMenu($Element) {
    [void][OffscreenUi]::SetFocus($Element)
    Start-Sleep -Milliseconds 400
    Key $qgVk.Apps
    @(Wait-Until { $n = @(G2-MenuNames); if ($n.Count) { , $n } } -Seconds 6 -PollMs 200)
}

switch ($qgCase) {
    'menus' {
        $qgBig = $fixture.big_series
        if (-not $qgBig) { Qg-Check 'setup' 'the fake has the big series (FAKESERVER_BIG_SERIES)' $false ''; break }
        $qgS2 = @($qgBig.seasons | Sort-Object index)[1]
        $qgN = @($qgS2.episodes).Count
        if ($qgSilo) {
            $qgBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
            [void][OffscreenUi]::SetFocus($qgBox)
            try { ($qgBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($qgBig.name) } catch { }
            Start-Sleep -Milliseconds 600
            Key $qgVk.Enter
        } else {
            Open-Library $qgBig.library
        }
        Open-Card $qgBig.name
        $qgPage = Wait-ItemPage $qgBig.name 30
        Qg-Check 'season' 'the big series'' page opens' ([bool]$qgPage) $qgBig.name
        # the season's own element: Classic's pill and Drive-in's tube (buttons), Cinematic's tab, Editorial's line; never its "details" link
        function Qg-Season([string]$Season) {
            $c = New-Object System.Windows.Automation.OrCondition(
                (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)),
                (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)),
                (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
            @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $c) | Where-Object { try { $n = $_.Cached.Name; $n -eq $Season -or $n.StartsWith("$Season, ") } catch { $false } }) | Select-Object -First 1
        }
        function Qg-Name($e) { try { [string]$e.Current.Name } catch { '' } }
        # the season shown: the one named "current season" (Classic, Drive-in, Cinematic), else the selected season (Editorial's line)
        function Qg-Current {
            foreach ($s in @($qgBig.seasons)) {
                $e = Qg-Season $s.name
                if (-not $e) { continue }
                $n = Qg-Name $e
                if ($n -match '^Season \d+, current season') { return $s.name }
                $sel = try { ($e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Current.IsSelected } catch { $false }
                if ($sel) { return $s.name }
            }
            ''
        }
        # the season's mark: its id in Jellyfin's path; Silo's season-tmdb-<show>-<season number>
        function Qg-Is($Request, [string]$Id) {
            if ($qgSilo) { return "$($Request.path)" -match ('/watched/season-[^/]*-{0}(~\d+)?$' -f $qgS2.index) }
            ("$($Request.path)" -replace '-', '').ToLowerInvariant().Contains(($Id -replace '-', '').ToLowerInvariant())
        }
        # the season's own menu by the keyboard: its button given the keyboard, then the menu key. A Cinematic tab that isn't its row's
        # stop takes no focus from UI Automation: the arrows from the season shown, as the keyboard and the D-pad go
        function Qg-SeasonMenu([string]$Season) {
            $el = Qg-Season $Season
            if (-not $el) { return @() }
            [void][OffscreenUi]::SetFocus($el); Start-Sleep -Milliseconds 400
            if (-not (G2-HasFocus $el)) {
                $cur = Qg-Season (Qg-Current)
                if ($cur) { [void][OffscreenUi]::SetFocus($cur); Start-Sleep -Milliseconds 300 }
                for ($i = 0; $i -lt 6 -and -not (G2-HasFocus (Qg-Season $Season)); $i++) { Key 0x27; Start-Sleep -Milliseconds 300 }
                Say "${qgId}: $Season by the arrows: focus $(G2-HasFocus (Qg-Season $Season))"
            }
            Key $qgVk.Apps
            @(Wait-Until { $n = @(G2-MenuNames); if ($n.Count) { , $n } } -Seconds 6 -PollMs 200)
        }
        $qgEl = Wait-Until { Qg-Season $qgS2.name } -Seconds 20 -PollMs 200
        $qgBefore = Qg-Name $qgEl
        $qgNone = "^$([regex]::Escape($qgS2.name)), (0 of $qgN watched|Not started)"
        $qgAll = "^$([regex]::Escape($qgS2.name)), ($qgN of $qgN watched|Watched)"
        Qg-Check 'season' "$($qgS2.name)'s button says how much of it is watched (#27)" ($qgBefore -match $qgNone) "'$qgBefore'"
        $qgShown = Qg-Current
        if (-not $qgEl) { break }
        $qgNames = Qg-SeasonMenu $qgS2.name
        Shot "qol-menus-season-$qgTheme"
        Qg-Check 'season' "its menu has Mark as watched, and no Play" ($qgNames -contains 'Mark as watched' -and $qgNames -notcontains 'Play') ($qgNames -join ' | ')
        $qgMark = Get-Mark
        $qgItem = Qg-MenuItem 'Mark as watched'
        if ($qgItem) { Say "Mark as watched ($(Invoke-Element $qgItem))" }
        $qgAfter = Wait-Until { $n = Qg-Name (Qg-Season $qgS2.name); if ($n -match $qgAll) { $n } } -Seconds 10 -PollMs 250
        $qgPlayed = @(Qg-Played $qgMark)
        Qg-Check 'season' 'Mark as watched marks the whole season, and its button says so' ([bool]$qgAfter -and @($qgPlayed | Where-Object { Qg-Is $_ $qgS2.id }).Count -ge 1) `
            ("'{0}'; {1} mark(s): {2}" -f (Qg-Name (Qg-Season $qgS2.name)), $qgPlayed.Count, (($qgPlayed | ForEach-Object { "$($_.method) $($_.path)" }) -join ', '))
        # the review of the qol stream: the recount makes the buttons anew; the keyboard stays on the season marked (SeasonPillFocus)
        $qgKept = Wait-Until { if (G2-HasFocus (Qg-Season $qgS2.name)) { $true } } -Seconds 3 -PollMs 200
        Qg-Check 'season' "and $($qgS2.name)'s button keeps the keyboard" ([bool]$qgKept) "focus: $(G2-Focused)"
        # nothing else: the page stays, the season shown stays, no other mark, the menu closed
        Start-Sleep -Milliseconds 800
        $qgOther = @($qgPlayed | Where-Object { -not (Qg-Is $_ $qgS2.id) })
        Qg-Check 'season' 'and nothing else: the page and the season shown stay, no other title marked, the menu closed' `
            ([bool](Wait-ItemPage $qgBig.name 3) -and (Qg-Current) -eq $qgShown -and $qgOther.Count -eq 0 -and -not (G2-MenuOpen)) `
            ("season shown '{0}' (was '{1}'); other marks {2}; menu open {3}" -f (Qg-Current), $qgShown, $qgOther.Count, (G2-MenuOpen))
        # the way back
        $qgEl = Qg-Season $qgS2.name
        $qgNames = if ($qgEl) { Qg-SeasonMenu $qgS2.name } else { @() }
        $qgItem = Qg-MenuItem 'Mark as unwatched'
        if ($qgItem) { Say "Mark as unwatched ($(Invoke-Element $qgItem))" }
        $qgBack = Wait-Until { $n = Qg-Name (Qg-Season $qgS2.name); if ($n -match $qgNone) { $n } } -Seconds 10 -PollMs 250
        Qg-Check 'season' 'Mark as unwatched takes it back' ([bool]$qgBack) ("menu: {0}; '{1}'" -f ($qgNames -join ' | '), (Qg-Name (Qg-Season $qgS2.name)))
        if ($qgSilo) {
            $qgAll2 = @(Qg-Played $qgMark)
            Qg-Check 'season' 'Silo: one POST and one DELETE of the season''s own watched mark' ((@($qgAll2 | Where-Object { $_.method -eq 'POST' -and (Qg-Is $_ '') }).Count -eq 1) -and (@($qgAll2 | Where-Object { $_.method -eq 'DELETE' -and (Qg-Is $_ '') }).Count -eq 1)) `
                (($qgAll2 | ForEach-Object { "$($_.method) $($_.path)" }) -join ', ')
            Qg-Check 'season' 'Silo: no "Jellyfin" on the page' (-not (Find-Ui -Name 'Jellyfin' -Contains)) ''
            [void](Test-SiloZeroCompat $qgId)
            break
        }

        # the review of the qol stream (Major 1, Minor 5): on Season 1's own page, Season 2 marked from its button's menu: its count says
        # so at once (it waited for the page to load again), and its menu then offers Mark as unwatched, the way back
        $qgS1 = @($qgBig.seasons | Sort-Object index)[0]
        $qgLink = Wait-Until { Find-Ui -Name "$($qgS1.name) details" -Type 'Hyperlink' -OffscreenToo } -Seconds 4 -PollMs 200
        if (-not $qgLink) {
            $qgTab = Qg-Season $qgS1.name
            if ($qgTab) { [void](Invoke-Element $qgTab) }
            $qgLink = Wait-Until { Find-Ui -Name "$($qgS1.name) details" -Type 'Hyperlink' -OffscreenToo } -Seconds 10 -PollMs 200
        }
        if ($qgLink) { [void](Invoke-Element $qgLink) }
        $qgOnS1 = Wait-Until { if ([OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $($qgS1.name) of $($qgBig.name) as ", '')) { $true } } -Seconds 20 -PollMs 250
        Qg-Check 'season page' "$($qgS1.name)'s own page opens" ([bool]$qgOnS1) "its details link $([bool]$qgLink)"
        if ($qgOnS1) {
            [void](Wait-Until { $n = Qg-Name (Qg-Season $qgS2.name); if ($n -match $qgNone) { $n } } -Seconds 15 -PollMs 250)
            $qgNames = Qg-SeasonMenu $qgS2.name
            $qgItem = Qg-MenuItem 'Mark as watched'
            if ($qgItem) { Say "season page: Mark as watched ($(Invoke-Element $qgItem))" }
            $qgAfter = Wait-Until { $n = Qg-Name (Qg-Season $qgS2.name); if ($n -match $qgAll) { $n } } -Seconds 10 -PollMs 250
            Shot "qol-menus-seasonpage-$qgTheme"
            Qg-Check 'season page' "on $($qgS1.name)'s page, $($qgS2.name) marked from its menu: its button says so at once" ([bool]$qgAfter) `
                ("menu: {0}; '{1}'" -f ($qgNames -join ' | '), (Qg-Name (Qg-Season $qgS2.name)))
            $qgKept = Wait-Until { if (G2-HasFocus (Qg-Season $qgS2.name)) { $true } } -Seconds 3 -PollMs 200
            Qg-Check 'season page' "and $($qgS2.name)'s button keeps the keyboard" ([bool]$qgKept) "focus: $(G2-Focused)"
            Start-Sleep -Milliseconds 600
            $qgNames = Qg-SeasonMenu $qgS2.name
            $qgItem = Qg-MenuItem 'Mark as unwatched'
            Qg-Check 'season page' 'and its menu then offers Mark as unwatched, not Mark as watched' ($qgNames -contains 'Mark as unwatched' -and $qgNames -notcontains 'Mark as watched') ($qgNames -join ' | ')
            if ($qgItem) { Say "season page: Mark as unwatched ($(Invoke-Element $qgItem))" } else { Key $qgVk.Esc }
            $qgBack = Wait-Until { $n = Qg-Name (Qg-Season $qgS2.name); if ($n -match $qgNone) { $n } } -Seconds 10 -PollMs 250
            Qg-Check 'season page' 'Mark as unwatched takes it back there too' ([bool]$qgBack) "'$(Qg-Name (Qg-Season $qgS2.name))'"
        }

        # a library's list rows (LibraryListRow: Classic, Drive-in, Cinematic; Editorial's list is its own posters, menus since 1.3)
        if ($qgTheme -ne 'Editorial') {
            Qg-Library
            $qgView = Find-Ui -Id 'ViewButton'
            if ($qgView) { [void](Invoke-Element $qgView) }
            $qgList = Qg-MenuItem 'List'
            if ($qgList) { [void](Invoke-Element $qgList) }
            Start-Sleep -Milliseconds 1500
            $qgRow = Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 10 -PollMs 200
            $qgClass = try { $qgRow.Current.ClassName } catch { '' }
            Qg-Check 'list' 'Movies shows its List view (the film''s row)' ([bool]$qgList -and $qgRow -and $qgClass -match 'LibraryListRow') "row class '$qgClass'"
            if ($qgRow) {
                $qgWas = Qg-Name $qgRow
                $qgNames = Qg-OpenMenu $qgRow
                $qgWant = if ($qgWas -match ', watched\b') { 'Mark as unwatched' } else { 'Mark as watched' }
                Qg-Check 'list' "the film's row has the card's menu, with $qgWant" ($qgNames -contains $qgWant) ($qgNames -join ' | ')
                $qgMark = Get-Mark
                $qgItem = Qg-MenuItem $qgWant
                if ($qgItem) { Say "$qgWant ($(Invoke-Element $qgItem))" }
                $qgNow = Wait-Until { $n = Qg-Name (Find-MediaCard $fixture.movie.name); if (($n -match ', watched\b') -ne ($qgWas -match ', watched\b')) { $n } } -Seconds 10 -PollMs 250
                $qgPlayed = @(Qg-Played $qgMark)
                Qg-Check 'list' "$qgWant marks the film alone, and its row says so" ([bool]$qgNow -and $qgPlayed.Count -eq 1) ("'{0}' -> '{1}'; {2} mark(s)" -f $qgWas, (Qg-Name (Find-MediaCard $fixture.movie.name)), $qgPlayed.Count)
                $qgStill = Find-MediaCard $fixture.movie.name
                Qg-Check 'list' 'and nothing else: Movies stays, in List view, the menu closed' ((Qg-OnLibrary) -and ($(try { $qgStill.Current.ClassName } catch { '' }) -match 'LibraryListRow') -and -not (G2-MenuOpen)) (G2-Focused)
                # the way back, and the view as it was (this run's own data folder)
                $qgNames = Qg-OpenMenu (Find-MediaCard $fixture.movie.name)
                $qgBackItem = Qg-MenuItem $(if ($qgWant -eq 'Mark as watched') { 'Mark as unwatched' } else { 'Mark as watched' })
                if ($qgBackItem) { [void](Invoke-Element $qgBackItem) }
                Start-Sleep -Milliseconds 800
            }
        }
    }
    'reach' {
        $qgSize = G2-Size '1920x1080'
        Qg-Library
        $qgCard = Find-MediaCard $fixture.movie.name
        [void][OffscreenUi]::SetFocus($qgCard)
        Start-Sleep -Milliseconds 500
        $qgSeen = New-Object System.Collections.Generic.List[string]
        function Qg-Press([int]$Vk, [string]$Label) { Key $Vk; Start-Sleep -Milliseconds 400; $f = Qg-Focus; $qgSeen.Add("$Label -> $(Qg-Desc $f)"); $f }
        function Qg-IsSection($f) { $f.id -like 'Preset-*' }
        $qgUps = 0; $qgF = $null
        for ($i = 1; $i -le 4; $i++) { $qgF = Qg-Press $qgVk.PadUp 'Up'; $qgUps = $i; if (Qg-IsSection $qgF) { break } }
        Qg-Check 'reach' ("the D-pad's Up from the grid reaches a section in at most 4 presses ({0})" -f $qgSize) (Qg-IsSection $qgF) ("{0} press(es): {1}" -f $qgUps, ($qgSeen -join ' | '))
        if (Qg-IsSection $qgF) {
            $qgF = Qg-Press $qgVk.PadUp 'Up'
            Qg-Check 'reach' 'one more Up is Sort' ($qgF.id -eq 'SortButton') (Qg-Desc $qgF)
            $qgGot = @{}
            for ($i = 1; $i -le 4 -and -not ($qgGot.FilterButton -and $qgGot.ViewButton); $i++) { $qgF = Qg-Press $qgVk.PadRight 'Right'; $qgGot[$qgF.id] = $i }
            Qg-Check 'reach' 'then Right along the toolbar reaches Filter and View' ($qgGot.FilterButton -and $qgGot.ViewButton) ($qgSeen -join ' | ')
            if ($qgTheme -eq 'Editorial') {
                # Right past the last section to the genres, and Up from a genre to Sort
                $qgFirst = Find-Ui -Id 'Preset-All'
                if (-not $qgFirst) { $qgFirst = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsKeyboardFocusableProperty, $true))) | Where-Object { try { $_.Cached.AutomationId -like 'Preset-*' } catch { $false } })[0] }
                [void][OffscreenUi]::SetFocus($qgFirst); Start-Sleep -Milliseconds 400
                $qgGenre = $null
                for ($i = 1; $i -le 30; $i++) { $qgF = Qg-Press $qgVk.PadRight 'Right'; if (-not (Qg-IsSection $qgF) -and $qgF.type -in @('TabItem', 'Button', 'RadioButton', 'ListItem') -and $qgF.id -notin @('SortButton', 'FilterButton', 'ViewButton', 'DirectionButton')) { $qgGenre = $qgF; break } }
                $qgGenres = @($fixture.movie.genres)
                Qg-Check 'reach' 'Editorial: Right past the last section goes on to the genres' ([bool]$qgGenre -and $qgGenre.name -notmatch '^More filters') ("{0}" -f ($qgSeen | Select-Object -Last 4) -join ' | ')
                if ($qgGenre) {
                    $qgF = Qg-Press $qgVk.PadUp 'Up'
                    Qg-Check 'reach' 'Editorial: Up from a genre is Sort' ($qgF.id -eq 'SortButton') (Qg-Desc $qgF)
                    $qgF = Qg-Press $qgVk.PadLeft 'Left'
                }
            }
            Shot "qol-reach-$qgTheme"
            Qg-Check 'reach' 'Movies stays (the walk opened nothing)' ((Qg-OnLibrary) -and -not (G2-MenuOpen)) (G2-Focused)
        }
    }
    'far' {
        # Movies: the last cards
        Qg-Library
        $qgCard = Find-MediaCard $fixture.movie.name
        [void][OffscreenUi]::SetFocus($qgCard); Start-Sleep -Milliseconds 500
        Key $qgVk.End; Start-Sleep -Milliseconds 1500
        Key $qgVk.Left; Start-Sleep -Milliseconds 500; Key $qgVk.Left; Start-Sleep -Milliseconds 800
        $qgLeft = Qg-Focus
        Say "${qgId}: left Movies at $(Qg-Desc $qgLeft)"
        Key $qgVk.Enter
        $qgGone = Wait-Until { $f = Qg-Focus; if ($f.name -ne $qgLeft.name -and -not (Find-Ui -Id 'SortButton')) { $true } } -Seconds 15 -PollMs 200
        # Editorial: Enter opens the poster's details in place; Full details opens the page
        $qgFull = Find-Ui -Name 'Full details' -Type 'Button' -Contains
        if (-not $qgGone -and $qgFull) { [void](Invoke-Element $qgFull); $qgGone = Wait-Until { if (-not (Find-Ui -Id 'SortButton')) { $true } } -Seconds 15 -PollMs 200 }
        Start-Sleep -Milliseconds 1200
        $qgAt = Get-Date
        Key $qgVk.BackKey
        $qgBack = Wait-Until { $f = Qg-Focus; if ($f.name -eq $qgLeft.name -and $f.el -and (G2-OnScreen $f.el)) { $f } } -Seconds 3 -PollMs 100
        $qgMs = [int]((Get-Date) - $qgAt).TotalMilliseconds
        Shot "qol-far-library-$qgTheme"
        Qg-Check 'library' 'Back from a card at the end of Movies: the same card has the keyboard, on screen, within 3 s' ([bool]$qgGone -and [bool]$qgBack) ("left '{0}'; after Back: {1} ({2} ms)" -f $qgLeft.name, (Qg-Desc (Qg-Focus)), $qgMs)
        # Home: a card of its lowest row
        Open-Nav 'Home'
        Start-Sleep -Milliseconds 3000
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 100)
        Start-Sleep -Milliseconds 1500
        $qgCards = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
                Where-Object { try { -not $_.Cached.IsOffscreen -and $_.Cached.Name -match ', ' } catch { $false } } | Sort-Object { $_.Cached.BoundingRectangle.Y } -Descending)
        if (-not $qgCards.Count) { Qg-Check 'home' 'Home has a card in its lowest row' $false ''; break }
        [void][OffscreenUi]::SetFocus($qgCards[0]); Start-Sleep -Milliseconds 800
        $qgLeft = Qg-Focus
        $qgHelp = try { [string]$qgLeft.el.Current.HelpText } catch { '' }
        if ($qgHelp -match '^(Resume|Play) ') { Say "${qgId}: '$($qgLeft.name)' plays on a press: its page by its menu"; [void](Open-EntryPage $qgLeft.el) } else { Key $qgVk.Enter }
        $qgGone = Wait-Until { $f = Qg-Focus; if ($f.name -ne $qgLeft.name) { $true } } -Seconds 15 -PollMs 200
        $qgFull = Find-Ui -Name 'Full details' -Type 'Button' -Contains
        if ($qgFull) { [void](Invoke-Element $qgFull) }
        Start-Sleep -Milliseconds 1500
        $qgAt = Get-Date
        Key $qgVk.BackKey
        $qgBack = Wait-Until { $f = Qg-Focus; if ($f.name -eq $qgLeft.name -and $f.el -and (G2-OnScreen $f.el)) { $f } } -Seconds 3 -PollMs 100
        $qgMs = [int]((Get-Date) - $qgAt).TotalMilliseconds
        Shot "qol-far-home-$qgTheme"
        Qg-Check 'home' 'Back from a card of Home''s lowest row: the same card has the keyboard, on screen, within 3 s' ([bool]$qgGone -and [bool]$qgBack) ("left '{0}'; after Back: {1} ({2} ms)" -f $qgLeft.name, (Qg-Desc (Qg-Focus)), $qgMs)
    }
    'search' {
        # the list's rows, each once: UI Automation can reach a windowed popup's rows by two ways (the same element: one runtime id)
        function Qg-RowNames {
            $seen = @{}
            @(SrRows | Where-Object { try { -not $_.Current.IsOffscreen } catch { $false } } | Where-Object {
                $k = try { [string]::Join('.', $_.GetRuntimeId()) } catch { [guid]::NewGuid().ToString() }
                if ($seen.ContainsKey($k)) { $false } else { $seen[$k] = $true; $true } } | ForEach-Object { try { $_.Current.Name } catch { '' } })
        }
        function Qg-ResultsFor([string]$Q) { [bool](Find-Ui -Name "Results for" -Type 'Text' -Contains) -and (SrText) -eq $Q }
        # back where the search began (Home): no results page (Silo's Home has no Continue watching to look for)
        function Qg-OffResults { -not (Find-Ui -Name 'Results for' -Type 'Text' -Contains) -and [bool](SrBox) }
        SrSearch 'sunny'
        Qg-Check 'search' 'a search run opens its results' (Qg-ResultsFor 'sunny') "box '$(SrText)'"
        Key $qgVk.BackKey
        [void](Wait-Until { Qg-OffResults } -Seconds 15 -PollMs 200)
        Start-Sleep -Milliseconds 800
        $qgBox = SrBox
        [void][OffscreenUi]::SetFocus($qgBox); Start-Sleep -Milliseconds 500
        $qgNoList = @(Qg-RowNames).Count
        Key 0x28; Start-Sleep -Milliseconds 900   # Down
        $qgRows = @(Qg-RowNames)
        Say ("{0}: the list's rows by UI Automation, every way: {1}" -f $qgId, (@(SrRows | ForEach-Object { try { "$($_.Current.Name) [$([string]::Join('.', $_.GetRuntimeId()))]" } catch { '?' } }) -join ' | '))
        SrShot "qol-search-recent-$qgTheme"
        Qg-Check 'search' 'the box given the keyboard opens no list by itself; Down in it lists the recent search, then Clear recent searches' `
            ($qgNoList -eq 0 -and $qgRows.Count -eq 2 -and $qgRows[0] -eq 'Recent search: sunny' -and $qgRows[1] -eq 'Clear recent searches') ("before Down {0} row(s); after: {1}" -f $qgNoList, ($qgRows -join ' | '))
        Key 0x28; Start-Sleep -Milliseconds 400; Key $qgVk.Enter
        $qgAgain = Wait-Until { if (Qg-ResultsFor 'sunny') { $true } } -Seconds 15 -PollMs 200
        Qg-Check 'search' 'Down and Enter on the recent search opens its results again' ([bool]$qgAgain) "box '$(SrText)'; $(G2-Focused)"
        Key $qgVk.BackKey
        [void](Wait-Until { Qg-OffResults } -Seconds 15 -PollMs 200)
        Start-Sleep -Milliseconds 800
        # the review of the qol stream (Minor 3): "sunn" typed and emptied (Ctrl+A, Delete) before its answer came (the fake holds it
        # 3 s), Down in the empty box: the recent searches, and the late answer never replaces them
        [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @('\?.*=sunn(&|$)', 3000)) })
        SrType 'sunn'
        Start-Sleep -Milliseconds 400   # past the pause: asked, its answer held
        CK-Key 'Ctrl+A'; Start-Sleep -Milliseconds 200; Key 0x2E; Start-Sleep -Milliseconds 400
        if (SrText) { $kw = [OffscreenUi]::KeyWindow($script:hwnd, $script:ui.Id); [void][OffscreenUi]::PostMessage($kw, 0x0102, [IntPtr]8, [IntPtr]1); Start-Sleep -Milliseconds 400 }
        Key 0x28; Start-Sleep -Milliseconds 700   # Down
        $qgEarly = @(Qg-RowNames)
        Start-Sleep -Milliseconds 3500   # its answer has come
        $qgLate = @(Qg-RowNames)
        $qgLateText = SrText
        [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
        SrShot "qol-search-late-$qgTheme"
        Qg-Check 'search' 'words emptied from the box before their answer came: Down lists the recent searches, and the late answer never replaces them' `
            ($qgLateText -eq '' -and $qgEarly.Count -eq 2 -and $qgEarly[0] -eq 'Recent search: sunny' -and ($qgLate -join '|') -eq ($qgEarly -join '|')) ("box '{0}'; at Down: {1}; 3.5 s on: {2}" -f $qgLateText, ($qgEarly -join ' | '), ($qgLate -join ' | '))
        Key $qgVk.Esc; Start-Sleep -Milliseconds 600
        [void][OffscreenUi]::SetFocus((SrBox)); Start-Sleep -Milliseconds 500
        Key 0x28; Start-Sleep -Milliseconds 900
        Key 0x26; Start-Sleep -Milliseconds 400   # Up from the text: the list's last row, Clear
        $qgOn = SrText
        Key $qgVk.Enter; Start-Sleep -Milliseconds 900
        $qgLeft = @(Qg-RowNames)
        $qgInBox = (Qg-Focus).type -eq 'Edit'
        Qg-Check 'search' 'Clear recent searches empties them: the list shuts, the box stays empty with the keyboard, Home stays' `
            ($qgOn -eq '' -and $qgLeft.Count -eq 0 -and (SrText) -eq '' -and $qgInBox -and (Qg-OffResults)) ("box while on Clear '{0}'; rows after: {1}; focus {2}" -f $qgOn, ($qgLeft -join ' | '), (Qg-Desc (Qg-Focus)))
        Key 0x28; Start-Sleep -Milliseconds 900
        Qg-Check 'search' 'and Down then opens nothing' (@(Qg-RowNames).Count -eq 0) ((Qg-RowNames) -join ' | ')
        if ($qgSilo) { [void](Test-SiloZeroCompat $qgId) }
    }
    'settings' {
        function Qg-Find { Find-Ui -Name 'Find a setting' -Type 'Edit' }
        function Qg-Shown([string]$Name, [string]$Type) { $e = Find-Ui -Name $Name -Type $Type; [bool]($e -and (G2-OnScreen $e)) }
        function Qg-FindText { $b = Qg-Find; if ($b) { try { ($b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).Current.Value } catch { $null } } }
        function Qg-TypeInto($Box, [string]$Text) {
            [void][OffscreenUi]::SetFocus($Box); Start-Sleep -Milliseconds 400
            $kw = [OffscreenUi]::KeyWindow($script:hwnd, $script:ui.Id)
            foreach ($ch in $Text.ToCharArray()) { [void][SgSearch.W]::PostMessage($kw, 0x0102, [IntPtr][int]$ch, [IntPtr]1); Start-Sleep -Milliseconds 80 }
            Start-Sleep -Milliseconds 900
        }
        CK-Key 'Ctrl+,'
        $qgBox = Wait-Until { Qg-Find } -Seconds 15 -PollMs 200
        Qg-Check 'settings' 'Settings has Find a setting' ([bool]$qgBox) ''
        if (-not $qgBox) { break }
        $qgGlass = Qg-Shown 'Glass' 'ComboBox'
        Qg-TypeInto $qgBox 'countdown'
        $qgCount = Qg-Shown 'Next episode countdown' ''
        $qgGlassNow = Qg-Shown 'Glass' 'ComboBox'
        Shot "qol-settings-find-$qgTheme"
        Qg-Check 'settings' '"countdown" leaves the Next episode countdown and hides the rest (Glass)' ($qgGlass -and $qgCount -and -not $qgGlassNow) "Glass before $qgGlass, after $qgGlassNow; countdown $qgCount"
        Qg-TypeInto $qgBox ' zzqx'
        $qgNone = Find-Ui -Name 'No settings match' -Type 'Text' -Contains
        Qg-Check 'settings' 'words nothing has say so: No settings match' ([bool]$qgNone -and -not (Qg-Shown 'Next episode countdown' '')) "$(if ($qgNone) { $qgNone.Current.Name })"
        Key $qgVk.Esc; Start-Sleep -Milliseconds 900
        Qg-Check 'settings' 'Esc empties the box and every setting shows again' ((Qg-FindText) -eq '' -and (Qg-Shown 'Glass' 'ComboBox') -and -not (Find-Ui -Name 'No settings match' -Type 'Text' -Contains) -and [bool](Qg-Find)) "box '$(Qg-FindText)'; $(G2-Focused)"

        # the 1.13 integration: Find a setting reaches what the other 1.13 streams put in Settings: the accent's Accent color (Appearance)
        # and the habits' In the player (far down Playback: there at all is shown, as a hidden one leaves the tree); the rest goes
        foreach ($qgPair in @(@('accent', 'Accent color'), @('double-click', 'Double-click the video for full screen'))) {
            Qg-TypeInto (Qg-Find) $qgPair[0]
            $qgFound = [bool](Find-Ui -Name $qgPair[1] -OffscreenToo)
            $qgRest = [bool](Find-Ui -Name 'Next episode countdown' -OffscreenToo) -or (Qg-Shown 'Glass' 'ComboBox')
            Shot "qol-settings-$($qgPair[0])-$qgTheme"
            Qg-Check 'settings' ('"{0}" finds {1} and hides the rest (the 1.13 integration)' -f $qgPair[0], $qgPair[1]) ($qgFound -and -not $qgRest) "found $qgFound; the countdown or Glass still there $qgRest"
            [void][OffscreenUi]::SetFocus((Qg-Find)); Start-Sleep -Milliseconds 300
            Key $qgVk.Esc; Start-Sleep -Milliseconds 900
        }
        Qg-TypeInto (Qg-Find) 'glass'
        Key $qgVk.BackKey; Start-Sleep -Milliseconds 1500
        CK-Key 'Ctrl+,'
        [void](Wait-Until { Qg-Find } -Seconds 15 -PollMs 200)
        Start-Sleep -Milliseconds 800
        # the countdown sits far down the page (scrolled out, so IsOffscreen): there at all is shown (a hidden one leaves the tree)
        Qg-Check 'settings' 'left with words in it and opened again: the box is empty, every setting shown' ((Qg-FindText) -eq '' -and (Qg-Shown 'Glass' 'ComboBox') -and [bool](Find-Ui -Name 'Next episode countdown' -OffscreenToo)) "box '$(Qg-FindText)'"

        # the review of the qol stream (Minor 2): the find never fights what the page shows or hides itself. "player" typed (the mpv-only
        # "Learn skips from my seeks" hidden by the find), Windows Media Player picked, the box emptied: the mpv-only cards stay hidden
        function Qg-There([string]$Name) { [bool](Find-Ui -Name $Name -OffscreenToo) }
        function Qg-PickPlayer([string]$Player) {
            $box = Find-Ui -Name 'Player' -Type 'ComboBox' -OffscreenToo
            if (-not $box) { return $false }
            try { ($box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand() } catch { }
            $item = Wait-Until { Find-Ui -Name $Player -Type 'ListItem' } -Seconds 5 -PollMs 200
            if ($item) { try { ($item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $item) } }
            Start-Sleep -Milliseconds 400
            try { ($box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Collapse() } catch { }
            Start-Sleep -Milliseconds 600
            $picked = try { @(($box.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)).Current.GetSelection() | ForEach-Object { $_.Current.Name }) } catch { @() }
            return ($picked -contains $Player)
        }
        $qgLearn = 'Learn skips from my seeks'
        $qgMpvBefore = Qg-There $qgLearn
        Qg-TypeInto (Qg-Find) 'player'
        $qgLearnFound = Qg-There $qgLearn
        $qgWmp = Qg-PickPlayer 'Windows Media Player'
        [void][OffscreenUi]::SetFocus((Qg-Find)); Start-Sleep -Milliseconds 400
        Key $qgVk.Esc; Start-Sleep -Milliseconds 900
        $qgLearnAfter = Qg-There $qgLearn
        $qgGlassAfter = Qg-Shown 'Glass' 'ComboBox'
        Shot "qol-settings-wmp-$qgTheme"
        Qg-Check 'settings' '"player" found, Windows Media Player picked, the box emptied: the mpv-only cards stay hidden, the rest shows' `
            ($qgMpvBefore -and -not $qgLearnFound -and $qgWmp -and (Qg-FindText) -eq '' -and -not $qgLearnAfter -and $qgGlassAfter) `
            ("'$qgLearn' with mpv $qgMpvBefore, found by 'player' $qgLearnFound, Windows Media Player picked $qgWmp, after Esc $qgLearnAfter; Glass $qgGlassAfter; box '$(Qg-FindText)'")
        $qgMpv = Qg-PickPlayer 'mpv'
        Qg-Check 'settings' 'mpv picked again: its cards are back' ($qgMpv -and (Qg-There $qgLearn)) "mpv picked $qgMpv; '$qgLearn' $(Qg-There $qgLearn)"

        # and a panel the page shows late (the playback preferences, once loaded: the fake holds the languages 8 s) is narrowed as it
        # comes: "countdown" typed while it loads finds nothing yet, then the countdown once it's in; "No settings match" goes, the
        # languages stay hidden
        Key $qgVk.BackKey; Start-Sleep -Milliseconds 1500
        [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @('^/Localization/Cultures', 8000)) })
        CK-Key 'Ctrl+,'
        $qgBox = Wait-Until { Qg-Find } -Seconds 15 -PollMs 200
        $qgLateAt = Get-Date
        if ($qgBox) { Qg-TypeInto $qgBox 'countdown' }
        $qgEarlyNone = [bool](Find-Ui -Name 'No settings match' -Type 'Text' -Contains)
        $qgEarlyCount = Qg-There 'Next episode countdown'
        $qgIn = Wait-Until { if (Qg-There 'Next episode countdown') { $true } } -Seconds 15 -PollMs 200
        Start-Sleep -Milliseconds 800
        $qgLateMs = [int]((Get-Date) - $qgLateAt).TotalMilliseconds
        [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
        $qgLangs = Qg-There 'Preferred audio language'
        $qgNoneAfter = [bool](Find-Ui -Name 'No settings match' -Type 'Text' -Contains)
        Shot "qol-settings-late-$qgTheme"
        Qg-Check 'settings' '"countdown" typed while the playback preferences load: once in, the countdown shows, "No settings match" goes, the languages stay hidden' `
            (-not $qgEarlyCount -and $qgEarlyNone -and [bool]$qgIn -and -not $qgLangs -and -not $qgNoneAfter -and -not (Qg-Shown 'Glass' 'ComboBox')) `
            ("while loading: countdown $qgEarlyCount, No settings match $qgEarlyNone; after {0} ms: countdown {1}, Preferred audio language {2}, No settings match {3}" -f $qgLateMs, [bool]$qgIn, $qgLangs, $qgNoneAfter)
        Key $qgVk.Esc; Start-Sleep -Milliseconds 600
    }
    'hints' {
        function Qg-Hints { $e = Find-Ui -Id 'PadHints'; if ($e -and (G2-OnScreen $e)) { $e.Current.Name } else { $null } }
        Start-Sleep -Milliseconds 1500
        $qgBefore = Qg-Hints
        Key $qgVk.PadDown; Start-Sleep -Milliseconds 700
        $qgOn = Qg-Hints
        Shot "qol-hints-$qgTheme"
        Qg-Check 'hints' 'a gamepad''s D-pad on Home shows the footer''s hints, on screen (none before)' (-not $qgBefore -and $qgOn -match '^A  Select' -and $qgOn -match 'Y  Search' -and $qgOn -match 'Menu  More options') "before '$qgBefore'; after '$qgOn'"
        Key 0x28; Start-Sleep -Milliseconds 700   # the keyboard's Down
        Qg-Check 'hints' 'a keyboard key hides them' (-not (Qg-Hints)) "'$(Qg-Hints)'"
        Key $qgVk.PadUp; Start-Sleep -Milliseconds 700
        Qg-Check 'hints' 'the gamepad again shows them' ([bool](Qg-Hints)) "'$(Qg-Hints)'"
        if ($qgTheme -eq 'Classic') {
            # a notice is 640 wide at most, centred, 32 above the bottom: in 1280 wide it reaches the hints' corner
            $qgSize = G2-Size '1280x800'
            [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
            Start-Sleep -Milliseconds 600
            $qgCw = Find-Ui -Name 'Continue watching' -Type 'List'
            $qgCard = if ($qgCw) { $qgCw.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) }
            $qgUndo = $null
            if ($qgCard) {
                [void][OffscreenUi]::SetFocus($qgCard); Start-Sleep -Milliseconds 500
                Key $qgVk.Apps
                $qgRemove = Wait-Ui -Name 'Remove from Continue watching' -Type 'MenuItem' -Seconds 4
                if ($qgRemove) { [void](Invoke-Element $qgRemove) } else { Key $qgVk.Esc }
                $qgUndo = Wait-Ui -Name 'Undo' -Type 'Button' -Seconds 5
            }
            Qg-Check 'hints' "Home's notice with Undo is up (Continue watching's first card removed; $qgSize)" ([bool]$qgUndo) "row $([bool]$qgCw), card $([bool]$qgCard)"
            if ($qgUndo) {
                Key $qgVk.PadUp; Start-Sleep -Milliseconds 900
                $qgText = Qg-Hints
                $qgH = Find-Ui -Id 'PadHints'
                $qgHr = try { $qgH.Current.BoundingRectangle } catch { $null }
                $qgUr = try { (Find-Ui -Name 'Undo' -Type 'Button').Current.BoundingRectangle } catch { $null }
                $qgAbove = $qgHr -and $qgUr -and -not $qgHr.IsEmpty -and ($qgHr.Bottom -le $qgUr.Top)
                Shot "qol-hints-notice-$qgTheme"
                Qg-Check 'hints' 'with the notice up they add X Undo, drawn above the notice, clear of its Undo' ($qgText -match 'X  Undo$' -and $qgAbove) `
                    ("'{0}'; hints {1}; Undo {2}" -f $qgText, (G2-Rect $qgH), (G2-Rect (Find-Ui -Name 'Undo' -Type 'Button')))
                Key 0xC5; Start-Sleep -Milliseconds 1200   # the gamepad's X: Undo
                $qgText = Qg-Hints
                $qgHr2 = try { (Find-Ui -Id 'PadHints').Current.BoundingRectangle } catch { $null }
                Qg-Check 'hints' 'X undoes it: the notice goes, and the hints drop the X and go back down' (-not (Find-Ui -Name 'Undo' -Type 'Button') -and $qgText -and $qgText -notmatch 'X  Undo' -and $qgHr2 -and $qgHr -and $qgHr2.Top -gt $qgHr.Top) `
                    ("'{0}'; hints {1}" -f $qgText, (G2-Rect (Find-Ui -Id 'PadHints')))
            }
            [void](G2-Size '1920x1080')
        }
        Qg-Library
        Open-Card $fixture.movie.name
        [void](Wait-ItemPage $fixture.movie.name)
        Start-Sleep -Milliseconds 1200
        Key $qgVk.PadDown; Start-Sleep -Milliseconds 700
        $qgPage = Qg-Hints
        Qg-Check 'hints' 'on a film''s page (a page to go back to) B Back is among them' ($qgPage -match 'B  Back') "'$qgPage'"
    }
    default { Qg-Check 'setup' 'GATE_QOL names a case (menus, reach, far, search, settings or hints)' $false "'$qgCase'" }
}
