<#
  The basics gate, class 1 (sign-in and sessions; Nixie 1.12.2, stream sess). A -Then script of run-offscreen.ps1 (manifest\sess1122.psd1,
  id "sess-switch"), after the driver signed in by Quick Connect to the run's fake server A ("Harness Jellyfin (fake)", a Jellyfin
  server). A second fake server, S, runs beside it with the silo-native profile: reached as http://localhost:PORT it is a Silo server's
  own address (checks\second-server.py, --profile silo-native). Never a real server, never the local Silo QA server.

  The owner's 1.12.0 log (2026-12-04): after a Jellyfin sign-in, Sign out, then a native Silo sign-in, Nixie's Jellyfin websocket kept
  dialling the old server with the ended token, 14 dials in 4 minutes. The fake ends the session's socket at /Sessions/Logout, as
  Jellyfin does, and refuses a dial with the ended token (403); every dial is in A's request log (route "websocket"), and A's summary
  counts the sockets open now (jellyfin_sockets). In order:
    1. [Jellyfin]: the Jellyfin websocket is connected to A (101), so the rest isn't true by default;
    2. [Jellyfin, Sign out, native Silo]: Account > Sign out, then S's own address on the server page, signed in natively by
       password with Remember me: Home; Silo's own events socket connects on S; then, a minute after the sign-out: no Jellyfin
       socket dial to A after the native sign-in, none after the sign-out (1 s after its Logout), none open;
    3. [restart, saved native session]: closed and started again: Home signed in natively with no sign-in page; no dial to A;
    4. [native Silo, Sign out, Jellyfin]: Sign out, A's row, Quick Connect: Home on A; the Jellyfin websocket connects to A again
       (as it always did), and S's events socket is closed.
  Fails on 1.12.1 (its revert check): 2's dial counts (the socket redials A with the 1 s x 1.5 backoff). Every name here starts with
  sw / Sw- (dot-sourced by drive.ps1). ASCII only.
#>
. (Join-Path $PSScriptRoot 'g2-common.ps1')
$swId = if ($env:GATE_ID) { $env:GATE_ID } else { 'sess-switch' }
$swA = 'Harness Jellyfin (fake)'
$swCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$swWait = if ($env:GATE_SWITCH_WAIT) { [int]$env:GATE_SWITCH_WAIT } else { 60 }   # seconds after the sign-out before the counts

function Sw-Check([string]$Case, [string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $swId, $Case, $What) $Ok $Detail }

# A's socket dials (/socket, the UI's: the mpv backend opens none in bridge mode) that arrived since a time (a line's t is when the
# request ended: an open socket's is written at its close, so it counts when it arrived); their offsets and statuses for a detail
function Sw-Arrived($Request) { [double]$Request.t - [double]$Request.ms / 1000.0 }
function Sw-Dials([double]$Since) { @(Get-Requests 0 | Where-Object { $_.route -eq 'websocket' -and (Sw-Arrived $_) -ge $Since }) }
function Sw-Says($Dials, [double]$From) {
    $list = @($Dials | Select-Object -First 6 | ForEach-Object { '+{0:N1} s {1}' -f ((Sw-Arrived $_) - $From), $_.status })
    if ($list) { $list -join ', ' } else { 'none' }
}
function Sw-OpenOnA { [int](Invoke-Server '/__harness/summary').jellyfin_sockets }

# S: the fake with the silo-native profile, in this run's job and tracked (drive.ps1's cleanup ends it); its log in <Out>\server-s
function Start-SwSilo {
    $dir = Join-Path $Out 'server-s'
    New-Item -ItemType Directory -Force $dir | Out-Null
    $ready = Join-Path $dir 'ready.json'
    $a = @('-B', '-I', (Join-Path $PSScriptRoot 'second-server.py'), '--out', $dir, '--media', $Media, '--ready-file', $ready, '--auth', 'strict', '--profile', 'silo-native')
    $q = @($a | ForEach-Object { if ("$_" -match '[\s"]') { '"' + ("$_" -replace '"', '\"') + '"' } else { "$_" } })
    $p = Start-Process -FilePath $Python -ArgumentList $q -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $dir 'stdout.txt') -RedirectStandardError (Join-Path $dir 'stderr.txt')
    Add-Tracked -Process $p
    if (-not (Wait-Until { Test-Path -LiteralPath $ready } -Seconds 60)) { throw "the Silo fake did not start (see $dir\stderr.txt)" }
    $url = (Get-Content -LiteralPath $ready -Raw | ConvertFrom-Json).url
    $own = $url -replace '127\.0\.0\.1', 'localhost'
    if ($own -notmatch '^http://localhost:\d+$') { throw "the Silo fake's own address is not local ($own)" }
    Say "Silo fake at $own (silo-native)"
    [pscustomobject]@{ Url = $url; Own = $own; Folder = $dir }
}
function Sw-SiloNative($S) { (Invoke-WebRequest -Uri "$($S.Url)/__harness/silo-native" -UseBasicParsing -TimeoutSec 10).Content | ConvertFrom-Json }

# on the server page: S's own address, Silo's sign-in by password with Remember me, Home (as checks\2-silo111-add.ps1 does)
function Sw-SignInNative($S) {
    Submit-Address $S.Own
    $user = Wait-Ui -Name 'Silo username' -Type 'Edit' -Seconds 20
    if (-not $user) { Shot 'sw-no-silo-signin'; throw "S's own address opened no Silo sign-in" }
    $remember = Find-Ui -Name 'Remember me' -Type 'CheckBox'
    if ($remember) { $t = $remember.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); if ($t.Current.ToggleState -ne 'On') { $t.Toggle() } }
    Set-ElementValue $user $swCreds.username
    Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit') $swCreds.password
    [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Sign in')))
    $main = Wait-Until { Find-Ui -Name 'Main' -Type 'ListItem' -Contains } -Seconds 4 -PollMs 200
    if ($main) { try { ($main.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $main) } }
    $cont = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Continue') } -Seconds 3 -PollMs 200
    if ($cont) { [void](Invoke-Element $cont) }
    $home_ = Wait-Until { G2-OnHome } -Seconds 60 -PollMs 200
    $script:navPane = $null
    [bool]$home_
}

$swS = $null
try {
    # --- 1. the Jellyfin socket is up ----------------------------------------------------------------------------------------
    # (an open socket's line is written to the log when it closes: the summary counts the ones open now)
    $swUp = Wait-Until { (Sw-OpenOnA) -ge 1 } -Seconds 30 -PollMs 250
    Sw-Check 'Jellyfin' "Nixie's Jellyfin websocket is connected to A (one open)" ([bool]$swUp) "open $(Sw-OpenOnA)"

    # --- 2. Jellyfin, Sign out, native Silo -----------------------------------------------------------------------------------
    $swCase = 'Jellyfin, Sign out, native Silo'
    $swBefore = Get-Epoch
    G2-SignOut
    $swLogout = @(Get-Requests $swBefore | Where-Object { $_.route -eq 'logout' }) | Select-Object -Last 1
    Sw-Check $swCase 'Sign out ends the session on A (/Sessions/Logout) and shows the server page' ([bool]$swLogout -and (G2-OnServerPage))
    $swOut = if ($swLogout) { [double]$swLogout.t } else { $swBefore }
    $swS = Start-SwSilo
    $swAdd = Get-Epoch
    $swHome = Sw-SignInNative $swS
    $swSignIn = @(G2-RequestsIn $swS.Folder $swAdd | Where-Object { [int]$_.status -eq 200 -and $_.report -and $_.report.signin -eq 'login' -and "$($_.ua)" -notmatch 'WindowsPowerShell' }) | Select-Object -First 1
    $swNative = if ($swSignIn) { [double]$swSignIn.t } else { Get-Epoch }
    Sw-Check $swCase 'signed in natively at the Silo server''s own address (auth/login 200), Home opens' ($swHome -and [bool]$swSignIn) `
        $(if ($swSignIn) { 'the native sign-in {0:N1} s after the sign-out' -f ($swNative - $swOut) } else { 'no native sign-in in its log' })
    Shot "sess-switch-native-home"
    $swLive = Wait-Until { @((Sw-SiloNative $swS).sockets).Count -ge 1 } -Seconds 30 -PollMs 500
    Sw-Check $swCase "Silo's own live updates connect (its events socket, open on S)" ([bool]$swLive)
    # the 1.12.1 socket dials again 1 s after its close, then 1.5 s, 2.25 s... (the SDK's backoff): wait out a minute of it
    $swLeft = $swOut + $swWait - (Get-Epoch)
    if ($swLeft -gt 0) { Say "${swId}: waiting $([int]$swLeft) s on Home (a minute after the sign-out)"; Start-Sleep -Seconds ([int][Math]::Ceiling($swLeft)) }
    $swAfterNative = Sw-Dials $swNative
    Sw-Check $swCase 'no Jellyfin socket dial to A after the native sign-in' ($swAfterNative.Count -eq 0) `
        ("{0} dial(s) in {1:N0} s after it: {2}" -f $swAfterNative.Count, ((Get-Epoch) - $swNative), (Sw-Says $swAfterNative $swNative))
    $swAfterOut = Sw-Dials ($swOut + 1.0)
    Sw-Check $swCase 'none after the sign-out either (from 1 s after its Logout)' ($swAfterOut.Count -eq 0) `
        ("{0} dial(s) in {1:N0} s after the Logout: {2}" -f $swAfterOut.Count, ((Get-Epoch) - $swOut), (Sw-Says $swAfterOut $swOut))
    $swOpen = Sw-OpenOnA
    Sw-Check $swCase 'no Jellyfin socket open on A' ($swOpen -eq 0) "open: $swOpen"

    # --- 3. a restart with the saved native session ---------------------------------------------------------------------------
    $swCase = 'restart, saved native session'
    Step-Close 'restart'
    $swAgain = Get-Epoch
    Start-App 'restart_window_ms'
    $swShell = Wait-Until { G2-OnHome } -Seconds 90 -PollMs 200
    $script:navPane = $null
    Sw-Check $swCase 'Home opens signed in, no sign-in page' ([bool]$swShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
    Start-Sleep -Seconds 15
    $swRestartDials = Sw-Dials $swAgain
    Sw-Check $swCase 'no Jellyfin socket dial to A' ($swRestartDials.Count -eq 0) ("{0} dial(s): {1}" -f $swRestartDials.Count, (Sw-Says $swRestartDials $swAgain))

    # --- 4. native Silo, Sign out, Jellyfin -----------------------------------------------------------------------------------
    $swCase = 'native Silo, Sign out, Jellyfin'
    G2-SignOut
    $swRow = Wait-Until { G2-ServerRow $swA } -Seconds 10
    if ($swRow) { [void](Invoke-Element $swRow) }
    $swPage = Wait-Until { G2-SignInPageServer } -Seconds 20
    if ($swPage -ne $swA) { Shot 'sw-no-a-signin'; throw "A's row opened no sign-in page for A ('$swPage')" }
    $swBack = Get-Epoch
    G2-SignInQuick $script:serverUrl
    $swAs = G2-SignedInAs
    Sw-Check $swCase 'Home, signed in to A again (Quick Connect)' ($swAs.Server -eq $swA) "account: $($swAs.User) on $($swAs.Server)"
    $swAgainUp = Wait-Until { (Sw-OpenOnA) -ge 1 } -Seconds 30 -PollMs 250
    Sw-Check $swCase 'the Jellyfin websocket connects to A again, as it always did (one open)' ([bool]$swAgainUp) `
        ("dials since: {0}; open {1}" -f (Sw-Says (Sw-Dials $swBack) $swBack), (Sw-OpenOnA))
    $swSiloGone = Wait-Until { @((Sw-SiloNative $swS).sockets).Count -eq 0 } -Seconds 15 -PollMs 500
    Sw-Check $swCase "Silo's events socket is closed on S" ([bool]$swSiloGone) "open: $(@((Sw-SiloNative $swS).sockets).Count)"
    Shot "sess-switch-jellyfin-again"
}
finally {
    if ($swS) { try { [void](Invoke-WebRequest -Uri "$($swS.Url)/__harness/shutdown" -Method Post -UseBasicParsing -TimeoutSec 10) } catch {} }
}
