# The basics gate's Silo profile (Nixie 1.10, class 2, owner silo): Add server with a Silo server's OWN address, against the
# fake server's silo profile only (NIXIE_FAKE_PROFILE=silo or silo-native: the listener reached as http://localhost:PORT is
# Silo's own address, as 127.0.0.1 its Jellyfin layer), never a real server nor the local Silo QA server. A -Before script of
# run-offscreen.ps1: it replaces Step-SignIn. GATE_SILO_MODE = code (default: "Use a code instead", the code approved on
# "another device" through the fake's native API, as before-191-silo-add.ps1 does on the QA server) | password (the fake's
# generated test account). "Remember me" is ticked, so a restart signs in with both sessions (2-silo-add-then.ps1).
# Silo names its layer at 127.0.0.1, another host than the one typed, so the panel asks first: "Use this address".
# Accounts: fakeserver\credentials.json (generated, never a real one); no password is printed, logged or on a command line.
# Dot-sourced by drive.ps1: every name here starts with gsa / Gsa. ASCII only.
$gsaId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-add' }
$gsaMode = if ($env:GATE_SILO_MODE) { $env:GATE_SILO_MODE } else { 'code' }
$gsaCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$gsaOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'

function Step-SignIn([bool]$Capture, [switch]$OnSignInPage) {
    if ($gsaMode -notin @('code', 'password')) { throw "GATE_SILO_MODE '$gsaMode' (code or password)" }
    if ($script:serverUrl -notmatch '^http://127\.0\.0\.1:\d+$') { throw "the Silo add runs against the fake server only ($($script:serverUrl))" }
    $url = Wait-Ui -Id 'TxtUrl' -Type 'Edit' -Seconds 30
    if (-not $url) { throw 'no server page (TxtUrl) within 30 s' }
    Start-Sleep -Milliseconds 1200
    Set-ElementValue $url $gsaOwn
    [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Connect')))
    $user = Wait-Ui -Name 'Silo username' -Type 'Edit' -Seconds 20
    Check "${gsaId}: Silo's own address opens the Silo sign-in (not 'Something went wrong')" ([bool]$user)
    if (-not $user) { Shot 'silo-add-failed'; throw 'no Silo sign-in panel' }
    $remember = Find-Ui -Name 'Remember me' -Type 'CheckBox'
    $ticked = $false
    if ($remember) {
        $toggle = $remember.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($toggle.Current.ToggleState -ne 'On') { $toggle.Toggle() }
        $ticked = $toggle.Current.ToggleState -eq 'On'
    }
    Check "${gsaId}: the Silo sign-in has Remember me, ticked" $ticked
    Shot 'silo-add-panel'
    if ($gsaMode -eq 'password') {
        Set-ElementValue $user $gsaCreds.username
        Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit') $gsaCreds.password
        [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Sign in')))
    }
    else {
        [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use a code instead')))
        # the code drawn large and named to Narrator digit by digit ("1 2 3 4 5 6 7 8")
        $spoken = Wait-Until { $t = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.Text' -and ($_.Cached.Name -replace '\s', '') -match '^\d{8}$' } catch { $false } }) | Select-Object -First 1; if ($t) { $t } } -Seconds 20 -PollMs 150
        Check "${gsaId}: the code is shown, Narrator reads it digit by digit" ([bool]($spoken -and $spoken.Cached.Name -match '^\d( \d){7}$')) $(if ($spoken) { "$(($spoken.Cached.Name -split ' ').Count) digits" } else { 'no code' })
        if (-not $spoken) { Shot 'silo-add-nocode'; throw 'no device code shown' }
        Shot 'silo-add-code'
        $digits = $spoken.Cached.Name -replace '\s', ''
        # approved on "another device": the fake account's own native session (its generated password, never typed into Nixie),
        # signed out again at once
        $login = Invoke-RestMethod -Method Post -Uri "$gsaOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $gsaCreds.username; password = $gsaCreds.password } | ConvertTo-Json)
        $bearer = @{ Authorization = "Bearer $($login.access_token)" }
        [void](Invoke-RestMethod -Method Post -Uri "$gsaOwn/api/v2/auth/device/approve" -ContentType 'application/json' -Headers $bearer -TimeoutSec 10 -Body (@{ code = $digits } | ConvertTo-Json))
        [void](Invoke-RestMethod -Method Post -Uri "$gsaOwn/api/v2/auth/logout" -Headers $bearer -TimeoutSec 10)
        $login = $null; $bearer = $null
        Say "${gsaId}: the code was approved through the fake's native API"
        # a household with more than one profile asks which: Continue takes the one chosen
        $cont = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Continue') } -Seconds 4 -PollMs 200
        if ($cont) { Say "${gsaId}: the profile choice showed"; [void](Invoke-Element $cont) }
    }
    # the layer's address (127.0.0.1) is another host than the one typed (localhost): the panel asks before using it
    $use = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use this address') } -Seconds 20 -PollMs 200
    Check "${gsaId}: the panel asks before using Silo's Jellyfin address on another host (Use this address)" ([bool]$use)
    if ($use) { Shot 'silo-add-use-address'; [void](Invoke-Element $use) }
    $shell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
    Check "${gsaId}: signed in ($gsaMode) through Silo's Jellyfin address, Home opens" ([bool]$shell)
    if (-not $shell) { Shot 'silo-add-noshell'; throw 'no navigation pane after the Silo sign-in' }
    $script:navPane = $shell
    $script:page = 'home'
    $script:signedInAt = Get-Epoch
    $script:gsaSignedInAt = Get-Epoch
}
