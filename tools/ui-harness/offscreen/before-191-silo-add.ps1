# Nixie 1.9.1 (silo 2a): Add server with a Silo server's OWN address, live on the local Silo QA server only (127.0.0.1:8290; its Jellyfin layer
# is 127.0.0.1:8296). A -Before script of run-offscreen.ps1 (NIXIE_QA_UPSTREAM=http://127.0.0.1:8296): it replaces Step-SignIn, so the sign-in
# is the Silo panel's: $env:NIXIE_SILO_MODE = password (qa-user, one profile) | code (a code approved through the native API by qa-user).
# Accounts come from F:\Dev\silo-qa\qa-credentials.json; no password is printed, logged or put on a command line.
$siloOwn = 'http://127.0.0.1:8290'
$siloMode = if ($env:NIXIE_SILO_MODE) { $env:NIXIE_SILO_MODE } else { 'password' }
$siloCreds = Get-Content -LiteralPath 'F:\Dev\silo-qa\qa-credentials.json' -Raw -Encoding utf8 | ConvertFrom-Json

function Step-SignIn([bool]$Capture, [switch]$OnSignInPage) {
    $url = Wait-Ui -Id 'TxtUrl' -Type 'Edit' -Seconds 30
    if (-not $url) { throw 'no server page (TxtUrl) within 30 s' }
    Start-Sleep -Milliseconds 1200
    Set-ElementValue $url $siloOwn
    $connect = [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Connect')
    [void](Invoke-Element $connect)
    $user = Wait-Ui -Name 'Silo username' -Type 'Edit' -Seconds 20
    Check "silo add: Silo's own address opens the Silo sign-in (not 'Something went wrong')" ([bool]$user)
    if (-not $user) { Shot 'silo-add-failed'; throw 'no Silo sign-in panel' }
    # 1.11 (S10): Remember me ticked (NIXIE_SILO_REMEMBER=0 leaves it as the panel has it), so a restart signs in with the kept session
    $remember = Find-Ui -Name 'Remember me' -Type 'CheckBox'
    if ($env:NIXIE_SILO_REMEMBER -ne '0' -and $remember) {
        $toggle = $remember.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($toggle.Current.ToggleState -ne 'On') { $toggle.Toggle() }
        Check 'silo add: Remember me ticked' ($toggle.Current.ToggleState -eq 'On')
    }
    Shot 'silo-add-panel'
    if ($siloMode -eq 'password') {
        # NIXIE_SILO_ACCOUNT=admin-second (1.9.1 leftovers): qa-admin#second, the admin's second profile, typed as one name
        $acct = if ($env:NIXIE_SILO_ACCOUNT -in 'admin-second', 'admin') { $siloCreds.admin } else { $siloCreds.user }
        Set-ElementValue $user $(if ($env:NIXIE_SILO_ACCOUNT -eq 'admin-second') { "$($acct.username)#second" } else { $acct.username })
        Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit') $acct.password
        [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Sign in')))
    }
    else {
        [void](Invoke-Element ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use a code instead')))
        $spoken = Wait-Until { $t = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.Text' -and ($_.Cached.Name -replace '\s', '') -match '^\d{8}$' } catch { $false } }) | Select-Object -First 1; if ($t) { $t } } -Seconds 20 -PollMs 150
        Check 'silo add: the code is shown, digit by digit' ([bool]$spoken)
        if (-not $spoken) { Shot 'silo-add-nocode'; throw 'no device code shown' }
        Shot 'silo-add-code'
        $digits = $spoken.Cached.Name -replace '\s', ''
        # approved on "another device": qa-user's own native session, never typed anywhere
        $login = Invoke-RestMethod -Method Post -Uri "$siloOwn/api/v2/auth/login" -ContentType 'application/json' -Body (@{ username = $siloCreds.user.username; password = $siloCreds.user.password } | ConvertTo-Json)
        [void](Invoke-RestMethod -Method Post -Uri "$siloOwn/api/v2/auth/device/approve" -ContentType 'application/json' -Headers @{ Authorization = "Bearer $($login.access_token)" } -Body (@{ code = $digits } | ConvertTo-Json))
        [void](Invoke-RestMethod -Method Post -Uri "$siloOwn/api/v2/auth/logout" -Headers @{ Authorization = "Bearer $($login.access_token)" })
        Say 'silo add: the code was approved through the native API'
    }
    # a household with more than one profile asks which (a code, or the admin's password): Continue takes the pre-selected one
    if ($siloMode -ne 'password' -or $env:NIXIE_SILO_ACCOUNT -eq 'admin') {
        $cont = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Continue') } -Seconds 8 -PollMs 200
        if ($cont) { Say 'silo add: the profile choice showed'; Shot 'silo-add-profile'; [void](Invoke-Element $cont) }
    }
    $shell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 60 -PollMs 200
    if (-not $shell) { Shot 'silo-add-noshell'; $err = Find-Ui -Type 'Text' -Name 'Nixie' -Contains; Say 'silo add: no shell'; }
    Check "silo add: signed in ($siloMode), Home opens" ([bool]$shell)
    if (-not $shell) { throw 'no navigation pane after the Silo sign-in' }
    $script:navPane = $shell
    $script:page = 'home'
    $script:signedInAt = Get-Epoch
    # 1.11 (S10): a native sign-in's Home names its rows as Jellyfin's does; any of them counts
    $row = Wait-Until { foreach ($n in @('New in', 'New films', 'New shows', 'Continue Watching', 'Continue watching', 'Next up', 'Up next')) { $c = Find-Ui -Name $n -Contains; if ($c) { return $c } } } -Seconds 30 -PollMs 300
    Check 'silo add: Home loads its rows' ([bool]$row)
    Shot 'silo-add-home'
}
