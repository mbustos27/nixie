# Nixie 1.11 (S10, "Silo, fully native"): the QA pass, live on the local Silo QA server's OWN API only (127.0.0.1:8290; never its
# Jellyfin layer, never another server), after before-191-silo-add.ps1's sign-in (NIXIE_SILO_MODE=password, Remember me as the panel
# has it). Off-screen and silent (run-offscreen.ps1). What it checks, as the user sees it:
#   1. Home shows its rows;
#   2. a film's page and a series' page open (titles read from Silo's own catalog as the QA user, read-only);
#   3. Play on the film: the video shows, a seek (Right), the Back key leaves; Silo keeps a resume spot for it (its own user data,
#      read as the same profile), and the app's log has the native start and one stop;
#   4. a restart opens Home signed in, the kept native session in use again, no sign-in page.
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-191-silo-add.ps1 -Then offscreen\then-111-qa-native.ps1
# Accounts: F:\Dev\silo-qa\qa-credentials.json, read here, never printed, logged or on a command line.
# Dot-sourced by drive.ps1: every name here starts with qn / Qn. ASCII only.
$qnOwn = 'http://127.0.0.1:8290'
$qnStart = if ($script:signedInAt) { $script:signedInAt } else { Get-Epoch }

function Qn-Lines([string]$Pattern, [double]$Since) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern } | Where-Object {
                $w = [DateTimeOffset]::MinValue
                [DateTimeOffset]::TryParse(($_ -split ' \[(INF|WRN|ERR|DBG)\] ')[0], [ref]$w) -and $w.ToUnixTimeMilliseconds() / 1000.0 -ge $Since
            }
        })
}

# a read of Silo's own API as the QA user's primary profile (its own session, signed out at once): the harness's, never the app's
function Qn-Read([string[]]$Paths) {
    $creds = Get-Content -LiteralPath 'F:\Dev\silo-qa\qa-credentials.json' -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$qnOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 15 -Body (@{ username = $creds.user.username; password = $creds.user.password } | ConvertTo-Json)
    $creds = $null
    $bearer = @{ Authorization = "Bearer $($login.access_token)" }
    try {
        $profiles = Invoke-RestMethod -Uri "$qnOwn/api/v2/profiles" -Headers $bearer -TimeoutSec 15
        $primary = @($profiles.items | Where-Object { $_.is_primary }) | Select-Object -First 1
        $h = @{ Authorization = $bearer.Authorization; 'X-Profile-Id' = "$($primary.id)" }
        $out = @{}
        foreach ($p in $Paths) { $out[$p] = Invoke-RestMethod -Uri "$qnOwn$p" -Headers $h -TimeoutSec 20 }
        $out
    }
    finally {
        try { [void](Invoke-RestMethod -Method Post -Uri "$qnOwn/api/v2/auth/logout" -Headers $bearer -TimeoutSec 10) } catch { }
        $login = $null; $bearer = $null
    }
}

function Qn-Pick($Items) {
    # a plain ASCII title (UI Automation finds it as typed)
    @($Items | Where-Object { "$($_.title)" -match '^[A-Za-z0-9][A-Za-z0-9 :,.''-]{1,60}$' }) | Select-Object -First 1
}

# 1. Home
$qnRow = Wait-Until { foreach ($n in @('New in', 'New films', 'New shows', 'Continue Watching', 'Continue watching', 'Next up', 'Up next')) { $c = Find-Ui -Name $n -Contains; if ($c) { return $c } } } -Seconds 30 -PollMs 300
Check 'qa-native: Home shows its rows' ([bool]$qnRow) $(if ($qnRow) { $qnRow.Current.Name } else { 'none' })
Shot 'qa-native-home'

# 2. a film and a series, their libraries, from Silo's own catalog
$qnLibs = (Qn-Read @('/api/v2/user/libraries'))['/api/v2/user/libraries'].items
$qnMovieLib = @($qnLibs | Where-Object { $_.type -eq 'movies' }) | Select-Object -First 1
$qnShowLib = @($qnLibs | Where-Object { $_.type -in @('series', 'tvshows', 'shows') }) | Select-Object -First 1
$qnPaths = @()
if ($qnMovieLib) { $qnPaths += "/api/v2/catalog?library_id=$($qnMovieLib.id)&type=movie&limit=50" }
if ($qnShowLib) { $qnPaths += "/api/v2/catalog?library_id=$($qnShowLib.id)&type=series&limit=50" }
$qnCat = if ($qnPaths) { Qn-Read $qnPaths } else { @{} }
$qnFilm = if ($qnMovieLib) { Qn-Pick $qnCat[$qnPaths[0]].items } else { $null }
$qnShow = if ($qnShowLib) { Qn-Pick $qnCat[$qnPaths[-1]].items } else { $null }
Say ("qa-native: libraries {0}; a film {1}; a series {2}" -f @($qnLibs).Count, [bool]$qnFilm, [bool]$qnShow)
$fixture = [pscustomobject]@{
    movie  = [pscustomobject]@{ name = "$($qnFilm.title)"; library = "$($qnMovieLib.name)" }
    series = [pscustomobject]@{ name = "$($qnShow.title)"; library = "$($qnShowLib.name)" }
}
if ($qnFilm) {
    Step-Movie
    $qnPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
    Check 'qa-native: the film page has Play' ([bool]$qnPlay)
    if ($qnPlay) {
        $qnAt = Get-Epoch
        [void](Invoke-Element $qnPlay)
        $qnLit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 200
        Check 'qa-native: the film plays (the video shows)' ([bool]$qnLit) "$qnLit% not black"
        $script:page = 'player'
        Start-Sleep -Seconds 12
        Send-PlayerKey 0x27 ([char]0)   # Right: a seek
        Start-Sleep -Seconds 10
        Key 0xA6                         # Back: leave, one stop
        Start-Sleep -Seconds 6
        $script:page = 'movie'
        $qnStarted = @(Qn-Lines '\[silo\] play session started' $qnAt)
        $qnStops = @(Qn-Lines '\[silo\] stop: ' $qnAt)
        Check 'qa-native: one native start and one stop (the app log)' ($qnStarted.Count -ge 1 -and $qnStops.Count -eq 1) "starts $($qnStarted.Count), stops $($qnStops.Count)"
        $qnItem = (Qn-Read @("/api/v2/catalog/items/$($qnFilm.content_id)"))["/api/v2/catalog/items/$($qnFilm.content_id)"]
        $qnPos = [double]("0" + "$($qnItem.user_data.position_seconds)")
        Check 'qa-native: Silo kept the play''s spot (its resume position, read as the same profile)' ($qnPos -gt 5) ("{0:N0} s" -f $qnPos)
        Shot 'qa-native-after-play'
    }
}
else { Check 'qa-native: a film in Silo''s catalog to open' $false 'none with a plain title' }
if ($qnShow) { Step-Series $false } else { Check 'qa-native: a series in Silo''s catalog to open' $false 'none with a plain title' }

# 4. a restart: Home, signed in, the kept native session
Start-Sleep -Seconds 3
Step-Close 'restart'
$qnAgain = Get-Epoch
$script:navPane = $null
Start-App 'restart_window_ms'
$qnShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
Check 'qa-native [restart]: Home opens signed in, no page asks' ([bool]$qnShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
if ($qnShell) { $script:navPane = $qnShell; $script:page = 'home' }
$qnKept = Wait-Until { $l = @(Qn-Lines '\[silo\] the native session is the sign-in' $qnAgain); if ($l.Count) { , $l } } -Seconds 60 -PollMs 500
Check 'qa-native [restart]: the kept native session is in use again' (@($qnKept | Where-Object { $_ }).Count -ge 1)   # @($null) counts 1
$qnRow2 = Wait-Until { foreach ($n in @('New in', 'New films', 'New shows', 'Continue Watching', 'Continue watching', 'Next up', 'Up next')) { $c = Find-Ui -Name $n -Contains; if ($c) { return $c } } } -Seconds 30 -PollMs 300
Check 'qa-native [restart]: Home shows its rows' ([bool]$qnRow2)
Shot 'qa-native-restart'
