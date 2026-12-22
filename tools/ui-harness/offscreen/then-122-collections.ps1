# Nixie 1.22: on a Silo whose box sets are off, Collections has franchises made from the titles, each with its Next in, and Home's first
# cards come as soon as before. Against the fake server's silo-native profile only. Off-screen and silent (run-offscreen.ps1).
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_SILO='{"native_box_sets":"off"}'; $env:FAKESERVER_BIG_LIBRARY='25000'
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-122-collections.ps1
#   $env:C122_STARTS='3': only Home's start, that many times (an older build's, to compare)
# Dot-sourced by drive.ps1: every name here starts with c122 / C122-. ASCII only.
$c122PagesWere = $env:BK_PAGES; $env:BK_PAGES = 'none'
. (Join-Path $PSScriptRoot 'then-174-back.ps1')   # its helpers only
$env:BK_PAGES = $c122PagesWere
$c122Theme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
function C122-Tiles([string]$Like) {
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($bkA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))) | Where-Object { $_.Cached.Name -match $Like }
}
$c122Read = Wait-Until { @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Where-Object { Select-String -LiteralPath $_.FullName -Pattern 'Library index: \d+ titles in' -Quiet }).Count -gt 0 } -Seconds 240 -PollMs 1000
Check "collections122 [$c122Theme]: the index is read" ([bool]$c122Read)
Start-Sleep -Seconds 6

# Home from a cold start with everything saved: the process started to the first cards
$c122Times = @(for ($c122I = 0; $c122I -lt $(if ($env:C122_STARTS) { [int]$env:C122_STARTS } else { 1 }); $c122I++) {
    Step-Close 'relaunch'
    $script:navPane = $null
    Start-Sleep -Seconds 2
    $c122At = [DateTime]::UtcNow
    Start-App 'relaunch_window_ms'
    if (Wait-Until { $n = [OffscreenUi]::CountByClass($script:hwnd, $script:ui.Id, @('BaseItemDtoCard', 'EditorialPoster', 'EditorialStill')); ($n['BaseItemDtoCard'] + $n['EditorialPoster'] + $n['EditorialStill']) -gt 0 } -Seconds 60 -PollMs 50) { [int]([DateTime]::UtcNow - $c122At).TotalMilliseconds } else { -1 }
    $script:navPane = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
    Start-Sleep -Seconds 4
})
$script:page = 'home'
Say "collections122 [$c122Theme]: Home's first cards after the start: $($c122Times -join ', ') ms"
Check "collections122 [$c122Theme]: Home's first cards came" (@($c122Times | Where-Object { $_ -lt 0 }).Count -eq 0) "$($c122Times -join ', ') ms"
if ($env:C122_STARTS) { return }

Open-Library 'Collections'
$c122Got = Wait-Until { @(C122-Tiles 'made by Nixie').Count -ge 4 } -Seconds 60 -PollMs 400
Check "collections122 [$c122Theme]: Collections shows collections made by Nixie" ([bool]$c122Got)
Start-Sleep -Seconds 6
$c122Names = @{}
for ($c122I = 0; $c122I -le 12; $c122I++) {
    foreach ($t in @(C122-Tiles 'made by Nixie')) { $c122Names["$($t.Cached.Name)"] = 1 }
    if ($c122I -in 0, 2, 4, 6, 8, 10, 12) { Shot "collections122-$c122Theme-$c122I" }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, [Math]::Min(100, ($c122I + 1) * 100 / 12)); Start-Sleep -Milliseconds 1000
}
$c122Fr = @($c122Names.Keys | Where-Object { $_ -match 'made by Nixie, franchise' })
$c122Next = @($c122Names.Keys | Where-Object { $_ -match '^Next in ' })
Check "collections122 [$c122Theme]: Franchises, with the server's box sets off" ($c122Fr.Count -ge 1) "$($c122Fr.Count): $(($c122Fr | Select-Object -First 4) -join ' | ')"
Check "collections122 [$c122Theme]: a franchise's Next in" ($c122Next.Count -ge 1) "$($c122Next.Count): $(($c122Next | Select-Object -First 4) -join ' | ')"

$c122Tile = C122-Tiles 'made by Nixie, franchise' | Select-Object -First 1
if ($c122Tile) {
    [void](Invoke-Element $c122Tile)
    $c122Cards = Wait-Until { $c = @(Bk-Cards); if ($c.Count -ge 2) { $c } } -Seconds 30 -PollMs 300
    Start-Sleep -Seconds 3
    Shot "collections122-$c122Theme-franchise"
    Check "collections122 [$c122Theme]: a franchise opens with its films" ([bool]$c122Cards) "$(@($c122Cards).Count) films: $((@($c122Cards) | ForEach-Object { ($_.Cached.Name -split ',')[0] } | Select-Object -First 5) -join ' | ')"
}
