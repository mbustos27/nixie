# The basics gate (Nixie 1.16.1, Collections' first read): on a first read of a real-sized library the server's own collections show
# first and Tonight's pick comes seconds later (it waits for the whole index). What the user sees must not jump:
#   1. the "Collections" heading stays whole under the top bar for the whole read (it was cut about 50 px while the read ran: the first tile
#      took the keyboard and scrolled the page)
#   2. a collection tile the user has scrolled to stays where it is when the pick and its rows arrive (the pick's space is kept from the start,
#      and the page is scrolled by what the rows added above)
# Against the fake server's Jellyfin profile with box sets (FAKESERVER_COLLECTIONS) and 25,000 titles; never a real server. A -Then script of
# run-offscreen.ps1 (manifest collections1161.psd1). Dot-sourced by drive.ps1: every name here starts with c1161. ASCII only.
$c1161Common = Join-Path $PSScriptRoot '..\gate-common.ps1'
. $c1161Common
$c1161A = [System.Windows.Automation.AutomationElement]
function C1161-Play { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'Play ', '') }
# the page's scroller (the largest vertically scrollable element) as a percent, 0 when it is at its top
function C1161-PageScrolledPercent {
    $best = $null
    foreach ($sc in @([OffscreenUi]::ScrollState($script:hwnd, $script:ui.Id))) { $q = $sc -split '\|'; if ($q.Count -lt 7 -or $q[6] -ne 'True') { continue }; $rc = $q[2] -split ',' | ForEach-Object { [double]$_ }; if (-not $best -or $rc[2] * $rc[3] -gt $best.Area) { $best = [pscustomobject]@{ Area = $rc[2] * $rc[3]; V = [double]$q[4] } } }
    if ($best) { $best.V } else { -1 }
}
function C1161-Tiles {
    # a tile of the rows under the heading: a list item or a button (a collection's tile is a button in a row), below the heading
    $or = New-Object System.Windows.Automation.OrCondition((New-Object System.Windows.Automation.PropertyCondition($c1161A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)), (New-Object System.Windows.Automation.PropertyCondition($c1161A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $or) |
        Where-Object { -not $_.Cached.IsOffscreen -and $_.Cached.Name -match 'collection|made by Nixie|playlist' -and $_.Cached.BoundingRectangle.Y -gt 140 -and $_.Cached.BoundingRectangle.Width -gt 100 } | Sort-Object { $_.Cached.BoundingRectangle.Y })
}

$c1161Size = Set-GateSize '1280x720'   # a window the first read's page can scroll in
Open-Nav 'Collections'
[void](Wait-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo -Seconds 30)
$c1161Bk = Find-Ui -Name 'Back' -Type 'Button'
$c1161Bar = if ($c1161Bk) { $rb = [OffscreenUi]::RectOf($c1161Bk); $rb.Y + $rb.Height } else { 0 }
$c1161Scrolled = $null; $c1161Samples = 0; $c1161HeadMin = [double]::MaxValue; $c1161Cut = @(); $c1161Anchor = $null; $c1161Y0 = $null; $c1161TileAt = $null
$c1161T0 = Get-Date
$c1161End = $c1161T0.AddSeconds(120)
while ((Get-Date) -lt $c1161End) {
    if (C1161-Play) { break }
    $h = Find-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo
    if ($h -and $null -eq $c1161Scrolled) { $hr = [OffscreenUi]::RectOf($h); $c1161Samples++; if ($hr.Y -lt $c1161HeadMin) { $c1161HeadMin = $hr.Y }; if ($hr.Y -lt $c1161Bar) { $c1161Cut += "y $($hr.Y) under the bar's bottom $c1161Bar" } }
    if (-not $c1161Anchor) { $t = @(C1161-Tiles); if ($t.Count -gt 0) { $c1161Anchor = "$($t[0].Cached.Name)"; $c1161Y0 = [double]$t[0].Cached.BoundingRectangle.Y; $c1161TileAt = [int]((Get-Date) - $c1161T0).TotalMilliseconds } }
    # three seconds after the first tile: the user scrolls down to look at the collections (UI Automation's scroll: no key, no click)
    if ($c1161Anchor -and $null -eq $c1161Scrolled -and ((Get-Date) - $c1161T0).TotalMilliseconds -gt $c1161TileAt + 3000) {
        # (a busy PC lays the page out late: tried again until the scroller moves, 8 s at most)
        foreach ($try in 1..8) {
            [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 100)
            Start-Sleep -Milliseconds 700
            $c1161Scrolled = C1161-PageScrolledPercent
            if ($c1161Scrolled -gt 0) { break }
        }
        $t = @(C1161-Tiles)
        if ($t.Count -gt 0) { $c1161Anchor = "$($t[0].Cached.Name)"; $c1161Y0 = [double]$t[0].Cached.BoundingRectangle.Y }
    }
    Start-Sleep -Milliseconds 150
}
$c1161PickAt = [int]((Get-Date) - $c1161T0).TotalMilliseconds
$c1161Pick = [bool](C1161-Play)
Start-Sleep -Milliseconds 1500   # the pick's arrival settles (its focus, the page's top)
$c1161Shift = $null
# (1.23.9) the tile is told by its title and kind ("Coming of age, made by Nixie"), not its whole name: since Made by Nixie's first rows
# come from the index's pages so far, a tile's counts ("2,456 titles") grow while the read runs, and the whole name never matched again
# ("moved Infinity px" with the tile where it was)
function C1161-Key([string]$Name) { (@($Name -split ', ') | Select-Object -First 2) -join ', ' }
if ($c1161Anchor) { $an = @(C1161-Tiles) | Where-Object { (C1161-Key "$($_.Cached.Name)") -eq (C1161-Key $c1161Anchor) } | Select-Object -First 1; $c1161Shift = if ($an) { [double]$an.Cached.BoundingRectangle.Y - $c1161Y0 } else { [double]::PositiveInfinity } }
Say "first read: a collection tile seen after $c1161TileAt ms, the pick after $c1161PickAt ms"
Check 'collections1161: the pick arrives after the server''s collections were on screen (the read this check is about)' ($c1161Pick -and $c1161Anchor -and $c1161PickAt -gt $c1161TileAt + 500) "tile '$c1161Anchor' at $c1161TileAt ms, pick at $c1161PickAt ms (pick: $c1161Pick)"
Check 'collections1161: the "Collections" heading is never cut under the top bar during the first read' ($c1161Samples -gt 0 -and $c1161Cut.Count -eq 0) "$c1161Samples samples; top bar's bottom $c1161Bar; lowest heading y $c1161HeadMin; $($c1161Cut | Select-Object -First 2)"
Check 'collections1161: the page was scrolled to the collections while the read ran' ($null -ne $c1161Scrolled -and $c1161Scrolled -gt 0) "scrolled to $c1161Scrolled %"
Check 'collections1161: the collection tile the user is looking at does not move when the pick and its rows arrive (within 3 px)' ($null -ne $c1161Shift -and [math]::Abs($c1161Shift) -le 3) "tile '$c1161Anchor' at y $c1161Y0 after the scroll; moved $c1161Shift px"
Shot 'collections1161-after'
[void](Set-GateSize 'max')
