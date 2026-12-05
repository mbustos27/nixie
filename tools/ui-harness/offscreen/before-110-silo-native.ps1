# Nixie 1.10 (silo, B0/B1): Add server with the fake server's Silo OWN address (NIXIE_FAKE_PROFILE=silo-native: the same listener
# reached as http://localhost:PORT is Silo's own address, as 127.0.0.1 its Jellyfin layer), signed in natively with the fake's
# generated test account (fakeserver\credentials.json, never a real one), "Remember me" ticked, so both sessions are kept and a
# relaunch signs in with them. A -Before script of run-offscreen.ps1: it replaces Step-SignIn. No password is printed, logged or on a
# command line. 1.11 (S10): the sign-in is native, Silo's own API only: 1.10's "Use this address" (the handoff to Silo's Jellyfin
# layer) is never asked, and the native sign-in's 200 opens the zero-Jellyfin check's window (silo111-common.ps1).
# Dot-sourced by drive.ps1: every name here starts with sn / Sn (silo111-common.ps1's with s111 / S111-). ASCII only.
. (Join-Path $PSScriptRoot '..\..\gate\checks\silo111-common.ps1')   # S111-SignedInAt
$snCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$snOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'

function Step-SignIn([bool]$Capture, [switch]$OnSignInPage) {
    $url = Wait-Ui -Id 'TxtUrl' -Type 'Edit' -Seconds 30
    if (-not $url) { throw 'no server page (TxtUrl) within 30 s' }
    Start-Sleep -Milliseconds 1200
    $script:snAddAt = Get-Epoch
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
    # 1.11: a household of more than one profile asks which: Main (no PIN), then Continue. 1.12 (B6, age limits): SN_PROFILE names
    # another (the fake's "Kids", native_profiles "kids"), and then the run checks it was offered
    $snProfile = if ($env:SN_PROFILE) { $env:SN_PROFILE } else { 'Main' }
    if ($env:SN_PROFILE) {
        # the sign-in's Profile box (a combo box: its items are there once it's opened), the profile picked in it
        $snBox = Wait-Until { Find-Ui -Name 'Profile' -Type 'ComboBox' } -Seconds 20 -PollMs 200
        $snPicked = @()
        if ($snBox) {
            try { ($snBox.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand() } catch { Say "the Profile box didn't open: $($_.Exception.Message)" }
            $snItem = Wait-Until { Find-Ui -Name $snProfile -Type 'ListItem' } -Seconds 5 -PollMs 200
            if ($snItem) { try { ($snItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $snItem) } }
            Start-Sleep -Milliseconds 400
            try { ($snBox.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Collapse() } catch { }
            try { $snPicked = @(($snBox.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)).Current.GetSelection() | ForEach-Object { $_.Current.Name }) } catch { }
        }
        Check "silo-native: the sign-in's Profile box offers '$snProfile', and it is picked" ($snPicked -contains $snProfile) "box: $([bool]$snBox); picked: $($snPicked -join ', ')"
        $main = $null
    }
    else { $main = Wait-Until { Find-Ui -Name $snProfile -Type 'ListItem' -Contains } -Seconds 4 -PollMs 200 }
    if ($main) { try { ($main.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $main) } }
    $cont = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Continue') } -Seconds 3 -PollMs 200
    if ($cont) { [void](Invoke-Element $cont) }
    $shell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
    $asked = [bool]([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use this address'))
    Check 'silo-native: signed in natively, Home opens, never asking to use Silo''s Jellyfin address' ([bool]$shell -and -not $asked) "Home: $([bool]$shell); 'Use this address' asked: $asked"
    if (-not $shell) { Shot 'sn-add-noshell'; throw 'no navigation pane after the Silo sign-in' }
    $script:navPane = $shell
    $script:page = 'home'
    $script:signedInAt = Get-Epoch
    $at = S111-SignedInAt $script:snAddAt
    $script:snSignedInAt = if ($at -gt 0) { $at } else { $script:snAddAt }
    $script:s1aSignedInAt = $script:snSignedInAt
}
