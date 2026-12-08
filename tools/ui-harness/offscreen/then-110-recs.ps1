# Nixie 1.10 (silo, B2): Silo's recommendations as candidates Nixie re-ranks, at the owner's scale, against the fake server's
# silo-native profile (its recommendation routes: silonative.py). Run with the -Before script that signs in at Silo's own address with
# "Remember me" (both sessions kept):
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_BIG_LIBRARY='152800'; $env:FAKESERVER_BIG_SHOWS='37700'
#   $env:FAKESERVER_COLLECTIONS='1'; $env:FAKESERVER_FRANCHISES190='1'
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-110-recs.ps1
# Checks:
#   1. Silo's recommendations are read once, behind the native catalog's whole read: one For you rows request, at most 8 played titles'
#      because-watched and similar, the capability and the Not interested marks; no busy answer;
#   2. the Collections page: a "For fans of" row of taste clusters, each named only by titles the user played ("For fans of X and Y"),
#      never by Silo's label ("Because you enjoy ..."), its reason saying what its titles share or that they are Silo's picks, the
#      played titles it names in "With ..." played ones; the More like row; the lineup's line (the clusters' counts);
#   3. no recommendation read at the page visits (Home, Collections, Home, Collections);
#   4. a relaunch on the same data folder: none read again within the local day; the row is there from the saved index.
# Durations and counts only (and the names of the fake's own titles in the checks' details). Dot-sourced by drive.ps1: every name
# here starts with rc / Rc. ASCII only.
function Rc-Lines([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content $_.FullName -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}
function Rc-At([string]$Line) {
    try { [DateTimeOffset]::ParseExact($Line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture) } catch { [DateTimeOffset]::MinValue }
}
function Rc-Wait([string]$Pattern, [DateTimeOffset]$Since, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $l = @(Rc-Lines $Pattern | Where-Object { (Rc-At $_) -ge $Since })
        if ($l.Count -ge 1) { return $l }
        Start-Sleep -Milliseconds 1000
    }
    @(Rc-Lines $Pattern | Where-Object { (Rc-At $_) -ge $Since })
}
$rcRoutes = @('native-recs-rows', 'native-recs-because', 'native-recs-similar', 'native-capability', 'native-not-interested', 'native-recs-off', 'native-recs')
function Rc-Recs([double]$Since) { @(Get-Requests $Since | Where-Object { $rcRoutes -contains $_.route }) }
function Rc-Count([double]$Since, [string]$Route) { @(Get-Requests $Since | Where-Object { $_.route -eq $Route }).Count }
# the tiles of a kind, by their Narrator names ("For fans of X and Y, made by Nixie, taste, ..."), on screen or off
function Rc-Tiles([string]$Starts, [string]$Kind) {
    @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | ForEach-Object { try { $_.Cached.Name } catch { $null } } |
        Where-Object { $_ -and $_.StartsWith($Starts) -and $_.Contains(", made by Nixie, $Kind, ") } | Select-Object -Unique)
}
$rcOpen = [string][char]0x201C
$rcClose = [string][char]0x201D

$rcIndexSeconds = if ($env:SC_INDEX_SECONDS) { [int]$env:SC_INDEX_SECONDS } else { 1800 }
$rcSince = if ($script:snSignedInAt) { $script:snSignedInAt } else { 0 }
$rcStart = [DateTimeOffset]::MinValue

# 1. the reads
$rcTitles = Rc-Wait 'Library index: \d+ titles in \d+ libraries' $rcStart $rcIndexSeconds
Check 'recs: the index read every title' ($rcTitles.Count -ge 1) ($rcTitles | Select-Object -First 1)
$rcWhole = Rc-Wait "Library index: Silo's catalog read whole" $rcStart 900
Check "recs: Silo's native catalog was read whole first" (@($rcWhole | Where-Object { $_ -notmatch 'stopped' }).Count -ge 1)
$rcRead = Rc-Wait "Library index: Silo's recommendations" $rcStart 900
$rcLine = $rcRead | Select-Object -First 1
Check "recs: Silo's recommendations were read behind the native catalog, whole" ($rcRead.Count -ge 1 -and $rcLine -notmatch 'stopped') $rcLine
$rcRows = 0; $rcTied = 0; $rcAsked = 0
if ($rcLine -match '(\d+) For you rows \((\d+) titles tied\), (\d+) played titles asked about') { $rcRows = [int]$Matches[1]; $rcTied = [int]$Matches[2]; $rcAsked = [int]$Matches[3] }
Check "recs: Silo's For you rows came, tied to the index's titles" ($rcRows -ge 1 -and $rcTied -ge 1) "$rcRows rows, $rcTied titles"
Check 'recs: played titles were asked about (at most 8)' ($rcAsked -ge 1 -and $rcAsked -le 8) "$rcAsked"
$rcN = @{}
foreach ($r in $rcRoutes) { $rcN[$r] = Rc-Count $rcSince $r }
Check 'recs: one For you rows request' ($rcN['native-recs-rows'] -eq 1) "$($rcN['native-recs-rows'])"
Check "recs: because-watched and similar, one each a played title asked about" ($rcN['native-recs-because'] -eq $rcAsked -and $rcN['native-recs-similar'] -eq $rcAsked) "because $($rcN['native-recs-because']), similar $($rcN['native-recs-similar'])"
Check 'recs: Not interested read once (the capability, then the marks)' ($rcN['native-capability'] -eq 1 -and $rcN['native-not-interested'] -ge 1 -and $rcN['native-not-interested'] -le 5) "capability $($rcN['native-capability']), marks $($rcN['native-not-interested'])"
$rcAll = (Rc-Recs $rcSince).Count
Check 'recs: the whole recommendations read is at most 1 + 16 + 1 + 5 requests' ($rcAll -le 23) "$rcAll"
$rcBusy = @(Get-Requests $rcSince | Where-Object { $_.status -in 429, 503 })
Check 'recs: no busy answer (429, 503) on either side' ($rcBusy.Count -eq 0) "$($rcBusy.Count)"
foreach ($l in @(Rc-Lines "Library index: (\d+ titles in|Silo's)")) { Say "TIMING first-start $l" }

# 2. the Collections page
$rcPlayed = @((Invoke-Server '/__harness/silo-played').names)
Say "recs: the fake's user played $($rcPlayed.Count) titles"
$rcPlayedSet = [System.Collections.Generic.HashSet[string]]::new([string[]]$rcPlayed, [StringComparer]::Ordinal)
$rcPageAt = Get-Date
Open-Nav 'Collections'
$rcTitle = Wait-Ui -Id 'TitleText' -Name 'Collections' -Seconds 30
Check 'recs: the Collections tab opens the page' ([bool]$rcTitle)
$rcFirst = Wait-Until { $t = Rc-Tiles 'For fans of ' 'taste'; if ($t.Count -ge 1) { , $t } } -Seconds 180 -PollMs 1000
Check 'recs: a taste cluster shows on the Collections page' (@($rcFirst).Count -ge 1) "after $([int]((Get-Date) - $rcPageAt).TotalSeconds) s"
$rcHeader = Wait-Ui -Name 'For fans of' -OffscreenToo -Seconds 30
Check 'recs: the page has a row titled For fans of' ([bool]$rcHeader)
$rcLineup = Rc-Wait 'Made by Nixie lineup: .*taste clusters' $rcStart 60 | Select-Object -Last 1
$rcInRow = if ($rcLineup -match 'taste clusters \d+ past the gates, (\d+) in the row') { [int]$Matches[1] } else { 0 }
# the page's rows below the first are realized as they come into view: the page scrolled down in steps, each step's tiles kept,
# then back to the top (the row's tile and This week's one of the same cluster are one name)
$rcSeen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$rcLikeSeen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($pct in @(0, 15, 30, 45, 60, 75, 90, 100)) {
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $pct)
    Start-Sleep -Milliseconds 700
    foreach ($n in @(Rc-Tiles 'For fans of ' 'taste')) { [void]$rcSeen.Add($n) }
    foreach ($n in @(Rc-Tiles 'More like ' 'more like a title')) { [void]$rcLikeSeen.Add($n) }
    if ($pct -eq 45) { Shot 'rc-fans-row' }
}
[void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
$rcFans = @($rcSeen)
Check "recs: the For fans of row holds the lineup's taste clusters" ($rcInRow -ge 1 -and $rcFans.Count -eq $rcInRow) "$($rcFans.Count) tiles named; the lineup's row: $rcInRow"
$rcBad = @()
$rcNoReason = @()
$rcWithBad = @()
foreach ($name in $rcFans) {
    $title = $name.Substring(0, $name.IndexOf(', made by Nixie, '))
    $named = $title.Substring('For fans of '.Length)
    $ok = $rcPlayedSet.Contains($named) -or @($rcPlayed | Where-Object { $named.StartsWith("$_ and ", [StringComparison]::Ordinal) -and $rcPlayedSet.Contains($named.Substring($_.Length + 5)) }).Count -ge 1
    if (-not $ok) { $rcBad += $title }
    $reason = $name.Substring($name.IndexOf(', taste, ') + ', taste, '.Length)
    if ($reason -notmatch "^(Shares |Silo's picks)") { $rcNoReason += $name }
    foreach ($m in [regex]::Matches($reason, [regex]::Escape($rcOpen) + '([^' + $rcClose + ']+)' + [regex]::Escape($rcClose))) {
        if (-not $rcPlayedSet.Contains($m.Groups[1].Value)) { $rcWithBad += $m.Groups[1].Value }
    }
}
Check 'recs: every taste cluster is named only by titles the user played' ($rcFans.Count -ge 1 -and $rcBad.Count -eq 0) "$(@($rcFans | ForEach-Object { $_.Substring(0, $_.IndexOf(', made by Nixie, ')) }) -join ' | ')"
Check "recs: no cluster says Silo's own label (Because you enjoy ...)" (-not (@($rcFans | Where-Object { $_ -match 'Because you enjoy' }).Count))
Check "recs: every cluster's reason says what its titles share or that they are Silo's picks" ($rcNoReason.Count -eq 0) "$($rcNoReason -join ' | ')"
Check 'recs: the played titles a reason names (With ...) are played ones' ($rcWithBad.Count -eq 0) "$($rcWithBad -join ', ')"
$rcLikes = @($rcLikeSeen)
Check 'recs: the More like row is there' ($rcLikes.Count -ge 1) "$($rcLikes.Count) tiles; $(@($rcLikes | Where-Object { $_ -match "Silo's picks" }).Count) with Silo's picks"
foreach ($n in $rcFans + $rcLikes) { Say "recs tile: $n" }
if ($rcLineup -match 'taste clusters (\d+) past the gates, (\d+) in the row \((\d+) carried over\), (\d+) played titles in them, (\d+) in no category of the row') {
    Say "recs: lineup: $($Matches[0])"
    Check "recs: the lineup's For fans of row holds played titles no category of its row holds" ([int]$Matches[2] -ge 1 -and [int]$Matches[4] -ge 2) $Matches[0]
}
else {
    Check "recs: the lineup's line counts the taste clusters" $false ($rcLineup)
}
$rcCats = if ($rcLineup -match '(\d+) played titles in the row') { $Matches[0] } else { '' }
Say "recs: categories row: $rcCats"
Shot 'rc-collections'

# 3. no recommendation read at the page visits
$rcVisitAt = Get-Epoch
foreach ($p in @('Home', 'Collections', 'Home', 'Collections')) {
    Open-Nav $p
    Start-Sleep -Seconds 5
}
Start-Sleep -Seconds 10
$rcVisits = (Rc-Recs $rcVisitAt).Count
Check 'recs: no recommendation read at four page visits' ($rcVisits -eq 0) "$rcVisits"
Check 'recs: the For fans of row is still there after the visits' (@(Rc-Tiles 'For fans of ' 'taste').Count -ge 1)

# 4. a relaunch: none again within the local day, the row from the saved index
Start-Sleep -Seconds 4
Step-Close 'relaunch'
$rcAgain = [DateTimeOffset]::Now
$rcAgainAt = Get-Epoch
$script:navPane = $null
Start-App 'relaunch_window_ms'
$rcShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
Check 'recs: the relaunch signs in with the remembered sign-in' ([bool]$rcShell)
if ($rcShell) { $script:navPane = $rcShell; $script:page = 'home' }
Start-Sleep -Seconds 45   # the start's check, marks and (when due) the native step
Check 'recs: no recommendations read again after the relaunch (once a local day)' ((Rc-Recs $rcAgainAt).Count -eq 0) "$((Rc-Recs $rcAgainAt).Count)"
$rcAgainPage = Get-Date
Open-Nav 'Collections'
$rcAgainFans = Wait-Until { $t = Rc-Tiles 'For fans of ' 'taste'; if ($t.Count -ge 1) { , $t } } -Seconds 60 -PollMs 500
Check 'recs: after the relaunch, the For fans of row comes from the saved index' (@($rcAgainFans).Count -ge 1) "after $([int]((Get-Date) - $rcAgainPage).TotalMilliseconds) ms"
Shot 'rc-relaunch'
