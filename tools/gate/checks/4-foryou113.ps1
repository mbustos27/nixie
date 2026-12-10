# The basics gate (Nixie 1.13, foryou: D2, a For you view in Movies and Shows), asserted on what the user sees: the entry on the
# library's strip right after All, its rows in the grid's place (the grid, its A to Z and its toolbar gone), where the keyboard goes,
# a genre tile's page and the way back, R, leaving and coming back, a second click back to the grid, and Shows' own choice.
#   strip     Movies opened from the top bar: For you on screen, right after All on its row (Cinematic: its sections)
#   rows      For you clicked (UI Automation's Invoke: a click's way, so a release package runs it too): the Genres tiles and New in Movies drawn, on screen, not overlapping; no grid, no A to Z,
#             no Sort; For you alone lit; Nixie's rows (Because you watched, the categories, Franchises) named as they come
#   keys      the keyboard on For you's entry: Down reaches For you's first row, on screen; Right moves along it; Up comes back
#             above the rows; Enter on a Genres tile: its page, the keyboard on its first title, Right the next; the Back key: the
#             rows again, the keyboard on that tile (1.14)
#   pad       the same with a gamepad: D-pad Down, Right and Up; A on a tile; B back (1.14)
#   genre     a genre tile invoked: the genre's own page (its name the title, its titles in the grid, the top bar's Movies lit);
#             Back: For you's rows again, For you lit
#   refresh   R: For you's rows again, For you lit
#   kept      Home and back to Movies: For you's rows (kept for the library); Shows opens at All (its own choice), and offers For you
#   back      Enter on For you (the keyboard's way out): the grid as it was, All lit, the A to Z back; For you's rows gone
#   big       (its own entry, foryou-big) a genre tile at real scale: its page from the library index on this PC (1.14)
# Dot-sourced by drive.ps1 (Kind then). FY_PARTS chooses the parts (default: all of them, in that order; each after 'rows' needs it).
. (Join-Path $PSScriptRoot '..\gate-common.ps1')

$fyId = if ($env:GATE_ID) { $env:GATE_ID } else { 'foryou' }
$fyTheme = Get-GateTheme
$fyParts = @(("$(if ($env:FY_PARTS) { $env:FY_PARTS } else { 'strip,rows,keys,pad,genre,refresh,kept,back' })" -split ',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$fyA = [System.Windows.Automation.AutomationElement]
$fyCT = [System.Windows.Automation.ControlType]

function Fy-Rect($Element) {
    if (-not $Element) { return $null }
    try {
        $b = $Element.Current.BoundingRectangle
        if ($b.IsEmpty -or $Element.Current.IsOffscreen -or $b.Width -lt 4 -or $b.Height -lt 4) { return $null }
        $w = $fyA::FromHandle($script:hwnd).Current.BoundingRectangle
        if ($b.Bottom -le $w.Top + 1 -or $b.Top -ge $w.Bottom - 1 -or $b.Right -le $w.Left + 1 -or $b.Left -ge $w.Right - 1) { return $null }
        $b
    } catch { $null }
}
function Fy-RectText($R) { if ($R) { '{0:0},{1:0} {2:0}x{3:0}' -f $R.Left, $R.Top, $R.Width, $R.Height } else { 'not on screen' } }
# a strip entry: the presets strip's button (Preset-<id>), else Cinematic's section (a TabItem named "All titles, 320", "For you")
function Fy-Entry([string]$PresetId, [string]$TabName) {
    $e = Find-Ui -Id "Preset-$PresetId"
    if (-not $e) { $e = @(Find-Ui -Name $TabName -Type 'TabItem' -Contains) | Where-Object { $_ -and $_.Current.Name.StartsWith($TabName) } | Select-Object -First 1 }
    $e
}
function Fy-ForYou { Fy-Entry 'foryou' 'For you' }
function Fy-All { Fy-Entry 'all' 'All titles' }
function Fy-IsOn($Element) {
    if (-not $Element) { return $false }
    $p = $null
    try {
        if ($Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return $p.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On }
        if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { return $p.Current.IsSelected }
    } catch { }
    $false
}
function Fy-Row([string]$Name) { @(Find-Ui -Name $Name -Type 'List') | Where-Object { $_ -and $_.Current.Name -eq $Name } | Select-Object -First 1 }
function Fy-Rows { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($fyA::ControlTypeProperty, $fyCT::List)))) | Where-Object { try { $_.Current.Name } catch { $false } } }
function Fy-Tiles {
    $row = Fy-Row 'Genres'
    if (-not $row) { return @() }
    @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition($fyA::AutomationIdProperty, 'ForYouTile'))) | Where-Object { Fy-Rect $_ })
}
function Fy-Cards($Row) {
    if (-not $Row) { return @() }
    @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition($fyA::ControlTypeProperty, $fyCT::ListItem))) | Where-Object { Fy-Rect $_ })
}
function Fy-Focused {
    try {
        $cond = New-Object System.Windows.Automation.PropertyCondition($fyA::HasKeyboardFocusProperty, $true)
        $f = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond) | Where-Object { $_.Cached.ControlType -ne $fyCT::Window }) | Select-Object -First 1
        if (-not $f) { return [pscustomobject]@{ Name = '(nothing)'; Id = ''; Row = ''; Rect = $null } }
        $row = ''
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        for ($p = $walker.GetParent($f); $p; $p = $walker.GetParent($p)) { if ($p.Current.ControlType -eq $fyCT::List) { $row = $p.Current.Name; break } }
        [pscustomobject]@{ Name = $f.Current.Name; Id = $f.Current.AutomationId; Row = $row; Rect = (Fy-Rect $f) }
    } catch { [pscustomobject]@{ Name = '(error)'; Id = ''; Row = ''; Rect = $null } }
}
function Fy-Say([string]$Part, [string]$What) { Say "foryou113 [$fyTheme] ${Part}: $What" }
# For you's two first rows drawn (the Genres tiles and New in <library>)
function Fy-WaitRows([string]$Library, [double]$Seconds = 60) {
    Wait-Until { if ((Fy-Tiles).Count -ge 1 -and (Fy-Cards (Fy-Row "New in $Library")).Count -ge 1) { $true } } -Seconds $Seconds -PollMs 300
}
# what shows of the grid: its A to Z ("Jump to A"), its toolbar's Sort, its cards outside For you's rows
function Fy-GridShown {
    $bits = New-Object System.Collections.Generic.List[string]
    if (Fy-Rect (Find-Ui -Name 'Jump to A')) { $bits.Add('the A to Z') }
    $sort = @(Find-Ui -Name 'Sort' -Type 'Button' -Contains) | Where-Object { Fy-Rect $_ } | Select-Object -First 1
    if ($sort) { $bits.Add("'$($sort.Current.Name)'") }
    $bits
}
function Fy-OpenMovies {
    Open-Nav 'Movies'; $script:page = 'library:Movies'
    [void](Wait-Until { if (Fy-ForYou) { $true } } -Seconds 30 -PollMs 300)
}
# a genre page's title on screen: the genre's name (Editorial sets it in capitals)
function Fy-WaitTitle([string]$Genre, [double]$Seconds = 20) {
    Wait-Until {
        @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($fyA::ControlTypeProperty, $fyCT::Text))) |
            Where-Object { try { $_.Cached.Name -ieq $Genre } catch { $false } } | Where-Object { Fy-Rect $_ }) | Select-Object -First 1
    } -Seconds $Seconds -PollMs 300
}
# 1.14 (the review): from For you's strip entry (the keyboard on it), Down into the Genres tiles, then Press on that tile: the genre's page,
# the keyboard on its first title, on screen; Right the next title; Back: For you's rows again, the keyboard back on the tile it left
function Fy-GenrePage([string]$Part, [hashtable]$Vk, [string]$Way) {
    $fy = Fy-ForYou
    [void][OffscreenUi]::SetFocus($fy); Start-Sleep -Milliseconds 500
    Key $Vk.Down; Start-Sleep -Milliseconds 800
    $tile = Fy-Focused
    $genre = ($tile.Name -split ',')[0]
    Key $Vk.Press
    $title = Fy-WaitTitle $genre
    $card = Wait-Until { $f = Fy-Focused; if ($f.Rect -and $f.Row -and $f.Row -ne 'Genres' -and $f.Name -notlike 'For you*') { $f } } -Seconds 20 -PollMs 300
    if (-not $card) { $card = Fy-Focused }
    Key $Vk.Right; Start-Sleep -Milliseconds 800
    $next = Fy-Focused
    Shot "foryou-$Part-genre"
    Fy-Say $Part "on the '$($tile.Name)' tile ($($tile.Row)); pressed: title $(Fy-RectText (Fy-Rect $title)); the keyboard on '$($card.Name)' in '$($card.Row)' $(Fy-RectText $card.Rect); Right -> '$($next.Name)' $(Fy-RectText $next.Rect)"
    Check "$fyId [$fyTheme]: $Way on a Genres tile opens its page, the keyboard on its first title on screen, and Right moves to the next" `
        ($tile.Row -eq 'Genres' -and $genre -and $title -and $card.Rect -and $card.Row -and $card.Row -ne 'Genres' -and $next.Rect -and $next.Name -ne $card.Name -and $next.Row -eq $card.Row) `
        ("tile '$($tile.Name)' in '$($tile.Row)'; title $(Fy-RectText (Fy-Rect $title)); first '$($card.Name)' in '$($card.Row)' ($(Fy-RectText $card.Rect)); Right '$($next.Name)' in '$($next.Row)' ($(Fy-RectText $next.Rect))")
    Key $Vk.Back
    $again = [bool](Fy-WaitRows 'Movies' 20)
    $back = Wait-Until { $f = Fy-Focused; if ($f.Row -eq 'Genres' -and $f.Rect) { $f } } -Seconds 5 -PollMs 300
    if (-not $back) { $back = Fy-Focused }
    Shot "foryou-$Part-genre-back"
    Check "$fyId [$fyTheme]: $Way's Back from the genre's page: For you's rows again, For you lit, the keyboard back on the tile it left, on screen" `
        ($again -and (Fy-IsOn (Fy-ForYou)) -and $back.Row -eq 'Genres' -and $back.Name -eq $tile.Name -and $back.Rect) ("rows=$again, For you lit=$(Fy-IsOn (Fy-ForYou)); the keyboard on '$($back.Name)' in '$($back.Row)' ($(Fy-RectText $back.Rect))")
}

$st = Set-GateSize '1920x1080'
Fy-Say 'start' "window $(Format-GateSize $st); parts $($fyParts -join ',')"
Fy-OpenMovies

# ---- strip: For you right after All -----------------------------------------------------------------------------------------
if ('strip' -in $fyParts) {
    $all = Fy-All; $fy = Fy-ForYou
    $ra = Fy-Rect $all; $rf = Fy-Rect $fy
    $after = $ra -and $rf -and [Math]::Abs(($rf.Top + $rf.Height / 2) - ($ra.Top + $ra.Height / 2)) -lt [Math]::Max($ra.Height, 8) / 2 -and $rf.Left -ge $ra.Right - 1
    Shot 'foryou-strip'
    Check "$fyId [$fyTheme]: Movies' strip has For you, on screen, right after All on its row, All lit" ($after -and (Fy-IsOn $all) -and -not (Fy-IsOn $fy)) `
        ("All '$(if ($all) { $all.Current.Name })' at $(Fy-RectText $ra) lit=$(Fy-IsOn $all); For you '$(if ($fy) { $fy.Current.Name })' at $(Fy-RectText $rf) lit=$(Fy-IsOn $fy)")
}

# ---- rows: For you clicked -------------------------------------------------------------------------------------------------
$fyRowsUp = $false
if ('rows' -in $fyParts) {
    $fy = Fy-ForYou
    if ($fy) { Fy-Say 'rows' "For you ($(Invoke-Element $fy))" } else { Fy-Say 'rows' 'no For you entry to click' }
    $since = Get-Epoch
    $fyRowsUp = [bool](Fy-WaitRows 'Movies')
    $secs = [Math]::Round((Get-Epoch) - $since, 1)
    Start-Sleep -Seconds 2
    $tiles = @(Fy-Tiles)
    $new = Fy-Row 'New in Movies'
    $rg = Fy-Rect (Fy-Row 'Genres'); $rn = Fy-Rect $new
    $overlap = $rg -and $rn -and ([Math]::Min($rg.Bottom, $rn.Bottom) - [Math]::Max($rg.Top, $rn.Top)) -gt 2
    $named = @($tiles | Where-Object { $_.Current.Name -match '^[^,]+, [\d,]+ films?(, [\d,]+ unwatched)?$' })
    $grid = @(Fy-GridShown)
    $fy = Fy-ForYou; $all = Fy-All
    Shot 'foryou-rows'
    Check "$fyId [$fyTheme]: For you clicked: the Genres tiles (named 'Comedy, 12 films, 3 unwatched') and New in Movies' posters on screen, one row under the other" `
        ($fyRowsUp -and $tiles.Count -ge 3 -and $named.Count -eq $tiles.Count -and (Fy-Cards $new).Count -ge 3 -and -not $overlap -and $rg -and $rn -and $rn.Top -ge $rg.Bottom - 2) `
        ("in $secs s: $($tiles.Count) tiles ($(@($tiles | Select-Object -First 3 | ForEach-Object { "'$($_.Current.Name)'" }) -join ', ')), $($named.Count) named so; New in Movies $((Fy-Cards $new).Count) posters; Genres $(Fy-RectText $rg), New $(Fy-RectText $rn)")
    Check "$fyId [$fyTheme]: under For you the grid, its A to Z and its Sort are gone, and For you alone is lit" `
        ($grid.Count -eq 0 -and (Fy-IsOn $fy) -and -not (Fy-IsOn $all)) ("shown of the grid: $(if ($grid.Count) { $grid -join ', ' } else { 'nothing' }); For you lit=$(Fy-IsOn $fy), All lit=$(Fy-IsOn $all)")
    # Nixie's rows come after the quick ones: named for the log, and the page says nothing failed
    [void](Wait-Until { if (@(Fy-Rows | Where-Object { $_.Current.Name -like 'Because you watched*' -or $_.Current.Name -eq 'Franchises' }).Count) { $true } } -Seconds 45 -PollMs 500)
    $names = @(Fy-Rows | ForEach-Object { $_.Current.Name })
    Fy-Say 'rows' "rows: $($names -join ' | ')"
    Shot 'foryou-rows-nixie'
    $because = @($names | Where-Object { $_ -like 'Because you watched *' })
    Check "$fyId [$fyTheme]: Nixie's rows follow (Because you watched a title, Franchises), each named" `
        ($because.Count -ge 1 -and 'Franchises' -in $names) ("rows: $($names -join ' | ')")
}

# ---- keys: Down from the strip into the rows, Right along them -------------------------------------------------------------
if ('keys' -in $fyParts -and $fyRowsUp) {
    $fy = Fy-ForYou
    [void][OffscreenUi]::SetFocus($fy); Start-Sleep -Milliseconds 500
    $on = Fy-Focused
    Key 0x28; Start-Sleep -Milliseconds 800
    $down = Fy-Focused
    Key 0x27; Start-Sleep -Milliseconds 800
    $right = Fy-Focused
    Key 0x26; Start-Sleep -Milliseconds 800
    $up = Fy-Focused
    $top = Fy-Rect (Fy-Row 'Genres')
    $above = $up.Rect -and $top -and $up.Rect.Bottom -le $top.Top + 2 -and $up.Row -ne 'Genres'
    Fy-Say 'keys' "on '$($on.Name)'; Down -> '$($down.Name)' [$($down.Id)] in '$($down.Row)' $(Fy-RectText $down.Rect); Right -> '$($right.Name)' in '$($right.Row)' $(Fy-RectText $right.Rect); Up -> '$($up.Name)' [$($up.Id)] $(Fy-RectText $up.Rect)"
    Check "$fyId [$fyTheme]: the keyboard on For you: Down reaches For you's first row on screen, Right the next tile in it, and Up comes back above the rows" `
        ($on.Name -like 'For you*' -and $down.Row -eq 'Genres' -and $down.Rect -and $right.Row -eq 'Genres' -and $right.Rect -and $right.Name -ne $down.Name -and $above) `
        ("on '$($on.Name)'; Down: '$($down.Name)' in '$($down.Row)' ($(Fy-RectText $down.Rect)); Right: '$($right.Name)' in '$($right.Row)' ($(Fy-RectText $right.Rect)); Up: '$($up.Name)' ($(Fy-RectText $up.Rect))")
    # 1.14 (the review): Enter on a Genres tile: its page with the keyboard on its first title, Right the next; the Back key: the rows
    Fy-GenrePage 'keys' @{ Down = 0x28; Right = 0x27; Press = 0x0D; Back = 0xA6 } 'the keyboard'
}

# ---- pad: a gamepad's D-pad from the strip into the rows, A on a tile, the genre page, B back (1.14, the review) -----------------
if ('pad' -in $fyParts -and $fyRowsUp) {
    $fy = Fy-ForYou
    [void][OffscreenUi]::SetFocus($fy); Start-Sleep -Milliseconds 500
    $on = Fy-Focused
    Key 0xCC; Start-Sleep -Milliseconds 800
    $down = Fy-Focused
    Key 0xCE; Start-Sleep -Milliseconds 800
    $right = Fy-Focused
    Key 0xCB; Start-Sleep -Milliseconds 800
    $up = Fy-Focused
    $top = Fy-Rect (Fy-Row 'Genres')
    $above = $up.Rect -and $top -and $up.Rect.Bottom -le $top.Top + 2 -and $up.Row -ne 'Genres'
    Fy-Say 'pad' "on '$($on.Name)'; D-pad Down -> '$($down.Name)' in '$($down.Row)' $(Fy-RectText $down.Rect); Right -> '$($right.Name)' in '$($right.Row)'; Up -> '$($up.Name)' $(Fy-RectText $up.Rect)"
    Check "$fyId [$fyTheme]: a gamepad on For you: D-pad Down reaches For you's first row on screen, Right the next tile in it, and Up comes back above the rows" `
        ($on.Name -like 'For you*' -and $down.Row -eq 'Genres' -and $down.Rect -and $right.Row -eq 'Genres' -and $right.Rect -and $right.Name -ne $down.Name -and $above) `
        ("on '$($on.Name)'; Down: '$($down.Name)' in '$($down.Row)' ($(Fy-RectText $down.Rect)); Right: '$($right.Name)' in '$($right.Row)'; Up: '$($up.Name)' ($(Fy-RectText $up.Rect))")
    Fy-GenrePage 'pad' @{ Down = 0xCC; Right = 0xCE; Press = 0xC3; Back = 0xC4 } 'a gamepad'
}

# ---- genre: a tile's page, and Back --------------------------------------------------------------------------------------------
if ('genre' -in $fyParts -and $fyRowsUp) {
    $tile = @(Fy-Tiles) | Select-Object -First 1
    $genre = if ($tile) { ($tile.Current.Name -split ',')[0] } else { '' }
    if ($tile) { Fy-Say 'genre' "the '$genre' tile ($(Invoke-Element $tile))" }
    # the page's title: the genre's name (Editorial sets it in capitals)
    $title = Fy-WaitTitle $genre
    $cards = Wait-Until { $c = @(Fy-Rows | Where-Object { $_.Current.Name -notin 'Genres' } | ForEach-Object { Fy-Cards $_ }); if ($c.Count -ge 1) { $c } } -Seconds 30 -PollMs 400
    Start-Sleep -Seconds 1
    $movies = @(Find-Ui -Name 'Movies' -Type 'TabItem') | Select-Object -First 1
    $lit = Fy-IsOn $movies
    $stillRows = [bool](Fy-Row 'Genres')
    Shot 'foryou-genre'
    Check "$fyId [$fyTheme]: a genre tile opens that genre's page: its name the title, its titles shown, Movies lit in the top bar" `
        ($genre -and $title -and @($cards).Count -ge 1 -and $lit -and -not $stillRows) ("'$genre': title $(Fy-RectText (Fy-Rect $title)), $(@($cards).Count) titles drawn, Movies lit=$lit, For you's rows still shown=$stillRows")
    $back = @(Find-Ui -Name 'Back' -Type 'Button') | Select-Object -First 1
    if ($back) { Fy-Say 'genre' "Back ($(Invoke-Element $back))" } else { Key 0xA6 }
    $again = [bool](Fy-WaitRows 'Movies' 20)
    Shot 'foryou-genre-back'
    Check "$fyId [$fyTheme]: Back from the genre's page: For you's rows again, For you lit" ($again -and (Fy-IsOn (Fy-ForYou))) ("rows=$again, For you lit=$(Fy-IsOn (Fy-ForYou))")
}

# ---- refresh: R ------------------------------------------------------------------------------------------------------------------
if ('refresh' -in $fyParts -and $fyRowsUp) {
    $t = @(Fy-Tiles) | Select-Object -First 1
    if ($t) { [void][OffscreenUi]::SetFocus($t); Start-Sleep -Milliseconds 400 }
    Key 0x52; Start-Sleep -Seconds 3
    $again = [bool](Fy-WaitRows 'Movies' 30)
    $grid = @(Fy-GridShown)
    Shot 'foryou-refresh'
    Check "$fyId [$fyTheme]: R: For you's rows again, For you lit, no grid" ($again -and (Fy-IsOn (Fy-ForYou)) -and $grid.Count -eq 0) ("rows=$again, For you lit=$(Fy-IsOn (Fy-ForYou)), grid shown: $(if ($grid.Count) { $grid -join ', ' } else { 'nothing' })")
}

# ---- kept: Home and back; Shows' own choice ------------------------------------------------------------------------------------
if ('kept' -in $fyParts -and $fyRowsUp) {
    Open-Nav 'Home'; Start-Sleep -Seconds 2
    Fy-OpenMovies
    $again = [bool](Fy-WaitRows 'Movies' 30)
    Check "$fyId [$fyTheme]: Home, then Movies from the top bar: For you's rows (kept for Movies), For you lit" ($again -and (Fy-IsOn (Fy-ForYou))) ("rows=$again, For you lit=$(Fy-IsOn (Fy-ForYou))")
    Open-Nav 'Shows'; $script:page = 'library:Shows'
    [void](Wait-Until { if (Fy-ForYou) { $true } } -Seconds 30 -PollMs 300)
    Start-Sleep -Seconds 2
    $sAll = Fy-All; $sFy = Fy-ForYou
    $showsGrid = @(Fy-GridShown)
    Shot 'foryou-shows'
    Check "$fyId [$fyTheme]: Shows opens at All (Movies' For you is Movies' own), and offers For you" `
        ((Fy-IsOn $sAll) -and $sFy -and -not (Fy-IsOn $sFy) -and -not (Fy-Row 'Genres') -and $showsGrid.Count -ge 1) ("All lit=$(Fy-IsOn $sAll), For you $(if ($sFy) { 'offered' } else { 'missing' }) lit=$(Fy-IsOn $sFy), grid shown: $($showsGrid -join ', ')")
    Fy-OpenMovies
    [void](Fy-WaitRows 'Movies' 30)
}

# ---- back: Enter on For you: the grid as it was ---------------------------------------------------------------------------------
if ('back' -in $fyParts -and $fyRowsUp) {
    $fy = Fy-ForYou
    if ($fy) { [void][OffscreenUi]::SetFocus($fy); Start-Sleep -Milliseconds 400; Key 0x0D }
    $grid = Wait-Until { $g = @(Fy-GridShown); if ($g.Count -ge 2) { $g } } -Seconds 20 -PollMs 300
    Start-Sleep -Seconds 1
    $rowsGone = -not (Fy-Row 'Genres') -and -not (Fy-Row 'New in Movies')
    Shot 'foryou-back-to-all'
    Check "$fyId [$fyTheme]: Enter on For you: the grid with its A to Z and Sort, All lit, For you's rows gone" `
        (@($grid).Count -ge 2 -and (Fy-IsOn (Fy-All)) -and -not (Fy-IsOn (Fy-ForYou)) -and $rowsGone) ("grid shown: $(@($grid) -join ', '); All lit=$(Fy-IsOn (Fy-All)), For you lit=$(Fy-IsOn (Fy-ForYou)), rows gone=$rowsGone")
}

# ---- big: a genre tile at real scale (1.14, the review's Major 1) ----------------------------------------------------------------
# the Archive (FAKESERVER_BIG_LIBRARY=152800 films; FAKESERVER_BIG_SHOWS=37700 more titles in the index): For you's rows, then a genre
# tile. Its page is made from the library index on this PC: its first titles drawn within FY_BIG_FIRST_MS (5000) ms of the tile's
# Invoke (UI Automation's Invoke takes about 2.5 s to come back here even on an idle window: the time after it is said too), every
# title of the genre in within FY_BIG_ALL_S (10) s, and no page of the Archive read from the server for it. Before the fix (the merged
# a21d4de1 + qol, 12-09): first titles after 3.1 s (every genre of the fake's Archive is on its first page), every title after 156.6 s,
# 156 pages of the Archive read; after it: 3.3 s, 2.9 s (363 ms in the app), none. The index is read first (at most 600 s).
if ('big' -in $fyParts) {
    $fyLogs = Join-Path $DataDir 'Logs'
    function Fy-Lines([string]$Pattern) {
        @(Get-ChildItem $fyLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
                Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
            })
    }
    function Fy-At([string]$Line) {
        try { [DateTimeOffset]::ParseExact($Line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture) } catch { [DateTimeOffset]::MinValue }
    }
    function Fy-Since([string]$Pattern, [DateTimeOffset]$Since) { @(Fy-Lines $Pattern | Where-Object { (Fy-At $_) -ge $Since }) }
    function Fy-GridCards { @(Fy-Rows | Where-Object { $_.Current.Name -notin 'Genres' } | ForEach-Object { Fy-Cards $_ }) }
    $fyFirstMs = if ($env:FY_BIG_FIRST_MS) { [int]$env:FY_BIG_FIRST_MS } else { 5000 }
    $fyAllS = if ($env:FY_BIG_ALL_S) { [int]$env:FY_BIG_ALL_S } else { 10 }
    $fyBig = [int]("0$env:FAKESERVER_BIG_LIBRARY" -replace '\D', '')
    Check "$fyId [$fyTheme] big: the fake's Archive is at real scale (100,000 films or more)" ($fyBig -ge 100000) "'$env:FAKESERVER_BIG_LIBRARY'"
    $at = Get-Epoch
    $index = Wait-Until { @(Fy-Lines 'Library index: summaries pass (done|stopped)|Summaries: \d+ titles read') | Select-Object -Last 1 } -Seconds 600 -PollMs 2000
    Fy-Say 'big' "the library index read first: $(if ($index) { 'done' } else { 'not done' }) after $([int]((Get-Epoch) - $at)) s"
    $opened = [DateTimeOffset]::Now.AddSeconds(-2)
    Open-Library 'Archive'
    [void](Wait-Until { if (Fy-ForYou) { $true } } -Seconds 60 -PollMs 300)
    # the Archive's own pages all in first (its grid, behind For you), so a page read after the tile is the genre page's
    $own = Wait-Until { @(Fy-Since 'Library Archive: \d+ titles in \d+ requests' $opened) | Select-Object -Last 1 } -Seconds 300 -PollMs 1000
    Fy-Say 'big' "the Archive's own pages: $(if ($own) { $own.Substring([Math]::Min(31, $own.Length)) } else { 'not all in after 300 s' })"
    if (-not (Fy-IsOn (Fy-ForYou))) { Fy-Say 'big' "For you ($(Invoke-Element (Fy-ForYou)))" }
    [void](Wait-Until { if ((Fy-Tiles).Count -ge 1) { $true } } -Seconds 120 -PollMs 500)
    $tile = @(Fy-Tiles) | Where-Object { $_.Current.Name -like 'Western,*' } | Select-Object -First 1
    if (-not $tile) { $tile = @(Fy-Tiles) | Select-Object -First 1 }
    $name = if ($tile) { $tile.Current.Name } else { '' }
    $genre = ($name -split ',')[0]
    $since = [DateTimeOffset]::Now.AddMilliseconds(-50)
    $t0 = Get-Epoch
    if ($tile) { Fy-Say 'big' "the '$name' tile ($(Invoke-Element $tile))" }
    $invoked = Get-Epoch
    $first = Wait-Until { if ((Fy-GridCards).Count -ge 1) { Get-Epoch } } -Seconds 300 -PollMs 150
    $firstMs = Ms $t0 $first
    $done = Wait-Until { @(Fy-Since 'Library Archive: \d+ titles in \d+ requests|\[library\] .+ in Archive: [\d,]+ titles? from the library index' $since) | Select-Object -First 1 } -Seconds 600 -PollMs 500
    $allMs = if ($done) { [int]((Fy-At $done).ToUnixTimeMilliseconds() - $t0 * 1000) } else { $null }
    $pages = @(Fy-Since 'Library Archive: titles \d+ to \d+ in' $since).Count
    Shot 'foryou-big-genre'
    Fy-Say 'big' "'$genre': first titles drawn after $firstMs ms ($(Ms $invoked $first) ms after the Invoke came back); every title in after $allMs ms ($(if ($done) { $done.Substring([Math]::Min(31, $done.Length)) } else { 'not all in after 600 s' })); $pages page(s) of the Archive read from the server since the tile"
    Check "$fyId [$fyTheme] big: a genre tile on the 152,800-film Archive draws the genre's first titles within $fyFirstMs ms" ($null -ne $firstMs -and $firstMs -le $fyFirstMs) "'$genre' after $firstMs ms"
    Check "$fyId [$fyTheme] big: every title of the genre in within $fyAllS s, from the library index on this PC (no page of the Archive read from the server for it)" `
        ($null -ne $allMs -and $allMs -le $fyAllS * 1000 -and $pages -eq 0) ("after $allMs ms; $pages page(s) read: $(if ($done) { $done.Substring([Math]::Min(31, $done.Length)) })")
}
