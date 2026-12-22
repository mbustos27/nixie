# Nixie 1.21.1: on Silo, every poster on Collections and on a collection of more than 12 titles is drawn, though no address of theirs is
# known when the pages open (the owner's blank posters, 2026-12-21: an index's title has no picture address until its details are read).
# Against the fake server's silo-native profile only. Off-screen and silent (run-offscreen.ps1); any theme (NIXIE_LAYOUT).
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_COLLECTIONS='1'; $env:FAKESERVER_REAL_SHAPE='1'
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-1211-silo-posters.ps1
# The index is read, Nixie is closed, this run's saved pictures and their addresses are deleted, and Nixie starts again. Checks:
#   1. Collections, scrolled from top to bottom: every card and tile on screen has a picture (the fake's are gradients: many colors down
#      the middle; a card with none is flat);
#   2. a collection made by Nixie with more than 12 titles: the same;
#   3. there, the card given the keyboard before the pictures came still has it, and the page hasn't scrolled.
# Dot-sourced by drive.ps1: every name here starts with px / Px. ASCII only.
$pxPagesWere = $env:BK_PAGES; $env:BK_PAGES = 'none'
. (Join-Path $PSScriptRoot 'then-174-back.ps1')   # its helpers only (Bk-Cards, Bk-Take, Bk-Focus, Bk-Px)
$env:BK_PAGES = $pxPagesWere
Add-Type -AssemblyName System.Drawing

function Px-Tiles {
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($bkA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))) |
        Where-Object { $_.Cached.Name -match ', made by Nixie, ' }
}
# the colors down a line of a picture, brightness steps apart: a gradient has many, a flat card one or two
function Px-Colors($Bmp, [int]$X, [int]$Top, [int]$Bottom) {
    $seen = @{}
    for ($y = [Math]::Max(0, $Top); $y -lt [Math]::Min($Bmp.Height, $Bottom); $y += 2) { $c = $Bmp.GetPixel($X, $y); $seen["$($c.R),$($c.G),$($c.B)"] = 1 }
    $seen.Count
}
# the pictures on screen now, wholly in the window: each one's name and its colors (the least of a cover's four posters)
function Px-Look([string]$Shot, [switch]$Tiles) {
    Shot $Shot
    $file = Get-ChildItem $Out -Recurse -Filter "*$Shot*.png" | Sort-Object LastWriteTime | Select-Object -Last 1
    $win = $bkA::FromHandle($script:hwnd).Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap $file.FullName
    try {
        foreach ($e in @(Bk-Cards) + $(if ($Tiles) { @(Px-Tiles) } else { @() })) {
            $r = $e.Cached.BoundingRectangle
            if ($e.Cached.IsOffscreen -or $r.IsEmpty -or $r.Width -lt 60 -or $r.Top -lt $win.Top + 60 -or $r.Bottom -gt $win.Bottom - 4 -or $r.Left -lt $win.Left -or $r.Right -gt $win.Right - 4) { continue }
            $x = $r.X - $win.X; $y = $r.Y - $win.Y
            $made = $e.Cached.ControlType -eq [System.Windows.Automation.ControlType]::Button
            $n = if ($made) {
                $h = [Math]::Min($r.Height, $r.Width * 1.5)   # the cover is the tile's top, four posters
                (@(0.25, 0.75) | ForEach-Object { $fx = $_; @(0.08, 0.55) | ForEach-Object { Px-Colors $bmp ([int]($x + $r.Width * $fx)) ([int]($y + $h * $_)) ([int]($y + $h * ($_ + 0.3))) } } | Measure-Object -Minimum).Minimum
            } else { Px-Colors $bmp ([int]($x + $r.Width * 0.5)) ([int]($y + $r.Height * 0.08)) ([int]($y + $r.Height * 0.5)) }
            [pscustomobject]@{ Name = $e.Cached.Name; Colors = [int]$n; Tile = $made }
        }
    } finally { $bmp.Dispose() }
}
# the page from top to bottom, a screen at a time: name -> its colors, the most seen
function Px-Page([string]$Shot, [switch]$Tiles) {
    $all = @{}
    $last = -1
    for ($i = 0; $i -lt 14; $i++) {
        foreach ($p in @(Px-Look "$Shot-$i" -Tiles:$Tiles)) { if (-not $all.ContainsKey($p.Name) -or $all[$p.Name] -lt $p.Colors) { $all[$p.Name] = $p.Colors } }
        $pct = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, [Math]::Min(100, ($i + 1) * 100 / 13))
        if ($pct -eq $last -or $pct -lt 0) { break }
        $last = $pct
        Start-Sleep -Milliseconds 1200
    }
    $all
}
$pxFlat = 6
function Px-Say($All) { "$($All.Count) looked at; blank: $((@($All.GetEnumerator() | Where-Object { $_.Value -lt $pxFlat } | ForEach-Object { "$($_.Key) ($($_.Value))" }) | Select-Object -First 12) -join ' | ')" }

# the index read, then a start that knows no address
$pxRead = Wait-Until { @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Where-Object { Select-String -LiteralPath $_.FullName -Pattern 'Library index: \d+ titles in' -Quiet }).Count -gt 0 } -Seconds 180 -PollMs 1000
Check 'silo posters: the index is read' ([bool]$pxRead)
Start-Sleep -Seconds 6
Step-Close 'relaunch'
$pxArt = Join-Path $DataDir 'SiloArt'
$pxHad = Test-Path -LiteralPath $pxArt
if ($pxHad) { Remove-Item -LiteralPath $pxArt -Recurse -Force }
Check "silo posters: this run's saved pictures and addresses deleted" ($pxHad -and -not (Test-Path -LiteralPath $pxArt))
$script:navPane = $null
Start-App 'relaunch_window_ms'
$pxShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
if (-not $pxShell) { throw 'no shell after the relaunch' }
$script:navPane = $pxShell; $script:page = 'home'
Start-Sleep -Seconds 3

# the biggest collection made by Nixie, opened first from a page whose answers are held: its cards are blank when the keyboard comes
Open-Library 'Collections'
$pxTile = Wait-Until { @(Px-Tiles | Where-Object { $_.Cached.Name -match 'made by Nixie' }) | Select-Object -First 1 } -Seconds 40 -PollMs 400
Check 'silo posters: Collections shows collections made by Nixie' ([bool]$pxTile)
Start-Sleep -Seconds 8
$pxAll = Px-Page 'silo-posters-collections' -Tiles
Check 'silo posters: Collections draws every poster and cover' ($pxAll.Count -ge 10 -and @($pxAll.Values | Where-Object { $_ -lt $pxFlat }).Count -eq 0) (Px-Say $pxAll)

$pxBig = Px-Tiles | Where-Object { $_.Cached.Name -like 'Unfinished series, made by Nixie*' } | Select-Object -First 1   # 28 shows
if (-not $pxBig) { Check 'silo posters: Collections has Unfinished series' $false; return }
[void](Invoke-Server '/__harness/latency' 'POST' @{ default = 8000; rules = @() })
[void](Invoke-Element $pxBig)
$pxCards = Wait-Until { $c = @(Bk-Cards | Where-Object { [int]$_.GetCurrentPropertyValue($bkIds::SizeOfSetProperty) -gt 12 }); if ($c.Count -gt 12) { $c } } -Seconds 40 -PollMs 200
$pxCount = if ($pxCards) { [int]$pxCards[0].GetCurrentPropertyValue($bkIds::SizeOfSetProperty) } else { 0 }
Check 'silo posters: a collection of more than 12 titles opens with its cards' ([bool]$pxCards) "$(@($pxCards).Count) made of $pxCount"
if (-not $pxCards) { [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @() }); return }
# the lowest card seen blank takes the keyboard (the last card may have its poster already), and is blank still once it has it
$pxTo = Px-Look 'silo-posters-opened' | Where-Object { $_.Colors -lt $pxFlat } | Select-Object -Last 1
$pxCard = if ($pxTo) { $pxCards | Where-Object { $_.Cached.Name -eq $pxTo.Name } | Select-Object -First 1 }
if ($pxCard) { Bk-Take $pxCard }
$pxHadIt = Bk-Focus; $pxWasAt = Bk-Px
$pxFirst = @(Px-Look 'silo-posters-held')
$pxBlank = @($pxFirst | Where-Object { $_.Colors -lt $pxFlat })
Check 'silo posters: (the card given the keyboard is blank)' ($pxCard -and $pxHadIt -and @($pxBlank | Where-Object { $_.Name -eq $pxHadIt.Name }).Count -ge 1) "$($pxBlank.Count) of $($pxFirst.Count) blank; given to $(Bk-Describe $pxHadIt)"
[void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @() })
Start-Sleep -Seconds 16
$pxNow = Bk-Focus; $pxNowAt = Bk-Px
Check 'silo posters: the card with the keyboard keeps it as the pictures come' ($pxHadIt -and $pxNow -and $pxNow.Name -eq $pxHadIt.Name) "before $(Bk-Describe $pxHadIt); after $(Bk-Describe $pxNow)"
Check 'silo posters: the page did not scroll' ([Math]::Abs($pxNowAt - $pxWasAt) -le 2) "$pxWasAt -> $pxNowAt px"
$pxGot = @(Px-Look 'silo-posters-came' | Where-Object { $pxNow -and $_.Name -eq $pxNow.Name -and $_.Colors -ge $pxFlat }).Count
Check 'silo posters: ... and that card has its poster now' ($pxGot -ge 1)
[void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0); Start-Sleep -Milliseconds 1200
$pxAll = Px-Page 'silo-posters-collection'
Check 'silo posters: a collection of more than 12 titles draws every poster' ($pxAll.Count -eq $pxCount -and @($pxAll.Values | Where-Object { $_ -lt $pxFlat }).Count -eq 0) "of $pxCount; $(Px-Say $pxAll)"
