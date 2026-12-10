# Nixie 1.13 (silo2): more of Silo's own features as the user sees them, against the fake server only (never a real server, never the
# local Silo QA server: that one has its opt-in live check, ui\FluentFin.Core.Tests\LiveSiloUsedMoreTests.cs). Two runs of this script:
#   Silo:     $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_SILO='{"native_sections": "...", "native_watchlist_seed": 2}'
#             run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-113-silo2.ps1
#   Jellyfin: (no NIXIE_FAKE_PROFILE) run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-113-silo2.ps1
# Silo checks (the profile's layout: Popular placed, the watchlist hidden, Watch tonight and Recently added shown):
#   1. Home has rows named exactly "Watch tonight", "Popular" and "Recently added", each with cards, in Drive-in, Cinematic, Editorial
#      and Classic (Settings' tiles), a shot each; no "Your watchlist" row though the watchlist holds titles (the profile hid it);
#   2. Popular's first card's menu "Not interested": one PUT, and the title leaves every Silo row at once, nothing else sent;
#   3. Account > Watch history opens a page named "Watch history" with the profile's titles; a card's menu "Remove from watch history"
#      asks first; Cancel sends nothing; Remove sends one POST and the card leaves; the menu entry is on that page's cards only.
# Jellyfin checks: none of Silo's rows on Home, no Watch history in the Account menu, and nothing asked of those routes.
# Dot-sourced by drive.ps1: every name here starts with s2 / S2-. ASCII only.
function S2-Settle([int]$Ms = 1200) { Start-Sleep -Milliseconds $Ms }
# (a count is @(S2-Requests ...).Count: one entry comes back as itself, and Windows PowerShell's custom object has no Count)
function S2-Requests([string]$Route, [string]$Method) {
    if (-not (Test-Path $requestLog)) { return @() }
    @(Get-Content -LiteralPath $requestLog -Encoding utf8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json } |
        Where-Object { $_.route -eq $Route -and (-not $Method -or $_.method -eq $Method) })
}
# a Home row by its exact name (a list where the theme draws one)
function S2-Row([string]$Name) {
    $r = Find-Ui -Name $Name -Type 'List' -OffscreenToo
    if (-not $r) { $r = Find-Ui -Name $Name -OffscreenToo }
    if ($r -and $r.Current.Name -ceq $Name) { $r } else { $null }
}
function S2-RowItems([string]$Name) {
    $row = S2-Row $Name
    if (-not $row) { return @() }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) | Where-Object { try { $_.Current.Name } catch { $false } })
}
function S2-RowCards([string]$Name) { @(S2-RowItems $Name | ForEach-Object { $_.Current.Name }) }
function S2-TitleOf([string]$CardName) { ($CardName -split ', ')[0] }
# a card's menu (the menu key on the focused card); true when it opened (a favorite entry is in every title menu)
function S2-OpenMenu($Card) {
    if (-not $Card) { return $false }
    [void][OffscreenUi]::SetFocus($Card); S2-Settle 500
    Key 0x5D
    [bool](Wait-Until { $m = Find-Ui -Name 'Add to favorites' -Type 'MenuItem'; if (-not $m) { $m = Find-Ui -Name 'Remove from favorites' -Type 'MenuItem' }; $m } -Seconds 5 -PollMs 150)
}
function S2-ListItemNames {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond) | ForEach-Object { try { $_.Cached.Name } catch { '' } } | Where-Object { $_ })
}
# the top bar's lit section ('' for none): a selected tab, as the user sees it lit (g3-common's G3-Lit, wide window)
function S2-Lit {
    $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id)
    if (-not $p) { return '' }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)
    @($p.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) | Where-Object { -not $_.Current.IsOffscreen } | Where-Object {
        $sp = $null; $_.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$sp) -and $sp.Current.IsSelected } | ForEach-Object { $_.Current.Name }) -join ','
}
function S2-AccountMenu {
    $acct = Wait-Until { Find-Ui -Name 'Account, ' -Type 'Button' -Contains } -Seconds 15 -PollMs 150
    if ($acct) { [void](Invoke-Element $acct); S2-Settle 700 }
    [bool]$acct
}

$s2Silo = $env:NIXIE_FAKE_PROFILE -eq 'silo-native'
$s2Rows = @('Watch tonight', 'Popular', 'Recently added')
$s2Native = @('native-watch-tonight', 'native-popular', 'native-recently-added', 'native-favorites', 'native-history', 'native-history-remove', 'native-section-settings')
Say "silo2: $(if ($s2Silo) { 'a native Silo sign-in' } else { 'a Jellyfin sign-in' })"

if (-not $s2Silo) {
    # ---- Jellyfin: none of it -------------------------------------------------------------------------------------------
    Open-Nav 'Home'; S2-Settle 5000
    foreach ($s2Name in $s2Rows) { Check "silo2 (Jellyfin): Home has no '$s2Name' row from Silo" (-not (S2-Row $s2Name)) }
    Check "silo2 (Jellyfin): no 'FROM SILO' caption" (-not (Find-Ui -Name 'FROM SILO' -OffscreenToo))
    Shot 'silo2-jellyfin-home'
    Check 'silo2 (Jellyfin): the Account menu opens' (S2-AccountMenu)
    Check "silo2 (Jellyfin): ... with Settings and no 'Watch history'" ([bool](Wait-Ui -Name 'Settings' -Type 'Button' -Seconds 5) -and -not (Find-Ui -Name 'Watch history' -Type 'Button'))
    Key 0x1B; S2-Settle 600
    $s2Asked = @(Get-Content -LiteralPath $requestLog -Encoding utf8 | Where-Object { $_ -match '/recommendations/(watch-tonight|popular|recently-added)|/api/v2/history|/api/v2/audio-prefs|title-allowances' })
    Check 'silo2 (Jellyfin): nothing asked of those routes' ($s2Asked.Count -eq 0) "$($s2Asked.Count)"
}
else {
    $s2Seeded = try { [int](Invoke-Server '/__harness/silo-native').watchlist_seeded } catch { -1 }
    Say "silo2: the watchlist seeded with $s2Seeded titles"

    # ---- 1. Home's rows in every theme ------------------------------------------------------------------------------------
    foreach ($s2Theme in @('Drive-in', 'Cinematic', 'Editorial', 'Classic')) {
        Open-Nav 'Settings'
        $s2Tile = Wait-Until { Find-Ui -Name $s2Theme -Type 'ListItem' -Contains } -Seconds 15 -PollMs 200
        Check "silo2 ($s2Theme): Settings offers the theme" ([bool]$s2Tile)
        if ($s2Tile) { [void](Invoke-Element $s2Tile); S2-Settle 3000 }
        Open-Nav 'Home'; S2-Settle 2500
        foreach ($s2Name in $s2Rows) {
            $s2Has = Wait-Until { if ((S2-RowCards $s2Name).Count -gt 0) { $true } } -Seconds 20 -PollMs 300
            Check "silo2 ($s2Theme): Home has a row named exactly '$s2Name', with cards" ([bool]$s2Has) "$((S2-RowCards $s2Name).Count) cards"
        }
        Check "silo2 ($s2Theme): no 'Your watchlist' row (the profile hid it on Silo)" (-not (Find-Ui -Name 'Your watchlist' -OffscreenToo)) "seeded $s2Seeded"
        Shot "silo2-home-$(Safe-Name $s2Theme)"
    }

    # ---- 2. Not interested from Popular's first card ------------------------------------------------------------------------
    $s2Card = @(S2-RowItems 'Popular')[0]
    $s2Title = if ($s2Card) { S2-TitleOf $s2Card.Current.Name } else { '' }
    Check "silo2: Popular's first card" ([bool]$s2Card) $s2Title
    $s2Puts = @(S2-Requests 'native-not-interested' 'PUT').Count
    if (S2-OpenMenu $s2Card) {
        $s2Ni = Wait-Ui -Name 'Not interested' -Type 'MenuItem' -Seconds 5
        Check "silo2: the card's menu offers Not interested" ([bool]$s2Ni)
        if ($s2Ni) { Say "not interested ($(Invoke-Element $s2Ni))" } else { Key 0x1B }
    }
    else { Check "silo2: the card's menu opens" $false }
    $s2Gone = Wait-Until { $all = @($s2Rows | ForEach-Object { S2-RowCards $_ }); if (-not @($all | Where-Object { (S2-TitleOf $_) -ceq $s2Title }).Count -and $all.Count) { $true } } -Seconds 10 -PollMs 300
    Check "silo2: ... and '$s2Title' leaves every Silo row at once" ([bool]$s2Gone)
    [void](Wait-Until { if (@(S2-Requests 'native-not-interested' 'PUT').Count -gt $s2Puts) { $true } } -Seconds 10 -PollMs 300)
    Check 'silo2: one PUT to Silo' (@(S2-Requests 'native-not-interested' 'PUT').Count -eq $s2Puts + 1) "$(@(S2-Requests 'native-not-interested' 'PUT').Count - $s2Puts)"
    Shot 'silo2-home-not-interested'

    # ---- 3. Account > Watch history, and Remove -----------------------------------------------------------------------------
    Check 'silo2: the Account menu opens' (S2-AccountMenu)
    $s2Item = Wait-Ui -Name 'Watch history' -Type 'Button' -Seconds 5
    Check "silo2: the Account menu offers 'Watch history'" ([bool]$s2Item)
    if ($s2Item) {
        Say "watch history ($(Invoke-Element $s2Item))"
        $s2Page = Wait-Until { Find-Ui -Name 'Watch history' -Type 'Text' } -Seconds 15 -PollMs 200
        Check "silo2: a page named 'Watch history' opens" ([bool]$s2Page)
        $s2Names = Wait-Until { $n = @(S2-ListItemNames | Where-Object { $_ -match ', ' }); if ($n.Count) { , $n } } -Seconds 20 -PollMs 300
        Check 'silo2: ... with the profile''s titles' (@($s2Names).Count -gt 0) "$(@($s2Names).Count)"
        $s2Lit = S2-Lit
        Check 'silo2: ... and the top bar lights no section over it (not Home)' ($s2Lit -eq '') "lit: '$s2Lit'"
        Shot 'silo2-history'
        $s2First = if (@($s2Names).Count) { S2-TitleOf @($s2Names)[0] } else { '' }
        $s2Removes = @(S2-Requests 'native-history-remove').Count
        $s2HCard = if ($s2First) { Find-MediaCard $s2First } else { $null }
        if (S2-OpenMenu $s2HCard) {
            $s2Rm = Wait-Ui -Name 'Remove from watch history' -Type 'MenuItem' -Seconds 5
            Check "silo2: a history card's menu offers 'Remove from watch history'" ([bool]$s2Rm) $s2First
            if ($s2Rm) {
                [void](Invoke-Element $s2Rm)
                $s2Ask = Wait-Ui -Name 'Remove from watch history?' -Seconds 6
                Check 'silo2: Remove asks first' ([bool]$s2Ask)
                Shot 'silo2-history-ask'
                $s2No = Find-Ui -Name 'Cancel' -Type 'Button'
                if ($s2No) { [void](Invoke-Element $s2No); S2-Settle 1500 }
                Check 'silo2: Cancel sends nothing, the card stays' (@(S2-Requests 'native-history-remove').Count -eq $s2Removes -and [bool](Find-MediaCard $s2First))
                if (S2-OpenMenu (Find-MediaCard $s2First)) {
                    $s2Rm = Wait-Ui -Name 'Remove from watch history' -Type 'MenuItem' -Seconds 5
                    if ($s2Rm) { [void](Invoke-Element $s2Rm) } else { Key 0x1B }
                    $s2Yes = Wait-Ui -Name 'Remove' -Type 'Button' -Seconds 6
                    if ($s2Yes) { [void](Invoke-Element $s2Yes) }
                    Check "silo2: Remove takes '$s2First' off the page" ([bool](Wait-Until { if (-not (Find-MediaCard $s2First)) { $true } } -Seconds 10 -PollMs 300))
                    [void](Wait-Until { if (@(S2-Requests 'native-history-remove').Count -gt $s2Removes) { $true } } -Seconds 10 -PollMs 300)
                    Check 'silo2: ... with one POST to Silo' (@(S2-Requests 'native-history-remove' 'POST').Count -eq $s2Removes + 1) "$(@(S2-Requests 'native-history-remove').Count - $s2Removes)"
                    Shot 'silo2-history-removed'
                }
            }
            else { Key 0x1B }
        }
        else { Check "silo2: a history card's menu opens" $false $s2First }
    }

    # the way up: Back returns to Home, its rows there
    $s2Back = Find-Ui -Name 'Back' -Type 'Button'
    if ($s2Back) { [void](Invoke-Element $s2Back) } else { Key 0x08 }
    Check 'silo2: Back from the history returns to Home (its Watch tonight row), Home lit' ([bool](Wait-Until { if ((S2-RowCards 'Watch tonight').Count -and (S2-Lit) -eq 'Home') { $true } } -Seconds 15 -PollMs 300)) "lit: '$(S2-Lit)'"

    # the entry is on the history page's cards only: a library card has none
    Open-Library $fixture.movie.library
    # the library's first card on screen (a big library draws only what's near: the fixture's film may be far down)
    $s2LibTitle = Wait-Until { $n = @(S2-ListItemNames | Where-Object { $_ -match ', ' }); if ($n.Count) { S2-TitleOf $n[0] } } -Seconds 30 -PollMs 300
    $s2Lib = if ($s2LibTitle) { Find-MediaCard $s2LibTitle } else { $null }
    $s2LibMenu = S2-OpenMenu $s2Lib
    Check "silo2: a library card's menu opens" $s2LibMenu $s2LibTitle
    if ($s2LibMenu) {
        Check "silo2: ... with no 'Remove from watch history'" (-not (Find-Ui -Name 'Remove from watch history' -Type 'MenuItem'))
        Key 0x1B; S2-Settle 600
    }
}
