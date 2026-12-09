# Nixie 1.10 (B11), the Trailer button's own lookup on TMDb when the server lists no trailer, as the user meets it, against
# the fake server (its showcase movie with no trailer listed: POST /__harness/trailer {"none": true}) and its strict fake
# TMDb (outside_tmdb_trending.py's /3/{movie,tv}/<id>/videos; a harness run's outside requests go there, never to TMDb).
#   run-offscreen.ps1 -Script movie -NoA11y -Then offscreen\then-110-trailer.ps1   (NIXIE_LAYOUT=DriveIn|Cinematic|Editorial|Classic)
# Covers: the button shows with none listed and drawing the page asks TMDb nothing; Enter on Trailer (keyboard first): the
# theatre opens at once looking, then TMDb's official trailer plays (one request, the Bearer, the languages, no api_key);
# a second press plays at once and asks nothing; Settings > Playback > Look up trailers on TMDb is there and on, and off it
# asks nothing and says so; "No trailer found" (mouse first, a click on Close); Esc while TMDb is slow closes it and the late
# answer shows nowhere (and is kept); a refusal in Nixie's words. Each time the keyboard is inside and comes back to Trailer.
# Dot-sourced by drive.ps1: every name here starts with tk. ASCII only.

$tkTag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'classic' }
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'chord-keys.ps1') }

function TK-Log([double]$Since) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
        Get-Content -LiteralPath $_.FullName -Encoding utf8 | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match '^(\S+ \S+ [+-]\d\d:\d\d) \[(INF|WRN)\] \[trailer\] (.*)$' } | ForEach-Object {
            $tkWhen = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParse(($_ -split ' \[(INF|WRN)\] ')[0], [ref]$tkWhen) -and $tkWhen.ToUnixTimeMilliseconds() / 1000.0 -ge $Since) { ($_ -split '\[trailer\] ', 2)[1] }
        }
    })
}
function TK-Button { Wait-Ui -Name 'Watch trailer' -Type 'Button' -Seconds 15 }
# the fake TMDb's own record of the videos requests since $Since (path, query, whether the Bearer was right; never the token)
function TK-Videos([double]$Since) {
    @((Invoke-Server '/__harness/outside/config').'api.themoviedb.org'.requests | Where-Object { $_.t -ge $Since -and $_.path -match '^/3/(movie|tv)/\d+(/videos)?$' })
}
function TK-Config([hashtable]$Videos) { [void](Invoke-Server '/__harness/outside/config' 'POST' @{ 'api.themoviedb.org' = @{ videos = $Videos } }) }
function TK-Reload {
    $tkAt = Get-Epoch
    Key 0x52   # R: the movie page asks the server again
    [void](Wait-Until { @(Get-Requests $tkAt | Where-Object { $_.auth -and $_.path -match [regex]::Escape($fixture.movie.id) }) | Select-Object -First 1 } -Seconds 10 -PollMs 200)
    Start-Sleep -Seconds 2
}
function TK-Closed([string]$How, [double]$Since) {
    $tkGone = Wait-Until { @(TK-Log $Since | Where-Object { $_ -eq 'theatre closed' }) | Select-Object -First 1 } -Seconds 6 -PollMs 150
    Check "trailer lookup: $How closes the theatre" ([bool]$tkGone)
    $tkBack = Wait-Until { $f = CK-Focus; if ($f -match "'Watch trailer'") { $f } } -Seconds 5 -PollMs 150
    Check "trailer lookup: after $How, the keyboard is back on Trailer" ([bool]$tkBack) "$(CK-Focus)"
}
function TK-Press([switch]$Mouse) {
    $tkB = TK-Button
    if (-not $tkB) { return $null }
    $tkAt = Get-Epoch
    if ($Mouse) { CK-Click $tkB }
    else { [void][OffscreenUi]::SetFocus($tkB); Start-Sleep -Milliseconds 300; $tkAt = Get-Epoch; Key 0x0D }
    return $tkAt
}
function TK-Switch {
    Wait-Until {
        $all = ([OffscreenUi]::Root($script:hwnd, $script:ui.Id)).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Look up trailers on TMDb')))
        foreach ($e in $all) { $p = $null; if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return $e } }
    } -Seconds 15 -PollMs 200
}
function TK-On($Element) { $p = $null; if ($Element -and $Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return $p.Current.ToggleState -eq 'On' }; $false }
# Settings > Playback > Look up trailers on TMDb to $On (each flip back off then on forgets TMDb's answers), then Back to the
# movie, drawn again with R (the Trailer button follows the switch) unless -NoReload
function TK-SetSwitch([bool]$On, [switch]$Forget, [switch]$NoReload) {
    Open-Nav 'Settings'
    $tkS = TK-Switch
    if (-not $tkS) { Check 'trailer lookup: Settings has the switch Look up trailers on TMDb' $false; return }
    if ($Forget -and (TK-On $tkS)) { [void](Invoke-Element $tkS); Start-Sleep -Milliseconds 500 }
    if ((TK-On $tkS) -ne $On) { [void](Invoke-Element $tkS); Start-Sleep -Milliseconds 500 }
    Check "trailer lookup: the switch is $(if ($On) { 'on' } else { 'off' })$(if ($Forget) { ' again (its answers forgotten)' })" ((TK-On $tkS) -eq $On)
    CK-Key 'Alt+Left'
    Start-Sleep -Milliseconds 1500
    if (-not $NoReload) { TK-Reload; [void](TK-Button) }
    Start-Sleep -Milliseconds 500
}
function TK-Message([string]$How, [string]$Text, [double]$Since, [string]$ShotName) {
    $tkPanel = Wait-Ui -Name $Text -Seconds 15
    Check "trailer lookup ($How): Nixie's message, Narrator's name what it says ('$Text')" ([bool]$tkPanel) ((TK-Log $Since) -join ' | ')
    $tkOnClose = Wait-Until { $f = CK-Focus; if ($f -match "^Button 'Close'") { $f } } -Seconds 5 -PollMs 150
    Check "trailer lookup ($How): the keyboard is on the message's Close" ([bool]$tkOnClose) "$(CK-Focus)"
    $tkElsewhere = @('Watch on YouTube') | Where-Object { Find-Ui -Name $_ -Type 'Button' }
    Check "trailer lookup ($How): the message offers no other way out but Close (nowhere else to watch)" (-not $tkElsewhere) "$tkElsewhere"
    if ($ShotName) { Start-Sleep -Milliseconds 500; Shot $ShotName }
}

# --- the guard: the app's outside requests go to the fake server, never to TMDb ------------------------------------------
$tkLog = Get-ChildItem -LiteralPath (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
$tkFake = $tkLog -and (Select-String -LiteralPath $tkLog.FullName -Pattern '\[outside\] harness run: every outside source goes to "?http://127\.0\.0\.1:' -Quiet)
Check "trailer lookup ($tkTag): the app sends its outside requests to the fake server" ([bool]$tkFake) $(if ($tkLog) { $tkLog.Name } else { 'no app log' })
if ($tkFake) {

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080)
Start-Sleep -Milliseconds 1200
[void](Invoke-Server '/__harness/trailer' 'POST' @{ mode = 'play'; url = ''; none = $true })
TK-Config @{ mode = 'ok'; slow = 0 }
$tkAt0 = Get-Epoch
TK-Reload

# 1. the button shows (the movie has a TMDb id), and drawing the page asked TMDb nothing
$tkB = TK-Button
Check 'trailer lookup: with no trailer listed, the movie page still has its Trailer button (the film has a TMDb id)' ([bool]$tkB)
Start-Sleep -Seconds 2
Check 'trailer lookup: drawing the page asked TMDb nothing' (@(TK-Videos $tkAt0).Count -eq 0) "$(@(TK-Videos $tkAt0).Count) videos requests"

# 2. keyboard first: the theatre opens at once looking, then TMDb's official trailer plays in it
$tkAt = TK-Press
if ($tkAt) {
    $tkLooking = Wait-Until { @(TK-Log $tkAt | Where-Object { $_ -like 'theatre opened (looking on TMDb*' }) | Select-Object -First 1 } -Seconds 8 -PollMs 150
    Check 'trailer lookup (keyboard first): Enter on Trailer opens the theatre at once, looking on TMDb' ([bool]$tkLooking) ((TK-Log $tkAt) -join ' | ')
    $tkEmbed = Wait-Until { @(Get-Requests $tkAt | Where-Object { $_.path -like '/__harness/trailer/*' }) | Select-Object -First 1 } -Seconds 20 -PollMs 200
    Check "trailer lookup (keyboard first): TMDb's official YouTube trailer plays (the harness's embed page for TmdbTrailer)" ([bool]($tkEmbed -and $tkEmbed.path -eq '/__harness/trailer/TmdbTrailer')) "$($tkEmbed.path)"
    $tkV = @(TK-Videos $tkAt)
    $tkQ = if ($tkV.Count) { $tkV[0].query.include_video_language } else { '' }
    Check 'trailer lookup (keyboard first): one request to TMDb, the title with its videos, the Bearer only, the languages then English then none, no api_key' `
        ($tkV.Count -eq 1 -and $tkV[0].bearer_ok -and -not $tkV[0].api_key_in_url -and $tkV[0].path -match '^/3/movie/\d+$' -and "$($tkV[0].query.append_to_response)" -eq 'videos' -and "$tkQ" -match '^([a-z]{2},)?en,null$') `
        "$($tkV.Count) requests; $(($tkV | ForEach-Object { "$($_.path)?append_to_response=$($_.query.append_to_response)&include_video_language=$($_.query.include_video_language) bearer=$($_.bearer_ok) api_key=$($_.api_key_in_url)" }) -join '; ')"
    $tkFound = @(TK-Log $tkAt | Where-Object { $_ -match "^TMDb asked for a film's trailer \(.*\): \d+ ms, found a Trailer \(official, en\)$" })
    Check 'trailer lookup (keyboard first): the log says what TMDb answered (never an id or a token)' ($tkFound.Count -eq 1 -and -not (@(TK-Log $tkAt) -match 'TmdbTrailer|eyJ')) ((TK-Log $tkAt) -join ' | ')
    $tkIn = Wait-Until { @(TK-Log $tkAt | Where-Object { $_ -match 'keyboard to Close after the page loaded: True' }) | Select-Object -First 1 } -Seconds 10 -PollMs 200
    Check 'trailer lookup (keyboard first): the keyboard is in the theatre (Close) once the trailer is up' ([bool]$tkIn) ((TK-Log $tkAt) -join ' | ')
    Start-Sleep -Milliseconds 1500
    Shot "$tkTag-110-trailer-tmdb-1920"
    $tkAt = Get-Epoch
    Key 0x1B
    TK-Closed 'Esc (TMDb''s trailer)' $tkAt
}
else { Check 'trailer lookup: the movie page has a Trailer button to press' $false }

# 3. a second press: the answer kept, the theatre plays at once, nothing asked
$tkAt = TK-Press
if ($tkAt) {
    $tkOpened = Wait-Until { @(TK-Log $tkAt | Where-Object { $_ -like 'theatre opened*' }) | Select-Object -First 1 } -Seconds 8 -PollMs 150
    Check 'trailer lookup (again): the second press plays at once, with no Looking' ([bool]($tkOpened -and $tkOpened -like 'theatre opened (embed*')) "$tkOpened"
    Start-Sleep -Milliseconds 1500
    Check 'trailer lookup (again): TMDb was asked nothing the second time' (@(TK-Videos $tkAt).Count -eq 0) "$(@(TK-Videos $tkAt).Count)"
    $tkAt2 = Get-Epoch
    Key 0x1B
    TK-Closed 'Esc (again)' $tkAt2
}

# 4. the switch: in Settings > Playback, on by default; off, the film's TMDb-only Trailer button is gone once the page is
# drawn again, and a press on the page kept from before (Back is instant) asks nothing and says so
Open-Nav 'Settings'
$tkS = TK-Switch
Check 'trailer lookup: Settings has Look up trailers on TMDb, on by default' ([bool]($tkS -and (TK-On $tkS)))
CK-Key 'Alt+Left'
[void](TK-Button)
$tkAtOff = Get-Epoch
TK-SetSwitch $false -NoReload
$tkKept = Find-Ui -Name 'Watch trailer' -Type 'Button'
if ($tkKept) {
    $tkAt = TK-Press
    TK-Message 'switch off, the page kept from before' "No trailer found. Nixie got no trailer from the server and didn't ask TMDb: Look up trailers on TMDb is off in Settings, under Playback." $tkAt "$tkTag-110-trailer-off-1920"
    $tkAt2 = Get-Epoch
    Key 0x0D   # Enter on the message's Close
    TK-Closed 'Enter on Close (switch off)' $tkAt2
}
else { Say 'trailer lookup (switch off): the page kept from before already drew no Trailer button' }
TK-Reload
$tkNone = -not (Wait-Ui -Name 'Watch trailer' -Type 'Button' -Seconds 3)
Check 'trailer lookup (switch off): drawn again, the film (a trailer only TMDb could give) has no Trailer button' $tkNone
Check 'trailer lookup (switch off): TMDb was asked nothing' (@(TK-Videos $tkAtOff).Count -eq 0) "$(@(TK-Videos $tkAtOff).Count)"

# 5. on again (what was kept is forgotten); TMDb has nothing: "No trailer found", mouse first, a click on Close
TK-SetSwitch $true
TK-Config @{ mode = 'none'; slow = 0 }
$tkAt = TK-Press -Mouse
if ($tkAt) {
    TK-Message 'none found, mouse first' 'No trailer found. Nixie got no trailer from the server, and TMDb has none in English.' $tkAt "$tkTag-110-trailer-none-1920"
    Check 'trailer lookup (none found): TMDb was asked once (the answer from before the switch-off was forgotten)' (@(TK-Videos $tkAt).Count -eq 1) "$(@(TK-Videos $tkAt).Count)"
    $tkClose = Find-Ui -Id 'CloseButton'
    $tkAt2 = Get-Epoch
    if ($tkClose) { CK-Click $tkClose } else { Key 0x1B }
    TK-Closed 'a click on the message''s Close' $tkAt2
}

# 6. TMDb slow: the theatre says it is looking; Esc closes it while it looks, and the late answer shows nowhere (it is kept)
TK-SetSwitch $true -Forget
TK-Config @{ mode = 'ok'; slow = 5 }
$tkAt = TK-Press
if ($tkAt) {
    $tkL = Wait-Ui -Name 'Looking for a trailer. Nixie got no trailer from the server, so it''s asking TMDb.' -Seconds 6
    Check 'trailer lookup (slow): the theatre says it is looking (Narrator''s name)' ([bool]$tkL) ((TK-Log $tkAt) -join ' | ')
    $tkOnClose = Wait-Until { $f = CK-Focus; if ($f -match "^Button 'Close'") { $f } } -Seconds 4 -PollMs 150
    Check 'trailer lookup (slow): the keyboard is inside while it looks (the message''s Close)' ([bool]$tkOnClose) "$(CK-Focus)"
    Shot "$tkTag-110-trailer-looking-1920"
    $tkAt2 = Get-Epoch
    Key 0x1B
    TK-Closed 'Esc while looking' $tkAt2
    Start-Sleep -Seconds 6
    $tkLate = @(TK-Log $tkAt2 | Where-Object { $_ -like 'theatre opened*' -or $_ -like "TMDb's trailer plays*" })
    $tkDropped = @(TK-Log $tkAt2 | Where-Object { $_ -eq 'the theatre was closed before the answer came: nothing shown' })
    Check 'trailer lookup (slow): the late answer opened nothing (the theatre stays closed)' ($tkLate.Count -eq 0 -and $tkDropped.Count -eq 1) ((TK-Log $tkAt2) -join ' | ')
    TK-Config @{ mode = 'ok'; slow = 0 }
    $tkAt3 = TK-Press
    $tkOpened = Wait-Until { @(TK-Log $tkAt3 | Where-Object { $_ -like 'theatre opened*' }) | Select-Object -First 1 } -Seconds 8 -PollMs 150
    Check 'trailer lookup (slow): the late answer was kept: the next press plays at once, asking nothing' ([bool]($tkOpened -like 'theatre opened (embed*') -and @(TK-Videos $tkAt3).Count -eq 0) "$tkOpened"
    $tkAt4 = Get-Epoch
    Key 0x1B
    TK-Closed 'Esc (after the late answer)' $tkAt4
}

# 7. TMDb refuses (a 502): Nixie's words, never TMDb's page
TK-SetSwitch $true -Forget
TK-Config @{ mode = 'error'; slow = 0 }
$tkAt = TK-Press
if ($tkAt) {
    TK-Message 'TMDb in trouble' "Couldn't look up a trailer. TMDb is having trouble right now. Try again later." $tkAt ''
    $tkAt2 = Get-Epoch
    Key 0x1B
    TK-Closed 'Esc (TMDb in trouble)' $tkAt2
}

TK-Config @{ mode = 'ok'; slow = 0 }
[void](Invoke-Server '/__harness/trailer' 'POST' @{ mode = 'play'; url = ''; none = $false })
}   # the guard
