# Nixie 1.13 (start), the basics gate, class 6: an episode starts before its series' episodes are read. The run's fake answers
# the play's read of the series (GET /Shows/<id>/Episodes without a season, enableImages=false) late (QUICK_LIST_MS), as a long
# series on a real server or a Silo one does (a request a season). The check sets that rule once the season page is open: the
# series page makes the same read for its own buttons, and a late answer there slows the way in, not the play. What the user sees: the
# episode plays while that read is still out; the player's Next is on and named "Next episode" meanwhile; Shift+N pressed then
# says "Loading the next episode" and plays the next episode once the rest comes (1.14: the app holds the press; 1.13's backend
# waited for it, at most 20 s), the server hearing E1 stopped and E2 playing from the backend only; Shift+P plays E1 again; and
# the Next button is named after E2 as always. Nixie 1.14 (BH-113 m2): QUICK_LIST_MS past the backend's 20 s wait (manifest\
# fix114.psd1's quick-start-long) is a long show's read: 1.13's press waited 20 s and then did nothing.
#   run-gate.ps1 ... -Checks quick-start      (manifest\start113.psd1)
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\6-quick-start.ps1
# Dot-sourced by drive.ps1 after the sign-in (FluentFin's controls). Every name here starts with qs or QS- (g4-common.ps1: g4 / G4-).

$script:g4DefaultId = 'quick-start'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

$qsListMs = if ($env:QUICK_LIST_MS) { [int]$env:QUICK_LIST_MS } else { 15000 }
$qsListRule = '^/Shows/[^/]+/Episodes\?(?!.*seasonid).*enableimages=false'   # with \? the fake matches the path and its query
# the play's read of the series: no season, no pictures (JellyfinClient.EpisodesPage); a season page's reads name their season
function QS-IsQueueRead($R) { "$($R.path)" -match '(?i)^/Shows/[^/]+/Episodes$' -and "$($R.query | ConvertTo-Json -Compress)" -match '(?i)enableimages' -and "$($R.query | ConvertTo-Json -Compress)" -notmatch '(?i)seasonid' }
function QS-Bar([string]$Id) {
    $e = Find-Ui -Id $Id
    if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }
    $e
}
function QS-Episode { $e = QS-Bar 'SubtitleText'; if ($e) { $e.Current.Name } else { '' } }
function QS-Reports([double]$Since, [string]$Route) {
    @(Get-Requests $Since | Where-Object { $_.route -eq $Route } | ForEach-Object { [pscustomobject]@{ Origin = Get-Origin $_; Item = "$($_.report.item)"; T = [double]$_.t } })
}
function QS-Short([string]$Id) { if ($Id.Length -gt 6) { $Id.Substring(0, 6) } else { $Id } }
# when the fake answered a request: it stamps t as it answers (drive.ps1's Get-Done adds the duration on top of that)
function QS-Answered($R) { [double]$R.t }
function QS-SlowList([double]$Ms) { [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @(if ($Ms -gt 0) { , @($qsListRule, $Ms) }) }) }

$qsSeries = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
$qsEps = @($qsSeries.episodes | Where-Object { $_.season -eq 1 } | Sort-Object index)
$qsE1 = $qsEps[0]; $qsE2 = $qsEps[1]
Say "$(G4-Id): $($fixture.series.name) not watched; S1 E1 '$($qsE1.name)', S1 E2 '$($qsE2.name)'; the series read answered after $qsListMs ms"
Step-Season $false
QS-SlowList $qsListMs
$qsAt = Get-Epoch
Step-Play
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-SetWindowed
KM-HomeKeyboard

G4-Part 'start' {
    # the episode plays (its Playing report) before the series read is answered
    $playing = @(QS-Reports $qsAt 'report-playing' | Where-Object { $_.Item -eq $qsE1.id }) | Select-Object -First 1
    $read = @(Get-Requests $qsAt | Where-Object { QS-IsQueueRead $_ }) | Select-Object -First 1
    $readDone = if ($read) { QS-Answered $read } else { $null }
    Say "$(G4-Id): E1 Playing at $(if ($playing) { [int](($playing.T - $qsAt) * 1000) } else { '-' }) ms after Play; the series read $(if ($read) { "answered at $([int](($readDone - $qsAt) * 1000)) ms" } else { 'not answered yet' })"
    G4-Check 'Play' 'the episode plays before the series'' episodes are read (its Playing report first)' ([bool]$playing -and (-not $read -or $playing.T -lt $readDone)) "Playing $(if ($playing) { "at $([int](($playing.T - $qsAt) * 1000)) ms" } else { 'never' }), the read $(if ($read) { "answered at $([int](($readDone - $qsAt) * 1000)) ms" } else { 'still out' })"
}

G4-Part 'next-early' {
    KM-SetPaused $false
    # the rest still coming: Next is on, named as the button always is
    $read = @(Get-Requests $qsAt | Where-Object { QS-IsQueueRead $_ }) | Select-Object -First 1
    $next = QS-Bar 'NextButton'
    $enabled = $next -and $next.Current.IsEnabled
    G4-Check 'the rest still coming' 'Next is on, named "Next episode"' ($enabled -and $next.Current.Name -eq 'Next episode' -and -not $read) "$(if ($next) { "'$($next.Current.Name)', enabled $($next.Current.IsEnabled)" } else { 'no Next button' }); the series read $(if ($read) { 'answered already: too late to try' } else { 'still out' })"
    $at = Get-Epoch
    [void](KM-Press 'Shift+N')
    # Nixie 1.14: the press says it is waiting (the toast where the speed shows)
    $said = Wait-Ui -Name 'Loading the next episode' -Contains -Seconds 3 -PollMs 100
    G4-Check 'Shift+N before the rest came' 'says "Loading the next episode"' ([bool]$said) "$(if ($said) { $said.Current.Name } else { 'nothing said' })"
    $e2 = Wait-Until { $t = QS-Episode; if ($t -like "*$($qsE2.name)") { $t } } -Seconds ([math]::Ceiling($qsListMs / 1000) + 25) -PollMs 300
    $read = @(Get-Requests $qsAt | Where-Object { QS-IsQueueRead $_ }) | Select-Object -First 1
    G4-Check 'Shift+N before the rest came' 'the next episode plays once the rest comes: its title in the player''s top bar' ([bool]$e2) "shown '$(QS-Episode)', want '... $($qsE2.name)' ($([int](((Get-Epoch) - $at) * 1000)) ms after the press; the series read answered $(if ($read) { "$([int](((QS-Answered $read) - $at) * 1000)) ms after it" } else { 'never' }))"
    [void](Wait-Until { @(QS-Reports $at 'report-playing' | Where-Object { $_.Item -eq $qsE2.id }).Count } -Seconds 15 -PollMs 300)
    $stops = @(QS-Reports $at 'report-stopped'); $plays = @(QS-Reports $at 'report-playing')
    G4-Check 'Shift+N before the rest came' 'the server hears E1 stopped once and E2 playing, from the backend only' (@($stops | Where-Object { $_.Item -eq $qsE1.id }).Count -eq 1 -and @($plays | Where-Object { $_.Item -eq $qsE2.id }).Count -ge 1 -and @(@($stops) + @($plays) | Where-Object { $_.Origin -ne 'backend' }).Count -eq 0) "stopped: $(($stops | ForEach-Object { "$(QS-Short $_.Item) by $($_.Origin)" }) -join ', '); playing: $(($plays | ForEach-Object { "$(QS-Short $_.Item) by $($_.Origin)" }) -join ', ') (E1 $(QS-Short $qsE1.id), E2 $(QS-Short $qsE2.id))"
}

G4-Part 'after' {
    QS-SlowList 0
    Start-Sleep -Seconds 2
    [void](KM-Press 'Shift+P')
    $e1 = Wait-Until { $t = QS-Episode; if ($t -like "*$($qsE1.name)") { $t } } -Seconds 20 -PollMs 300
    G4-Check 'Shift+P' 'the previous episode plays again (the rest of the queue is in)' ([bool]$e1) "shown '$(QS-Episode)'"
    Start-Sleep -Seconds 2
    $next = Wait-Until { $n = QS-Bar 'NextButton'; if ($n -and $n.Current.Name -like "Next episode:*$($qsE2.name)") { $n } } -Seconds 8 -PollMs 300
    G4-Check 'Next button' 'named after what it plays, as always' ([bool]$next) "$(if ($n = QS-Bar 'NextButton') { $n.Current.Name })"
}
