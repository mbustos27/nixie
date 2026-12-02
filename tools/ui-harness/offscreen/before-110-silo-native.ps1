# Nixie 1.10 (silo, B0/B1): Add server with the fake server's Silo OWN address (NIXIE_FAKE_PROFILE=silo-native: the same listener
# reached as http://localhost:PORT is Silo's own address, as 127.0.0.1 its Jellyfin layer), signed in natively with the fake's
# generated test account (fakeserver\credentials.json, never a real one), "Remember me" ticked, so both sessions are kept and a
# relaunch signs in with them. A -Before script of run-offscreen.ps1: it replaces Step-SignIn. Silo names the layer at 127.0.0.1,
# another host than the one typed, so the panel asks first: "Use this address". No password is printed, logged or on a command line.
# Dot-sourced by drive.ps1: every name here starts with sn / Sn. ASCII only.
$snCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$snOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'

function Step-SignIn([bool]$Capture, [switch]$OnSignInPage) {
    $url = Wait-Ui -Id 'TxtUrl' -Type 'Edit' -Seconds 30
    if (-not $url) { throw 'no server page (TxtUrl) within 30 s' }
    Start-Sleep -Milliseconds 1200
    Set-ElementValue $url $snOwn
    [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Connect')))
    $user = Wait-Ui -Name 'Silo username' -Type 'Edit' -Seconds 20
    Check "silo-native: Silo's own address opens the Silo sign-in" ([bool]$user)
    if (-not $user) { Shot 'sn-add-failed'; throw 'no Silo sign-in panel' }
    Set-ElementValue $user $snCreds.username
    Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit') $snCreds.password
    $remember = Find-Ui -Name 'Remember me' -Type 'CheckBox'
    Check 'silo-native: the Silo sign-in has Remember me' ([bool]$remember)
    if ($remember) {
        $toggle = $remember.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($toggle.Current.ToggleState -ne 'On') { $toggle.Toggle() }
        Check 'silo-native: Remember me ticked' ($toggle.Current.ToggleState -eq 'On')
    }
    Shot 'sn-add-panel'
    [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Sign in')))
    # Silo's Jellyfin address is 127.0.0.1, the typed one localhost: asked first
    $use = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use this address') } -Seconds 20 -PollMs 200
    if ($use) { Say 'silo-native: the panel asked before using the layer address'; [void](Invoke-Element $use) }
    $shell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
    Check 'silo-native: signed in through the layer, Home opens' ([bool]$shell)
    if (-not $shell) { Shot 'sn-add-noshell'; throw 'no navigation pane after the Silo sign-in' }
    $script:navPane = $shell
    $script:page = 'home'
    $script:signedInAt = Get-Epoch
    $script:snSignedInAt = Get-Epoch
}
