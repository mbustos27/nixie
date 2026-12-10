# The basics gate (Nixie 1.13, cine: the Cinematic hunt's Feel #1, #5 and #7, F1, F2 and F7), asserted on what the user sees:
# where the keyboard is (UI Automation's focus), on screen, after each key or resize, and where the library's cells stand.
#   topdown   straight after sign-in, keyboard Down on the top bar's tab leaves the bar for the page (every theme: the bar is shared)
#   topfold   a narrow window (the tabs folded into one sections button): keyboard Down on the button leaves for the page, no menu
#   hero      Cinematic's hero: keyboard Right from Play reaches another of its buttons, and Left comes back to Play
#   item      a season page: keyboard Down from the stage's Play leaves Play for what is below (it only scrolled the page), Up back
#   stage     the library's preview stage: keyboard Right from Play reaches More info
#   nextrow   Home: Down from Up next to the next row leaves the row after it drawn (its stills), before the keyboard gets there
#   resize    the keyboard on Up next's 2nd card and on a library card, the window across 1,400 px and back: the same card, on screen
#   skeleton  two libraries opened in a row, their answers held: the placeholders stand where the grid's cells are
# Dot-sourced by drive.ps1 (Kind then). CN_PARTS chooses the parts (default: every part the theme has).
. (Join-Path $PSScriptRoot '..\gate-common.ps1')

$cnTheme = Get-GateTheme
$cnCinematic = $cnTheme -eq 'Cinematic'
$cnDefault = if ($cnCinematic) { 'topdown,topfold,hero,item,stage,nextrow,resize,skeleton' } else { 'topdown,topfold' }
$cnParts = @(("$(if ($env:CN_PARTS) { $env:CN_PARTS } else { $cnDefault })" -split ',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$cnA = [System.Windows.Automation.AutomationElement]
$cnCT = [System.Windows.Automation.ControlType]
$cnVk = @{ Left = 0x25; Up = 0x26; Right = 0x27; Down = 0x28 }

function Cn-Focused {
    try {
        $cond = New-Object System.Windows.Automation.PropertyCondition($cnA::HasKeyboardFocusProperty, $true)
        $f = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond) | Where-Object { $_.Cached.ControlType -ne $cnCT::Window }) | Select-Object -First 1
        if (-not $f) { return [pscustomobject]@{ Name = '(nothing)'; Type = ''; Id = ''; OnScreen = $false; Row = ''; Rect = $null } }
        $w = $cnA::FromHandle($script:hwnd).Current.BoundingRectangle
        $r = $f.Current.BoundingRectangle
        $on = -not $f.Current.IsOffscreen -and $r.Height -gt 0 -and $r.Top -ge $w.Top - 1 -and $r.Bottom -le $w.Bottom + 1
        $row = ''
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        for ($p = $walker.GetParent($f); $p; $p = $walker.GetParent($p)) { if ($p.Current.ControlType -eq $cnCT::List -or $p.Current.ControlType -eq $cnCT::Tab) { $row = $p.Current.Name; break } }
        [pscustomobject]@{ Name = $f.Current.Name; Type = $f.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''; Id = $f.Current.AutomationId; OnScreen = $on; Row = $row; Rect = $r }
    } catch { [pscustomobject]@{ Name = '(error)'; Type = ''; Id = ''; OnScreen = $false; Row = ''; Rect = $null } }
}
function Cn-Say([string]$Part, [string]$What, $F) { Say "cine113 [$cnTheme] $Part $What -> '$($F.Name)' [$($F.Type)/$($F.Id)] in '$($F.Row)' onscreen=$($F.OnScreen) $($F.Rect)" }
function Cn-Press([string]$Part, [string]$Name, [int]$WaitMs = 700) {
    Key $cnVk[$Name]
    Start-Sleep -Milliseconds $WaitMs
    $f = Cn-Focused
    Cn-Say $Part $Name $f
    $f
}
# the menu items drawn now (a menu that opens adds its own; a page can show some of its own all along: Editorial's Details)
function Cn-MenuItems { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($cnA::ControlTypeProperty, $cnCT::MenuItem))) | Where-Object { try { -not $_.Cached.IsOffscreen } catch { $false } }).Count }
function Cn-Lists { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($cnA::ControlTypeProperty, $cnCT::List))) | Where-Object { try { $_.Cached.Name } catch { $false } }) }
function Cn-Items($List) { @($List.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition($cnA::ControlTypeProperty, $cnCT::ListItem)))) }
function Cn-Drawn($List) { @(Cn-Items $List | Where-Object { try { $r = $_.Current.BoundingRectangle; -not $r.IsEmpty -and $r.Width -gt 0 } catch { $false } }) }
function Cn-Home {
    Open-Nav 'Home'; $script:page = 'home'
    [void](Wait-Until { if ((Cn-Lists).Count -ge 3) { $true } } -Seconds 40 -PollMs 300)
    Start-Sleep -Seconds 2
}
function Cn-Grid { Cn-Lists | Sort-Object { (Cn-Items $_).Count } -Descending | Select-Object -First 1 }
function Cn-Log([double]$Since, [string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
        Get-Content -LiteralPath $_.FullName -Encoding utf8 | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern } | ForEach-Object {
            $when = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParse(($_ -split ' \[[A-Z]{3}\] ')[0], [ref]$when) -and $when.ToUnixTimeMilliseconds() / 1000.0 -ge $Since) { ($_ -split '\] ', 2)[1] }
        }
    })
}

$st = Set-GateSize '1920x1080'
Say "cine113 [$cnTheme]: window $(Format-GateSize $st); parts $($cnParts -join ',')"

# ---- topdown: straight after sign-in, nothing pressed; the keyboard on the top bar's tab; Down -----------------------------------
if ('topdown' -in $cnParts) {
    [void](Wait-Until { if ((Cn-Lists).Count -ge 2) { $true } } -Seconds 40 -PollMs 300)
    Start-Sleep -Seconds 2
    $script:page = 'home'
    $f = Cn-Focused
    Cn-Say 'topdown' 'arrival' $f
    if ($f.Type -ne 'TabItem') {
        # the run's sign-in left the keyboard elsewhere: on the bar's Home tab as a sign-in by hand leaves it
        $tab = Find-Ui -Name 'Home' -Type 'TabItem'
        if ($tab) { [void][OffscreenUi]::SetFocus($tab); Start-Sleep -Milliseconds 500 }
        $f = Cn-Focused
        Cn-Say 'topdown' 'the Home tab' $f
    }
    $bar = $f
    $f = Cn-Press 'topdown' 'Down'
    $left = $bar.Type -eq 'TabItem' -and $f.Type -ne 'TabItem' -and $f.Name -notin '(nothing)', '(error)' -and $f.OnScreen -and $f.Rect -and $bar.Rect -and $f.Rect.Top -ge $bar.Rect.Bottom
    Check "cine113 topdown ($cnTheme): keyboard Down on the top bar's tab leaves the bar for the page, on screen" $left "from '$($bar.Name)' [$($bar.Type)] to '$($f.Name)' [$($f.Type)] onscreen=$($f.OnScreen) $($f.Rect)"
    Shot "cine113-topdown-$cnTheme"
}

# ---- topfold: a window narrow enough to fold the tabs into the sections button (how narrow depends on the tabs: the first of these
# widths that folds them); the keyboard on it; Down (the review's Minor: it did nothing) -----------------------------------------
if ('topfold' -in $cnParts) {
    Cn-Home
    $fold = $null
    foreach ($cnFoldTry in @('1000x700', '860x640', '760x600', '640x560')) {
        $cnFoldSize = Set-GateSize $cnFoldTry
        $fold = Wait-Until { Find-Ui -Id 'TopTabsMenu' } -Seconds 3 -PollMs 200
        if ($fold) { break }
    }
    if (-not $fold) {
        Check "cine113 topfold ($cnTheme): keyboard Down on the folded sections button leaves the bar for the page" $false "no sections button at $(Format-GateSize $cnFoldSize)"
    } else {
        $foldName = $fold.Current.Name
        [void][OffscreenUi]::SetFocus($fold); Start-Sleep -Milliseconds 500
        $bar = Cn-Focused
        Cn-Say 'topfold' 'the sections button' $bar
        $items = Cn-MenuItems
        $f = Cn-Press 'topfold' 'Down' 900
        $itemsAfter = Cn-MenuItems
        $menu = $itemsAfter -gt $items -or $f.Type -in 'MenuItem', 'Menu'
        $after = Find-Ui -Id 'TopTabsMenu'
        $left = $bar.Id -eq 'TopTabsMenu' -and $f.Id -ne 'TopTabsMenu' -and $f.Name -notin '(nothing)', '(error)' -and $f.OnScreen -and $f.Rect -and $bar.Rect -and $f.Rect.Top -ge $bar.Rect.Bottom
        # menus do only what they say: no menu opened, the section the same
        $only = -not $menu -and $after -and $after.Current.Name -eq $foldName
        Check "cine113 topfold ($cnTheme): keyboard Down on the folded sections button leaves the bar for the page, on screen, no menu" ($left -and $only) "at $(Format-GateSize $cnFoldSize): from '$($bar.Name)' [$($bar.Id)] to '$($f.Name)' [$($f.Type)] onscreen=$($f.OnScreen) $($f.Rect); a menu open: $([bool]$menu) (menu items $items -> $itemsAfter); the button '$foldName' -> '$(if ($after) { $after.Current.Name })'"
        Shot "cine113-topfold-$cnTheme"
        if ($menu) { Key 0x1B; Start-Sleep -Milliseconds 400 }
        # and the button's own key still opens its menu (Down only leaves): Enter, then Escape
        $fold = Find-Ui -Id 'TopTabsMenu'
        if ($fold) { [void][OffscreenUi]::SetFocus($fold); Start-Sleep -Milliseconds 500 }
        $items = Cn-MenuItems
        Key 0x0D; Start-Sleep -Milliseconds 900
        $f = Cn-Focused; $itemsAfter = Cn-MenuItems
        $opened = $itemsAfter -gt $items -or $f.Type -in 'MenuItem', 'Menu'
        Check "cine113 topfold enter ($cnTheme): Enter on the folded sections button still opens its menu" $opened "menu items $items -> $itemsAfter; the keyboard on '$($f.Name)' [$($f.Type)]"
        Key 0x1B; Start-Sleep -Milliseconds 500
    }
    $st = Set-GateSize '1920x1080'
}

# ---- hero: Home's hero, the keyboard on Play; Right, Left --------------------------------------------------------------------------
if ('hero' -in $cnParts) {
    Cn-Home
    $first = Cn-Lists | Where-Object { $_.Cached.Name -like 'Up next*' } | Select-Object -First 1
    $it = @(if ($first) { Cn-Items $first })
    if ($it.Count) { [void][OffscreenUi]::SetFocus($it[0]); Start-Sleep -Milliseconds 500; Key $cnVk.Right; Start-Sleep -Milliseconds 300; Key $cnVk.Left; Start-Sleep -Milliseconds 500 }
    $play = $null
    for ($i = 0; $i -lt 3; $i++) { $f = Cn-Press 'hero' 'Up'; if ($f.Name -match '^(Play|Resume)') { $play = $f; break } }
    if (-not $play) {
        Check "cine113 hero ($cnTheme): keyboard Right from the hero's Play reaches its next button" $false "Up from Up next never reached the hero's Play (on '$($f.Name)')"
    } else {
        $r = Cn-Press 'hero' 'Right'
        $l = Cn-Press 'hero' 'Left'
        Check "cine113 hero ($cnTheme): keyboard Right from the hero's Play reaches its next button, on screen; Left comes back" ($r.Name -ne $play.Name -and $r.Type -in 'Button', 'CheckBox', 'Hyperlink' -and $r.OnScreen -and $l.Name -eq $play.Name) "Play '$($play.Name)'; Right -> '$($r.Name)' [$($r.Type)] onscreen=$($r.OnScreen); Left -> '$($l.Name)'"
    }
}

# ---- item: a season page's stage: the keyboard on Play (its arrival); Down ---------------------------------------------------------
if ('item' -in $cnParts) {
    Step-Series $false
    $link = Wait-Until { Find-Ui -Name "$($fixture.season.name) details" -Type 'Hyperlink' -OffscreenToo } -Seconds 10 -PollMs 200
    if ($link) { [void](Invoke-Element $link) } else { Open-Card $fixture.season.name }
    $script:page = 'season'
    Start-Sleep -Seconds 3
    $playBtn = Wait-Until { Find-Ui -Id 'PlayButton' } -Seconds 10 -PollMs 200
    if ($playBtn) { [void][OffscreenUi]::SetFocus($playBtn); Start-Sleep -Milliseconds 600 }
    $at = Cn-Focused
    Cn-Say 'item' 'the stage''s Play' $at
    $d = Cn-Press 'item' 'Down'
    Shot "cine113-item-down-$cnTheme"
    $u = Cn-Press 'item' 'Up'
    Check "cine113 item ($cnTheme): keyboard Down from a season page's Play leaves it for what is below, on screen" ($at.Id -eq 'PlayButton' -and $d.Name -notin $at.Name, '(nothing)', '(error)' -and $d.OnScreen) "Play '$($at.Name)'; Down -> '$($d.Name)' [$($d.Type)] in '$($d.Row)' onscreen=$($d.OnScreen); then Up -> '$($u.Name)'"
    # the review's Major (06c2c3ab): Up from there stayed on the season tab, and the keyboard never got back to Play
    Check "cine113 item up ($cnTheme): keyboard Up from there comes back to the stage's Play, on screen" ($d.Name -ne $at.Name -and $u.Id -eq 'PlayButton' -and $u.OnScreen) "Down -> '$($d.Name)' [$($d.Type)]; Up -> '$($u.Name)' [$($u.Type)/$($u.Id)] onscreen=$($u.OnScreen)"
}

# ---- stage: the library's preview stage, the keyboard on its Play; Right -----------------------------------------------------------
if ('stage' -in $cnParts) {
    Open-Nav 'Movies'; $script:page = 'library'
    [void](Wait-Ui -Id 'MoreInfoButton' -Seconds 20)
    Start-Sleep -Seconds 2
    $playBtn = Find-Ui -Id 'PlayButton'
    if ($playBtn) { [void][OffscreenUi]::SetFocus($playBtn); Start-Sleep -Milliseconds 600 }
    $at = Cn-Focused
    Cn-Say 'stage' 'the stage''s Play' $at
    $r = Cn-Press 'stage' 'Right'
    Check "cine113 stage ($cnTheme): keyboard Right from the library stage's Play reaches More info, on screen" ($at.Id -eq 'PlayButton' -and $r.Id -eq 'MoreInfoButton' -and $r.OnScreen) "from '$($at.Name)' [$($at.Id)] to '$($r.Name)' [$($r.Id)] onscreen=$($r.OnScreen)"
}

# ---- nextrow: Home, Up next's first card; Down; is the row after drawn before the keyboard goes there? -----------------------------
if ('nextrow' -in $cnParts) {
    Cn-Home
    $up = Cn-Lists | Where-Object { $_.Cached.Name -like 'Up next*' } | Select-Object -First 1
    $it = @(if ($up) { Cn-Items $up })
    if ($it.Count) { [void][OffscreenUi]::SetFocus($it[0]); Start-Sleep -Milliseconds 500; Key $cnVk.Right; Start-Sleep -Milliseconds 300; Key $cnVk.Left; Start-Sleep -Milliseconds 900 }
    $bad = New-Object System.Collections.Generic.List[string]
    $seen = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt 3; $i++) {
        $f = Cn-Press 'nextrow' 'Down' 900
        # the page's order (UI Automation's tree): a row below the view has no rectangle to sort by
        $rows = @(Cn-Lists)
        $at = -1; for ($j = 0; $j -lt $rows.Count; $j++) { if ($rows[$j].Cached.Name -eq $f.Row) { $at = $j; break } }
        if ($at -lt 0 -or $at + 1 -ge $rows.Count) { $seen.Add("on '$($f.Name)' in '$($f.Row)' (no row after)"); continue }
        $next = $rows[$at + 1]
        $drawn = @(Cn-Drawn $next).Count
        $seen.Add("'$($f.Row)' -> next '$($next.Cached.Name)' $drawn drawn")
        if (-not $f.OnScreen) { $bad.Add("the keyboard's card '$($f.Name)' off screen") }
        if ($drawn -lt 2) { $bad.Add("'$($next.Cached.Name)' had $drawn card(s) drawn with the keyboard on the row before") }
    }
    Shot "cine113-nextrow-$cnTheme"
    Check "cine113 nextrow ($cnTheme): Down along Home's rows leaves the row after the keyboard's drawn (its stills fade in before the keyboard gets there)" ($bad.Count -eq 0 -and $seen.Count -gt 0) "$($seen -join '; ')$(if ($bad.Count) { ' | ' + ($bad -join '; ') })"
}

# ---- resize: the keyboard on a card; the window across 1,400 px and back -----------------------------------------------------------
function Cn-Resize([string]$Where) {
    $before = Cn-Focused
    Cn-Say "resize-$Where" 'start' $before
    $bad = New-Object System.Collections.Generic.List[string]
    foreach ($s in @('1280x720', '1920x1080', '1500x900', '1300x900', '1920x1080')) {
        try { [void](Set-GateSize $s 1500) } catch { $bad.Add("resize to $s failed: $($_.Exception.Message)"); continue }
        $f = Cn-Focused
        Cn-Say "resize-$Where" "to $s" $f
        if ($f.Name -ne $before.Name -or -not $f.OnScreen) { $bad.Add("at $s on '$($f.Name)' onscreen=$($f.OnScreen)") }
        if ($s -eq '1280x720') { Shot "cine113-resize-$Where-1280-$cnTheme" }
    }
    $r = Cn-Press "resize-$Where" 'Right'
    Check "cine113 resize ($cnTheme, $Where): the keyboard stays on its card, on screen, through each resize across 1,400 px, and Right goes on from it" ($before.Type -eq 'ListItem' -and $bad.Count -eq 0 -and $r.Name -ne $before.Name -and $r.OnScreen) "on '$($before.Name)'; $(if ($bad.Count) { $bad -join '; ' } else { 'kept at every size' }); Right -> '$($r.Name)'"
}
if ('resize' -in $cnParts) {
    Cn-Home
    $up = Cn-Lists | Where-Object { $_.Cached.Name -like 'Up next*' } | Select-Object -First 1
    $it = @(if ($up) { Cn-Items $up })
    if ($it.Count -ge 3) { [void][OffscreenUi]::SetFocus($it[0]); Start-Sleep -Milliseconds 400; Key $cnVk.Right; Start-Sleep -Milliseconds 900 }
    Cn-Resize 'home'
    [void](Set-GateSize '1920x1080')
    Open-Nav 'Movies'; $script:page = 'library'
    [void](Wait-Until { if (@(Cn-Items (Cn-Grid)).Count -ge 8) { $true } } -Seconds 30 -PollMs 300)
    Start-Sleep -Seconds 2
    $it = @(Cn-Items (Cn-Grid))
    if ($it.Count -ge 8) { [void][OffscreenUi]::SetFocus($it[0]); Start-Sleep -Milliseconds 400; Key $cnVk.Right; Start-Sleep -Milliseconds 300; Key $cnVk.Down; Start-Sleep -Milliseconds 1200 }
    Cn-Resize 'library'
    [void](Set-GateSize '1920x1080')
}

# ---- skeleton: two libraries in a row, the items held 2.5 s: the placeholders where the cells land ---------------------------------
if ('skeleton' -in $cnParts) {
    foreach ($s in @('1920x1080', '1280x720')) {
        [void](Set-GateSize $s)
        foreach ($lib in @($fixture.movie.library, $fixture.series.library)) {
            Cn-Home
            [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @('^/(Users/[^/]+/)?Items$', 2500)) })
            $since = Get-Epoch
            Open-Library $lib; $script:page = "library:$lib"
            $lay = Wait-Until { Cn-Log $since '\[layout\] library skeleton' | Select-Object -First 1 } -Seconds 20 -PollMs 250
            [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
            Check "cine113 skeleton ($cnTheme, $s, $lib): the placeholders stand where the grid's cells are" ([bool]$lay -and $lay -match 'the same cells') "$lay"
        }
    }
    [void](Set-GateSize '1920x1080')
}
Say "cine113 [$cnTheme]: done"
