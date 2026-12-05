# Nixie 1.12 (Silo extras, B6): the watchlist as the user sees it, against the fake server. Two runs of this one script:
#   Silo:     $env:NIXIE_FAKE_PROFILE='silo-native'
#             run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-112-watchlist.ps1
#   Jellyfin: (no NIXIE_FAKE_PROFILE) run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-112-watchlist.ps1
# Silo checks:
#   1. a film's menu offers "Add to watchlist" (not Remove); picked: one PUT, the notice says so, the card's name has the mark;
#   2. the notice's Undo is pressed at once (a check fails when it can't be): one DELETE, "Undone.", the mark goes;
#   3. added again; the library's "On your watchlist only" filter shows that film alone, and "Added to watchlist" sorts it first;
#   4. Home's row, named exactly "Your watchlist", holds the film in each of the four themes (Settings' tiles), with a shot each;
#   5. the row's card menu "Remove from watchlist": one DELETE, and the row goes;
#   6. Silo's own app puts it back (the harness's mark: a live frame): the row comes back without a reload; taken off there, it goes.
# Jellyfin checks: no row on Home, no watchlist entry in a film's menu, no filter, no sort, and nothing asked of any watchlist route.
# Dot-sourced by drive.ps1: every name here starts with wl / Wl. ASCII only.
function Wl-Settle([int]$Ms = 1200) { Start-Sleep -Milliseconds $Ms }
function Wl-Requests([string]$Route) {
    if (-not (Test-Path $requestLog)) { return @() }
    @(Get-Content -LiteralPath $requestLog -Encoding utf8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object { $_.route -eq $Route })
}
# the library-title writes the fake took, from its state (live: its request log reaches the disk later)
function Wl-Writes { [int](Invoke-Server '/__harness/silo-native').watchlist_writes.item }
function Wl-Wrote([int]$Want) { [bool](Wait-Until { if ((Wl-Writes) -ge $Want) { $true } } -Seconds 6 -PollMs 200) -and (Wl-Writes) -eq $Want }
# Home's row: its name exactly "Your watchlist" (case and all; UIA's name condition is exact), a list where the theme draws one
function Wl-Row {
    $r = Find-Ui -Name 'Your watchlist' -Type 'List' -OffscreenToo
    if (-not $r) { $r = Find-Ui -Name 'Your watchlist' -OffscreenToo }
    if ($r -and $r.Current.Name -ceq 'Your watchlist') { $r } else { $null }
}
# the row's cards (list items inside it); none when the row isn't there
function Wl-RowCards {
    $row = Wl-Row
    if (-not $row) { return @() }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) | ForEach-Object { try { $_.Current.Name } catch { '' } } | Where-Object { $_ })
}
function Wl-RowHasFilm { [bool](@(Wl-RowCards | Where-Object { $_ -like "$wlFilm*" -and $_ -like '*on your watchlist*' }).Count) }
# a card's menu (the menu key on the focused card); true when it opened (a favourite entry is in every title menu)
function Wl-OpenMenu($Card) {
    if (-not $Card) { return $false }
    [void][OffscreenUi]::SetFocus($Card); Wl-Settle 500
    Key 0x5D   # the menu key (Shift+F10 cannot be posted)
    [bool](Wait-Until { $m = Find-Ui -Name 'Add to favorites' -Type 'MenuItem'; if (-not $m) { $m = Find-Ui -Name 'Remove from favorites' -Type 'MenuItem' }; $m } -Seconds 5 -PollMs 150)
}
function Wl-CardName { $c = Find-MediaCard $wlFilm; if ($c) { $c.Current.Name } else { '' } }
# the film's card in a big library: the grid draws only what's near, so its letter is jumped to (sorted without "The", "A", "An")
function Wl-FindFilm {
    # the library is in once the film's card or the letter bar is there (a small one has no letter bar)
    [void](Wait-Until { $x = Find-MediaCard $wlFilm; if (-not $x) { $x = Find-Ui -Name 'Jump to a letter' -OffscreenToo }; $x } -Seconds 30 -PollMs 200)
    $c = Find-MediaCard $wlFilm
    if ($c) { return $c }
    $letter = ($wlFilm -replace '^(The|A|An) ', '').Substring(0, 1).ToUpperInvariant()
    $jump = Find-Ui -Name "Jump to $letter" -OffscreenToo
    if ($jump) { Say "jump to $letter ($(Invoke-Element $jump))"; Wl-Settle 1500 }
    Wait-Until { Find-MediaCard $wlFilm } -Seconds 10 -PollMs 200
}
function Wl-FilterBox {
    $open = Find-Ui -Name 'Filter (' -Type 'Button' -Contains
    if (-not $open) { $open = Find-Ui -Name 'Filter' -Type 'Button' -Contains }
    if (-not $open) { return $null }
    [void](Invoke-Element $open); Wl-Settle 900
    [void](Wait-Until { Find-Ui -Name 'Favorites only' -Type 'CheckBox' } -Seconds 4)
    Find-Ui -Name 'On your watchlist only' -Type 'CheckBox' -OffscreenToo
}
function Wl-SortItems {
    $sort = Find-Ui -Name ', Sort' -Type 'Button' -Contains
    if (-not $sort) { return @() }
    [void](Invoke-Element $sort); Wl-Settle 700
    [void](Wait-Until { Find-Ui -Name 'Date added' -Type 'MenuItem' } -Seconds 4)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond) | ForEach-Object { try { $_.Cached.Name } catch { '' } } | Where-Object { $_ })
}

$wlFilm = $fixture.movie.name
$wlSilo = $env:NIXIE_FAKE_PROFILE -eq 'silo-native'
Say "watchlist: $(if ($wlSilo) { 'a native Silo sign-in' } else { 'a Jellyfin sign-in' }), the film '$wlFilm'"

if (-not $wlSilo) {
    # ---- Jellyfin: none of it -------------------------------------------------------------------------------------------
    Open-Nav 'Home'; Wl-Settle 4000
    Check 'watchlist (Jellyfin): Home has no Your watchlist row' (-not (Find-Ui -Name 'Your watchlist' -OffscreenToo))
    Shot 'watchlist-jellyfin-home'
    Open-Library $fixture.movie.library
    $wlCard = Wl-FindFilm
    Check 'watchlist (Jellyfin): the film is in its library' ([bool]$wlCard) $wlFilm
    $wlOpened = Wl-OpenMenu $wlCard
    Check "watchlist (Jellyfin): the film's menu opens" $wlOpened
    Check "watchlist (Jellyfin): ... with no watchlist entry" ($wlOpened -and -not (Find-Ui -Name 'Add to watchlist' -Type 'MenuItem') -and -not (Find-Ui -Name 'Remove from watchlist' -Type 'MenuItem'))
    Key 0x1B; Wl-Settle 600
    $wlBox = Wl-FilterBox
    Check "watchlist (Jellyfin): the filter panel opens (Favorites only)" ([bool](Find-Ui -Name 'Favorites only' -Type 'CheckBox'))
    Check "watchlist (Jellyfin): ... with no 'On your watchlist only'" (-not $wlBox -or $wlBox.Current.IsOffscreen)
    Key 0x1B; Wl-Settle 600
    $wlSorts = Wl-SortItems
    Check "watchlist (Jellyfin): the sort menu has no 'Added to watchlist'" ($wlSorts -contains 'Date added' -and $wlSorts -notcontains 'Added to watchlist') ($wlSorts -join ' | ')
    Key 0x1B; Wl-Settle 600
    $wlAsked = @(Get-Content -LiteralPath $requestLog -Encoding utf8 | Where-Object { $_ -match 'watchlist' })
    Check 'watchlist (Jellyfin): nothing asked of a watchlist route' ($wlAsked.Count -eq 0) "$($wlAsked.Count)"
}
else {
    # ---- 1. the menu's Add to watchlist ---------------------------------------------------------------------------------
    Open-Library $fixture.movie.library
    $wlCard = Wl-FindFilm
    Check 'watchlist: the film is in its library' ([bool]$wlCard) $wlFilm
    Check "watchlist: the film's menu opens" (Wl-OpenMenu $wlCard)
    $wlAdd = Wait-Ui -Name 'Add to watchlist' -Type 'MenuItem' -Seconds 5
    Check 'watchlist: the menu offers Add to watchlist' ([bool]$wlAdd)
    Check 'watchlist: ... and not Remove (it is not on it)' (-not (Find-Ui -Name 'Remove from watchlist' -Type 'MenuItem'))
    $wlWrites = Wl-Writes
    if ($wlAdd) { Say "add ($(Invoke-Element $wlAdd))" } else { Key 0x1B }
    $wlSaid = Wait-Ui -Name "Added $wlFilm to your watchlist." -Contains -Seconds 5
    Check 'watchlist: the notice says it was added' ([bool]$wlSaid)
    Check 'watchlist: one write (the PUT)' (Wl-Wrote ($wlWrites + 1)) "$((Wl-Writes) - $wlWrites)"
    $wlName = Wait-Until { $n = Wl-CardName; if ($n -like '*on your watchlist*') { $n } } -Seconds 5 -PollMs 200
    Check "watchlist: the card's name has the mark" ([bool]$wlName) (Wl-CardName)
    Shot 'watchlist-library-marked'

    # ---- 2. Undo, pressed while the notice is up (it must be pressable) ------------------------------------------------
    $wlWrites = Wl-Writes
    $wlUndo = Find-Ui -Name 'Undo' -Type 'Button'
    Check 'watchlist: the notice offers Undo, and it can be pressed' ([bool]$wlUndo)
    if ($wlUndo) {
        Say "undo ($(Invoke-Element $wlUndo))"
        Check 'watchlist: Undo says Undone.' ([bool](Wait-Ui -Name 'Undone.' -Seconds 5))
        Check 'watchlist: Undo sends one write (the DELETE)' (Wl-Wrote ($wlWrites + 1)) "$((Wl-Writes) - $wlWrites)"
        Check "watchlist: ... and the card's mark goes" ([bool](Wait-Until { $n = Wl-CardName; if ($n -and $n -notlike '*on your watchlist*') { $true } } -Seconds 5 -PollMs 200)) (Wl-CardName)
    }

    # ---- 3. on again; the library's filter and sort --------------------------------------------------------------------
    $wlCard = Wl-FindFilm
    if (Wl-OpenMenu $wlCard) {
        $wlAdd = Wait-Ui -Name 'Add to watchlist' -Type 'MenuItem' -Seconds 5
        Check 'watchlist: after Undo, the menu offers Add again' ([bool]$wlAdd)
        if ($wlAdd) { [void](Invoke-Element $wlAdd); Wl-Settle 1500 } else { Key 0x1B }
    }
    Check 'watchlist: on again (the mark)' ([bool](Wait-Until { if ((Wl-CardName) -like '*on your watchlist*') { $true } } -Seconds 5 -PollMs 200))
    $wlBox = Wl-FilterBox
    Check "watchlist: the filter panel offers 'On your watchlist only'" ([bool]$wlBox)
    if ($wlBox) {
        [void](Invoke-Element $wlBox); Wl-Settle 1200
        Key 0x1B; Wl-Settle 800
        $wlShowing = Wait-Until { Find-Ui -Name 'Showing 1 of ' -Type 'Text' -Contains } -Seconds 6 -PollMs 200
        Check 'watchlist: the filter shows the one film on the watchlist' ($wlShowing -and (Find-MediaCard $wlFilm)) "$(if ($wlShowing) { $wlShowing.Current.Name } else { (Find-Ui -Name 'Showing ' -Type 'Text' -Contains).Current.Name })"
        Check 'watchlist: ... with its chip' ([bool](Find-Ui -Name 'On your watchlist' -Contains -Type 'Button'))
        Shot 'watchlist-library-filter'
        $wlBox = Wl-FilterBox
        if ($wlBox) { [void](Invoke-Element $wlBox); Wl-Settle 900 }
        Key 0x1B; Wl-Settle 900
        Check 'watchlist: the filter off, the whole library again' (-not (Find-Ui -Name 'Showing 1 of ' -Type 'Text' -Contains))
    }
    $wlSorts = Wl-SortItems
    $wlByAdded = Find-Ui -Name 'Added to watchlist' -Type 'MenuItem'
    Check "watchlist: the sort menu offers 'Added to watchlist'" ([bool]$wlByAdded) ($wlSorts -join ' | ')
    if ($wlByAdded) {
        [void](Invoke-Element $wlByAdded); Wl-Settle 1500
        # the film's place in the grid (its list item's position in its set), 1 = first
        $wlPlace = Wait-Until { $c = Find-MediaCard $wlFilm; if ($c) { $p = [int]$c.GetCurrentPropertyValue([System.Windows.Automation.AutomationElementIdentifiers]::PositionInSetProperty); if ($p -eq 1) { $p } } } -Seconds 6 -PollMs 200
        $wlSortName = (Find-Ui -Name ', Sort' -Type 'Button' -Contains).Current.Name
        Check 'watchlist: sorted by Added to watchlist, the film comes first' ($wlPlace -eq 1 -and $wlSortName -like '*Added to watchlist*') "place $wlPlace; '$wlSortName'"
        Shot 'watchlist-library-sort'
    }
    else { Key 0x1B }

    # ---- 4. Home's row in every theme -----------------------------------------------------------------------------------
    foreach ($wlTheme in @('Drive-in', 'Cinematic', 'Editorial', 'Classic')) {
        Open-Nav 'Settings'
        $wlTile = Wait-Until { Find-Ui -Name $wlTheme -Type 'ListItem' -Contains } -Seconds 15 -PollMs 200
        Check "watchlist ($wlTheme): Settings offers the theme" ([bool]$wlTile)
        if ($wlTile) { [void](Invoke-Element $wlTile); Wl-Settle 3000 }
        Open-Nav 'Home'; Wl-Settle 2500
        Check "watchlist ($wlTheme): Home's row is named exactly 'Your watchlist'" ([bool](Wait-Until { Wl-Row } -Seconds 20 -PollMs 300))
        Check "watchlist ($wlTheme): ... and holds the film, marked" ([bool](Wait-Until { if (Wl-RowHasFilm) { $true } } -Seconds 10 -PollMs 300)) ((Wl-RowCards) -join ' | ')
        Shot "watchlist-home-$(Safe-Name $wlTheme)"
    }

    # ---- 5. the row's card menu takes it off; the row goes ------------------------------------------------------------
    $wlWrites = Wl-Writes
    $wlRowCard = Find-Ui -Name "$wlFilm, " -Type 'ListItem' -Contains -OffscreenToo
    if (Wl-OpenMenu $wlRowCard) {
        $wlRemove = Wait-Ui -Name 'Remove from watchlist' -Type 'MenuItem' -Seconds 5
        Check "watchlist: the row's card offers Remove from watchlist" ([bool]$wlRemove)
        if ($wlRemove) { [void](Invoke-Element $wlRemove) } else { Key 0x1B }
    }
    else { Check "watchlist: the row's card menu opens" $false }
    Check 'watchlist: Remove sends one write (the DELETE)' (Wl-Wrote ($wlWrites + 1)) "$((Wl-Writes) - $wlWrites)"
    Check 'watchlist: ... and the row goes with its last title' ([bool](Wait-Until { if (-not (Wl-Row)) { $true } } -Seconds 10 -PollMs 300))

    # ---- 6. Silo's own app: a live frame brings it back, and takes it off -----------------------------------------------
    [void](Wait-Until { Wl-Requests 'native-watchlist-put' } -Seconds 10 -PollMs 300)
    $wlCid = (Wl-Requests 'native-watchlist-put' | Select-Object -First 1).path -replace '^.*/api/v2/watchlist/', ''
    Check 'watchlist: the film has a Silo id (from its PUT)' ([bool]$wlCid)
    if ($wlCid) {
        $wlTold = (Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $wlCid; watchlist = $true } }).done.mark
        Check 'watchlist: the socket heard the mark' ($wlTold.told -ge 1) "$($wlTold.told)"
        Check 'watchlist: the row comes back from the live update' ([bool](Wait-Until { if (Wl-RowHasFilm) { $true } } -Seconds 15 -PollMs 300))
        Shot 'watchlist-home-live'
        [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $wlCid; watchlist = $false } })
        Check 'watchlist: taken off in Silo, the row goes' ([bool](Wait-Until { if (-not (Wl-Row)) { $true } } -Seconds 15 -PollMs 300))
    }

    # the writes, by method, from the request log (on disk by now): add, Undo, add again, Remove
    [void](Wait-Until { if ((Wl-Requests 'native-watchlist-delete').Count -ge 2) { $true } } -Seconds 15 -PollMs 500)
    $wlMethods = @((Wl-Requests 'native-watchlist-put') + (Wl-Requests 'native-watchlist-delete') | Sort-Object t | ForEach-Object { $_.method })
    Check 'watchlist: the writes were PUT, DELETE, PUT, DELETE (nothing more)' (($wlMethods -join ',') -eq 'PUT,DELETE,PUT,DELETE') ($wlMethods -join ',')
}
