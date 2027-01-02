# The basics gate (Nixie 1.23.2): landing inside an episode's credits never moves on by itself. 1.23.1 and every release before
# it played the next episode at once when an episode was resumed, or moved, more than ten seconds into its marked credits (the
# countdown always counted from the credits' start, so it was already over). What the viewer sees, in the theme the run is in:
#   seek     S1 E1 playing, moved with the keyboard to 28 s before its end (inside its credits, more than ten seconds in): the
#            same episode still shows, the Next prompt counts a full countdown from there (in Drive-in under its Up next board,
#            whose tubes count the same seconds; in any other theme no board), it counts down, and then S1 E2 starts by itself.
#   resume   back on the season's page, S1 E1 left 28 s before its end, played again from its row: the same.
#   scene    Nixie 1.26.1: the credits end 25 s before the episode does (a scene after them). Played from just inside them: the
#            prompt says Next episode with no count, the same episode still shows through the credits and into the scene, and the
#            count comes in its last ten seconds, then S1 E2.
#   run-gate.ps1 ... -Checks credits-land, credits-land-silo        (manifest\credits1232.psd1)
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\6-credits-land.ps1
# Against the fake server only (its Jellyfin profile marks the last 40 s as credits; its native Silo the last 45 s, and until
# Silo's markers are in, the file's "Credits" chapter 100 s before the end). Dot-sourced by drive.ps1 after the sign-in (Nixie's
# controls, the default). Every name here starts with cl / Cl-. ASCII only.

$script:g4DefaultId = 'credits-land'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

$clDriveIn = (Get-GateTheme) -eq 'DriveIn'
function Cl-Shown([string]$Id) { $e = Find-Ui -Id $Id; if ($e -and -not $e.Current.IsOffscreen) { $e } }
function Cl-Episode {
    $e = Find-Ui -Id 'SubtitleText'
    if (-not $e -and (Get-Command KM-OvMove -ErrorAction SilentlyContinue)) { KM-OvMove; $e = Wait-Until { Find-Ui -Id 'SubtitleText' } -Seconds 3 -PollMs 100 }
    if ($e) { $e.Current.Name } else { '' }
}
# the countdown as the prompt says it: its seconds, or $null while it does not count
function Cl-Count { $p = Cl-Shown 'NextPill'; if ($p -and $p.Current.Name -match '^Next episode in (\d+)') { [int]$Matches[1] } }
function Cl-Tubes { $c = Cl-Shown 'UpNextCount'; if ($c -and $c.Current.Name -match '^Starts in (\d+) seconds?$') { [int]$Matches[1] } }
function Cl-Board { [bool](Cl-Shown 'UpNextHeading') }
# the seconds the player shows as played ("9:32", "1:09:32"); $null when the bars are away
function Cl-Elapsed {
    $e = Find-Ui -Id 'ElapsedText'
    if (-not $e -or $e.Current.Name -notmatch '^(?:(\d+):)?(\d+):(\d\d)$') { return $null }
    [int]$(if ($Matches[1]) { $Matches[1] } else { 0 }) * 3600 + [int]$Matches[2] * 60 + [int]$Matches[3]
}
function Cl-Season {
    Key 0xA6   # the Back key
    if (-not (Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -and (Find-EpisodeRow)) { $true } } -Seconds 25 -PollMs 300)) { throw 'Back did not show the season''s page' }
    $script:page = 'season'
    Start-Sleep -Milliseconds 1500
}
# what stands once playback has landed inside the credits, and what follows: a full countdown on the same episode, counted
# down, then the next episode by itself
function Cl-Landed([string]$Case, [double]$WaitSeconds) {
    $first = Wait-Until { Cl-Count } -Seconds $WaitSeconds -PollMs 120
    $on = Cl-Episode
    # (the other button and the board come with the prompt, a moment after its name counts)
    $keep = Wait-Until { Cl-Shown 'CancelNextButton' } -Seconds 2 -PollMs 100
    if ($clDriveIn) { [void](Wait-Until { if ($null -ne (Cl-Tubes)) { $true } } -Seconds 2 -PollMs 100) }
    $board = if ($clDriveIn) { [bool](Wait-Until { if (Cl-Board) { $true } } -Seconds 2 -PollMs 100) } else { Cl-Board }
    $tubes = Cl-Tubes
    $now = Cl-Count
    $at = Cl-Elapsed
    Shot "$(G4-Id)-$Case"
    G4-Check $Case 'the same episode still plays: landing in its credits did not start the next one' ($on -like "*$($clE1.name)") "shown '$on'$(if ($null -ne $at) { ", $at s played of $([int]$clRuntime)" })"
    G4-Check $Case 'the Next prompt counts a full countdown from where playback landed, with Watch credits beside it' `
        ($null -ne $first -and $first -ge 8 -and $first -le 10 -and [bool]$keep -and $keep.Current.Name -like 'Watch credits*') `
        "first seen 'Next episode in $first'; the other button '$(if ($keep) { $keep.Current.Name })'"
    if ($clDriveIn) {
        G4-Check $Case 'Drive-in: the Up next board stands, and its tubes count the prompt''s seconds' ($board -and $null -ne $tubes -and $null -ne $now -and [math]::Abs($tubes - $now) -le 2) "board $board, tubes $tubes, prompt $now"
    }
    else { G4-Check $Case "$(Get-GateTheme): no board, the prompt alone" (-not $board) "board $board" }
    Start-Sleep -Seconds 4
    $later = Cl-Count
    G4-Check $Case 'four seconds on it has counted down, on the same episode' ($null -ne $first -and $null -ne $later -and $later -le $first - 2 -and $later -ge $first - 7 -and (Cl-Episode) -like "*$($clE1.name)") "from $first to $later; shown '$(Cl-Episode)'"
    $next = Wait-Until { $t = Cl-Episode; if ($t -like "*$($clE2.name)") { $t } } -Seconds 16 -PollMs 250
    G4-Check $Case 'when the countdown has run, the next episode starts by itself' ([bool]$next) "shown '$(Cl-Episode)'"
    Start-Sleep -Seconds 2
}

# ---- the start: the series not watched, its first season's page, S1 E1 playing ------------------------------------------------
$clSeries = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
$clS1 = @($clSeries.episodes | Where-Object { $_.season -eq 1 } | Sort-Object index)
$clE1 = @($clS1 | Where-Object { $_.name -eq $fixture.episode.name }) | Select-Object -First 1
if (-not $clE1) { $clE1 = $clS1[0] }
$clE2 = @($clS1 | Where-Object { $_.index -eq $clE1.index + 1 }) | Select-Object -First 1
$clRuntime = [double]$clE1.runtime
if (-not $clE2 -or $clRuntime -le 200) { throw 'the fake names no episode with one after it and room for its credits' }
$clLand = [math]::Round($clRuntime - 28, 1)
Say "$(G4-Id): '$($clE1.name)' then '$($clE2.name)', $([int]$clRuntime) s each; landing at $clLand s; theme $(Get-GateTheme)"
if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native' -and $script:page -notin 'series', 'season') {
    # a native Silo sorts its Shows without the leading article, so the series is not among the first cards: its letter first
    Open-Library $fixture.series.library
    $clLetter = Wait-Until { Find-Ui -Name 'Jump to S' -Type 'Button' } -Seconds 20 -PollMs 250
    if ($clLetter) { Say "$(G4-Id): the letter S ($(Invoke-Element $clLetter))"; Start-Sleep -Seconds 3 }
    $script:page = "library:$($fixture.series.library)"
}
Step-Season $false
$clRow = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 200
if (-not $clRow) { throw 'no row for the episode on the season''s page' }
[void](Invoke-Element $clRow)
$clRow = $null
$script:page = 'player'
if (-not (Wait-Ui -Id 'PlayPauseButton' -OffscreenToo -Seconds 40)) { throw 'the player did not show' }
Start-Sleep -Seconds 5
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-SetWindowed

# ---- seek: moved into the credits with the keyboard, while it plays -------------------------------------------------------------
G4-Part 'seek' {
    KM-Ready $false
    # digit 9 (90 %), then 5 s steps, to at least 12 s inside the later of the fake's credits marks (40 s before the end)
    [void](KM-Press '9'); Start-Sleep -Milliseconds 700
    for ($i = 0; $i -lt 30 -and ($null -eq (KM-Num 'time-pos') -or (KM-Num 'time-pos') -lt $clLand); $i++) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 300 }
    Say "$(G4-Id): moved to $([int](KM-Num 'time-pos')) s of $([int]$clRuntime)"
    Cl-Landed 'seek' 6
}

# ---- resume: left inside its credits, played again from the season's page -------------------------------------------------------
G4-Part 'resume' {
    KM-SetPaused $false
    Cl-Season
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $clE1.id; seconds = $clLand })
    Key 0x52   # R: the season's page asks again, so its row has the point
    Start-Sleep -Milliseconds 2000
    $row = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 250
    if (-not $row) { throw 'no row for the episode on the season''s page' }
    [void](Invoke-Element $row)
    $row = $null
    $script:page = 'player'
    if (-not (Wait-Ui -Id 'PlayPauseButton' -OffscreenToo -Seconds 40)) { throw 'the player did not show' }
    Cl-Landed 'resume' 40
}

# ---- scene: credits with a scene after them --------------------------------------------------------------------------------------
G4-Part 'scene' {
    KM-SetPaused $false
    Cl-Season
    # S1 E3, not played yet in this run: a native Silo's markers are read once a file and kept
    $e3 = @($clS1 | Where-Object { $_.index -eq $clE2.index + 1 })[0]
    $e4 = @($clS1 | Where-Object { $_.index -eq $clE2.index + 2 })[0]
    if (-not $e4) { throw 'the fake''s first season has no fourth episode' }
    $clE1 = $e3; $clE2 = $e4   # in this part only
    [void](Invoke-Server '/__harness/segments' 'POST' @{ outro_seconds = 45; outro_after = 25 })
    [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $clE1.id; seconds = [math]::Round($clRuntime - 66, 1) })
    Key 0x52
    Start-Sleep -Milliseconds 2000
    $row = Wait-Until { Find-Ui -Name $clE1.name -Type 'ListItem' -Contains -OffscreenToo } -Seconds 20 -PollMs 250
    if (-not $row) { throw 'no row for the episode on the season''s page' }
    [void](Invoke-Element $row)
    $row = $null
    $script:page = 'player'
    if (-not (Wait-Ui -Id 'PlayPauseButton' -OffscreenToo -Seconds 40)) { throw 'the player did not show' }
    $pill = Wait-Until { Cl-Shown 'NextPill' } -Seconds 40 -PollMs 120
    Start-Sleep -Seconds 2   # Silo's marker takes the place of the file's Credits chapter
    $pill = Cl-Shown 'NextPill'
    Shot "$(G4-Id)-scene"
    G4-Check 'scene' 'in the credits the prompt offers the next episode and counts nothing' ([bool]$pill -and $pill.Current.Name -like 'Next episode*' -and $null -eq (Cl-Count) -and -not (Cl-Shown 'CancelNextButton')) "the prompt '$(if ($pill) { $pill.Current.Name })'"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $counted = $null
    while ($clock.Elapsed.TotalSeconds -lt 40 -and $null -eq $counted) { Start-Sleep -Milliseconds 400; $counted = Cl-Count }
    $waited = [math]::Round($clock.Elapsed.TotalSeconds, 1)
    $left = $clRuntime - (KM-Num 'time-pos')
    G4-Check 'scene' 'the count comes only in the last ten seconds, after the scene, on the same episode' ($null -eq $counted -or ($left -le 11 -and (Cl-Episode) -like "*$($clE1.name)")) "counting after $waited s, $([math]::Round($left, 1)) s before the end"
    if ($null -eq $counted) { $counted = Wait-Until { Cl-Count } -Seconds 25 -PollMs 200; $left = $clRuntime - (KM-Num 'time-pos') }
    G4-Check 'scene' 'the end''s own count runs' ($null -ne $counted -and $left -le 11) "'$counted', $([math]::Round($left, 1)) s before the end"
    $next = Wait-Until { $t = Cl-Episode; if ($t -like "*$($clE2.name)") { $t } } -Seconds 25 -PollMs 250
    G4-Check 'scene' 'then the next episode starts by itself' ([bool]$next) "shown '$(Cl-Episode)'"
    [void](Invoke-Server '/__harness/segments' 'POST' @{ outro_seconds = 40; outro_after = 0 })
}

[KeysMatrix]::Close()
