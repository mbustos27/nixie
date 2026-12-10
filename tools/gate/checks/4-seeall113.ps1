# The basics gate (Nixie 1.13, "fewer clicks", F5): See all on every row that holds more, in the job's theme, against the fake server
# (its Jellyfin profile; never a real server nor the local Silo QA server: Silo's rows are read whole, so its See all has nothing past them).
# Before 1.13 Continue watching's and Up next's See all showed the rows' same 12 and 24 cards, and More like this's the same 12.
#   Home   Classic and Drive-in: Continue watching's See all, by a click's way (UI Automation's Invoke), holds the server's whole resume
#          list (the fake's fixture "rows": 25 by default, past the row's 12), read in pages from startIndex 0; Up next's, by the keyboard
#          (Enter on the link), goes past 24 (Drive-in's is its sign's "All of Up next (24+)": the + says the grid holds more). Cinematic
#          and Editorial: the one Up next See all (both rows merged) goes past their 12 + 24.
#          End reaches the grid's last card, in view, and says "m of m"; Enter on it (an episode of Up next: its page), Back: the grid
#          again with that same card focused (the rest kept for Back, so the place is restored); R there reads the rest again.
#   Movie  the film's More like this See all, once the library index is saved: past the row's 12 from the index's alike titles (at
#          most 100), End reaching the last, in view.
#   run-gate.ps1 ... -Checks seeall-rows      (manifest\seeall113.psd1)
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-seeall113.ps1
# Dot-sourced by drive.ps1: every name here starts with sa / Sa-. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')
$saId = if ($env:GATE_ID) { $env:GATE_ID } else { 'seeall-rows' }
$saTheme = G2-Theme
$saMerged = $saTheme -in @('Cinematic', 'Editorial')
$saRows = (Invoke-Server '/__harness/fixture').rows
$saA = [System.Windows.Automation.AutomationElement]
$saIds = [System.Windows.Automation.AutomationElementIdentifiers]

function Sa-Check([string]$Case, [string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $saId, $Case, $What) $Ok $Detail }
# the element with the keyboard: its name, class, "n of m" and whether it is in view
function Sa-Focus {
    $saCond = New-Object System.Windows.Automation.PropertyCondition($saA::HasKeyboardFocusProperty, $true)
    $saEl = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $saCond)) | Where-Object { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } | Select-Object -First 1
    if (-not $saEl) { return $null }
    try {
        [pscustomobject]@{ Name = $saEl.Current.Name; Class = $saEl.Current.ClassName; On = (G2-OnScreen $saEl)
            Pos = [int]$saEl.GetCurrentPropertyValue($saIds::PositionInSetProperty); Size = [int]$saEl.GetCurrentPropertyValue($saIds::SizeOfSetProperty) }
    } catch { $null }
}
function Sa-Describe($F) { if ($F) { '{0} [{1}] {2} of {3}{4}' -f $F.Name, $F.Class, $F.Pos, $F.Size, $(if ($F.On) { '' } else { ', out of view' }) } else { 'no focus' } }
function Sa-Card($F) { $F -and $F.Class -eq 'BaseItemDtoCard' }

# a See all link opened (Invoke, or the keyboard: focus and Enter); then the grid of that name, the keyboard on its first card and its
# "n of m" past $More (waited for: the rest comes after the grid shows). Returns the focused card, or $null with the reason said.
function Sa-OpenGrid([string]$Link, [string]$List, [int]$More, [string]$How, [string]$Case, [switch]$Starts) {
    $saLink = Wait-Until { $l = Find-Ui -Name $Link -Type 'Hyperlink' -OffscreenToo -Contains:$Starts; if ($l -and (-not $Starts -or $l.Current.Name.StartsWith($Link))) { $l } } -Seconds 30 -PollMs 200
    Sa-Check $Case "the row has its See all ('$(if ($saLink) { $saLink.Current.Name } else { $Link })')" ([bool]$saLink)
    if (-not $saLink) { return $null }
    if ($Starts) {
        # Drive-in's sign: its link counts the entries, and says + when the grid holds more (Next up's read stopped at its 24)
        $script:saLinkName = $saLink.Current.Name
        Sa-Check $Case 'the link says the grid holds more than its entries ("(n+)")' ($script:saLinkName -match '^All of Up next \(\d+\+\)$') $script:saLinkName
    }
    if ($How -eq 'keys') {
        [void][OffscreenUi]::SetFocus($saLink); Start-Sleep -Milliseconds 500
        Key 0x0D
        Say "$saId [$Case]: '$Link' by Enter"
    } else {
        Say "$saId [$Case]: '$Link' ($(Invoke-Element $saLink))"
    }
    $saGrid = Wait-Until { $g = Find-Ui -Id 'GridList' -OffscreenToo; if ($g -and $g.Current.Name -eq $List) { $g } } -Seconds 15 -PollMs 200
    Sa-Check $Case "See all opens a grid named '$List'" ([bool]$saGrid) $(if (-not $saGrid) { "the keyboard on $(G2-Focused)" })
    if (-not $saGrid) { return $null }
    $saFirst = Wait-Until {
        @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($saA::ClassNameProperty, 'BaseItemDtoCard'))) |
            Where-Object { -not $_.Cached.IsOffscreen }) | Select-Object -First 1
    } -Seconds 15 -PollMs 200
    if ($saFirst) { [void][OffscreenUi]::SetFocus($saFirst); Start-Sleep -Milliseconds 600 }
    $saAt = Wait-Until { $x = Sa-Focus; if ((Sa-Card $x) -and $x.Size -gt $More) { $x } } -Seconds 30 -PollMs 300
    if (-not $saAt) { $saAt = Sa-Focus }
    $saAt
}
# End: the grid's last card has the keyboard, says "m of m" and is in view
function Sa-End([string]$Case, [int]$Want) {
    Key 0x23; Start-Sleep -Milliseconds 1500
    $saLast = Sa-Focus
    Sa-Check $Case 'End reaches the grid''s last card, in view' ((Sa-Card $saLast) -and $saLast.Pos -eq $saLast.Size -and $saLast.Size -ge $Want -and $saLast.On) (Sa-Describe $saLast)
    $saLast
}
# the app's own pages of a Home list since a mark: route resume or nextup, with a startIndex (the rows' own reads have none)
function Sa-Pages($Mark, [string]$Route) {
    @(Get-Requests $Mark | Where-Object { $_.route -eq $Route -and (Get-Origin $_) -eq 'ui' -and $_.query.PSObject.Properties['startindex'] } |
        ForEach-Object { "$(@($_.query.startindex)[0])" })
}
function Sa-Home {
    Key 0xA6; Start-Sleep -Milliseconds 1500
    if (-not (Wait-Until { Find-Ui -Name 'Home' -Type 'ListItem' -OffscreenToo } -Seconds 5 -PollMs 200)) { Open-Nav 'Home' }
    Start-Sleep -Milliseconds 1500
}

Say "$saId [$saTheme]: the server's lists: $($saRows.resume) to resume, $($saRows.next_up) up next"

# --- Home --------------------------------------------------------------------------------------------------------------------------
Open-Nav 'Home'
Start-Sleep -Milliseconds 2500
if (-not $saMerged) {
    $saCase = 'Continue watching'
    $saMark = Get-Mark
    $saAt = Sa-OpenGrid 'See all Continue watching' 'Continue watching' 12 'click' $saCase
    if ($saAt) {
        Shot 'seeall-1-continue'
        Sa-Check $saCase 'the grid holds the server''s whole list, past the row''s 12' ((Sa-Card $saAt) -and $saAt.Size -gt 12 -and $saAt.Size -eq [int]$saRows.resume) ("$(Sa-Describe $saAt); the server holds $($saRows.resume)")
        $saPages = @(Sa-Pages $saMark 'resume')
        Sa-Check $saCase 'its rest is read in pages from the list''s start' ($saPages.Count -ge 1 -and $saPages[0] -eq '0') ("pages from: $($saPages -join ', ')")
        [void](Sa-End $saCase 13)
        Sa-Home
    }
}

$saCase = 'Up next'
$saLink = switch ($saTheme) { 'Editorial' { 'See all of Up next' } 'DriveIn' { 'All of Up next (' } default { 'See all Up next' } }
$saMore = if ($saMerged) { 36 } else { 24 }
$saMost = if ($saMerged) { [int]$saRows.resume + [int]$saRows.next_up } else { [int]$saRows.next_up }
$saMark = Get-Mark
$saAt = Sa-OpenGrid $saLink 'Up next' $saMore 'keys' $saCase -Starts:($saTheme -eq 'DriveIn')
if ($saAt) {
    Shot 'seeall-2-upnext'
    Sa-Check $saCase "the grid goes past the row's $(if ($saMerged) { '12 + 24' } else { '24' })" ((Sa-Card $saAt) -and $saAt.Size -gt $saMore -and $saAt.Size -le $saMost) ("$(Sa-Describe $saAt); the server holds $saMost")
    $saPages = @(Sa-Pages $saMark 'nextup')
    Sa-Check $saCase 'its rest of Next up is read in pages from the list''s start' ($saPages.Count -ge 1 -and $saPages[0] -eq '0') ("pages from: $($saPages -join ', ')")
    $saLast = Sa-End $saCase ($saMore + 1)
    if (Sa-Card $saLast) {
        # Enter on the last card (Next up's last episode: its page), then Back: the same card, past the row's cards, has the keyboard
        Key 0x0D
        $saLeft = Wait-Until { $x = Sa-Focus; if ($x -and $x.Name -ne $saLast.Name) { $x } } -Seconds 10 -PollMs 200
        Start-Sleep -Milliseconds 2000
        Say "$saId [$saCase]: Enter on '$($saLast.Name)' left to $(Sa-Describe $saLeft)"
        Key 0xA6
        $saBack = Wait-Until { $x = Sa-Focus; if ((Sa-Card $x) -and $x.Name -eq $saLast.Name) { $x } } -Seconds 15 -PollMs 250
        Start-Sleep -Milliseconds 1000
        if ($saBack) { $saBack = Sa-Focus }
        Shot 'seeall-3-upnext-back'
        Sa-Check $saCase 'Back from the last card''s page: the grid, that card focused and in view, its rest still there' ((Sa-Card $saBack) -and $saBack.Name -eq $saLast.Name -and $saBack.Pos -eq $saLast.Pos -and $saBack.Size -eq $saLast.Size -and $saBack.On) ("left $(Sa-Describe $saLast); back on $(Sa-Describe $saBack)")
        # R: the grid made anew asks the server again (the rest kept for Back is not used)
        $saMark = Get-Mark
        Key 0x52
        $saAgain = Wait-Until { $p = @(Sa-Pages $saMark 'nextup'); if ($p.Count) { $p } } -Seconds 15 -PollMs 300
        Start-Sleep -Milliseconds 2500
        $saAfter = Wait-Until { $x = Sa-Focus; if ((Sa-Card $x) -and $x.Size -gt $saMore) { $x } } -Seconds 10 -PollMs 300
        if (-not $saAfter) { $saAfter = Sa-Focus }
        Sa-Check $saCase 'R in the grid reads its rest again and the grid still goes past the row' (@($saAgain).Count -ge 1 -and @($saAgain)[0] -eq '0' -and (Sa-Card $saAfter) -and $saAfter.Size -gt $saMore) ("pages from: $(@($saAgain) -join ', '); $(Sa-Describe $saAfter)")
    }
    Sa-Home
}

# --- the film's More like this -----------------------------------------------------------------------------------------------------
$saCase = 'More like this'
# the library index saved on this PC, and its people pass over (the likeness reads the cast and directors)
$saIndex = Wait-Until {
    $d = Get-ChildItem -LiteralPath $DataDir -Recurse -Directory -Filter 'LibraryIndex' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($d) { $f = Get-ChildItem -LiteralPath $d.FullName -Filter '*.json' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1 }
    if ($f -and ([IO.File]::ReadAllText($f.FullName) -match '"Entries":\[\{')) { $true }
} -Seconds 120 -PollMs 1000
Sa-Check $saCase 'the library index is saved on this PC' ([bool]$saIndex)
[void](Wait-Until {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Where-Object { (Get-Content -LiteralPath $_.FullName -Encoding utf8 -Raw) -match 'Library index: the people pass read' }).Count
} -Seconds 60 -PollMs 1000)
Open-Library $fixture.movie.library
Open-Card $fixture.movie.name
[void](Wait-ItemPage $fixture.movie.name)
Start-Sleep -Milliseconds 2500
$saAt = Sa-OpenGrid 'See all More like this' 'More like this' 12 'click' $saCase
if ($saAt) {
    Shot 'seeall-4-similar'
    Sa-Check $saCase 'the grid goes past the row''s 12, from the library index, at most 100' ((Sa-Card $saAt) -and $saAt.Size -gt 12 -and $saAt.Size -le 100) (Sa-Describe $saAt)
    [void](Sa-End $saCase 13)
}
