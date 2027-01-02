# The basics gate (Nixie 1.26.1, class 5, owner again1261): a show watched again, and a short play, on Jellyfin, against the fake server.
#   rewatch  the showcase series is watched 300 days ago but for its last two episodes, and its first two episodes again these days:
#            its page's Play names the third episode, its first season is the one listed, and Play plays that episode.
#   short    nothing of it is watched; the server forgets a place under 20 % of a title. S1 E1 played for over half a minute and left:
#            the server holds the place, and the show's Play says Resume S1 E1.
#   close    nothing of it is watched; S1 E1 plays for as long and the window is closed over it: once Nixie has gone the server holds the place.
# Dot-sourced by drive.ps1: every name here starts with ag / Ag-. ASCII only.
. (Join-Path $PSScriptRoot 'g3-common.ps1')
$agId = if ($env:GATE_ID) { $env:GATE_ID } else { 'again1261' }
function Ag-Played($Item, [bool]$Played, $DaysAgo) {
    $b = @{ id = $Item; played = $Played }; if ($null -ne $DaysAgo) { $b.days_ago = $DaysAgo }
    Invoke-Server '/__harness/played' 'POST' $b
}
function Ag-Play([string]$Verb, [string]$Code) { Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, $Verb, $Code) } -Seconds 10 -PollMs 300 }
function Ag-AnyPlay { foreach ($v in 'Play', 'Resume') { $b = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, $v, ' S'); if ($b) { return $b.Current.Name } }; 'none' }
function Ag-Back {
    Key 0xA6
    [void](Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton' -OffscreenToo)) { $true } } -Seconds 25 -PollMs 300)
    G3-Settle 2500
}

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1600, 900); G3-Settle 1500
$agAll = @((Ag-Played $fixture.series.id $true 300).episodes | Sort-Object season, index)
$agSeason = @($agAll | Where-Object { $_.season -eq 1 })
[void](Ag-Played $agAll[$agAll.Count - 1].id $false $null)
[void](Ag-Played $agAll[$agAll.Count - 2].id $false $null)
[void](Ag-Played $agSeason[0].id $true 2) # started a second time (the whole series is above): that is what watched again is
[void](Ag-Played $agSeason[1].id $true 1)

# ---- rewatch ------------------------------------------------------------------------------------------------------------------------------
Step-Series $false
G3-Settle 2000
$agCode = "S1 E$($agSeason[2].index)"
$agPlay = Ag-Play 'Play' $agCode
G3-Check $agId 'rewatch' 'Play names the episode after the two watched again, not the first one never watched' ([bool]$agPlay) "expected $agCode; the button: $(Ag-AnyPlay)"
Shot (Safe-Name "$agId-$g3Theme-rewatch")
if ($agPlay) {
    [void](Invoke-Element $agPlay)
    $agOn = Wait-Until { $e = Find-Ui -Id 'SubtitleText' -OffscreenToo; if ($e -and $e.Current.Name -like "*$($agSeason[2].name)*") { $e.Current.Name } } -Seconds 40 -PollMs 250
    G3-Check $agId 'rewatch' 'and the player gets that episode' ([bool]$agOn) "shown '$agOn'"
    Ag-Back
}

# ---- short --------------------------------------------------------------------------------------------------------------------------------
[void](Ag-Played $fixture.series.id $false $null)
[void](Invoke-Server '/__harness/resume' 'POST' @{ min_pct = 20 })
Key 0x52
G3-Settle 3000
$agPlay = Ag-Play 'Play' "S1 E$($agSeason[0].index)"
if ($agPlay) { [void](Invoke-Element $agPlay) }
$agUp = Wait-Ui -Id 'PlayPauseButton' -OffscreenToo -Seconds 40
G3-Check $agId 'short' 'S1 E1 plays' ([bool]$agUp) "the button: $(Ag-AnyPlay)"
Start-Sleep -Seconds 42
Ag-Back
$agHeld = Wait-Until { $x = @((Invoke-Server '/__harness/userdata' 'POST' @{ series = $fixture.series.id }).episodes | Where-Object { $_.id -eq $agSeason[0].id })[0]; if ($x.position -gt 0) { $x } } -Seconds 8 -PollMs 400
$agShare = [math]::Round(100 * $agHeld.position / 1e7 / $agSeason[0].runtime, 1)
G3-Check $agId 'short' 'the server holds the place of a play under its share of the title' ($agHeld -and $agHeld.position -ge 30e7 -and $agShare -lt 20) "$([math]::Round($agHeld.position / 1e7, 1)) s, $agShare %"
$agResume = Ag-Play 'Resume' "S1 E$($agSeason[0].index)"
G3-Check $agId 'short' 'and the show''s Play resumes it' ([bool]$agResume) "the button: $(Ag-AnyPlay)"
Shot (Safe-Name "$agId-$g3Theme-short")

# ---- close --------------------------------------------------------------------------------------------------------------------------------
[void](Ag-Played $fixture.series.id $false $null)
Key 0x52
G3-Settle 3000
$agPlay = Ag-Play 'Play' "S1 E$($agSeason[0].index)"
if ($agPlay) { [void](Invoke-Element $agPlay) }
$agUp = Wait-Ui -Id 'PlayPauseButton' -OffscreenToo -Seconds 40
Start-Sleep -Seconds 42
Step-Close "$agId-close"
$agHeld = @((Invoke-Server '/__harness/userdata' 'POST' @{ series = $fixture.series.id }).episodes | Where-Object { $_.id -eq $agSeason[0].id })[0]
G3-Check $agId 'close' 'the window closed over a short play: once Nixie has gone the server holds its place' ($agUp -and $agHeld.position -ge 30e7) "played $([bool]$agUp), $([math]::Round($agHeld.position / 1e7, 1)) s"
$script:navPane = $null
Start-App 'again_restart_ms'
[void](Invoke-Server '/__harness/resume' 'POST' @{ min_pct = 0 })
