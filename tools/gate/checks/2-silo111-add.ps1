# The basics gate's Silo-native profile (Nixie 1.11, S8): Add server with a Silo server's OWN address, signed in natively, against
# the fake server's silo-native profile only (NIXIE_FAKE_PROFILE=silo-native), never a real server nor the local Silo QA server.
# A -Before script of run-offscreen.ps1: it replaces Step-SignIn, as 2-silo-add.ps1 does for 1.10, with what 1.11 changes: Nixie
# uses only Silo's own API, so the panel never asks to use Silo's Jellyfin address ("Use this address"), and Home opens.
# GATE_SILO_MODE = password (default: the fake's generated test account) | code ("Use a code instead", the code approved on
# "another device" through the fake's native API). "Remember me" is ticked, so a restart signs in with the kept session. A household
# with more than one profile (FAKESERVER_SILO {"native_profiles": "pin"}) is asked which: Main, the one without a PIN.
# Accounts: fakeserver\credentials.json (generated, never a real one); no password is printed, logged or on a command line.
# Dot-sourced by drive.ps1: every name here starts with s1a / S1a. ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')   # S111-SignedInAt
$s1aId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo111-add' }
$s1aMode = if ($env:GATE_SILO_MODE) { $env:GATE_SILO_MODE } else { 'password' }
$s1aCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$s1aOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
# 1.11 (S10, b2; the owner's b1 test: their Silo's own address never opened Silo's sign-in): GATE_SILO_SLOW_INFO = the ms Silo's
# /api/v2/system/info takes to answer while the address is checked (the fake's latency rule, cleared once the sign-in shows). A page
# that is clearly Silo's opens Silo's sign-in without waiting for it; 1.11's b1 shared the page's 10 s with it, ran out, and showed
# 1.9.1's "This is a Silo server's own address ... ask the server's owner for it" instead.
$s1aSlowInfo = if ($env:GATE_SILO_SLOW_INFO) { [int]$env:GATE_SILO_SLOW_INFO } else { 0 }

function Step-SignIn([bool]$Capture, [switch]$OnSignInPage) {
    if ($s1aMode -notin @('code', 'password')) { throw "GATE_SILO_MODE '$s1aMode' (code or password)" }
    if ($script:serverUrl -notmatch '^http://127\.0\.0\.1:\d+$') { throw "the Silo-native add runs against the fake server only ($($script:serverUrl))" }
    $url = Wait-Ui -Id 'TxtUrl' -Type 'Edit' -Seconds 30
    if (-not $url) { throw 'no server page (TxtUrl) within 30 s' }
    Start-Sleep -Milliseconds 1200
    if ($s1aSlowInfo -gt 0) { [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @(, @('^/api/v2/system/info', $s1aSlowInfo)) }) }
    $script:s1aAddAt = Get-Epoch
    Set-ElementValue $url $s1aOwn
    [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Connect')))
    $user = Wait-Ui -Name 'Silo username' -Type 'Edit' -Seconds 20
    if ($s1aSlowInfo -gt 0) {
        $s1aOpened = (Get-Epoch) - $script:s1aAddAt
        [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @() })
        if (-not $user) { Shot 's1a-slow-info' }
        Check "${s1aId}: with Silo's system/info answering after $([int]($s1aSlowInfo / 1000)) s, its page opens Silo's sign-in without waiting for it" ([bool]$user -and $s1aOpened -lt ($s1aSlowInfo / 1000)) `
            $(if ($user) { 'the sign-in after {0:N1} s' -f $s1aOpened } else { "no Silo sign-in within $([int]$s1aOpened) s: $(foreach ($w in 'own address', 'web page', 'answer') { $t = Find-Ui -Type 'Text' -Name $w -Contains; if ($t) { $t.Current.Name; break } })" })
    }
    Check "${s1aId}: Silo's own address opens the Silo sign-in" ([bool]$user)
    if (-not $user) { Shot 's1a-failed'; throw 'no Silo sign-in panel' }
    $remember = Find-Ui -Name 'Remember me' -Type 'CheckBox'
    $ticked = $false
    if ($remember) {
        $toggle = $remember.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($toggle.Current.ToggleState -ne 'On') { $toggle.Toggle() }
        $ticked = $toggle.Current.ToggleState -eq 'On'
    }
    Check "${s1aId}: the Silo sign-in has Remember me, ticked" $ticked
    if ($s1aMode -eq 'password') {
        Set-ElementValue $user $s1aCreds.username
        Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit') $s1aCreds.password
        [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Sign in')))
    }
    else {
        [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use a code instead')))
        $spoken = Wait-Until { $t = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.Text' -and ($_.Cached.Name -replace '\s', '') -match '^\d{8}$' } catch { $false } }) | Select-Object -First 1; if ($t) { $t } } -Seconds 20 -PollMs 150
        Check "${s1aId}: the code is shown, Narrator reads it digit by digit" ([bool]($spoken -and $spoken.Cached.Name -match '^\d( \d){7}$'))
        if (-not $spoken) { Shot 's1a-nocode'; throw 'no device code shown' }
        $digits = $spoken.Cached.Name -replace '\s', ''
        # approved on "another device": the fake account's own native session, signed out again at once
        $login = Invoke-RestMethod -Method Post -Uri "$s1aOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $s1aCreds.username; password = $s1aCreds.password } | ConvertTo-Json)
        $bearer = @{ Authorization = "Bearer $($login.access_token)" }
        [void](Invoke-RestMethod -Method Post -Uri "$s1aOwn/api/v2/auth/device/approve" -ContentType 'application/json' -Headers $bearer -TimeoutSec 10 -Body (@{ code = $digits } | ConvertTo-Json))
        [void](Invoke-RestMethod -Method Post -Uri "$s1aOwn/api/v2/auth/logout" -Headers $bearer -TimeoutSec 10)
        $login = $null; $bearer = $null
        Say "${s1aId}: the code was approved through the fake's native API"
    }
    # a household with more than one profile asks which: Main (no PIN), then Continue
    $main = Wait-Until { Find-Ui -Name 'Main' -Type 'ListItem' -Contains } -Seconds 4 -PollMs 200
    if ($main) { try { ($main.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $main) } }
    $cont = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Continue') } -Seconds 3 -PollMs 200
    if ($cont) { Say "${s1aId}: the profile choice showed"; [void](Invoke-Element $cont) }
    $shell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
    $asked = [bool]([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use this address'))
    Check "${s1aId}: signed in natively ($s1aMode), Home opens, never asking to use Silo's Jellyfin address" ([bool]$shell -and -not $asked) `
        "Home: $([bool]$shell); 'Use this address' asked: $asked"
    if (-not $shell) { Shot 's1a-noshell'; throw 'no navigation pane after the native sign-in' }
    $script:navPane = $shell
    $script:page = 'home'
    $script:signedInAt = Get-Epoch
    # the zero-Jellyfin check's probe window opens when the native sign-in succeeded (its 200 in the fake's request log), not when Home
    # showed: a Jellyfin call during the profile choice or Home's first load must fail the run (S8's review)
    $at = S111-SignedInAt $script:s1aAddAt
    Check "${s1aId}: the app's own native sign-in was answered 200 (${s1aMode}: $(if ($s1aMode -eq 'code') { 'the device poll' } else { 'auth/login' }))" ($at -gt 0) `
        $(if ($at -gt 0) { '{0:N1} s after Add server, {1:N1} s before Home showed' -f ($at - $script:s1aAddAt), ($script:signedInAt - $at) } else { 'none in the request log' })
    $script:s1aSignedInAt = if ($at -gt 0) { $at } else { $script:s1aAddAt }
}
