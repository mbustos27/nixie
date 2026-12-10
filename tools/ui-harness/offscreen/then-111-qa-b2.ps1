# Nixie 1.11 (S10, b2): the release candidate's QA pass, live on the local Silo QA server's OWN API only (127.0.0.1:8290; never its
# Jellyfin layer, never another server), after before-191-silo-add.ps1's sign-in as the QA admin (NIXIE_SILO_MODE=password,
# NIXIE_SILO_ACCOUNT=admin: the account with a PIN profile), Remember me ticked. Off-screen and silent (run-offscreen.ps1).
#   1. Home shows its rows.
#   2. A film: Play; Quality > its lowest (a replan; a transcode where the QA server makes one); a seek back (past a transcode's start:
#      a re-anchor, another replan; on the original: mpv's position goes back); the video goes on; Back stops it (one stop). Then
#      Resume: it starts again near the spot it stopped at (mpv's own time-pos). (The QA server of 2026-12-02 keeps the original:
#      one quality rung; the re-anchor is silo111-play-transcode's on the fake and S6's tests'.)
#   3. A show: Play, the Next media key (the next episode, one stop for the first), the Previous media key (back, one stop more).
#   4. Account > Switch profile: "Who's watching", the PIN profile by its PIN (typed from the account file, never printed): Home again,
#      as that profile.
#   5. A restart: Home signed in, no page asks.
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-191-silo-add.ps1 -Then offscreen\then-111-qa-b2.ps1
# Accounts: F:\Dev\silo-qa\qa-credentials.json, read here, never printed, logged or on a command line.
# Dot-sourced by drive.ps1: every name here starts with qb / Qb. ASCII only.
$qbOwn = 'http://127.0.0.1:8290'
$qbRows = @('New in', 'New films', 'New shows', 'Continue Watching', 'Continue watching', 'Next up', 'Up next')

function Qb-Lines([string]$Pattern, [double]$Since) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern } | Where-Object {
                $w = [DateTimeOffset]::MinValue
                [DateTimeOffset]::TryParse(($_ -split ' \[(INF|WRN|ERR|DBG)\] ')[0], [ref]$w) -and $w.ToUnixTimeMilliseconds() / 1000.0 -ge $Since
            }
        })
}
function Qb-Rows { Wait-Until { foreach ($n in $qbRows) { $c = Find-Ui -Name $n -Contains; if ($c) { return $c } } } -Seconds 30 -PollMs 300 }

# a read of Silo's own API as the QA admin's primary profile (its own session, signed out at once): the harness's, never the app's
function Qb-Read([string[]]$Paths) {
    $creds = Get-Content -LiteralPath 'F:\Dev\silo-qa\qa-credentials.json' -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$qbOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 15 -Body (@{ username = $creds.admin.username; password = $creds.admin.password } | ConvertTo-Json)
    $creds = $null
    $bearer = @{ Authorization = "Bearer $($login.access_token)" }
    try {
        $profiles = Invoke-RestMethod -Uri "$qbOwn/api/v2/profiles" -Headers $bearer -TimeoutSec 15
        $primary = @($profiles.items | Where-Object { $_.is_primary }) | Select-Object -First 1
        $h = @{ Authorization = $bearer.Authorization; 'X-Profile-Id' = "$($primary.id)" }
        $out = @{}
        foreach ($p in $Paths) { $out[$p] = Invoke-RestMethod -Uri "$qbOwn$p" -Headers $h -TimeoutSec 20 }
        $out
    }
    finally {
        try { [void](Invoke-RestMethod -Method Post -Uri "$qbOwn/api/v2/auth/logout" -Headers $bearer -TimeoutSec 10) } catch { }
        $login = $null; $bearer = $null
    }
}
function Qb-Pick($Items) { @($Items | Where-Object { "$($_.title)" -match '^[A-Za-z0-9][A-Za-z0-9 :,.''-]{1,60}$' }) | Select-Object -First 1 }

function Qb-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
function Qb-Lit { [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7) }
# the player's helpers (playback-basics': the bars by the harness's pointer, mpv's own properties over its pipe) are loaded below, on the
# player page only and at the script's level (as 6-playback.ps1 does): off that page, then-keys-matrix.ps1 runs its own browsing

# 1. Home
Check 'qa-b2: Home shows its rows' ([bool](Qb-Rows))

# a film and a show from Silo's own catalog
$qbLibs = (Qb-Read @('/api/v2/user/libraries'))['/api/v2/user/libraries'].items
$qbMovieLib = @($qbLibs | Where-Object { $_.type -eq 'movies' }) | Select-Object -First 1
$qbShowLib = @($qbLibs | Where-Object { $_.type -in @('series', 'tvshows', 'shows') }) | Select-Object -First 1
$qbPaths = @("/api/v2/catalog?library_id=$($qbMovieLib.id)&type=movie&limit=50", "/api/v2/catalog?library_id=$($qbShowLib.id)&type=series&limit=50")
$qbCat = Qb-Read $qbPaths
$qbFilm = Qb-Pick $qbCat[$qbPaths[0]].items
$qbShow = Qb-Pick $qbCat[$qbPaths[1]].items
$fixture = [pscustomobject]@{
    movie  = [pscustomobject]@{ name = "$($qbFilm.title)"; library = "$($qbMovieLib.name)" }
    series = [pscustomobject]@{ name = "$($qbShow.title)"; library = "$($qbShowLib.name)" }
}

# 2. the film: a transcode, a seek back past its start, a stop, then Resume near the spot
if ($qbFilm) {
    Step-Movie
    $qbAt = Get-Epoch
    $qbPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
    if ($qbPlay) { [void](Invoke-Element $qbPlay) }
    $qbLit = Wait-Until { $v = Qb-Lit; if ($v -gt 20) { $v } } -Seconds 60 -PollMs 200
    Check 'qa-b2: the film plays' ([bool]$qbLit) "$qbLit% not black"
    $script:page = 'player'
    $env:NIXIE_MATRIX_ONLY = 'helpers'
    . (Join-Path $PSScriptRoot 'then-keys-matrix.ps1')   # connects to this play's mpv pipe too (KM-ConnectPipe)
    $env:NIXIE_MATRIX_ONLY = $null
    Start-Sleep -Seconds 10
    # Quality > 480p: Silo transcodes from here (a replan)
    $qbQAt = Get-Epoch
    $qbB = Qb-Bar 'QualityButton'
    $qbPicked = $false
    if ($qbB) {
        [void][OffscreenUi]::SetFocus($qbB); Start-Sleep -Milliseconds 300; Key 0x0D
        $qbList = Wait-Until { Find-Ui -Name 'Quality' -Type 'List' } -Seconds 6 -PollMs 150
        # the lowest picture the list offers (the likeliest to be a transcode)
        $qbItem = if ($qbList) {
            @($qbList.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
                Where-Object { $_.Current.Name -match '(\d{3,4})p' } | Sort-Object { [int]([regex]::Match($_.Current.Name, '(\d{3,4})p').Groups[1].Value) }) | Select-Object -First 1
        }
        if ($qbItem) { $qbQName = $qbItem.Current.Name; [void](Invoke-Element $qbItem); $qbPicked = $true }
    }
    $qbReplan = Wait-Until { $l = @(Qb-Lines '\[silo\] replan: ' $qbQAt); if ($l.Count) { , $l } } -Seconds 30 -PollMs 300
    $qbTranscode = @($qbReplan | Where-Object { $_ -match 'transcode' })
    # the QA server may keep the original (one quality rung, no transcoding there): then the replan is the check, and the re-anchor
    # past a transcode's start is the fake's (silo111-play-transcode) and S6's tests'
    Check 'qa-b2: a lower Quality is a replan, and the video goes on' ($qbPicked -and @($qbReplan | Where-Object { $_ }).Count -ge 1 -and (Qb-Lit) -gt 20) `
        $(if (-not $qbB) { 'no Quality button' } elseif (-not $qbPicked) { 'no NNNp choice' } else { "${qbQName}: $(@($qbReplan | Where-Object { $_ }).Count) replan line(s), $($qbTranscode.Count) a transcode" })
    if (-not $qbTranscode.Count) { Say 'qa-b2: the QA server kept the original at the lowest quality (no transcode there): the seek is checked as a plain seek back' }
    Start-Sleep -Seconds 8
    # a seek back: past a transcode's start (the stream begins where the quality changed) it is a re-anchor, a new plan there
    $qbSAt = Get-Epoch
    $qbPosBefore = KM-Num 'time-pos'
    foreach ($qbI in 1..4) { Send-PlayerKey 0x25 ([char]0); Start-Sleep -Milliseconds 700 }   # Left x4
    Start-Sleep -Milliseconds 800
    $qbPosSeek = KM-Num 'time-pos'
    $qbSeek = if ($qbTranscode.Count) { Wait-Until { $l = @(Qb-Lines '\[silo\] replan: ' $qbSAt); if ($l.Count) { , $l } } -Seconds 30 -PollMs 300 } else { @() }
    Start-Sleep -Seconds 4
    $qbPosAfter = KM-Num 'time-pos'
    $qbBack = $null -ne $qbPosBefore -and $null -ne $qbPosSeek -and $qbPosSeek -lt ($qbPosBefore - 5)
    if ($qbTranscode.Count) {
        Check 'qa-b2: a seek back past the transcode''s start is a new plan there (re-anchor), and the video goes on' (@($qbSeek | Where-Object { $_ }).Count -ge 1 -and (Qb-Lit) -gt 20) `
            ("replans after the seek: {0}; mpv's position {1} -> {2} -> {3}" -f @($qbSeek | Where-Object { $_ }).Count, $qbPosBefore, $qbPosSeek, $qbPosAfter)
    }
    else {
        Check 'qa-b2: a seek back moves back, and the video goes on' ($qbBack -and $null -ne $qbPosAfter -and $qbPosAfter -gt $qbPosSeek -and (Qb-Lit) -gt 20) `
            ("mpv's position {0} -> {1} after Left x4 -> {2} 4 s later" -f $qbPosBefore, $qbPosSeek, $qbPosAfter)
    }
    Start-Sleep -Seconds 4
    $qbSpot = KM-Num 'time-pos'
    Key 0xA6   # Back: one stop
    Start-Sleep -Seconds 5
    $script:page = 'movie'
    $qbStops = @(Qb-Lines '\[silo\] stop: ' $qbAt)
    Check 'qa-b2: Back sends one stop' ($qbStops.Count -eq 1) "$($qbStops.Count) stop(s)"
    # Resume: near the spot it stopped at
    $qbRAt = Get-Epoch
    $qbResume = Wait-Until { Find-Ui -Name 'Resume' -Type 'Button' -Contains } -Seconds 15 -PollMs 300
    if ($qbResume) { [void](Invoke-Element $qbResume) }
    $qbRLit = Wait-Until { $v = Qb-Lit; if ($v -gt 20) { $v } } -Seconds 60 -PollMs 200
    $script:page = 'player'
    Start-Sleep -Seconds 4
    KM-ConnectPipe   # a new play: its core's pipe
    $qbRPos = KM-Num 'time-pos'
    Check 'qa-b2: Resume plays again near where it stopped' ([bool]$qbResume -and [bool]$qbRLit -and $null -ne $qbRPos -and $null -ne $qbSpot -and [math]::Abs($qbRPos - $qbSpot) -le 20) `
        ("stopped at {0} s, resumed at {1} s; {2}" -f $qbSpot, $qbRPos, $(if ($qbResume) { $qbResume.Current.Name } else { 'no Resume button' }))
    Key 0xA6
    Start-Sleep -Seconds 4
    $script:page = 'movie'
}
else { Check 'qa-b2: a film in Silo''s catalog to open' $false 'none with a plain title' }

# 3. a show: Play, Next, Previous
if ($qbShow) {
    Step-Series $false
    $qbEAt = Get-Epoch
    $qbPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
    if ($qbPlay) { [void](Invoke-Element $qbPlay) }
    $qbELit = Wait-Until { $v = Qb-Lit; if ($v -gt 20) { $v } } -Seconds 60 -PollMs 200
    $script:page = 'player'
    Start-Sleep -Seconds 8
    $qbNAt = Get-Epoch
    Key 0xB0   # Next track (the media key)
    $qbNext = Wait-Until { $l = @(Qb-Lines '\[silo\] play session started' $qbNAt); if ($l.Count) { , $l } } -Seconds 40 -PollMs 300
    Start-Sleep -Seconds 8
    $qbPAt = Get-Epoch
    Key 0xB1   # Previous track
    $qbPrev = Wait-Until { $l = @(Qb-Lines '\[silo\] play session started' $qbPAt); if ($l.Count) { , $l } } -Seconds 40 -PollMs 300
    Start-Sleep -Seconds 4
    $qbEStops = @(Qb-Lines '\[silo\] stop: ' $qbEAt)
    Check 'qa-b2: an episode plays, Next starts the next and Previous goes back, each after one stop' ([bool]$qbELit -and @($qbNext | Where-Object { $_ }).Count -ge 1 -and @($qbPrev | Where-Object { $_ }).Count -ge 1 -and $qbEStops.Count -ge 2) `
        ("next: {0}, previous: {1}, stops: {2}" -f @($qbNext | Where-Object { $_ }).Count, @($qbPrev | Where-Object { $_ }).Count, $qbEStops.Count)
    Key 0xA6
    Start-Sleep -Seconds 4
    $script:page = 'series'
}
else { Check 'qa-b2: a show in Silo''s catalog to open' $false 'none with a plain title' }

# 4. Account > Switch profile: the PIN profile by its PIN
Open-Nav 'Home'; $script:page = 'home'
$qbWAt = Get-Epoch
$qbSwitch = Wait-Until { Find-Ui -Name 'Switch profile' -Contains } -Seconds 3 -PollMs 200
if (-not $qbSwitch) {
    $qbAcct = Find-Ui -Name 'Account, ' -Type 'Button' -Contains
    if ($qbAcct) { [void](Invoke-Element $qbAcct); $qbSwitch = Wait-Until { Find-Ui -Name 'Switch profile' -Contains } -Seconds 5 -PollMs 200 }
}
$qbSwitched = $false
if ($qbSwitch) {
    [void](Invoke-Element $qbSwitch)
    $qbCreds = Get-Content -LiteralPath 'F:\Dev\silo-qa\qa-credentials.json' -Raw -Encoding utf8 | ConvertFrom-Json
    $qbPinName = "$($qbCreds.admin.pin_profile.name)"
    $qbTarget = Wait-Until { Find-Ui -Name $qbPinName -Type 'ListItem' -Contains } -Seconds 10 -PollMs 200
    if ($qbTarget) { try { ($qbTarget.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $qbTarget) } }
    $qbPin = Wait-Until { Find-Ui -Name 'PIN' -Type 'Edit' -Contains } -Seconds 10 -PollMs 200
    if ($qbPin) { Set-ElementValue $qbPin "$($qbCreds.admin.pin_profile.pin)" }
    $qbCreds = $null
    $qbGo = Wait-Until { foreach ($n in @('Continue', 'Unlock', 'OK')) { $b = [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, $n); if ($b) { return $b } } } -Seconds 5 -PollMs 200
    if ($qbGo) { [void](Invoke-Element $qbGo) } else { Key 0x0D }
    $qbSwitched = [bool](Wait-Until { $l = @(Qb-Lines "\[silo\] Who's watching: another profile" $qbWAt); if ($l.Count) { $true } } -Seconds 30 -PollMs 300)
    $script:navPane = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p) { $p } } -Seconds 30 -PollMs 200
}
Check 'qa-b2: Switch profile to the PIN profile (its PIN), and Home again as it' ($qbSwitched -and [bool](Qb-Rows)) $(if (-not $qbSwitch) { 'no Switch profile in the Account menu' } else { "switched $qbSwitched" })
Shot 'qa-b2-profile'

# 5. a restart: signed in by itself
Start-Sleep -Seconds 3
Step-Close 'restart'
$qbAgain = Get-Epoch
$script:navPane = $null
Start-App 'restart_window_ms'
$qbShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
Check 'qa-b2 [restart]: Home opens signed in, no page asks' ([bool]$qbShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
if ($qbShell) { $script:navPane = $qbShell; $script:page = 'home' }
Check 'qa-b2 [restart]: Home shows its rows' ([bool](Qb-Rows))
Shot 'qa-b2-restart'
