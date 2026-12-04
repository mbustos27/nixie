# The basics gate's Silo-native profile (Nixie 1.11, S8): what a user sees on a native Silo server, and that Nixie asked Silo's
# Jellyfin layer nothing, against the fake server's silo-native profile only (never a real server nor the local Silo QA server).
# After 2-silo111-add.ps1's native sign-in (-Before), GATE_SILO111 names the job's case:
#   add      Home's rows; the native session kept (no token in the clear); a restart opens Home signed in with no sign-in again
#   pin      the PIN profile ("locked", PIN 1234): switched to by its PIN once (never retried), its own reads, Home again
#   browse   Home's rows; a library paged past one page (End: its last title by name, in view); the letter jump; the filters' facets
#            read; a search finds a title
#   pages    film, show, season, episode and person pages, each read natively
#   marks    Watched and Favourite on a film page, one native write each; a mark made in Silo's own web app comes back over the
#            events socket and Home follows it (Continue watching; S10: Home, as on Jellyfin, not the open film page)
#   play     Play (the delivery FAKESERVER_SILO's native_delivery names): the video shows, sequenced progress, a seek, the Back
#            key leaves with one stop at the spot
#   next     a season's first episode, the Next media key starts the second: one stop for the first, a start for the second
#   tracks   on a transcode, an audio track change and a quality change, each a replan
#   refresh  a short-lived access token (FAKESERVER_SILO native_token_ttl) expires mid-play: refreshed, progress goes on, one stop
#   lost     (1.11.2) on a transcode, Audio > Japanese: Silo takes the replan, the player can't load its stream
#            (native_replan_media_fails): Nixie stops the session itself, one DELETE at the last spot Silo took
#   refused  (1.11.2) on a transcode, Audio > Japanese asks a replan Silo refuses (FAKESERVER_SILO native_replan_terminal): the
#            video goes on in the same session, and leaving sends exactly one stop
#   link     (1.11.1) a short-lived stream link (FAKESERVER_SILO native_st_ttl): before it runs out the player restarts at its spot on a
#            new plan (refresh_stream, a seek_reanchor replan of the same session), and the play goes on past the first link's end
#   refusal  a film Silo can't play (native_delivery terminal): words, never "Jellyfin", Go back to the film
#   upgrade  Silo answers 426 client_upgrade_required: Nixie says to update Nixie
#   burst    Silo's 429s with Retry-After on the catalog: Nixie waits them out (never early) and the library shows
#   images   signed artwork that expired (native_art_ttl): pictures read again with new signatures, none left broken
#   images-saved  (S9) Home's pictures shown, then a restart after every signature expired, with Silo's Home and catalog answers
#            held 20 s (so what shows is the saved Home alone): its cards show the same pictures at once (Nixie's own cache, by the
#            pictures' stable addresses), no picture link asked, none left broken
#   images-heroes (S9, the review) Home's hero and a film page's hero show their backdrops, opaque: the heroes fade in on ImageOpened,
#            and a Silo picture is filled after it is attached (SetSourceAsync); read through the dev build's hook (HarnessPointer kind 10)
# Every case ends with Test-SiloZeroCompat (silo111-common.ps1). A case whose control the app doesn't have yet fails, naming it:
# a check never passes by being skipped.
#   NIXIE_FAKE_PROFILE=silo-native GATE_SILO111=<case>; run-offscreen.ps1 ... -Script wait:1 -NoA11y
#       -Before tools\gate\checks\2-silo111-add.ps1 -Then tools\gate\checks\8-silo111-native.ps1
# Dot-sourced by drive.ps1: every name here starts with sx / Sx (silo111-common.ps1's with s111 / S111-). ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')

$sxCase = if ($env:GATE_SILO111) { $env:GATE_SILO111 } else { 'add' }
$sxStart = if ($script:s1aSignedInAt) { $script:s1aSignedInAt } else { Get-Epoch }
$sxRowNames = @('Continue Watching', 'Continue watching', 'Recently Added', 'New in', 'Next up')

function Sx-HomeRows {
    # (S10) a row's header; a profile with nothing under way has no Continue watching, and in Cinematic its rows start below the hero,
    # unrealised until scrolled to: so the page is scrolled down a step at a time (as drive.ps1's Step-Home does), then back to the top
    $found = Wait-Until { foreach ($n in $sxRowNames) { $t = Find-Ui -Name $n -Contains; if ($t) { return $t } } } -Seconds 15 -PollMs 300
    foreach ($sxStep in 35, 70, 100) {
        if ($found) { break }
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $sxStep)
        $found = Wait-Until { foreach ($n in $sxRowNames) { $t = Find-Ui -Name $n -Contains; if ($t) { return $t } } } -Seconds 5 -PollMs 300
    }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
    $found
}

function Sx-Cid([string]$Name, [string]$Kind = 'movie') {
    # a content id the fake gave a library title, from its own native read (the harness's, never the app's session)
    $q = [uri]::EscapeDataString($Name)
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    $found = Invoke-RestMethod -Uri "$own/api/v2/catalog?type=$Kind&limit=50&q=$q" -Headers $h -TimeoutSec 20
    [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
    $login = $null; $h = $null
    @($found.items | Where-Object { $_.title -eq $Name } | ForEach-Object { $_.content_id }) | Select-Object -First 1
}

function Sx-WebApp([string]$Method, [string]$Path, [hashtable]$Body) {
    # a request of Silo's own web app (the harness's own native session as the fake account, never the app's), signed out at once
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    try { Invoke-RestMethod -Method $Method -Uri "$own$Path" -Headers $h -ContentType 'application/json' -TimeoutSec 20 -Body ($Body | ConvertTo-Json -Depth 6) }
    finally {
        [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
        $login = $null; $h = $null
    }
}

# 1.11 (S10): Home's Continue watching card of a title (its name: the title and a share watched, "1% watched" at least), any theme's
function Sx-ContinueCard([string]$Title, [int]$Seconds = 20) {
    Wait-Until {
        @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                try { $n = $_.Cached.Name; $n -and $n.Contains($Title) -and $n -match '\d+% watched' } catch { $false } }) | Select-Object -First 1
    } -Seconds $Seconds -PollMs 300
}

function Sx-OpenBySearch([string]$Title, [string]$Page) {
    # (S10) a showcase title's page, found as a user finds one in a big library: the search box. The silo-native libraries are sorted
    # by name without articles (Movies has 320 titles), so "A Quiet Harbor" and "A Signal in Winter" are never on their library's first
    # screen, and drive.ps1's Step-Movie and Step-Series (a card of the library's first screen) can't open them
    $box = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
    if (-not $box) { throw 'no search box' }
    [void][OffscreenUi]::SetFocus($box)
    try { ($box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($Title) } catch { }
    Start-Sleep -Milliseconds 600
    Key 0x0D
    Open-Card $Title
    $opened = Wait-ItemPage $Title
    Check "$Page page opened" ([bool]$opened) $Title
    $script:page = $Page
    Start-Sleep -Seconds 2
}

function Sx-StepMovie { Sx-OpenBySearch $fixture.movie.name 'movie' }

# (S10) the show's page, then drive.ps1's Step-Season from it (it opens the series only when not on its page)
function Sx-StepSeries { Sx-OpenBySearch $fixture.series.name 'series' }

# (S10) any media card in view: the shared card (BaseItemDtoCard) or Editorial's poster
function Sx-AnyCard {
    $one = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'BaseItemDtoCard')
    $two = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'EditorialPoster')
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.OrCondition($one, $two)))) | Select-Object -First 1
}

function Sx-PlayFilm {
    # the showcase film's page, its Play: the video shows; the native start's report
    if ($script:page -ne 'movie') { Sx-StepMovie }
    $at = Get-Epoch
    $play = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
    if (-not $play) { S111-Check $sxCase 'the film page has a Play button' $false; return $null }
    [void](Invoke-Element $play)
    $lit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 100
    S111-Check $sxCase 'the video shows' ([bool]$lit) "$lit% not black"
    $start = Wait-Until { S111-Reports 'NativeStart' $at | Select-Object -First 1 } -Seconds 20 -PollMs 300
    S111-Check $sxCase 'playback started natively (POST /playback/start, protocol v3)' ([bool]$start) $(if ($start) { "delivery $($start.delivery)" } else { 'no start' })
    $script:page = 'player'
    @{ At = $at; Start = $start }
}

function Sx-Leave([double]$Since, [string]$Session) {
    # the Back key leaves the player: one stop, carrying its OWN final sample (the fake reports it apart from the progress), at the spot
    # the player had reached: at or past the last progress, within the 5 s between samples and the leave's own time
    $at = Get-Epoch
    Key 0xA6
    $stop = Wait-Until { S111-Reports 'NativeStop' $at | Where-Object { -not $Session -or $_.play_session -eq $Session } | Select-Object -First 1 } -Seconds 30 -PollMs 300
    Start-Sleep -Seconds 2
    $stops = @(S111-Reports 'NativeStop' $Since | Where-Object { -not $Session -or $_.play_session -eq $Session })
    $last = @(S111-Reports 'NativeProgress' $Since | Where-Object { -not $Session -or $_.play_session -eq $Session }) | Select-Object -Last 1
    $own = if ($stop -and $stop.sample) { [double]$stop.sample.position / 1e7 } else { -1 }
    $prev = if ($last) { [double]$last.position / 1e7 } else { -1 }
    $ahead = $own - $prev
    S111-Check $sxCase 'leaving sends one stop (DELETE /playback/{id}) with its own final sample, at the spot the player had reached' `
        ($stops.Count -eq 1 -and $own -ge 0 -and $prev -ge 0 -and $ahead -ge -1 -and $ahead -le 15) `
        ("{0} stop(s); the stop's own sample {1}; the last progress at {2:N1} s" -f $stops.Count, $(if ($own -ge 0) { '{0:N1} s' -f $own } else { 'none (a stop must carry one)' }), $prev)
    $script:page = 'movie'
}

function Sx-Cards {
    # (S9) the media cards in view (Classic's BaseItemDtoCard), by name: their rectangles on the screen; at most 6
    $sxRoot = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    $sxCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'BaseItemDtoCard')
    $sxOut = [ordered]@{}
    foreach ($sxE in $sxRoot.FindAll([System.Windows.Automation.TreeScope]::Descendants, $sxCond)) {
        try {
            $sxR = $sxE.Current.BoundingRectangle
            if (-not $sxE.Current.IsOffscreen -and $sxR.Width -ge 60 -and $sxR.Height -ge 60 -and -not $sxOut.Contains($sxE.Current.Name)) { $sxOut[$sxE.Current.Name] = $sxR }
        } catch { }
        if ($sxOut.Count -ge 6) { break }
    }
    $sxOut
}

function Sx-Art($sxCards, [string]$sxShot) {
    # (S9) each card's picture in a shot: the share of its upper half in colour (the fake's art is a saturated gradient; a card
    # with no picture shows the theme's plain tile and its title) and its mean colour there, as "share|r,g,b"
    $sxW = New-Object OffscreenUi+RECT
    [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$sxW)
    $sxBmp = [System.Drawing.Bitmap]::FromFile($sxShot)
    try {
        $sxOut = [ordered]@{}
        foreach ($sxName in @($sxCards.Keys)) {
            $sxR = $sxCards[$sxName]
            $sxX0 = [Math]::Max(0, [int]($sxR.X - $sxW.L) + 4); $sxY0 = [Math]::Max(0, [int]($sxR.Y - $sxW.T) + 4)
            $sxX1 = [Math]::Min($sxBmp.Width, [int]($sxR.X - $sxW.L + $sxR.Width) - 4); $sxY1 = [Math]::Min($sxBmp.Height, [int]($sxR.Y - $sxW.T + $sxR.Height / 2))
            $sxN = 0; $sxC = 0; $sxSr = 0; $sxSg = 0; $sxSb = 0
            for ($sxY = $sxY0; $sxY -lt $sxY1; $sxY += 4) {
                for ($sxX = $sxX0; $sxX -lt $sxX1; $sxX += 4) {
                    $sxP = $sxBmp.GetPixel($sxX, $sxY)
                    $sxMax = [Math]::Max($sxP.R, [Math]::Max($sxP.G, $sxP.B)); $sxMin = [Math]::Min($sxP.R, [Math]::Min($sxP.G, $sxP.B))
                    $sxN++; $sxSr += $sxP.R; $sxSg += $sxP.G; $sxSb += $sxP.B
                    if ($sxMax - $sxMin -ge 60) { $sxC++ }
                }
            }
            $sxOut[$sxName] = if ($sxN) { [pscustomobject]@{ Share = [Math]::Round($sxC / $sxN, 2); R = [int]($sxSr / $sxN); G = [int]($sxSg / $sxN); B = [int]($sxSb / $sxN) } } else { $null }
        }
        $sxOut
    } finally { $sxBmp.Dispose() }
}

# (S9) the dev build's pointer hook (HarnessPointer, "NixieHarnessPointer"): kind 10 logs the window's named pictures
if (-not ('SxPointer' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SxPointer {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static bool Post(IntPtr main, int kind) { return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)kind, IntPtr.Zero); }
}
"@
}

function Sx-PictureLines([string]$sxLogs) {
    foreach ($sxF in @(Get-ChildItem $sxLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        Get-Content -LiteralPath $sxF.FullName -Encoding utf8 | Where-Object { $_.Contains('[harness] pictures: ') }
    }
}

function Sx-Pictures {
    # (S9) the window's named pictures as the app draws them ("Owner.Name opacity X shown|hidden WxH"), from its log
    $sxLogs = Join-Path $DataDir 'Logs'
    $sxSeen = @(Sx-PictureLines $sxLogs).Count
    [void][SxPointer]::Post($script:hwnd, 10)
    $sxLine = Wait-Until { $sxL = @(Sx-PictureLines $sxLogs); if ($sxL.Count -gt $sxSeen) { $sxL[-1] } } -Seconds 10 -PollMs 250
    if (-not $sxLine) { return @() }
    @(($sxLine -replace '^.*\[harness\] pictures: ', '') -split '; ' | ForEach-Object {
        if ($_ -match '^(\w*)\.(\w+) opacity ([\d.]+) (shown|hidden) (\d+)x(\d+)$') {
            [pscustomobject]@{ Owner = $Matches[1]; Name = $Matches[2]; Opacity = [double]$Matches[3]; Shown = $Matches[4] -eq 'shown'; Width = [int]$Matches[5]; Height = [int]$Matches[6] }
        }
    })
}

function Sx-Said($sxList) { (@($sxList) | ForEach-Object { "$($_.Owner).$($_.Name) $($_.Opacity) $(if ($_.Shown) { 'shown' } else { 'hidden' }) $($_.Width)x$($_.Height)" }) -join '; ' }

function Sx-Drawn($sxList, [string]$sxOwner, [string[]]$sxNames) {
    # the pictures of a control drawn: shown, opaque (0.99: a fade ended), decoded
    @(@($sxList) | Where-Object { $_.Owner -eq $sxOwner -and $sxNames -contains $_.Name -and $_.Shown -and $_.Opacity -ge 0.99 -and $_.Width -gt 0 })
}

switch ($sxCase) {
    'add' {
        S111-Check $sxCase "Home shows its rows (Silo's home sections)" ([bool](Sx-HomeRows))
        $sxHome = S111-Requests 'native-home*' $sxStart
        S111-Check $sxCase 'Home was read natively (GET /home/sections)' ($sxHome.Count -ge 1) "$($sxHome.Count) read(s)"
        # 1.10's check (then-110-native.ps1, 2-silo-add-then.ps1): the kept native session is a DPAPI blob, and no token is in the clear,
        # in snake_case or SiloKept's PascalCase (AccessToken, RefreshToken)
        $sxKept = S111-KeptSession
        S111-Check $sxCase 'the kept native session is DPAPI-protected, no token in the clear in the settings' ($sxKept.Dpapi -and -not $sxKept.Clear) `
            "blob $($sxKept.Bytes) bytes, DPAPI $($sxKept.Dpapi); a token in the clear: $($sxKept.Clear)"
        Shot 'silo111-add-home'
        Start-Sleep -Seconds 3
        Step-Close 'restart'
        $sxAgain = Get-Epoch
        $script:navPane = $null
        Start-App 'restart_window_ms'
        $sxShell = Wait-Until { $sxP = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($sxP -and ([OffscreenUi]::NavItem($sxP, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $sxP } } -Seconds 90 -PollMs 200
        S111-Check "$sxCase, restart" 'Home opens signed in, no page asks' ([bool]$sxShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
        if ($sxShell) { $script:navPane = $sxShell; $script:page = 'home' }
        S111-Check "$sxCase, restart" 'Home shows its rows' ([bool](Sx-HomeRows))
        $sxSignIns = @(Get-Requests $sxAgain | Where-Object { $_.path -match '(?i)^/api/v2/auth/(login|device/start)$' })
        S111-Check "$sxCase, restart" 'no sign-in again (the kept session; a refresh is fine)' ($sxSignIns.Count -eq 0) "$($sxSignIns.Count) sign-in request(s)"
        Shot 'silo111-add-restart'
    }
    'pin' {
        S111-Check $sxCase "Home shows the primary profile's rows" ([bool](Sx-HomeRows))
        $sxAt = Get-Epoch
        $sxSwitch = Wait-Until { foreach ($sxN in @('Switch profile', 'Profiles', 'Change profile')) { $sxB = Find-Ui -Name $sxN -Contains; if ($sxB) { return $sxB } } } -Seconds 5 -PollMs 200
        if (-not $sxSwitch) {
            $sxAcct = Find-Ui -Name 'Account, ' -Type 'Button' -Contains
            if ($sxAcct) { [void](Invoke-Element $sxAcct); $sxSwitch = Wait-Until { Find-Ui -Name 'Switch profile' -Contains } -Seconds 5 -PollMs 200 }
        }
        S111-Check $sxCase 'the app offers a profile switch (Account > Switch profile)' ([bool]$sxSwitch) 'needs: a Switch profile control (S1, B9)'
        if ($sxSwitch) {
            [void](Invoke-Element $sxSwitch)
            $sxLocked = Wait-Until { Find-Ui -Name 'locked' -Contains } -Seconds 10 -PollMs 200
            if ($sxLocked) { try { ($sxLocked.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $sxLocked) } }
            $sxPin = Wait-Until { Find-Ui -Name 'PIN' -Type 'Edit' -Contains } -Seconds 10 -PollMs 200
            S111-Check $sxCase 'the PIN profile asks for its PIN' ([bool]$sxPin)
            if ($sxPin) {
                Set-ElementValue $sxPin '1234'
                $sxGo = Wait-Until { foreach ($sxN in @('Continue', 'Unlock', 'OK')) { $sxB = [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, $sxN); if ($sxB) { return $sxB } } } -Seconds 5 -PollMs 200
                if ($sxGo) { [void](Invoke-Element $sxGo) } else { Key 0x0D }
                $sxAfter = Wait-Until { $sxR = @(Get-Requests $sxAt | Where-Object { $_.profile -eq 'prof-locked' -and $_.route -like 'native-home*' -and $_.status -eq 200 }); if ($sxR.Count) { $sxR } } -Seconds 30 -PollMs 300
                $sxChecks = @(S111-Requests 'native-verify-pin' $sxAt)
                $sxRefused = @(Get-Requests $sxAt | Where-Object { $_.report.problem -eq 'profile_verification_required' })
                S111-Check $sxCase 'one PIN check (never retried), then the PIN profile''s own reads with its proof' ($sxChecks.Count -eq 1 -and $sxChecks[0].status -eq 200 -and [bool]$sxAfter -and $sxRefused.Count -eq 0) `
                    "$($sxChecks.Count) PIN check(s); its Home reads: $(@($sxAfter).Count); refused for want of the proof: $($sxRefused.Count)"
                S111-Check $sxCase "Home shows the PIN profile's rows" ([bool](Sx-HomeRows))
            }
        }
        Shot 'silo111-pin'
    }
    'browse' {
        S111-Check $sxCase "Home shows its rows (Silo's home sections)" ([bool](Sx-HomeRows))
        $sxAt = Get-Epoch
        Open-Library $fixture.movie.library
        # (S10) its first screen's titles (the showcase film sorts under Q in 320 titles, off the first screen)
        $sxFirst = Wait-Until { Sx-AnyCard } -Seconds 30 -PollMs 250
        $sxBrowse = S111-Requests 'native-browse' $sxAt
        S111-Check $sxCase "the $($fixture.movie.library) library shows its titles, read natively" ([bool]$sxFirst -and $sxBrowse.Count -ge 1) "$($sxBrowse.Count) read(s)"
        # (S10) no check of GET /catalog/filters: opening a library reads no filters on either server (GetFilters is unused in Nixie,
        # docs\SILO-NATIVE.md), so S8's expectation was beyond parity
        if ($sxFirst) {
            [void][OffscreenUi]::SetFocus($sxFirst)
            Start-Sleep -Milliseconds 600
            $sxEndAt = Get-Epoch
            Key 0x23   # End
            Start-Sleep -Seconds 4
            $sxPages = @(S111-Requests 'native-browse' $sxAt | Where-Object { $_.query.cursor -or $_.query.seek })
            $sxFocused = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
            $sxFname = if ($sxFocused) { ($sxFocused | ConvertFrom-Json).name } else { '' }
            S111-Check $sxCase 'End takes the keyboard to the library''s last title, read past its first page (a cursor or seek)' ([bool]$sxFname -and $sxPages.Count -ge 1) `
                "focused '$sxFname'; reads past the first page: $($sxPages.Count)"
            Shot 'silo111-browse-end'
            Key 0x24   # Home
            Start-Sleep -Seconds 2
            $sxJumpAt = Get-Epoch
            Key 0x4D   # M: the letter jump
            Start-Sleep -Seconds 3
            $sxFocused = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
            $sxFname = if ($sxFocused) { ($sxFocused | ConvertFrom-Json).name } else { '' }
            $sxJumpReads = @(S111-Requests 'native-browse' $sxJumpAt | Where-Object { $_.query.name_prefix -or $_.query.seek })
            S111-Check $sxCase 'the letter jump (M) puts the keyboard on a title starting with M' ($sxFname -match '^(The |A |An )?[Mm]') "focused '$sxFname'; reads with name_prefix or seek: $($sxJumpReads.Count)"
            Shot 'silo111-browse-letter'
        }
        $sxBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
        $sxWord = ($fixture.movie.name -split ' ' | Where-Object { $_.Length -ge 4 } | Select-Object -First 1)
        if ($sxBox -and $sxWord) {
            $sxSAt = Get-Epoch
            [void][OffscreenUi]::SetFocus($sxBox)
            try { ($sxBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($sxWord) } catch { }
            Start-Sleep -Milliseconds 600
            Key 0x0D
            $sxHit = Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 20 -PollMs 300
            $sxQ = @(S111-Requests 'native-search' $sxSAt)
            S111-Check $sxCase "a search for '$sxWord' finds '$($fixture.movie.name)', read natively (GET /catalog?q=)" ([bool]$sxHit -and $sxQ.Count -ge 1) "$($sxQ.Count) search read(s)"
            Shot 'silo111-browse-search'
        }
        else { S111-Check $sxCase 'the search box' $false 'not found' }
    }
    'pages' {
        $sxAt = Get-Epoch
        Sx-StepMovie
        $sxFilm = S111-Requests 'native-item' $sxAt
        S111-Check $sxCase 'the film page was read natively (GET /catalog/items/{id})' ($sxFilm.Count -ge 1) "$($sxFilm.Count) read(s)"
        $sxCastAt = Get-Epoch
        $sxPerson = $null
        # (S10) the cast row's cards (CastCard, named "<name>, <role>" for Narrator; S8 looked for " as ", which no card says)
        $sxCastCard = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'CastCard')))) | Select-Object -First 1
        $sxCastName = if ($sxCastCard) { ($sxCastCard.Cached.Name -split ', ')[0] } else { '' }
        if ($sxCastName) {
            # (S10, b2) a cast card opens nothing in Nixie (CastCard.cs: "a person's page is not part of this release"), on either server: a
            # person's page is reached from search, as a user reaches it. The person found by name (catalog/people?q=), then their page:
            # their films and shows (catalog?source=person)
            $sxBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
            if ($sxBox) {
                [void][OffscreenUi]::SetFocus($sxBox)
                try { ($sxBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($sxCastName) } catch { }
                Start-Sleep -Milliseconds 600
                Key 0x0D
                $sxFound = Wait-Until { Find-MediaCard $sxCastName } -Seconds 20 -PollMs 300
                if ($sxFound) { [void](Invoke-Element $sxFound) }
                $sxPerson = Wait-Until { Get-Requests $sxCastAt | Where-Object { $_.route -like 'native-*' -and "$(@($_.query.source)[0])" -eq 'person' } | Select-Object -First 1 } -Seconds 20 -PollMs 300
            }
        }
        S111-Check $sxCase 'a cast member''s page (from search) lists their titles, read natively (catalog?source=person)' ([bool]$sxPerson) $(if ($sxCastName) { $sxCastName } else { 'no cast card on the film page' })
        $sxSAt = Get-Epoch
        Sx-StepSeries
        Step-Season $false
        $sxShow = S111-Requests 'native-item' $sxSAt
        $sxSeasons = S111-Requests 'native-seasons' $sxSAt
        $sxEps = S111-Requests 'native-item-episodes' $sxSAt
        S111-Check $sxCase 'the show and season pages were read natively (the show, its seasons, a season''s episodes)' ($sxShow.Count -ge 1 -and $sxSeasons.Count -ge 1 -and $sxEps.Count -ge 1) `
            "items $($sxShow.Count), seasons $($sxSeasons.Count), episodes $($sxEps.Count)"
        $sxEpAt = Get-Epoch
        $sxRow = Find-EpisodeRow
        $sxDetails = Find-Ui -Name "$($fixture.episode.name) details" -Contains
        if ($sxDetails) { [void](Invoke-Element $sxDetails) }
        elseif ($sxRow) {
            [void][OffscreenUi]::SetFocus($sxRow); Key 0x5D   # the menu key: its menu offers the episode's page
            # (S10, b2) then its "Episode details" (3-menus.ps1's entry), which S8's step never picked
            $sxEntry = Wait-Until { Find-Ui -Name 'Episode details' -Type 'MenuItem' } -Seconds 5 -PollMs 200
            if ($sxEntry) { [void](Invoke-Element $sxEntry) }
        }
        $sxEpPage = Wait-Until { S111-Requests 'native-item' $sxEpAt | Where-Object { $_.path -match '/episode-' } | Select-Object -First 1 } -Seconds 15 -PollMs 300
        S111-Check $sxCase 'the episode''s page was read natively' ([bool]$sxEpPage) 'needs: an episode page (details link or the row''s menu)'
        Shot 'silo111-pages'
    }
    'marks' {
        Sx-StepMovie
        $sxAt = Get-Epoch
        $sxSockets = @((S111-Native).sockets | Where-Object { $_.channels -contains 'user_state' })
        S111-Check $sxCase 'the app listens on Silo''s events socket (user_state)' ($sxSockets.Count -ge 1) "$($sxSockets.Count) socket(s)"
        $sxOff = Wait-Ui -Name "Mark $($fixture.movie.name) as watched" -Type 'Button' -Seconds 10
        if ($sxOff) {
            ([System.Windows.Automation.TogglePattern]$sxOff.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Toggle()
            $sxOn = Wait-Ui -Name "Mark $($fixture.movie.name) as unwatched" -Type 'Button' -Seconds 10
            $sxWrites = @(S111-Requests 'native-watched' $sxAt)
            S111-Check $sxCase 'Watched on the film page: one native mark (POST /watched/{id}), and the button says so' ([bool]$sxOn -and $sxWrites.Count -eq 1 -and $sxWrites[0].method -eq 'POST' -and $sxWrites[0].status -eq 204) `
                "$($sxWrites.Count) write(s)"
        }
        else { S111-Check $sxCase 'the film page''s Watched button' $false 'not found' }
        $sxFAt = Get-Epoch
        $sxFav = Wait-Ui -Name 'to favorites' -Type 'Button' -Contains -Seconds 5
        if ($sxFav) {
            try { ([System.Windows.Automation.TogglePattern]$sxFav.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Toggle() } catch { [void](Invoke-Element $sxFav) }
            $sxFavd = S111-Wait 'native-favorite' $sxFAt 10
            S111-Check $sxCase 'Favourite on the film page: one native write (PUT /favorites/{id})' ([bool]$sxFavd -and $sxFavd.method -eq 'PUT' -and $sxFavd.status -eq 204)
        }
        else { S111-Check $sxCase 'the film page''s Favourite button' $false 'not found' }
        Shot 'silo111-marks'
        # 1.11 (S10): a mark made in Silo's own web app is followed on HOME, as on Jellyfin, where only Home listens to the server's
        # user-data messages (an open item page doesn't, on either kind of server; S8's first version asked the film page to follow,
        # which is beyond parity). The film is put in progress from "the web app" (syncProgress as the same profile) and Home opened:
        # Continue watching shows it; then the web app marks it watched, and Home takes it out of Continue watching with no R.
        $sxCid = Sx-Cid $fixture.movie.name
        [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxCid; played = $false } }) # unwatched again (the app marked it)
        [void](Sx-WebApp 'POST' '/api/v2/sync/progress' @{ items = @(@{ media_item_id = $sxCid; position_ms = 1000; duration_ms = 0; force_overwrite = $true }) })
        Open-Nav 'Home'
        $script:page = 'home'
        $sxCard = Sx-ContinueCard $fixture.movie.name 30
        S111-Check $sxCase 'Home''s Continue watching shows the film the web app put in progress' ([bool]$sxCard) $(if ($sxCard) { $sxCard.Current.Name } else { 'no card names it with a share watched' })
        if ($sxCard) {
            $sxMarkAt = Get-Epoch
            $sxTold = (Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxCid; played = $true } }).done.mark
            $sxGone = Wait-Until { if (-not (Sx-ContinueCard $fixture.movie.name 1)) { $true } } -Seconds 20 -PollMs 500
            $sxRead = @(Get-Requests $sxMarkAt | Where-Object { $_.route -like 'native-item*' -and $_.path -match [regex]::Escape($sxCid) })
            S111-Check $sxCase 'a mark made in Silo''s own web app comes over the socket, and Home takes the film out of Continue watching (no R)' ([bool]$sxGone -and [int]$sxTold.told -ge 1) `
                "socket frames sent: $($sxTold.told); the app's reads of the title after it: $($sxRead.Count)"
        }
        Shot 'silo111-marks-home'
    }
    'play' {
        $sxWant = (Invoke-Server '/__harness/silo').native_delivery
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            S111-Check $sxCase "Silo's plan named $sxWant, and the player played it" ($sxP.Start.delivery -eq $sxWant) "delivery $($sxP.Start.delivery)"
            Start-Sleep -Seconds 7
            Send-PlayerKey 0x27 ([char]0)   # Right: a seek
            Start-Sleep -Seconds 7
            # (S10, b2) read after the seek: the fake logs a request when it ends, and a direct file's first GET lasts until the seek's
            # new range ends it (read at once it was "0 media requests" once in 2 runs, the video showing)
            $sxMedia = @(Wait-Until { $m = @(Get-Requests $sxP.At | Where-Object { $_.route -in @('native-stream', 'native-hls', 'native-segment') -and $_.status -lt 300 }); if ($m.Count) { , $m } } -Seconds 10 -PollMs 300 | Where-Object { $_ })
            S111-Check $sxCase "the media came from the plan's URL (its signed reference, no token added)" ($sxMedia.Count -ge 1 -and -not @($sxMedia | Where-Object { $_.report.auth -ne 'st' }).Count) `
                "$($sxMedia.Count) media request(s): $((@($sxMedia | ForEach-Object { $_.report.auth }) | Sort-Object -Unique) -join ', ')"
            $sxProg = @(S111-Reports 'NativeProgress' $sxP.At | Where-Object { $_.play_session -eq $sxP.Start.play_session })
            $sxSeqs = @($sxProg | ForEach-Object { [int]$_.sequence })
            $sxRising = ($sxSeqs.Count -ge 2) -and -not @(1..($sxSeqs.Count - 1) | Where-Object { $sxSeqs[$_] -le $sxSeqs[$_ - 1] }).Count
            $sxRefused = @(Get-Requests $sxP.At | Where-Object { $_.route -like 'native-playback-*' -and $_.status -ge 400 })
            S111-Check $sxCase 'progress every few seconds with a rising sequence, none refused' ($sxRising -and $sxRefused.Count -eq 0) "sequences $($sxSeqs -join ','); refused: $(($sxRefused | ForEach-Object { "$($_.route) $($_.status) $($_.report.problem)" }) -join '; ')"
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'next' {
        if ($script:page -ne 'series') { Sx-StepSeries }
        Step-Season $false
        $sxAt = Get-Epoch
        $sxPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
        if ($sxPlay) { [void](Invoke-Element $sxPlay) } else { $sxRow = Find-EpisodeRow; if ($sxRow) { [void](Invoke-Element $sxRow) } }
        $sxFirst = Wait-Until { S111-Reports 'NativeStart' $sxAt | Select-Object -First 1 } -Seconds 40 -PollMs 300
        S111-Check $sxCase 'the first episode starts natively' ([bool]$sxFirst)
        Start-Sleep -Seconds 6
        Key 0xB0   # Next (the media key)
        $sxTwo = Wait-Until { $sxS = @(S111-Reports 'NativeStart' $sxAt); if ($sxS.Count -ge 2) { $sxS } } -Seconds 40 -PollMs 300
        $sxStops = @(S111-Reports 'NativeStop' $sxAt | Where-Object { $sxFirst -and $_.play_session -eq $sxFirst.play_session })
        S111-Check $sxCase 'the Next key starts the second episode, after one stop for the first' ([bool]$sxTwo -and $sxTwo[1].content_id -ne $sxTwo[0].content_id -and $sxStops.Count -eq 1) `
            "starts: $((@($sxTwo) | ForEach-Object { $_.content_id }) -join ', '); stops of the first: $($sxStops.Count)"
        if ($sxTwo) { Start-Sleep -Seconds 6; Sx-Leave $sxTwo[1].t $sxTwo[1].play_session }
    }
    'tracks' {
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            # (S10, b2) the player's own menus, as playback-basics (6-playback.ps1) and then-160-player.ps1 reach them: the bars brought up
            # by the harness's pointer over the video (then-keys-matrix.ps1's helpers), the Audio and subtitles menu (TracksButton: the
            # AudioTracks radio list, or Cinematic's panel of "Audio: <track>" buttons) and the Quality list (QualityButton: "3 Mbps, 480p")
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            # (S10, b2 gate fix) the pointer move is the dev build's hook (HarnessPointer), so the job is Dev (manifest\silo111.psd1), as
            # playback-basics is: on the release package the bars never came up and both checks read "no ... button". Then, as
            # playback-basics starts: windowed, and the keyboard on the player (KM-HomeKeyboard's click on an empty spot of the bar)
            function Sx-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
            Start-Sleep -Seconds 5
            KM-SetWindowed
            KM-HomeKeyboard
            foreach ($sxT in @(@{ Name = 'Audio'; Pick = 'Japanese'; Op = 'track_change' }, @{ Name = 'Quality'; Pick = '480p'; Op = 'quality_change' })) {
                $sxTAt = Get-Epoch
                $sxWhy = ''
                if ($sxT.Name -eq 'Audio') {
                    $sxB = Sx-Bar 'TracksButton'
                    if ($sxB) {
                        [void](Invoke-Element $sxB)
                        [void](Wait-Until { if ((Find-Ui -Id 'TracksMenu') -or (Find-Ui -Name 'Audio: ' -Type 'Button' -Contains)) { $true } } -Seconds 4 -PollMs 150)
                        Shot 'silo111-tracks-audio-menu'
                        $sxG = Find-Ui -Id 'AudioTracks'
                        $sxItem = if ($sxG) {
                            @($sxG.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))) |
                                Where-Object { $_.Current.Name.StartsWith($sxT.Pick) }) | Select-Object -First 1
                        }
                        else {
                            @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                                Where-Object { try { $_.Cached.Name.StartsWith("Audio: $($sxT.Pick)") -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1
                        }
                        if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the menu lists no '$($sxT.Pick)'" }
                        [void](KM-Press 'Esc')
                    }
                    else { $sxWhy = 'no Audio and subtitles button'; Shot 'silo111-tracks-no-audio-button' }
                }
                else {
                    $sxB = Sx-Bar 'QualityButton'
                    if ($sxB) {
                        [void][OffscreenUi]::SetFocus($sxB)
                        Start-Sleep -Milliseconds 300
                        Key 0x0D
                        $sxList = Wait-Until { Find-Ui -Name 'Quality' -Type 'List' } -Seconds 6 -PollMs 150
                        Shot 'silo111-tracks-quality-menu'
                        $sxItem = if ($sxList) {
                            @($sxList.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
                                Where-Object { $_.Current.Name -match [regex]::Escape($sxT.Pick) }) | Select-Object -First 1
                        }
                        if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the Quality menu lists no '$($sxT.Pick)'" }
                    }
                    else { $sxWhy = 'no Quality button'; Shot 'silo111-tracks-no-quality-button' }
                }
                $sxRe = Wait-Until { S111-Reports 'NativeReplan' $sxTAt | Where-Object { $_.operation -eq $sxT.Op } | Select-Object -First 1 } -Seconds 20 -PollMs 300
                S111-Check $sxCase "$($sxT.Name) > $($sxT.Pick): a replan ($($sxT.Op)) and the video goes on" ([bool]$sxRe -and [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7) -gt 20) `
                    $(if ($sxWhy) { $sxWhy } elseif ($sxRe) { "delivery $($sxRe.delivery)" } else { 'no replan' })
                Start-Sleep -Seconds 4
            }
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'lost' {
        # 1.11.2: Silo takes a mid-play change (a replan), but the player can't load its new stream (FAKESERVER_SILO
        # native_replan_media_fails): mpv's stop() sends nothing after an aborted load, so Nixie stops the session itself (the
        # backend's `reported` failed): exactly one DELETE, at the last spot Silo took, and none more after Back
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            function Sx-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
            Start-Sleep -Seconds 5
            KM-SetWindowed
            KM-HomeKeyboard
            $sxSid = $sxP.Start.play_session
            $sxAt = Get-Epoch
            $sxWhy = ''
            $sxB = Sx-Bar 'TracksButton'
            if ($sxB) {
                [void](Invoke-Element $sxB)
                [void](Wait-Until { if ((Find-Ui -Id 'TracksMenu') -or (Find-Ui -Name 'Audio: ' -Type 'Button' -Contains)) { $true } } -Seconds 4 -PollMs 150)
                $sxG = Find-Ui -Id 'AudioTracks'
                $sxItem = if ($sxG) {
                    @($sxG.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))) |
                        Where-Object { $_.Current.Name.StartsWith('Japanese') }) | Select-Object -First 1
                }
                else {
                    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                        Where-Object { try { $_.Cached.Name.StartsWith('Audio: Japanese') -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1
                }
                if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the menu lists no 'Japanese'" }
                [void](KM-Press 'Esc')
            }
            else { $sxWhy = 'no Audio and subtitles button'; Shot 'silo111-lost-no-audio-button' }
            $sxRe = Wait-Until { S111-Reports 'NativeReplan' $sxAt | Where-Object { $_.play_session -eq $sxSid } | Select-Object -First 1 } -Seconds 20 -PollMs 300
            $sxStop = Wait-Until { S111-Reports 'NativeStop' $sxAt | Where-Object { $_.play_session -eq $sxSid } | Select-Object -First 1 } -Seconds 45 -PollMs 500
            $sxBefore = @(S111-Reports 'NativeProgress' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and $sxRe -and [double]$_.t -le [double]$sxRe.t }) | Select-Object -Last 1
            $sxOwn = if ($sxStop -and $sxStop.sample) { [double]$sxStop.sample.position / 1e7 } else { -1 }
            $sxPrev = if ($sxBefore) { [double]$sxBefore.position / 1e7 } else { -1 }
            Shot 'silo111-lost'
            S111-Check $sxCase 'Silo takes the replan and the player can''t load its stream: Nixie stops the session itself, at the last spot Silo took' `
                ([bool]$sxRe -and [bool]$sxStop -and $sxOwn -ge 0 -and $sxPrev -ge 0 -and [Math]::Abs($sxOwn - $sxPrev) -le 1) `
                $(if ($sxWhy) { $sxWhy } else { "replan $(if ($sxRe) { $sxRe.operation } else { 'none' }); stop $(if ($sxStop) { 'sent' } else { 'none in 45 s' }); its sample {0:N1} s; the last progress Silo took before the replan {1:N1} s" -f $sxOwn, $sxPrev })
            Key 0xA6
            Start-Sleep -Seconds 4
            $sxAll = @(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-playback-stop' })
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            S111-Check $sxCase 'the play ends with exactly one DELETE, and no new start' ($sxAll.Count -eq 1 -and $sxStarts.Count -eq 1) "$($sxAll.Count) DELETE(s); $($sxStarts.Count) start(s)"
        }
    }
    'refused' {
        # 1.11.2: a mid-play change Silo refuses (a terminal replan): the play goes on with the plan it had, and its one stop is the leave's
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            function Sx-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
            Start-Sleep -Seconds 5
            KM-SetWindowed
            KM-HomeKeyboard
            $sxSid = $sxP.Start.play_session
            $sxAt = Get-Epoch
            $sxWhy = ''
            $sxB = Sx-Bar 'TracksButton'
            if ($sxB) {
                [void](Invoke-Element $sxB)
                [void](Wait-Until { if ((Find-Ui -Id 'TracksMenu') -or (Find-Ui -Name 'Audio: ' -Type 'Button' -Contains)) { $true } } -Seconds 4 -PollMs 150)
                $sxG = Find-Ui -Id 'AudioTracks'
                $sxItem = if ($sxG) {
                    @($sxG.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))) |
                        Where-Object { $_.Current.Name.StartsWith('Japanese') }) | Select-Object -First 1
                }
                else {
                    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                        Where-Object { try { $_.Cached.Name.StartsWith('Audio: Japanese') -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1
                }
                if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the menu lists no 'Japanese'" }
                [void](KM-Press 'Esc')
            }
            else { $sxWhy = 'no Audio and subtitles button'; Shot 'silo111-refused-no-audio-button' }
            $sxRe = Wait-Until { S111-Reports 'NativeReplan' $sxAt | Where-Object { $_.play_session -eq $sxSid -and $_.refused } | Select-Object -First 1 } -Seconds 20 -PollMs 300
            Start-Sleep -Seconds 8
            $sxAfter = @(S111-Reports 'NativeProgress' ($sxAt + 4) | Where-Object { $_.play_session -eq $sxSid })
            $sxStops = @(S111-Reports 'NativeStop' $sxP.At)
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            $sxLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
            Shot 'silo111-refused'
            S111-Check $sxCase 'Audio > Japanese asks a replan Silo refuses, and the video goes on in the same session (progress, the picture, no stop, no new start)' `
                ([bool]$sxRe -and $sxAfter.Count -ge 1 -and $sxLit -gt 20 -and $sxStops.Count -eq 0 -and $sxStarts.Count -eq 1) `
                $(if ($sxWhy) { $sxWhy } else { "refused: $(if ($sxRe) { $sxRe.refused } else { 'no replan' }); progress after it $($sxAfter.Count); $sxLit% lit; stops $($sxStops.Count); starts $($sxStarts.Count)" })
            Sx-Leave $sxP.At $sxSid
            $sxAll = @(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-playback-stop' })
            S111-Check $sxCase 'the play ends with exactly one DELETE' ($sxAll.Count -eq 1) "$($sxAll.Count) DELETE(s)"
        }
    }
    'refresh' {
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_token_ttl
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            Start-Sleep -Seconds ([Math]::Min(170, $sxTtl + 20))
            $sxRefreshed = @(S111-Requests 'native-refresh' $sxP.At | Where-Object { $_.status -eq 200 })
            $sxLate = @(S111-Reports 'NativeProgress' ($sxP.At + $sxTtl + 2) | Where-Object { $_.play_session -eq $sxP.Start.play_session })
            $sxDeadToken = @(Get-Requests $sxP.At | Where-Object { $_.status -eq 401 -and $_.route -notlike 'native-refresh' })
            S111-Check $sxCase "the access token ($sxTtl s) is refreshed mid-play and progress goes on after it" ($sxRefreshed.Count -ge 1 -and $sxLate.Count -ge 1) `
                "refreshes $($sxRefreshed.Count); progress after the first token's end $($sxLate.Count); 401s answered $($sxDeadToken.Count)"
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'link' {
        # 1.11.1 (docs\BRIDGE.md section 7, "A stream link that runs out"): Silo's signed reference lives with its plan; on HLS every
        # segment asks with it. Before it runs out (90 s before, never in the plan's first half) the item restarts at its spot on a new
        # plan: a seek_reanchor replan of the same session, no new start, no stop; then progress and the picture go on past its end
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_st_ttl
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            Start-Sleep -Seconds ([Math]::Min(170, $sxTtl + 25))
            $sxSid = $sxP.Start.play_session
            $sxRe = @(S111-Reports 'NativeReplan' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and $_.operation -eq 'seek_reanchor' })
            $sxFirst = $sxRe | Select-Object -First 1
            $sxBefore = if ($sxFirst) { @(S111-Reports 'NativeProgress' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and [double]$_.t -le [double]$sxFirst.t }) | Select-Object -Last 1 }
            $sxGap = if ($sxFirst -and $sxBefore) { [Math]::Abs([double]$sxFirst.position - [double]$sxBefore.position) / 1e7 } else { -1 }
            $sxWhen = if ($sxFirst) { [double]$sxFirst.t - $sxP.At } else { -1 }
            S111-Check $sxCase "before the stream link ($sxTtl s) runs out, the item restarts at its spot on a new plan (a seek_reanchor replan of its session)" `
                ($sxRe.Count -ge 1 -and $sxWhen -gt 0 -and $sxWhen -lt $sxTtl -and $sxGap -ge 0 -and $sxGap -le 12) `
                ("{0} re-anchor(s); the first {1:N0} s into the play, {2:N1} s from the last progress before it" -f $sxRe.Count, $sxWhen, $sxGap)
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            $sxStops = @(S111-Reports 'NativeStop' $sxP.At)
            $sxLate = @(S111-Reports 'NativeProgress' ($sxP.At + $sxTtl + 2) | Where-Object { $_.play_session -eq $sxSid })
            $sxExpired = @(Get-Requests $sxP.At | Where-Object { $_.report.problem -eq 'st_expired' })
            $sxLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
            S111-Check $sxCase 'the play goes on past the first link''s end in the same session: progress, the picture, no expired link asked, no new start or stop' `
                ($sxLate.Count -ge 1 -and $sxLit -gt 20 -and $sxExpired.Count -eq 0 -and $sxStarts.Count -eq 1 -and $sxStops.Count -eq 0) `
                "progress after the first link's end $($sxLate.Count); $sxLit% lit; expired links asked $($sxExpired.Count); starts $($sxStarts.Count); stops $($sxStops.Count)"
            Shot 'silo111-link'
            Sx-Leave $sxP.At $sxSid
        }
    }
    'refusal' {
        Sx-StepMovie
        $sxPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
        if ($sxPlay) { [void](Invoke-Element $sxPlay) }
        $sxBack = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back') } -Seconds 30 -PollMs 300
        $sxTexts = @(S111-Texts)
        $sxWhy = @($sxTexts | Where-Object { $_ -match "can.t (be )?play|isn.t playable|can.t play" })
        S111-Check $sxCase 'a film Silo can''t play says why in words and offers Go back' ([bool]$sxBack -and $sxWhy.Count -ge 1) "words: $($sxWhy | Select-Object -First 1)"
        S111-Check $sxCase 'no word on screen says Jellyfin' (-not @($sxTexts | Where-Object { $_ -match 'Jellyfin' }).Count) (@($sxTexts | Where-Object { $_ -match 'Jellyfin' }) -join ' | ')
        Shot 'silo111-refusal'
        if ($sxBack) { [void](Invoke-Element $sxBack); S111-Check $sxCase 'Go back returns to the film''s page' ([bool](Wait-ItemPage $fixture.movie.name)) }
    }
    'upgrade' {
        [void](S111-Modes @{ native_upgrade = 426 })
        Key 0x52   # R: read again
        Start-Sleep -Seconds 5
        $sxTexts = @(S111-Texts)
        $sxWords = @($sxTexts | Where-Object { $_ -match 'update Nixie|Update Nixie|newer Nixie' })
        S111-Check $sxCase 'Silo''s 426 client_upgrade_required: Nixie asks to be updated, in words, never "Jellyfin"' ($sxWords.Count -ge 1 -and -not @($sxTexts | Where-Object { $_ -match 'Jellyfin' }).Count) "words: $($sxWords | Select-Object -First 1)"
        Shot 'silo111-upgrade'
        [void](S111-Modes @{ native_upgrade = 0 })
    }
    'burst' {
        [void](S111-Modes @{ native_burst = @{ count = 2; retry_after = 3; match = '^/catalog' } })
        $sxAt = Get-Epoch
        Open-Library $fixture.movie.library
        $sxCard = Wait-Until { Sx-AnyCard } -Seconds 40 -PollMs 300   # (S10) the first screen's titles (the showcase film sorts under Q)
        $sxB = (S111-Native).burst
        S111-Check $sxCase 'two 429s with Retry-After 3 s: the library shows once they''re past, no request came early' ([bool]$sxCard -and [int]$sxB.sent -eq 2 -and [int]$sxB.early -eq 0) `
            "sent $($sxB.sent), early $($sxB.early), left $($sxB.left)"
        Shot 'silo111-burst'
        [void](S111-Modes @{ native_burst = $null })
    }
    'images' {
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_art_ttl
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds ($sxTtl + [Math]::Ceiling($sxTtl / 8) + 2)   # every URL Home was given has expired
        $sxAt = Get-Epoch
        Open-Library $fixture.movie.library
        Start-Sleep -Seconds 3
        Open-Nav 'Home'
        Start-Sleep -Seconds 6
        $sxArt = @(Get-Requests $sxAt | Where-Object { $_.route -eq 'native-artwork' })
        $sxExpired = @($sxArt | Where-Object { $_.report.problem -eq 'artwork_expired' } | ForEach-Object { $_.path } | Sort-Object -Unique)
        $sxServed = @($sxArt | Where-Object { $_.status -eq 200 } | ForEach-Object { $_.path } | Sort-Object -Unique)
        $sxBroken = @($sxExpired | Where-Object { $sxServed -notcontains $_ })
        S111-Check $sxCase "artwork past its signature's life is read again with a new one, none left broken" ($sxServed.Count -ge 1 -and $sxBroken.Count -eq 0) `
            "served $($sxServed.Count) picture(s); expired answers for $($sxExpired.Count), never served again: $($sxBroken.Count)"
        Shot 'silo111-images'
    }
    'images-saved' {
        # (S9) Home with its pictures; every signature it was given expires; a restart: the saved Home's cards show the same pictures at
        # once, drawn from Nixie's own cache (no expired link asked, nothing broken)
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_art_ttl
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds 8                                             # the pictures in view arrive
        $sxCards = Sx-Cards
        Shot 'silo111-images-saved-before'
        $sxBefore = Sx-Art $sxCards $shots['silo111-images-saved-before']
        $sxArtOnes = @($sxBefore.Keys | Where-Object { $sxBefore[$_] -and $sxBefore[$_].Share -ge 0.3 })
        S111-Check $sxCase 'Home shows cards with their pictures before the restart' ($sxArtOnes.Count -ge 2) `
            ("{0} card(s) in view, {1} with a picture: {2}" -f $sxCards.Count, $sxArtOnes.Count, (($sxBefore.Keys | ForEach-Object { "$($_.Split(',')[0])=$($sxBefore[$_].Share)" }) -join '; '))
        Start-Sleep -Seconds ($sxTtl + [Math]::Ceiling($sxTtl / 8) + 2)   # every URL Home was given has expired
        # Silo's Home and catalog answers held 20 s across the restart: no fresh link can arrive, so the cards are the saved Home's own
        # (a fast server's fresh read would repaint them within a second and hide a saved page with no pictures)
        [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @(, @('^/api/v2/(home|catalog)', 20000)) })
        Step-Close 'restart'
        $sxAgain = Get-Epoch
        $script:navPane = $null
        Start-App 'restart_window_ms'
        $sxShell = Wait-Until { $sxP = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($sxP -and ([OffscreenUi]::NavItem($sxP, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $sxP } } -Seconds 90 -PollMs 200
        if ($sxShell) { $script:navPane = $sxShell; $script:page = 'home' }
        S111-Check "$sxCase, restart" 'Home opens with its rows' ([bool]$sxShell -and [bool](Sx-HomeRows))
        Start-Sleep -Seconds 4
        $sxCards2 = Sx-Cards
        Shot 'silo111-images-saved-after'
        $sxHeld = @(Get-Requests $sxAgain | Where-Object { $_.path -match '^/api/v2/(home|catalog)' -and $_.status -eq 200 })
        [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @() })
        S111-Check "$sxCase, restart" 'the shot is the saved Home alone (no Home or catalog answer had come)' ($sxHeld.Count -eq 0) "$($sxHeld.Count) answered"
        $sxAfter = Sx-Art $sxCards2 $shots['silo111-images-saved-after']
        # the same card, the same picture: in colour as before, and the same colours (within a little: the glass over it)
        $sxSame = @($sxArtOnes | Where-Object {
            $sxB = $sxBefore[$_]; $sxA = $sxAfter[$_]
            $sxA -and $sxA.Share -ge 0.6 * $sxB.Share -and ([Math]::Abs($sxA.R - $sxB.R) + [Math]::Abs($sxA.G - $sxB.G) + [Math]::Abs($sxA.B - $sxB.B)) -le 60 })
        $sxMissing = @($sxArtOnes | Where-Object { $sxSame -notcontains $_ } | ForEach-Object { "$($_.Split(',')[0])=$(if ($sxAfter[$_]) { $sxAfter[$_].Share } else { 'not in view' })" })
        S111-Check "$sxCase, restart" 'the saved Home shows each card''s picture again, past every signature''s life (none broken, none blank)' `
            ($sxArtOnes.Count -ge 2 -and $sxMissing.Count -eq 0) "$($sxSame.Count) of $($sxArtOnes.Count) the same; not: $($sxMissing -join '; ')"
        $sxArt = @(Get-Requests $sxAgain | Where-Object { $_.route -eq 'native-artwork' })
        $sxRefused = @($sxArt | Where-Object { $_.status -ne 200 })
        S111-Check "$sxCase, restart" 'no expired or unsigned picture link asked (the cache by stable address; links signed again)' ($sxRefused.Count -eq 0) `
            "$($sxArt.Count) picture request(s) since the restart, $($sxRefused.Count) refused: $((@($sxRefused | ForEach-Object { $_.report.problem }) | Sort-Object -Unique) -join ', ')"
    }
    'images-heroes' {
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds 6                                             # the hero's first backdrop arrives and fades in
        $sxHome = @(Sx-Pictures)
        S111-Check $sxCase "the app said how its pictures are drawn (the dev build's hook)" ($sxHome.Count -ge 1) (Sx-Said $sxHome)
        $sxHero = @($sxHome | Where-Object { $_.Owner -eq 'HomeHero' })
        S111-Check $sxCase "Home's hero shows its backdrop, faded in to opaque (ImageOpened of a bitmap filled after it was attached)" `
            (@(Sx-Drawn $sxHero 'HomeHero' @('BackdropTop', 'BackdropBottom')).Count -ge 1) (Sx-Said $sxHero)
        if (@($sxHero | Where-Object { $_.Name -eq 'Logo' })) {
            S111-Check $sxCase "Home's hero's logo is drawn" (@(Sx-Drawn $sxHero 'HomeHero' @('Logo')).Count -ge 1) (Sx-Said $sxHero)
        }
        Shot 'silo111-images-heroes-home'
        # the item the hero shows, by its More info: its page's hero (ItemHero, as a film page's)
        $sxMore = Find-Ui -Name 'More info about ' -Type 'Button' -Contains
        $sxTitle = if ($sxMore) { $sxMore.Current.Name -replace '^More info about ', '' } else { '' }
        if ($sxMore) { [void](Invoke-Element $sxMore) }
        # the page is in when its hero is (the hook's report), its backdrop given 3 s more to arrive
        $sxItem = @()
        for ($sxTry = 0; $sxTry -lt 20 -and $sxItem.Count -eq 0; $sxTry++) {
            Start-Sleep -Seconds 1
            $sxItem = @(@(Sx-Pictures) | Where-Object { $_.Owner -eq 'ItemHero' })
        }
        S111-Check $sxCase "the hero's More info opens its item's page" ([bool]$sxMore -and $sxItem.Count -ge 1) "the hero showed '$sxTitle' when its button was found (it turns its slides)"
        if ($sxItem.Count) { $script:page = 'item' }
        Start-Sleep -Seconds 3
        $sxItem = @(@(Sx-Pictures) | Where-Object { $_.Owner -eq 'ItemHero' })
        S111-Check $sxCase "the item page's hero shows its backdrop, opaque" (@(Sx-Drawn $sxItem 'ItemHero' @('BackdropImage')).Count -ge 1) (Sx-Said $sxItem)
        if (@($sxItem | Where-Object { $_.Name -eq 'LogoImage' })) {
            S111-Check $sxCase "the item page's logo is drawn" (@(Sx-Drawn $sxItem 'ItemHero' @('LogoImage')).Count -ge 1) (Sx-Said $sxItem)
        }
        Shot 'silo111-images-heroes-item'
    }
    default { S111-Check $sxCase 'GATE_SILO111 names a case' $false "'$sxCase'" }
}

[void](Test-SiloZeroCompat $sxCase)
