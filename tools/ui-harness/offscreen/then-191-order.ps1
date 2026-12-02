# Nixie 1.9.1 (order): what a Made by Nixie collection opens in. For the first tile of each row of the Collections page
# (Categories, Franchises, Keywords, Awards), opened with Enter: the Order button's name and the first cards' names; Back.
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-191-order.ps1
# with FAKESERVER_COLLECTIONS=1, FAKESERVER_FRANCHISES190=1 and FAKESERVER_BIG_LIBRARY=25000. ASCII only. The helpers are
# then-190-collections.ps1's (its lines up to the Categories row).
# C190-. ASCII only.

$env:BK_PAGES = 'none'
. (Join-Path $PSScriptRoot 'then-174-back.ps1')   # its helpers only (Bk-Take, Bk-Focus, Bk-OpenFocused, Bk-Measure)
. (Join-Path $PSScriptRoot '..\..\gate\gate-common.ps1')
$c190Id = "o191"
$c190Theme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$c190Sizes = @(Get-GateSizes)
if ($c190Sizes.Count -eq 0) { $c190Sizes = @('1920x1080') }
$c190Dash = [string][char]0x2013
$c190A = [System.Windows.Automation.AutomationElement]
$c190Button = New-Object System.Windows.Automation.PropertyCondition($c190A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$c190Size = ''

function C190-Check([string]$What, [bool]$Ok, [string]$Detail = '') {
    $where = if ($script:c190Size) { "$c190Theme, $($script:c190Size)" } else { $c190Theme }
    Check "$c190Id [$where]: $What" $Ok $Detail
}
# the list of a row (ShelfRow names its list after the row's title), in or out of view
function C190-List([string]$Row) { Find-Ui -Name $Row -Type 'List' -OffscreenToo }
# a row's tiles (its list's buttons named "..., made by Nixie, ..."), left to right
function C190-Tiles([string]$Row) {
    $list = C190-List $Row
    if (-not $list) { return @() }
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $c190Button) | Where-Object { try { $_.Current.Name -like '*, made by Nixie, *' } catch { $false } } |
        Sort-Object { $_.Current.BoundingRectangle.X })
}
function C190-Rect($Element) { try { $Element.Current.BoundingRectangle } catch { [System.Windows.Rect]::Empty } }
function C190-OnScreen($Element) {
    if (-not $Element) { return $false }
    try {
        $r = $Element.Current.BoundingRectangle
        $w = $c190A::FromHandle($script:hwnd).Current.BoundingRectangle
        -not $Element.Current.IsOffscreen -and $r.Width -gt 0 -and $r.Left -ge $w.Left - 1 -and $r.Right -le $w.Right + 1 -and $r.Bottom -le $w.Bottom + 1
    } catch { $false }
}
# the element with the keyboard's name (the tile, or one it is in)
function C190-FocusName { $f = Bk-Retry { Bk-Focus } 5 200; if ($f) { $f.Name } else { '' } }
# the page scrolled until a row's list is wholly in view (below the top bar)
function C190-ShowRow([string]$Row) {
    $w = $c190A::FromHandle($script:hwnd).Current.BoundingRectangle
    foreach ($pct in @(-1) + @(0..20 | ForEach-Object { $_ * 5 })) {
        if ($pct -ge 0) { [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $pct); Start-Sleep -Milliseconds 350 }
        $l = C190-List $Row
        if ($l) { $r = C190-Rect $l; if ($r.Height -gt 0 -and $r.Top -ge $w.Top + 56 -and $r.Bottom -le $w.Bottom - 2) { return $l } }
    }
    C190-List $Row
}
function C190-OpenCollections {
    Open-Nav 'Collections'
    [void](Wait-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo -Seconds 20)
}
function C190-Log([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}


C190-OpenCollections
$c191Deadline = (Get-Date).AddSeconds(300)
while ((Get-Date) -lt $c191Deadline -and -not ((C190-Log 'Library index: \d+ titles in \d+ libraries').Count -and (C190-List 'Categories'))) { Start-Sleep -Milliseconds 700 }
Start-Sleep -Seconds 3
foreach ($c191Row in @('Categories', 'Franchises', 'Keywords', 'Awards')) {
    [void](C190-ShowRow $c191Row)
    $c191Tiles = @(C190-Tiles $c191Row)
    if (-not $c191Tiles.Count) { C190-Check "$c191Row row has a tile to open" $false 'no row or no tile'; continue }
    $c191Name = ($c191Tiles[0].Current.Name -split ', made by Nixie, ')[0]
    Bk-Take $c191Tiles[0]
    Key 0x0D
    [void](Wait-Ui -Id 'TitleText' -Name $c191Name -OffscreenToo -Seconds 20)
    [void](Wait-Until { Find-Ui -Id 'OrderButton' -OffscreenToo } -Seconds 20 -PollMs 300)
    Start-Sleep -Milliseconds 1500
    $c191Order = Find-Ui -Id 'OrderButton' -OffscreenToo
    $c191Dir = Find-Ui -Id 'DirectionButton' -OffscreenToo
    $c191Cards = @(Bk-Cards | ForEach-Object { try { $_.Current.Name } catch { '' } } | Select-Object -First 6)
    C190-Check "$c191Row first tile '$c191Name' page" $true ("order='$(if ($c191Order) { $c191Order.Current.Name })'; direction='$(if ($c191Dir) { $c191Dir.Current.Name })'; first cards: $($c191Cards -join ' | ')")
    Shot (Safe-Name "o191-$($c191Row.ToLowerInvariant())")
    Key 0xA6
    [void](Wait-Until { C190-List $c191Row } -Seconds 15 -PollMs 300)
}
