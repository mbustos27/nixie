# Friends on a profile with an age limit: signed in natively as the fake's PG profile "Kids" (before-110-silo-native.ps1), with suggestions kept on this PC
# (social.json, written while the app is closed) of a film rated PG or under and of films above it. Against the fake server only.
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:SN_PROFILE='Kids'; $env:FAKESERVER_SILO='{"native_profiles": "kids", "native_watchlist_seed": 2}'
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-122-suggest-age.ps1
#   1. the film under the limit is named, by the server's name, and the page says that some are hidden; no film above PG is named anywhere on the page, nor
#      by a note; the suggestion of only such a film is a row with no name, to be dismissed;
#   2. with the limits refused (503) a new visit names nothing and says the same; answered again, the next visit names the film.
# Dot-sourced by drive.ps1: every name here starts with sa / Sa. ASCII only.
$saTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
function Sa-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
function Sa-Friends { Open-Nav 'Home'; Start-Sleep -Milliseconds 1200; Open-Nav 'Friends'; [void](Wait-Ui -Name 'Suggested by friends' -OffscreenToo -Seconds 15) }
function Sa-Pack([string]$Id, [string]$Note, $Titles) {
    @{ PackId = $Id; FromId = 'sam'; FromName = 'Sam'; ReceivedAt = '2026-12-20T12:00:00+00:00'; Seen = $false; Dismissed = $false
        Pack = @{ v = 1; id = $Id; at = '2026-12-20T12:00:00+00:00'; note = $Note; titles = @($Titles | ForEach-Object { @{ k = 'movie'; n = "Samwise calls it $($_.name)"; tmdb = ([string]$_.content_id -replace '^movie-tmdb-', '') } }) } }
}

$saSeeded = Wait-Until { $s = @((Invoke-Server '/__harness/silo-native').watchlist_seeded); if ($s.Count -ge 4) { , $s } } -Seconds 40 -PollMs 400
if (-not $saSeeded) { throw 'the fake named no seeded films' }
$saUnder = @($saSeeded | Where-Object { -not $_.over_pg -and $_.content_id -match '^movie-tmdb-\d+$' })
$saOver = @($saSeeded | Where-Object { $_.over_pg })
$saRead = Wait-Until { @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Where-Object { Select-String -LiteralPath $_.FullName -Pattern 'Library index: \d+ titles in' -Quiet }).Count -gt 0 } -Seconds 90 -PollMs 1000
Check "suggest-age [$saTag]: the library index is read" ([bool]$saRead) ''
Start-Sleep -Seconds 6
Step-Close 'relaunch'
$saStore = @{ Friends = @(); Inbox = @((Sa-Pack 'pack-a' "$($saOver[0].name) is the best" @($saUnder[0], $saOver[0])), (Sa-Pack 'pack-b' '' @(, $saOver[1])), (Sa-Pack 'pack-c' 'A nice one' @(, $saUnder[1]))) }
[IO.File]::WriteAllText((Join-Path $DataDir 'social.json'), ($saStore | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding $false))
$script:navPane = $null
Start-App 'relaunch_window_ms'
$saShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
if (-not $saShell) { throw 'no shell after the relaunch' }
$script:navPane = $saShell
Start-Sleep -Seconds 3

function Sa-NoneOver([string]$When) {
    $named = @($saOver | Where-Object { Sa-Has $_.name 0.3 } | ForEach-Object { $_.name })
    Check "suggest-age [$saTag]: ${When}, no film above PG is named on the page, by a note either" ($named.Count -eq 0) "named: $($named -join ', ')"
}

# ---- 1. what the limit lets through
Sa-Friends
Check "suggest-age [$saTag]: a film rated PG or under is named" ((Sa-Has $saUnder[0].name 20) -and (Sa-Has $saUnder[1].name 5)) "$($saUnder[0].name), $($saUnder[1].name)"
Check "suggest-age [$saTag]: by the server's name, not the friend's" (-not (Sa-Has 'Samwise calls it')) ''
Check "suggest-age [$saTag]: the page says that some are hidden" (Sa-Has 'Some suggestions are hidden.') ''
Check "suggest-age [$saTag]: no note is shown under a limit" (-not (Sa-Has 'A nice one')) ''
Check "suggest-age [$saTag]: a suggestion with nothing to name is there to be dismissed" (Sa-Has '1 title, hidden') ''
Sa-NoneOver 'with the limit read'
$saAt = Find-Ui -Name "Dismiss the suggestion from Sam" -Type 'Button' -OffscreenToo
if ($saAt) { try { $saAt.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch { [void][OffscreenUi]::SetFocus($saAt) } }
Start-Sleep -Milliseconds 900
Shot 'suggest-age-friends'

# ---- 2. the limits can't be read, then can
[void](Invoke-Server '/__harness/silo' 'POST' @{ native_profiles_refuse = 503 })
Sa-Friends
Check "suggest-age [$saTag]: with the limits refused, the page says that some are hidden" (Sa-Has 'Some suggestions are hidden.' 10) ''
Start-Sleep -Seconds 3
Check "suggest-age [$saTag]: and names none, those under the limit either" (-not (Sa-Has $saUnder[0].name) -and -not (Sa-Has $saUnder[1].name)) ''
Sa-NoneOver 'with the limits refused'
Shot 'suggest-age-refused'
[void](Invoke-Server '/__harness/silo' 'POST' @{ native_profiles_refuse = 0 })
Sa-Friends
Check "suggest-age [$saTag]: answered again, the next visit names them" (Sa-Has $saUnder[0].name 20) ''
