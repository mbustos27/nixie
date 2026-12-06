# The basics gate (Nixie 1.12.2, the Cinematic hunt's F5): the library's top at laptop sizes. At 1280 x 720 (a 1080p laptop at
# 150 %) Cinematic's preview stage was cut to a third of the page (1.4.0's cap): the presets and the A to Z sat over the lower half
# of its Play and More info, and a click on Play landed on "All". At each size the library is opened from the top bar, and the
# stage's Play, More info and heart, the presets "All" and "Unwatched" and the A to Z's "A" are each on screen, inside the window,
# and none overlaps another. Dot-sourced by drive.ps1 (Kind then); GATE_SIZES gives the sizes.
. (Join-Path $PSScriptRoot '..\gate-common.ps1')

$lfId = if ($env:GATE_ID) { $env:GATE_ID } else { 'library-fit' }
$lfTheme = Get-GateTheme
# what must be drawn (a missing one fails) and what may be (the heart and Unwatched: checked when shown)
$lfWant = [ordered]@{
    'Play' = @{ Id = 'PlayButton'; Must = $true }
    'More info' = @{ Id = 'MoreInfoButton'; Must = $true }
    'the heart' = @{ Id = 'FavoriteButton'; Must = $false }
    # Cinematic's sections are its own tab strip's TabItems, named "All titles, 320" and "Unwatched, 12 titles" (no Preset-* id)
    'All' = @{ Name = 'All titles'; Type = 'TabItem'; Contains = $true; Must = $true }
    'Unwatched' = @{ Name = 'Unwatched,'; Type = 'TabItem'; Contains = $true; Must = $false }
    'A' = @{ Name = 'Jump to A'; Must = $true }
}

function Lf-Rect($Element) {
    if (-not $Element) { return $null }
    $b = $Element.Current.BoundingRectangle
    if ($b.IsEmpty -or $Element.Current.IsOffscreen -or $b.Width -lt 4 -or $b.Height -lt 4) { return $null }
    $b
}

$lfFirst = $true
foreach ($lfSize in @(Get-GateSizes)) {
    $st = Set-GateSize $lfSize
    if ($lfFirst) { Open-Nav 'Movies'; $lfFirst = $false } else { Open-Nav 'Home'; Start-Sleep -Seconds 2; Open-Nav 'Movies' }
    $script:page = 'library'
    [void](Wait-Ui -Name 'All titles' -Type 'TabItem' -Contains -Seconds 20)
    [void](Wait-Ui -Id 'MoreInfoButton' -Seconds 15)
    Start-Sleep -Seconds 3   # the stage's words drawn: its row follows their height
    $client = [GateWindow]::ClientOnScreen($script:hwnd)
    $rects = [ordered]@{}
    $bad = New-Object System.Collections.Generic.List[string]
    foreach ($n in $lfWant.Keys) {
        $w = $lfWant[$n]
        $e = if ($w.Id) { Find-Ui -Id $w.Id } elseif ($w.Type) { Find-Ui -Name $w.Name -Type $w.Type -Contains:([bool]$w.Contains) } else { Find-Ui -Name $w.Name }
        $r = Lf-Rect $e
        if (-not $r) { if ($w.Must) { $bad.Add("$n not on screen") }; continue }
        if ($r.Left -lt $client[0] - 1 -or $r.Top -lt $client[1] - 1 -or $r.Right -gt $client[2] + 1 -or $r.Bottom -gt $client[3] + 1) {
            $bad.Add(("{0} outside the window ({1:0},{2:0} {3:0}x{4:0}; client {5})" -f $n, $r.Left, $r.Top, $r.Width, $r.Height, ($client -join ',')))
        }
        $rects[$n] = $r
    }
    $names = @($rects.Keys)
    for ($i = 0; $i -lt $names.Count; $i++) {
        for ($j = $i + 1; $j -lt $names.Count; $j++) {
            $a = $rects[$names[$i]]; $b = $rects[$names[$j]]
            $ow = [Math]::Min($a.Right, $b.Right) - [Math]::Max($a.Left, $b.Left)
            $oh = [Math]::Min($a.Bottom, $b.Bottom) - [Math]::Max($a.Top, $b.Top)
            if ($ow -gt 2 -and $oh -gt 2) { $bad.Add(("{0} overlaps {1} ({2:0} x {3:0} px)" -f $names[$i], $names[$j], $ow, $oh)) }
        }
    }
    $gap = if ($rects['Play'] -and $rects['All']) { [int]($rects['All'].Top - $rects['Play'].Bottom) } else { $null }
    Shot "library-fit-$lfSize"
    Check "$lfId [$lfTheme, $lfSize]: the library's stage (Play, More info, the heart), its presets and its A to Z each on screen, inside the window, none overlapping" `
        ($bad.Count -eq 0) ("{0}; Play's bottom to All's top {1} px{2}" -f (Format-GateSize $st), $(if ($null -ne $gap) { $gap } else { '?' }), $(if ($bad.Count) { ': ' + ($bad -join '; ') }))
}
