# The basics gate's Silo profile (Nixie 1.10 B11, class 5, owner silo): the Trailer button on a Silo server, against the fake
# server's silo profile and its strict fake TMDb (a harness run's outside requests go there, never to TMDb; a dev build only:
# a release package ignores NIXIE_OUTSIDE_BASE, so this checks the app's "harness run" line before any press).
#   1. the server lists a trailer (Silo fills RemoteTrailers from its catalog): Enter on Trailer (keyboard first) opens the
#      theatre at once with the server's own YouTube trailer (the harness's embed page for its id), no "Looking", and TMDb is
#      asked nothing; Esc closes it with the keyboard back on Trailer;
#   2. the server lists none: the button still shows (the film has a TMDb id) and drawing the page asks TMDb nothing; the press
#      opens the theatre looking, then TMDb's official trailer plays: one request to the fake TMDb, the Bearer only, no api_key;
#      a second press plays at once and asks nothing.
# (offscreen\then-110-trailer.ps1 is the whole B11 matrix: the switch, none found, slow, a refusal.)
#   NIXIE_FAKE_PROFILE=silo; run-offscreen.ps1 ... -Script movie -NoA11y -Then tools\gate\checks\5-silo-trailer.ps1
# Dot-sourced by drive.ps1: every name here starts with gt / Gt. ASCII only.
$gtId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-trailer' }
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\chord-keys.ps1') }

function Gt-Log([double]$Since) { @(CK-Log $Since '^\[trailer\] ' | ForEach-Object { $_ -replace '^\[trailer\] ', '' }) }
# the fake TMDb's own record of the title-and-videos requests since $Since (path, query, whether the Bearer was right; never the token)
function Gt-Videos([double]$Since) {
    @((Invoke-Server '/__harness/outside/config').'api.themoviedb.org'.requests | Where-Object { $_.t -ge $Since -and $_.path -match '^/3/(movie|tv)/\d+(/videos)?$' })
}
function Gt-Button { Wait-Ui -Name 'Watch trailer' -Type 'Button' -Seconds 15 }
function Gt-Reload {
    $at = Get-Epoch
    Key 0x52   # R: the movie page asks the server again
    [void](Wait-Until { @(Get-Requests $at | Where-Object { $_.auth -and $_.path -match [regex]::Escape($fixture.movie.id) }) | Select-Object -First 1 } -Seconds 10 -PollMs 200)
    Start-Sleep -Seconds 2
}
# Enter on Trailer with the keyboard on it: the time of the press, $null with no button
function Gt-Press {
    $b = Gt-Button
    if (-not $b) { return $null }
    [void][OffscreenUi]::SetFocus($b)
    Start-Sleep -Milliseconds 300
    $at = Get-Epoch
    Key 0x0D
    $at
}
function Gt-Opened([double]$Since) { Wait-Until { @(Gt-Log $Since | Where-Object { $_ -like 'theatre opened*' }) | Select-Object -First 1 } -Seconds 10 -PollMs 150 }
function Gt-Embed([double]$Since) { Wait-Until { @(Get-Requests $Since | Where-Object { $_.path -like '/__harness/trailer/*' }) | Select-Object -First 1 } -Seconds 20 -PollMs 200 }
function Gt-Close([string]$Case) {
    $at = Get-Epoch
    Key 0x1B
    $gone = Wait-Until { @(Gt-Log $at | Where-Object { $_ -eq 'theatre closed' }) | Select-Object -First 1 } -Seconds 6 -PollMs 150
    $back = Wait-Until { $f = CK-Focus; if ($f -match "'Watch trailer'") { $f } } -Seconds 5 -PollMs 150
    Check "$gtId [$Case]: Esc closes the theatre, the keyboard back on Trailer" ([bool]$gone -and [bool]$back) "closed: $([bool]$gone); focus: $(CK-Focus)"
}

# --- the guard: the app's outside requests go to the fake server, never to TMDb ----------------------------------------------
$gtLog = Get-ChildItem -LiteralPath (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
$gtFake = $gtLog -and (Select-String -LiteralPath $gtLog.FullName -Pattern '\[outside\] harness run: every outside source goes to "?http://127\.0\.0\.1:' -Quiet)
Check "${gtId}: the app sends its outside requests to the fake server (a dev build)" ([bool]$gtFake) $(if ($gtLog) { $gtLog.Name } else { 'no app log' })
if ($gtFake) {
    [void](Invoke-Server '/__harness/outside/config' 'POST' @{ 'api.themoviedb.org' = @{ videos = @{ mode = 'ok'; slow = 0 } } })

    # 1. the server's trailer wins
    [void](Invoke-Server '/__harness/trailer' 'POST' @{ mode = 'play'; url = ''; none = $false })
    Gt-Reload
    $gtAt = Gt-Press
    if ($gtAt) {
        $gtOpened = Gt-Opened $gtAt
        Check "$gtId [the server lists one]: Enter on Trailer opens the theatre at once with it (no Looking)" ([bool]($gtOpened -like 'theatre opened (embed*')) "$gtOpened"
        $gtEmbed = Gt-Embed $gtAt
        Check "$gtId [the server lists one]: it is the server's own YouTube trailer (the embed page for its id)" ([bool]($gtEmbed -and $gtEmbed.path -eq '/__harness/trailer/hArNeSs0001')) "$($gtEmbed.path)"
        Start-Sleep -Seconds 2
        $gtAsked = @(Gt-Videos $gtAt)
        $gtLooked = @(Gt-Log $gtAt | Where-Object { $_ -like 'TMDb asked*' -or $_ -like '*looking on TMDb*' })
        Check "$gtId [the server lists one]: TMDb was asked nothing (the server's trailer wins)" ($gtAsked.Count -eq 0 -and $gtLooked.Count -eq 0) "$($gtAsked.Count) TMDb requests; $($gtLooked -join ' | ')"
        Shot 'silo-trailer-server'
        Gt-Close 'the server lists one'
    }
    else { Check "$gtId [the server lists one]: the movie page has a Trailer button" $false }

    # 2. the server lists none: TMDb only on the press
    [void](Invoke-Server '/__harness/trailer' 'POST' @{ mode = 'play'; url = ''; none = $true })
    $gtDrawn = Get-Epoch
    Gt-Reload
    $gtB = Gt-Button
    Check "$gtId [none listed]: the movie page still has its Trailer button (the film has a TMDb id)" ([bool]$gtB)
    Start-Sleep -Seconds 2
    Check "$gtId [none listed]: drawing the page asked TMDb nothing" (@(Gt-Videos $gtDrawn).Count -eq 0) "$(@(Gt-Videos $gtDrawn).Count) TMDb requests"
    $gtAt = Gt-Press
    if ($gtAt) {
        $gtLooking = Wait-Until { @(Gt-Log $gtAt | Where-Object { $_ -like 'theatre opened (looking on TMDb*' }) | Select-Object -First 1 } -Seconds 8 -PollMs 150
        Check "$gtId [none listed]: Enter on Trailer opens the theatre at once, looking on TMDb" ([bool]$gtLooking) ((Gt-Log $gtAt) -join ' | ')
        $gtEmbed = Gt-Embed $gtAt
        Check "$gtId [none listed]: TMDb's official trailer plays (the embed page for TMDb's)" ([bool]($gtEmbed -and $gtEmbed.path -eq '/__harness/trailer/TmdbTrailer')) "$($gtEmbed.path)"
        $gtV = @(Gt-Videos $gtAt)
        Check "$gtId [none listed]: one request to the fake TMDb, the title with its videos, the Bearer only, no api_key" (
            $gtV.Count -eq 1 -and $gtV[0].bearer_ok -and -not $gtV[0].api_key_in_url -and $gtV[0].path -match '^/3/movie/\d+$' -and "$($gtV[0].query.append_to_response)" -eq 'videos') `
            "$($gtV.Count) requests; $(($gtV | ForEach-Object { "$($_.path) bearer=$($_.bearer_ok) api_key=$($_.api_key_in_url)" }) -join '; ')"
        Start-Sleep -Milliseconds 1500
        Shot 'silo-trailer-tmdb'
        Gt-Close 'none listed'
        $gtAt2 = Gt-Press
        if ($gtAt2) {
            $gtAgain = Gt-Opened $gtAt2
            Start-Sleep -Milliseconds 1500
            Check "$gtId [none listed, again]: the second press plays at once and asks TMDb nothing" ([bool]($gtAgain -like 'theatre opened (embed*') -and @(Gt-Videos $gtAt2).Count -eq 0) "$gtAgain; $(@(Gt-Videos $gtAt2).Count) TMDb requests"
            Gt-Close 'none listed, again'
        }
    }
    else { Check "$gtId [none listed]: the movie page has a Trailer button to press" $false }
    [void](Invoke-Server '/__harness/trailer' 'POST' @{ mode = 'play'; url = ''; none = $false })
}
