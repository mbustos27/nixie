# Nixie 1.10 (silo, B0): "Sign in to Silo too" on a server added through its Jellyfin layer (the run's own Quick Connect sign-in at
# 127.0.0.1, so no Silo address is saved), against the fake server's silo-native profile:
#   $env:NIXIE_FAKE_PROFILE='silo-native'; run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-110-alongside.ps1
# Settings' Silo card shows once one detail read shows the server is Silo; Sign in to Silo too opens the dialog: Silo's own address
# (the same listener reached as localhost), the fake's generated test account (never a real one), and the session is kept beside the
# Jellyfin sign-in, which stays as it is (no new layer sign-in). The card then says where; the native catalog is read; Sign out of
# Silo ends the native session only. Dot-sourced by drive.ps1: every name here starts with sa / Sa. ASCII only.
$saCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$saOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
$saStart = Get-Epoch
function Sa-Lines([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content $_.FullName -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}

# a detail read first (the card waits for one when the server's kind isn't known): the index reads, then Settings probes one title
Start-Sleep -Seconds 8
Open-Nav 'Settings'
$saIn = Wait-Ui -Name 'Sign in to Silo too' -Type 'Button' -OffscreenToo -Seconds 30
Check 'alongside: Settings offers Sign in to Silo too on a Silo server added through its Jellyfin layer' ([bool]$saIn)
if (-not $saIn) { Shot 'sa-no-card'; throw 'no Sign in to Silo too' }
Shot 'sa-card'
[void](Invoke-Element $saIn)
$saAddress = Wait-Ui -Name 'Silo address' -Type 'Edit' -OffscreenToo -Seconds 15
Check 'alongside: the dialog asks for Silo''s own address' ([bool]$saAddress)
if (-not $saAddress) { Shot 'sa-no-dialog'; throw 'no Silo address box' }
Set-ElementValue $saAddress $saOwn
[void](Invoke-Element (Wait-Ui -Name 'Continue' -Type 'Button' -OffscreenToo -Seconds 5))
$saUser = Wait-Ui -Name 'Silo username' -Type 'Edit' -OffscreenToo -Seconds 20
Check 'alongside: Silo''s address checked, the sign-in shows' ([bool]$saUser)
if (-not $saUser) { Shot 'sa-no-form'; throw 'no Silo username box' }
# B2's review: the Username starts with the Jellyfin user signed in as (the server's name for it: its account and profile)
$saValue = $null; $saStarts = if ($saUser.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$saValue)) { $saValue.Current.Value } else { '' }
Check 'alongside: the Username starts with the Jellyfin user signed in as' ($saStarts -eq $saCreds.username) $(if ($saStarts -eq $saCreds.username) { 'the run''s user' } elseif ($saStarts) { 'another name' } else { 'empty' })
Set-ElementValue $saUser $saCreds.username
Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit' -OffscreenToo) $saCreds.password
Shot 'sa-dialog'
[void](Invoke-Element (Wait-Ui -Name 'Sign in' -Type 'Button' -OffscreenToo -Seconds 5))
$saOut = Wait-Ui -Name 'Sign out of Silo' -Type 'Button' -OffscreenToo -Seconds 30
Check 'alongside: signed in to Silo, the card offers Sign out of Silo' ([bool]$saOut)
$saWords = Find-Ui -Name 'Signed in to Silo at' -Contains -OffscreenToo
Check 'alongside: the card says where' ([bool]$saWords) $(if ($saWords) { $saWords.Current.Name -replace 'localhost:\d+', 'localhost:PORT' } else { '' })
Shot 'sa-signed-in'
$saLayer = @(Get-Requests $saStart | Where-Object { $_.route -in 'authenticate', 'quickconnect-connect' -or $_.path -match '(?i)/Users/Authenticate' })
Check 'alongside: the Jellyfin sign-in stayed as it was (no new layer sign-in)' ($saLayer.Count -eq 0) "$($saLayer.Count)"
Check 'alongside: no handoff (approve-handoff) was asked' (@(Get-Requests $saStart | Where-Object { $_.path -match 'approve-handoff' }).Count -eq 0)
# the review round's Minor 9: connect-info once, to tell that this Silo is the server signed in to (its public_url, the layer's address)
$saInfo = @(Get-Requests $saStart | Where-Object { $_.path -match 'connect-info' })
Check 'alongside: connect-info asked once, to tell this server''s own Silo' ($saInfo.Count -eq 1) "$($saInfo.Count)"
# B2's review: account/me once, to tell the session is the Jellyfin user's own account (and so its profile)
$saMe = @(Get-Requests $saStart | Where-Object { $_.path -match 'account/me' })
Check 'alongside: account/me asked once, to tell it is the Jellyfin user''s own account' ($saMe.Count -eq 1) "$($saMe.Count)"
$saDeadline = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $saDeadline -and @(Sa-Lines "Library index: Silo's catalog read whole").Count -eq 0) { Start-Sleep -Seconds 2 }
$saWhole = @(Sa-Lines "Library index: Silo's catalog read whole")
Check 'alongside: the native catalog is read once the session is kept' ($saWhole.Count -ge 1) ($saWhole | Select-Object -First 1)
[void](Invoke-Element $saOut)
$saAgain = Wait-Ui -Name 'Sign in to Silo too' -Type 'Button' -OffscreenToo -Seconds 15
Check 'alongside: Sign out of Silo ends the native session only (Sign in to Silo too again, still signed in)' ([bool]$saAgain -and [bool](Find-Ui -Name 'Account, ' -Type 'Button' -Contains))
Check 'alongside: Sign out of Silo signed the native session out on Silo' (@(Get-Requests $saStart | Where-Object { $_.path -match 'auth/logout' }).Count -ge 1)
Shot 'sa-signed-out'
