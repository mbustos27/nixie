# Nixie 1.14 (1.13's known issue: every Silo episode start waited up to 3 s for Silo's kept audio of its show before mpv loaded), the
# basics gate, class 6: a quick start on the fake server's silo-native profile only (never a real server nor the local Silo QA server),
# signed in natively by 2-silo111-add.ps1 (-Before). Silo's audio-prefs route answers late (the fake's latency rule, set once the season
# page is open), and the Play press is timed. GATE_AUDIO_START names the case:
#   one   the episode's file lists one audio track (FAKESERVER_SILO native_audio_listed 1) and audio-prefs answers 8 s late: the episode
#         starts (Silo's playback start asked) less than 3 s after Play, and the video shows. 1.13 waited 3 s for the answer first.
#   two   two audio tracks, Silo keeping Japanese for the show (set as Silo's own web app would), audio-prefs answered 2.5 s late: the
#         show's audio is read once (the read begun as the play went out is the one the start waits for), the start asks Silo for
#         Japanese, and the video shows. The time from Play to the start is said in the log.
#   run-gate.ps1 ... -Checks silo-audio-start-one,silo-audio-start-two      (manifest\fix114.psd1)
# Dot-sourced by drive.ps1: every name here starts with sa / SA- (silo111-common.ps1's with s111 / S111-). ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')

$saCase = if ($env:GATE_AUDIO_START) { $env:GATE_AUDIO_START } else { 'one' }
$saId = "silo-audio-start-$saCase"
$saLate = if ($saCase -eq 'one') { 8000 } else { 2500 }

function SA-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "${saId}: $What" $Ok $Detail }

# a request of Silo's own web app (the harness's own native session as the fake account, never the app's), signed out at once
function SA-WebApp([string]$Method, [string]$Path, $Body = $null) {
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $creds = $null
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    try {
        if ($null -eq $Body) { Invoke-RestMethod -Method $Method -Uri "$own$Path" -Headers $h -TimeoutSec 20 }
        else { Invoke-RestMethod -Method $Method -Uri "$own$Path" -Headers $h -ContentType 'application/json' -TimeoutSec 20 -Body ($Body | ConvertTo-Json -Depth 6) }
    }
    finally {
        [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
        $login = $null; $h = $null
    }
}

function SA-Ms([double]$From, [double]$To) { [int](($To - $From) * 1000) }
# the fake logs a request once answered: t is when the answer went out, ms how long it took, so it arrived at t - ms
function SA-Arrived($Request) { [double]$Request.t - [double]$Request.ms / 1000.0 }

# the show's page found as a user finds one in a big library (the search box: 8-silo111-native.ps1's Sx-OpenBySearch), then its season
$saBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
if (-not $saBox) { throw 'no search box' }
[void][OffscreenUi]::SetFocus($saBox)
try { ($saBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($fixture.series.name) } catch { }
Start-Sleep -Milliseconds 600
Key 0x0D
Open-Card $fixture.series.name
SA-Check 'the show''s page opened' ([bool](Wait-ItemPage $fixture.series.name)) $fixture.series.name
$script:page = 'series'
Start-Sleep -Seconds 2
Step-Season $false

if ($saCase -eq 'two') {
    # Silo keeps Japanese for the show, as the profile's other device left it
    $saFound = SA-WebApp 'GET' "/api/v2/catalog?type=series&limit=50&q=$([uri]::EscapeDataString($fixture.series.name))"
    $saCid = @($saFound.items | Where-Object { $_.title -eq $fixture.series.name } | ForEach-Object { $_.content_id }) | Select-Object -First 1
    if ($saCid) {
        [void](SA-WebApp 'PUT' "/api/v2/audio-prefs/$([uri]::EscapeDataString($saCid))" @{ audio_language = 'ja'; audio_track_index = 1; track_signature = @{ language = 'jpn'; title = 'Japanese'; codec = 'aac' } })
    }
    SA-Check 'Silo keeps Japanese for the show (set as its own web app)' ([bool]$saCid) "$saCid"
}

[void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @(, @('^/api/v2/audio-prefs/', $saLate)) })
$saPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
if (-not $saPlay) { $saPlay = Find-EpisodeRow }
SA-Check 'the season page has Play' ([bool]$saPlay)
$saAt = Get-Epoch   # timed from the press
[void](Invoke-Element $saPlay)
$script:page = 'player'
$saStart = Wait-Until { S111-Requests 'native-playback-start' $saAt | Select-Object -First 1 } -Seconds 40 -PollMs 100
$saLit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 40 -PollMs 100
$saLitAt = Get-Epoch
# the audio read is logged once answered: case one's comes 8 s late, so it is waited for
$saPrefs = @(Wait-Until { $r = @(S111-Requests 'native-audio-prefs' $saAt | Where-Object { $_.method -eq 'GET' }); if ($r.Count) { $r } } -Seconds ($saLate / 1000 + 8) -PollMs 200)
$saReadAt = ($saPrefs | ForEach-Object { SA-Arrived $_ } | Measure-Object -Minimum).Minimum
$saStartMs = if ($saStart) { SA-Ms $saAt (SA-Arrived $saStart) } else { -1 }
$saPrefsSaid = ($saPrefs | ForEach-Object { "asked at $(SA-Ms $saAt (SA-Arrived $_)) ms, answered at $(SA-Ms $saAt ([double]$_.t)) ms" }) -join '; '
Say "${saId}: Play to Silo's playback start $saStartMs ms; the video lit $(SA-Ms $saAt $saLitAt) ms after Play; audio-prefs (answered $saLate ms late): $(if ($saPrefsSaid) { $saPrefsSaid } else { 'none answered yet' })"
SA-Check 'the video shows' ([bool]$saLit) "$saLit% not black"
Shot "$saId-playing"

if ($saCase -eq 'one') {
    # timed from the read reaching Silo, not from the press: the app's own way to its first request (the page, the backend's
    # start) took about 2 s of every run, and a slower machine takes more
    $saAfterRead = if ($saStart -and $saReadAt) { SA-Ms $saReadAt (SA-Arrived $saStart) } else { -1 }
    SA-Check 'one audio track: the episode starts without waiting for Silo''s kept audio (its start asked under 2 s after the read of it reached Silo)' `
        ($saStart -and $saReadAt -and $saAfterRead -lt 2000) "the start came $saAfterRead ms after the read; Play to start $saStartMs ms (1.13 waited 3 s for the answer)"
}
else {
    $saNative = @((Invoke-Server '/__harness/summary').reports | Where-Object { $_.kind -eq 'NativeStart' -and $_.t -ge $saAt }) | Select-Object -First 1
    SA-Check 'the show''s audio is read once: the read begun with the play is the one the start waits for' ($saPrefs.Count -eq 1) "$($saPrefs.Count) GET(s): $saPrefsSaid"
    SA-Check 'the start asks Silo for the show''s kept audio, Japanese (the second track)' ($saNative -and "$($saNative.audio)" -eq '1') "audio_track_index $(if ($saNative) { "'$($saNative.audio)'" } else { '(no start)' })"
}

[void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @() })
Key 0x1B   # Back: the player is left
Start-Sleep -Seconds 3
Test-SiloZeroCompat $saId
