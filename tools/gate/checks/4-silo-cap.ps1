# The basics gate's Silo profile (Nixie 1.10, class 4, owner silo): Silo's 1,000-row cap on a page (jellycompat-api.md 267-284:
# a Limit over 1,000 gets 1,000, TotalRecordCount stays the whole count), against the fake server's silo profile at that cap with
# a 2,500-film library ("Archive", FAKESERVER_BIG_LIBRARY=2500), never a real server. A library read past the cap with no hole:
#   1. the library index's first read: the titles pass's pages of every library, as the app logged each one ("Library index:
#      titles page of library L from S: C titles"), lie end to end from 0 (no hole, no title read twice), no page over the cap,
#      the Archive's pages hold its 2,500 titles, and the index holds every film and show the server has;
#   2. what the user sees: Libraries > Archive, End takes the keyboard to its last title by name, the card in view (the library
#      page's own pages past 1,000).
#   NIXIE_FAKE_PROFILE=silo FAKESERVER_BIG_LIBRARY=2500; run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-silo-cap.ps1
# Dot-sourced by drive.ps1: every name here starts with gc / Gc. ASCII only.
$gcId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-cap' }
$gcCap = 1000
$gcBig = @($fixture.big) | Where-Object { $_ -and $_.count } | Select-Object -First 1
function Gc-Lines([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}
if (-not $gcBig -or $gcBig.count -le $gcCap) { Check "${gcId}: the fake server has a library past the cap (FAKESERVER_BIG_LIBRARY over $gcCap)" $false "$(if ($gcBig) { $gcBig.count } else { 'none' })"; return }

# ---- 1. the index's pages, end to end --------------------------------------------------------------------------------------
$gcDone = Wait-Until { Gc-Lines 'Library index: \d+ titles in \d+ libraries' | Select-Object -First 1 } -Seconds 240 -PollMs 1000
$gcTitles = if ($gcDone -match 'Library index: (\d+) titles in (\d+) libraries') { [int]$Matches[1] } else { -1 }
$gcPages = @(Gc-Lines 'Library index: titles page of library \d+ from \d+: \d+ titles' | ForEach-Object {
        if ($_ -match 'titles page of library (\d+) from (\d+): (\d+) titles') { [pscustomobject]@{ Library = [int]$Matches[1]; Start = [int]$Matches[2]; Count = [int]$Matches[3] } }
    })
$gcLibraries = @($gcPages | Group-Object Library | ForEach-Object {
        $next = 0; $holes = New-Object System.Collections.Generic.List[string]
        foreach ($p in @($_.Group | Sort-Object Start)) {
            if ($p.Start -gt $next) { $holes.Add("rows $next-$($p.Start - 1) never read") }
            elseif ($p.Start -lt $next) { $holes.Add("rows $($p.Start)-$($next - 1) read twice") }
            $next = [Math]::Max($next, $p.Start + $p.Count)
        }
        [pscustomobject]@{ Library = [int]$_.Name; Pages = $_.Count; Read = $next; Most = ($_.Group | Measure-Object Count -Maximum).Maximum; Holes = $holes.ToArray() }
    })
$gcArchive = $gcLibraries | Where-Object { $_.Read -eq $gcBig.count } | Select-Object -First 1
$gcHoles = @($gcLibraries | Where-Object { $_.Holes.Count } | ForEach-Object { "library $($_.Library): $($_.Holes -join ', ')" })
$gcOver = @($gcLibraries | Where-Object { $_.Most -gt $gcCap })
Say ("${gcId}: the titles pass, {0} pages: {1}" -f $gcPages.Count, (($gcLibraries | ForEach-Object { "library $($_.Library) $($_.Read) titles in $($_.Pages) pages (at most $($_.Most))" }) -join '; '))
Check ("{0}: the index read {1}'s {2:N0} titles past the {3:N0}-row cap, page after page" -f $gcId, $gcBig.name, [int]$gcBig.count, $gcCap) ([bool]$gcArchive -and $gcArchive.Pages -ge 3) `
    $(if ($gcArchive) { "$($gcArchive.Pages) pages: $((@($gcPages | Where-Object { $_.Library -eq $gcArchive.Library } | Sort-Object Start | ForEach-Object { "$($_.Start)+$($_.Count)" })) -join ', ')" } else { "no library read to $($gcBig.count): $(($gcLibraries | ForEach-Object { $_.Read }) -join ', ')" })
Check "${gcId}: every library's pages lie end to end (no hole, no title read twice), none over the cap" ($gcLibraries.Count -ge 2 -and $gcHoles.Count -eq 0 -and $gcOver.Count -eq 0) `
    "$(if ($gcHoles) { $gcHoles -join '; ' } else { 'no hole' }); over the cap: $($gcOver.Count)"
$gcHas = [int]$fixture.counts.movie + [int]$fixture.counts.series
Check "${gcId}: the index holds every film and show the server has" ($gcTitles -eq $gcHas) "index $gcTitles, the server $gcHas"

# ---- 2. what the user sees: the library's last title by End ---------------------------------------------------------------
Open-Library $gcBig.name
$gcFirst = Wait-Until { Find-MediaCard $gcBig.first } -Seconds 30 -PollMs 250
if ($gcFirst) {
    [void][OffscreenUi]::SetFocus($gcFirst)
    Start-Sleep -Milliseconds 600
    $gcAt = Get-Date
    Key 0x23   # End
    $gcLast = Wait-Until { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f -and ($f | ConvertFrom-Json).name -like "$($gcBig.last)*") { $f } } -Seconds 30 -PollMs 300
    $gcMs = [int]((Get-Date) - $gcAt).TotalMilliseconds
    Start-Sleep -Milliseconds 800
    $gcCard = Find-MediaCard $gcBig.last
    $gcR = if ($gcCard) { $gcCard.Current.BoundingRectangle } else { $null }
    $gcIn = $gcR -and -not $gcCard.Current.IsOffscreen -and -not $gcR.IsEmpty -and $gcR.Top -ge 0
    Check "${gcId}: $($gcBig.name): End takes the keyboard to its last title by name, in view" ([bool]$gcLast -and $gcIn) `
        "the keyboard on the last after $gcMs ms: $([bool]$gcLast); its card $(if ($gcR) { "at $([int]$gcR.X),$([int]$gcR.Y) $([int]$gcR.Width)x$([int]$gcR.Height)" } else { 'not drawn' }); last '$($gcBig.last)'"
    Shot 'silo-cap-end'
}
else { Check "${gcId}: $($gcBig.name) shows its first title" $false $gcBig.first }
