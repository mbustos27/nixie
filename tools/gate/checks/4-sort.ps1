# The basics gate (Nixie 1.12.5; the owner, 2026-12-08: the window froze for about 35 s right after a sort was picked on a library
# page, in Editorial, on a native Silo sign-in, with 191,000 titles in the library index). A sort picked on the Archive at real scale
# (FAKESERVER_BIG_LIBRARY=152800 films, its pages still coming; FAKESERVER_BIG_SHOWS=37700 more titles in the index, whose reads run
# behind) never holds the window, against the fake server only (its Jellyfin profile, or its silo-native profile with
# NIXIE_FAKE_PROFILE=silo-native; never a real server nor the local Silo QA server):
#   1. while the pages come ("Loading..."): Sort and its menu by a click's way (UI Automation's Invoke), Date added: the new order is in
#      within ST_LAND_MS (1500) ms of the pick by the app's own clock (its "[library] sorted by ... in <ms> ms" line, from the menu's click
#      to the grid in the new order; the harness's time from its Invoke is said too: UI Automation's Invoke of a menu item takes about
#      2 s to reach the app even on an idle window); the first cards in view (UI Automation) are in it within ST_SHOWN_MS (6000); the
#      dev build's frame clock from the pick for ST_WATCH_S (25) s: no frame over ST_LONGEST_MS (3000);
#      Sort says Date added, newest first. The frames over 50 ms and the [freeze] lines are said, not judged: in a dev build on a shared
#      machine they are the collector's (a 1.5 GB heap, blocking gen-2 collections near 90% memory load) and the loading's own (stalls
#      of 0.5 to 0.8 s every 3 s or so with no sort, in title order too), not the sort's. Before the fix (e0425e50) the window held 1 to 3
#      s every 2 s from 30,000 titles, and the pages weren't all in after 300 s;
#   1b. the keyboard on a card in view while the pages still fold in: after the next fold (the grid's titles said anew at once, every
#      card drawn again) the keyboard is still on that card. Inside 1's watch, as soon as the new order's first cards show (a user's
#      sort, then the arrow keys): the folds come every few seconds then, where after the watch a quiet machine can have every page in
#      (12-09, one job at a time: 19 s after the pick, and no fold left for the step);
#   1c. every page is in within ST_ALLIN_S (150) s of the pick;
#   2. once every page is in: Title picked back (the whole library sorted again), timed the same way (ST_WATCH2_S, 10 s);
#   3. the app log says each sort's time at the normal level, with the count and no title ("[library] sorted by ..."; 1.12.5);
#   3b. the window's own share ("... ms of it on the window") of each sort is at most ST_WINDOW_MS (250) (the owner's bar: about 100 ms
#      at 190,000 titles; a dev build on a loaded machine gets the rest) and of each fold of later pages at most ST_FOLD_MS (600) (40 to
#      175 ms at 152,800 in a dev build, once 475 on a loaded machine; a sort made on the window again took 700 to 1,700), and pages
#      were folded in.
#   The library index is read first (its summaries pass done, at most ST_INDEX_S (480) s): the owner's was saved. A new profile reads all
#   190,500 titles from 0 for minutes behind the window, its heap growing to 1.5 GB, and its stalls are its own matter, not the sort's.
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-sort.ps1 (a dev build: the frame clock is the pointer hook's)
#   (Silo: NIXIE_FAKE_PROFILE=silo-native GATE_SILO_MODE=password -Before tools\gate\checks\2-silo111-add.ps1)
# Dot-sourced by drive.ps1: every name here starts with st / St. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')   # G2-MenuItems, G2-CloseFlyouts, G2-Theme
$stId = if ($env:GATE_ID) { $env:GATE_ID } else { 'sort-big' }
$stTheme = G2-Theme
$stWatchS = if ($env:ST_WATCH_S) { [int]$env:ST_WATCH_S } else { 25 }
$stWatch2S = if ($env:ST_WATCH2_S) { [int]$env:ST_WATCH2_S } else { 10 }
$stLongestMs = if ($env:ST_LONGEST_MS) { [int]$env:ST_LONGEST_MS } else { 3000 }
$stShownMs = if ($env:ST_SHOWN_MS) { [int]$env:ST_SHOWN_MS } else { 6000 }
$stLandMs = if ($env:ST_LAND_MS) { [int]$env:ST_LAND_MS } else { 1500 }
$stWindowMs = if ($env:ST_WINDOW_MS) { [int]$env:ST_WINDOW_MS } else { 250 }
$stFoldMs = if ($env:ST_FOLD_MS) { [int]$env:ST_FOLD_MS } else { 600 }
$stAllInS = if ($env:ST_ALLIN_S) { [int]$env:ST_ALLIN_S } else { 150 }
$stIndexS = if ($env:ST_INDEX_S) { [int]$env:ST_INDEX_S } else { 480 }
$stLogs = Join-Path $DataDir 'Logs'

function St-Check([string]$Case, [string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}, {2}]: {3}' -f $stId, $stTheme, $Case, $What) $Ok $Detail }
function St-Lines([string]$Pattern) {
    @(Get-ChildItem $stLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}
function St-At([string]$Line) {
    try { [DateTimeOffset]::ParseExact($Line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture) } catch { [DateTimeOffset]::MinValue }
}
function St-Since([string]$Pattern, [DateTimeOffset]$Since) { @(St-Lines $Pattern | Where-Object { (St-At $_) -ge $Since }) }
# the dev build's pointer hook (HarnessPointer): its message number from its start line; kind 9 is the frame clock (1 starts it, 2 stops
# it and logs "[harness] frames: ...")
$stMessage = 0
$stHook = @(St-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($stHook -and $stHook -match 'message 0x([0-9A-F]+)\)') { $stMessage = [Convert]::ToUInt32($Matches[1], 16) }
function St-Clock([int]$What) {
    if (-not $stMessage) { return $false }
    [OffscreenUi]::PostMessage($script:hwnd, [uint32]$stMessage, [IntPtr][long](9 -bor ($What -shl 16)), [IntPtr]::Zero)
}
function St-Frames([int]$Before) {
    $line = Wait-Until { $l = @(St-Lines '\[harness\] frames: \d+ in'); if ($l.Count -gt $Before) { $l[-1] } } -Seconds 60 -PollMs 300
    $m = if ($line) { [regex]::Match($line, 'frames: (\d+) in (\d+) ms, (\d+) over 50 ms \((\d+) ms together\), longest (\d+) ms, p95 (\d+) ms') } else { $null }
    if (-not $m -or -not $m.Success) { return [pscustomobject]@{ Ok = $false; Text = $(if ($line) { $line } else { 'no "[harness] frames" line (a dev build? NIXIE_HARNESS_POINTER=1?)' }) } }
    [pscustomobject]@{ Ok = $true; Frames = [int]$m.Groups[1].Value; Ms = [int]$m.Groups[2].Value; Slow = [int]$m.Groups[3].Value; SlowMs = [int]$m.Groups[4].Value
        Longest = [int]$m.Groups[5].Value; P95 = [int]$m.Groups[6].Value
        Text = ('{0} frames in {1} ms, {2} over 50 ms ({3} ms together), longest {4} ms, p95 {5} ms' -f $m.Groups[1].Value, $m.Groups[2].Value, $m.Groups[3].Value, $m.Groups[4].Value, $m.Groups[5].Value, $m.Groups[6].Value) }
}
# the library grid's cards in view, top row first, left to right (their names; the top bar left out)
function St-CardsInView {
    $w = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$w)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @(@([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond)) | ForEach-Object {
            try {
                $c = $_.Cached; $r = $c.BoundingRectangle
                if (-not $c.IsOffscreen -and $c.Name -and -not $r.IsEmpty -and $r.Height -gt 40 -and ($r.Y + $r.Height / 2) -gt $w.T + 60 -and ($r.Y + $r.Height / 2) -lt $w.B) {
                    [pscustomobject]@{ name = $c.Name; top = [int]$r.Y; left = [int]$r.X }
                }
            } catch { }
        } | Sort-Object { [int]($_.top / 20) }, left | ForEach-Object { $_.name })
}
function St-CountLine {
    $t = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) |
        ForEach-Object { try { $_.Current.Name } catch { '' } } | Where-Object { $_ -match '\d[\d,]* (films|movies|titles)\b' -or $_ -match '^Loading' }) | Select-Object -First 1
    if (-not $t -and $stOpenedAt) { $t = St-LogCount }
    "$t"
}
# Cinematic's library page shows no count line: there the app's own log says it, from the Archive's pages read since it opened (its
# "titles X to Y" page lines, then its "N titles in M requests" line once every page is in), said as such
$stOpenedAt = $null
function St-LogCount {
    $done = @(St-Since 'Library Archive: \d+ titles in \d+ requests' $stOpenedAt) | Select-Object -Last 1
    if ($done -and $done -match 'Archive: (\d+) titles in (\d+ requests, [\d.]+ s)') { return "$($Matches[1]) titles (the app's log: in $($Matches[2]))" }
    $page = @(St-Since 'Library Archive: titles \d+ to \d+ in' $stOpenedAt) | Select-Object -Last 1
    if ($page -and $page -match 'titles (\d+) to (\d+) in') { return "Loading (the app's log: titles $($Matches[1]) to $($Matches[2]) read)" }
    ''
}
# the second card in view (its UI Automation element), for the keyboard
function St-CardElement {
    $w = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$w)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @(@([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond)) | Where-Object {
            try { $c = $_.Cached; $r = $c.BoundingRectangle; -not $c.IsOffscreen -and $c.Name -and $r.Height -gt 40 -and ($r.Y + $r.Height / 2) -gt $w.T + 60 -and ($r.Y + $r.Height / 2) -lt $w.B } catch { $false }
        } | Sort-Object { try { [int]($_.Cached.BoundingRectangle.Y / 20) } catch { 0 } }, { try { [int]$_.Cached.BoundingRectangle.X } catch { 0 } }) | Select-Object -Skip 1 -First 1
}
function St-Focused { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { $f | ConvertFrom-Json } else { $null } }
function St-Name([string]$Id) { $e = Find-Ui -Id $Id -Type 'Button' -OffscreenToo; if ($e) { try { $e.Current.Name } catch { '' } } else { '' } }
# Sort, then its menu's item, by a click's way (UI Automation's Invoke); the epoch of the item's Invoke, or 0
function St-Pick([string]$Item) {
    [void](Invoke-Element (Find-Ui -Id 'SortButton' -Type 'Button'))
    $i = Wait-Until { @(G2-MenuItems | Where-Object { try { $_.Current.Name -eq $Item } catch { $false } })[0] } -Seconds 5 -PollMs 150
    if (-not $i) { G2-CloseFlyouts; return 0 }
    $at = Get-Epoch
    [void](Invoke-Element $i)
    $at
}
# one sort timed: the frame clock from just before the pick for $Seconds; how long until the first cards in view changed; the [freeze]
# lines since the pick
# (-During: run once inside the watch as soon as the first cards in view changed, or after it if they never did)
function St-Timed([string]$Case, [string]$Item, [int]$Seconds, [string]$Said, [scriptblock]$During = $null) {
    $was = @(St-CardsInView)
    $frames0 = @(St-Lines '\[harness\] frames: \d+ in').Count
    $since = [DateTimeOffset]::Now.AddMilliseconds(-50)
    $clock = St-Clock 1
    Start-Sleep -Milliseconds 300
    $at = St-Pick $Item
    $shown = $null; $first = $null
    $end = $at + $Seconds
    while ($at -and (Get-Epoch) -lt $end) {
        if ($null -eq $shown) {
            $now = @(St-CardsInView)
            if ($now.Count -and $was.Count -and $now[0] -ne $was[0]) { $shown = Ms $at (Get-Epoch); $first = $now[0] }
        }
        if ($During -and $null -ne $shown) { & $During; $During = $null }
        Start-Sleep -Milliseconds 100
    }
    if ($During) { & $During }
    [void](St-Clock 2)
    $t = St-Frames $frames0
    $freezes = @(St-Since '\[freeze\] the window (?:didn''t answer|hasn''t answered) for' $since)
    $sort = St-Name 'SortButton'
    $landed = if ($at) { @(St-Since '\[library\] sorted by ' ([DateTimeOffset]::FromUnixTimeMilliseconds([long]($at * 1000) - 50))) | Select-Object -First 1 } else { $null }
    $sawMs = if ($landed) { [int]((St-At $landed).ToUnixTimeMilliseconds() - $at * 1000) } else { $null }
    $landMs = if ($landed -and $landed -match 'titles in (\d+) ms') { [int]$Matches[1] } else { $null }
    Say ("{0}: picked {1}: the new order in after {2} ms by the app's clock ({11} ms from the harness's Invoke); {3}; the first cards changed after {4} ms ('{5}' -> '{6}'); Sort '{7}'; {8} [freeze] line(s){9}; the count '{10}'" -f $Case, $Item, $landMs, $t.Text, $shown, ($was | Select-Object -First 1), $first, $sort, $freezes.Count,
        $(if ($freezes.Count) { ': ' + (($freezes | Select-Object -First 2 | ForEach-Object { $_.Substring([Math]::Min(31, $_.Length)) }) -join ' | ') } else { '' }), (St-CountLine), $sawMs)
    St-Check $Case "$Item picked by Sort and its menu, said" ([bool]$at -and $sort -eq $Said) "'$sort'"
    St-Check $Case "the new order is in within $stLandMs ms of the pick (the app's own clock)" ($null -ne $landMs -and $landMs -le $stLandMs) $(if ($landed) { "after $landMs ms: " + $landed.Substring([Math]::Min(31, $landed.Length)) } else { 'no "[library] sorted by" line after the pick' })
    St-Check $Case "the first cards in view are in the new order within $stShownMs ms" ($null -ne $shown -and $shown -le $stShownMs) $(if ($null -ne $shown) { "after $shown ms: '$first'" } else { "unchanged after $Seconds s: '$($was | Select-Object -First 1)'" })
    St-Check $Case "the window never holds for seconds: no frame over $stLongestMs ms in $Seconds s" ($clock -and $t.Ok -and $t.Longest -le $stLongestMs) $t.Text
    Shot "$stId-$Case"
    $at
}

# ---- setup: the Archive at real scale, its pages still coming --------------------------------------------------------------------
$stBig = [int]("0$env:FAKESERVER_BIG_LIBRARY" -replace '\D', '')
St-Check 'setup' 'FAKESERVER_BIG_LIBRARY makes a big Archive (100,000 titles or more)' ($stBig -ge 100000) "'$env:FAKESERVER_BIG_LIBRARY'"
St-Check 'setup' "the dev build's frame clock is there (the pointer hook)" ([bool]$stMessage) $(if ($stHook) { 'listens' } else { 'no hook line: a release package, or NIXIE_HARNESS_POINTER unset' })
$stIndexAt = Get-Epoch
$stIndex = Wait-Until { @(St-Lines 'Library index: summaries pass (done|stopped)|Summaries: \d+ titles read') | Select-Object -Last 1 } -Seconds $stIndexS -PollMs 2000
Say ("setup: the library index read first: {0} after {1} s" -f $(if ($stIndex) { $stIndex.Substring([Math]::Min(31, $stIndex.Length)) } else { 'not done' }), [int]((Get-Epoch) - $stIndexAt))
$stOpenedAt = [DateTimeOffset]::Now.AddSeconds(-1)
Open-Library 'Archive'
[void](Wait-Ui -Id 'SortButton' -Type 'Button' -Seconds 40)
$stLoading = Wait-Until { $c = St-CountLine; if ($c -match 'Loading') { $c } } -Seconds 30 -PollMs 250
Start-Sleep -Seconds 3
$stCount0 = St-CountLine
St-Check 'setup' 'the Archive shows while its pages still come (the case is real)' ($stCount0 -match 'Loading') "'$stCount0'"

# ---- 1b. the keyboard's card kept across a fold (run inside 1's watch, see the top) ------------------------------------------------------
# (tried again for up to 20 s: a fold's moment can leave UI Automation without the grid's cards; and a focus set while the window is
# busy lands when it next answers, so it is waited for, not read once)
$stKb = @{ CardName = ''; On = $null; OnAt = $null; Folded = $null; After = $null }
$stKeyboard = {
    $stCardName = ''; $stOn = $null
    $stEnd = (Get-Epoch) + 20
    while ((Get-Epoch) -lt $stEnd) {
        $stCard = St-CardElement
        $stCardName = if ($stCard) { try { $stCard.Cached.Name } catch { '' } } else { '' }
        if ($stCardName) {
            [void][OffscreenUi]::SetFocus($stCard)
            $stOn = Wait-Until { $f = St-Focused; if ($f -and $f.name -eq $stCardName) { $f } } -Seconds 5 -PollMs 250
            if ($stOn) { break }
            $stOn = St-Focused
        } else { Start-Sleep -Milliseconds 500 }
    }
    # (a fold from the moment the keyboard is on the card: the last one can come while the card is being found)
    $stOnAt = [DateTimeOffset]::Now
    $stFolded = Wait-Until { if (@(St-Since '\[library\] later pages folded in' $stOnAt).Count) { $true } } -Seconds 40 -PollMs 300
    # (waited for up to 5 s: the card is given the keyboard back once the fold's cards are drawn, on a window still busy with its pages)
    $stAfter = Wait-Until { $f = St-Focused; if ($f -and $f.name -eq $stCardName) { $f } } -Seconds 5 -PollMs 250
    if (-not $stAfter) { $stAfter = St-Focused }
    $stKb.CardName = $stCardName; $stKb.On = $stOn; $stKb.OnAt = $stOnAt; $stKb.Folded = $stFolded; $stKb.After = $stAfter
}

# ---- 1. Date added while the pages come ---------------------------------------------------------------------------------------------
$stAt1 = St-Timed 'loading' 'Date added' $stWatchS 'Date added, newest first, Sort' $stKeyboard

$stCardName = $stKb.CardName; $stOn = $stKb.On; $stFolded = $stKb.Folded; $stAfter = $stKb.After
$stDesc = { param($f) if ($f) { "$($f.type) '$($f.name)'" } else { 'nothing' } }
Say ("keyboard: on {0} before a fold ({3:F1} s after the pick); a fold {1}; on {2} after it" -f (& $stDesc $stOn), $(if ($stFolded) { 'came' } else { "didn't come in 40 s" }), (& $stDesc $stAfter),
    $(if ($stKb.OnAt -and $stAt1) { ($stKb.OnAt.ToUnixTimeMilliseconds() / 1000.0) - $stAt1 } else { [double]::NaN }))
St-Check 'keyboard' 'the keyboard put on a card in view while the pages fold in is on it' ([bool]$stCardName -and $stOn -and $stOn.name -eq $stCardName) ("'$stCardName'; on " + (& $stDesc $stOn))
St-Check 'keyboard' 'after the next fold the keyboard is still on that card' ([bool]$stFolded -and $stAfter -and $stAfter.name -eq $stCardName) ("on " + (& $stDesc $stAfter) + $(if (-not $stFolded) { '; no fold came' } else { '' }))

# ---- 2. Title again once every page is in ---------------------------------------------------------------------------------------------
$stDone = Wait-Until { $c = St-CountLine; if ($c -and $c -notmatch 'Loading') { $c } } -Seconds 300 -PollMs 1000
$stAllInAt = Get-Epoch
St-Check 'setup' 'every page came in (the count line no longer says Loading)' ([bool]$stDone) "'$(St-CountLine)'"
$stPick1 = @($stAt1)[-1] # (St-Timed's last word is the pick's time)
$stAllInS1 = if ($stPick1 -and $stDone) { [int]($stAllInAt - $stPick1) } else { $null }
St-Check 'loading' "every page is in within $stAllInS s of the pick" ($null -ne $stAllInS1 -and $stAllInS1 -le $stAllInS) $(if ($null -ne $stAllInS1) { "after $stAllInS1 s (seen within 1 s): '$(St-CountLine)'" } else { "not after 300 s: '$(St-CountLine)'" })
if ($stDone) {
    Start-Sleep -Seconds 3
    $stAt2 = St-Timed 'all in' 'Title' $stWatch2S 'Title, A to Z, Sort'
}

# ---- 3. the sort's time in the log, at the normal level, without a title ----------------------------------------------------------------
$stSorted = @(St-Lines '\[library\] sorted by ')
$stTitles = @(@($fixture.movie.name, $fixture.series.name) + @(St-CardsInView | Select-Object -First 4 | ForEach-Object { ($_ -split ', ')[0] }) | Where-Object { $_ -and $_.Length -ge 4 })
$stLeak = @($stSorted | Where-Object { $l = $_; @($stTitles | Where-Object { $l.Contains($_) }).Count })
$stShares = @(@(St-Lines '\[library\] (sorted by |later pages folded in)') | ForEach-Object { $m = [regex]::Match($_, '\((\d+) ms of it on the window\)'); if ($m.Success) { [pscustomobject]@{ Ms = [int]$m.Groups[1].Value; Fold = $_ -match 'folded in'; Line = $_.Substring([Math]::Min(31, $_.Length)) } } })
$stSortWorst = @($stShares | Where-Object { -not $_.Fold }) | Sort-Object Ms -Descending | Select-Object -First 1
$stFoldWorst = @($stShares | Where-Object Fold) | Sort-Object Ms -Descending | Select-Object -First 1
$stFoldCount = @($stShares | Where-Object Fold).Count
St-Check 'log' "the window's share of each sort is at most $stWindowMs ms and of each fold at most $stFoldMs ms, and pages were folded in" `
    (($stShares.Count - $stFoldCount) -ge 2 -and $stFoldCount -ge 1 -and $stSortWorst.Ms -le $stWindowMs -and $stFoldWorst.Ms -le $stFoldMs) `
    ("{0} sorts, the most: {1}; {2} folds, the most: {3}" -f ($stShares.Count - $stFoldCount), $(if ($stSortWorst) { $stSortWorst.Line } else { 'none' }), $stFoldCount, $(if ($stFoldWorst) { $stFoldWorst.Line } else { 'none' }))
St-Check 'log' 'each sort''s time is in the log at the normal level, with the count, and no title' `
    ($stSorted.Count -ge 2 -and @($stSorted | Where-Object { $_ -match '\[(INF|Information)\]|INFO' -and $_ -match '[\d,]+ titles' -and $_ -match '\d+ ms' }).Count -ge 2 -and $stLeak.Count -eq 0) `
    $(if ($stSorted.Count) { (($stSorted | Select-Object -Last 2 | ForEach-Object { $_.Substring([Math]::Min(31, $_.Length)) }) -join ' | ') + "; titles looked for: $($stTitles.Count), found: $($stLeak.Count)" } else { 'no "[library] sorted by" line' })
