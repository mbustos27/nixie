# Nixie 1.22 (the PIN prompt, on screen): a video that STARTS under the open prompt. The prompt never opens over a video; this is the
# other half: it is open on a browsing page and another device tells this one to play (Jellyfin's Play over the session socket,
# which only a sign-in through Silo's Jellyfin layer has; a native Silo sign-in has no such socket, and its own plays are refused
# while the PIN is asked for). So: the run's Quick Connect sign-in on the layer, as the layer user of the PIN profile
# (native_layer_profile), "Sign in to Silo too" with that profile's PIN, the fake ends the proof, the prompt opens by itself, and the
# fake sends the Play (POST /__harness/remote-play). On the fake server's silo-native profile only, never a real server.
#   1. the prompt is open on a browsing page, the keyboard in its box
#   2. the Play arrives: the video starts and the prompt closes (no dialog over the playing video)
#   3. the player is left: the prompt again, once, the keyboard in its box
#   4. the right PIN closes it and nothing opens again
#   NIXIE_FAKE_PROFILE=silo-native  FAKESERVER_SILO={"native_profiles":"pin","native_pin_name":"Kid","native_layer_profile":"Kid"}
#   NIXIE_LAYOUT=Classic|Cinematic
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -TimeoutSeconds 900 -Then offscreen\then-122-pin-video-start.ps1
# Shots <theme>-pinvideo-*.png. Dot-sourced by drive.ps1: every name here starts with pv / Pv-. ASCII only.
. (Join-Path $PSScriptRoot '..\..\gate\checks\silo111-common.ps1')

$pvTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$pvTag = $pvTheme.ToLowerInvariant()
$pvPin = '1234'   # the fake's (silonative.NATIVE_PIN)
$pvCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
$pvOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
$script:pvPassed = 0; $script:pvAll = 0

function Pv-Check([string]$What, [bool]$Ok, [string]$Detail = '') { $script:pvAll++; if ($Ok) { $script:pvPassed++ }; Check "pin, a video started under it ($pvTheme): $What" $Ok $Detail }
function Pv-Shot([string]$Name) { Shot "$pvTag-pinvideo-$Name" }
function Pv-Focus { $x = [string][OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($x) { $x | ConvertFrom-Json } }
function Pv-FocusText { $f = Pv-Focus; if ($f) { "$($f.type) '$($f.name)'$(if ($f.automationId) { " #$($f.automationId)" })" } else { 'nothing' } }
function Pv-Button([string]$Text) { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, $Text) }
function Pv-IsOpen { [bool](Pv-Button 'Not now') }
function Pv-Box { Find-Ui -Name 'PIN' -Type 'Edit' }
function Pv-WaitOpen([double]$Seconds = 20) { [bool](Wait-Until { if (Pv-IsOpen) { $true } } -Seconds $Seconds -PollMs 200) }
function Pv-WaitClosed([double]$Seconds = 15) { [bool](Wait-Until { if (-not (Pv-IsOpen)) { $true } } -Seconds $Seconds -PollMs 200) }
function Pv-Refused($Since) { @(Get-Requests $Since | Where-Object { $_.status -eq 403 -and "$($_.ua)" -notmatch 'WindowsPowerShell' }) }
function Pv-PinChecks($Since) { @(Get-Requests $Since | Where-Object { $_.path -match '/verify-pin$' -and $_.status -eq 200 }) }
# the Jellyfin layer's playback reports since a mark: the start, and progress after it
function Pv-Plays($Since) { @(Get-Requests $Since | Where-Object { $_.method -eq 'POST' -and $_.path -match '(?i)/Sessions/Playing$' -and $_.status -lt 300 }) }
function Pv-Progress($Since) { @(Get-Requests $Since | Where-Object { $_.method -eq 'POST' -and $_.path -match '(?i)/Sessions/Playing/Progress$' -and $_.status -lt 300 }) }
function Pv-Stops($Since) { @(Get-Requests $Since | Where-Object { $_.method -eq 'POST' -and $_.path -match '(?i)/Sessions/Playing/Stopped$' -and $_.status -lt 300 }) }
function Pv-Cid([string]$Name) {
    # the content id the fake gave a film, from the harness's own native read (never the app's session), signed out again at once
    $q = [uri]::EscapeDataString($Name)
    $login = Invoke-RestMethod -Method Post -Uri "$pvOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $pvCreds.username; password = $pvCreds.password } | ConvertTo-Json)
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    $found = Invoke-RestMethod -Uri "$pvOwn/api/v2/catalog?type=movie&limit=50&q=$q" -Headers $h -TimeoutSec 20
    [void](Invoke-RestMethod -Method Post -Uri "$pvOwn/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
    $login = $null; $h = $null
    @($found.items | Where-Object { $_.title -eq $Name } | ForEach-Object { $_.content_id }) | Select-Object -First 1
}
function Pv-Titles {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $c) | ForEach-Object { try { if (-not $_.Current.IsOffscreen) { [string]$_.Current.Name } } catch { } } | Where-Object { $_ -like 'Enter *PIN' })
}

# ---- 0. "Sign in to Silo too", as the PIN profile ------------------------------------------------------------------------------
$pvStart = Get-Mark
Start-Sleep -Seconds 8
Open-Nav 'Settings'
$pvIn = Wait-Ui -Name 'Sign in to Silo too' -Type 'Button' -OffscreenToo -Seconds 30
if (-not $pvIn) { Pv-Shot '0-no-card'; throw 'no Sign in to Silo too' }
[void](Invoke-Element $pvIn)
$pvAddress = Wait-Ui -Name 'Silo address' -Type 'Edit' -OffscreenToo -Seconds 15
if (-not $pvAddress) { Pv-Shot '0-no-dialog'; throw 'no Silo address box' }
Set-ElementValue $pvAddress $pvOwn
[void](Invoke-Element (Wait-Ui -Name 'Continue' -Type 'Button' -OffscreenToo -Seconds 5))
$pvUser = Wait-Ui -Name 'Silo username' -Type 'Edit' -OffscreenToo -Seconds 20
if (-not $pvUser) { Pv-Shot '0-no-form'; throw 'no Silo username box' }
Set-ElementValue $pvUser $pvCreds.username
Set-ElementValue (Find-Ui -Name 'Silo password' -Type 'Edit' -OffscreenToo) $pvCreds.password
[void](Invoke-Element (Wait-Ui -Name 'Sign in' -Type 'Button' -OffscreenToo -Seconds 5))
$pvProfilePin = Wait-Ui -Name 'Profile PIN' -Type 'Edit' -OffscreenToo -Seconds 20
if ($pvProfilePin) {
    Set-ElementValue $pvProfilePin $pvPin
    Start-Sleep -Milliseconds 400
    # the profile step's Continue (the address step's own Continue is another button, hidden now)
    $pvGo = Wait-Ui -Name 'Continue with this profile' -Type 'Button' -OffscreenToo -Seconds 5
    $pvM1 = Get-Mark
    if ($pvGo) { [void](Invoke-Element $pvGo) }
    # A session kept beside a Jellyfin sign-in asks Silo's own API for little: its catalog once it is kept, then nothing while pages
    # are browsed (3 minutes of pages made no request). So the proof is ended the moment the PIN is taken: the catalog's read, which
    # follows within seconds, is what Silo refuses.
    [void](Wait-Until { Pv-PinChecks $pvStart | Select-Object -First 1 } -Seconds 15 -PollMs 50)
    $pvEnded = [int](Invoke-Server '/__harness/silo-native' 'POST' @{ end_proofs = $true }).done.proofs_ended
}
$pvOut = Wait-Ui -Name 'Sign out of Silo' -Type 'Button' -OffscreenToo -Seconds 30
Pv-Check '0: signed in on the Jellyfin layer, and to Silo too as the PIN profile Kid (its PIN asked for and taken)' ([bool]$pvProfilePin -and [bool]$pvOut -and @(Pv-PinChecks $pvStart).Count -eq 1) `
    "the PIN asked for: $([bool]$pvProfilePin); Sign out of Silo offered: $([bool]$pvOut); PIN checks: $(@(Pv-PinChecks $pvStart).Count)"
if (-not $pvOut) { Pv-Shot '0-not-kept'; throw 'the Silo session was not kept' }

# ---- 1. the proof ended: the prompt opens by itself on a browsing page ---------------------------------------------------------
Start-Sleep -Seconds 4
Say "pin, a video started under it: after the sign-in, refused 403: $(@(Pv-Refused $pvM1).Count); a prompt open on Settings: $(Pv-IsOpen)"
$pvWay = 'the catalog''s read after the sign-in, on Settings'
$pvOpened = Pv-WaitOpen 6
if (-not $pvOpened) { $pvWay = 'the catalog''s read after the sign-in; shown at the next page, Home'; Open-Nav 'Home'; $script:page = 'home'; $pvOpened = Pv-WaitOpen 10 }
if (-not $pvOpened) {
    # a mark made "in Silo's own web app" as the profile: the app hears user_state.changed and reads the title through its session
    $pvWay = 'Home, then a mark made elsewhere (the title read again over Silo''s own API)'
    $pvCid = Pv-Cid $fixture.movie.name
    if ($pvCid) { [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $pvCid; favorite = $true; profile = 'prof-locked' } }) }
    $pvOpened = Pv-WaitOpen 25
}
if (-not $pvOpened) { $pvWay = 'Home, a mark, then R'; Key 0x52; $pvOpened = Pv-WaitOpen 25 }
if (-not $pvOpened) { $pvWay = 'Home, R, then Movies'; Open-Library 'Movies'; $pvOpened = Pv-WaitOpen 25 }
if (-not $pvOpened) { $pvWay = 'Home, R, Movies, then Collections'; Open-Nav 'Collections'; $pvOpened = Pv-WaitOpen 30 }
if (-not $pvOpened) { $pvWay = 'Home, R, Movies, Collections, then R'; Key 0x52; $pvOpened = Pv-WaitOpen 30 }
Say "pin, a video started under it: requests to Silo's own API since the proof ended: $(@(Get-Requests $pvM1 | Where-Object { $_.path -like '/api/v2/*' }).Count), refused 403: $(@(Pv-Refused $pvM1).Count)"
Start-Sleep -Milliseconds 800
Pv-Check '1: the proof ended, the prompt opens by itself on a browsing page, "Enter Kid''s PIN", the keyboard in its box' `
    ($pvOpened -and @(Pv-Titles) -contains "Enter Kid's PIN" -and (Pv-Focus).name -eq 'PIN') "by: $pvWay; proofs ended: $pvEnded; refused requests: $(@(Pv-Refused $pvM1).Count); title: $(@(Pv-Titles) -join ' | '); focus: $(Pv-FocusText)"
Pv-Shot '1-prompt'
if (-not $pvOpened) { throw 'no prompt: nothing to start a video under' }

# ---- 2. another device's Play: the video starts, the prompt closes -------------------------------------------------------------
$pvM2 = Get-Mark
$pvSent = [int](Invoke-Server '/__harness/remote-play' 'POST' @{ id = $fixture.movie.id }).sockets
$pvStarted = Wait-Until { Pv-Plays $pvM2 | Select-Object -First 1 } -Seconds 60 -PollMs 200
Pv-Check '2: the Play reaches the app over its socket and the video starts (the layer''s own start report)' ($pvSent -ge 1 -and [bool]$pvStarted) "sockets that took it: $pvSent; start reports: $(@(Pv-Plays $pvM2).Count)"
# from the start on, 12 s: is a prompt over the video?
$pvOver = 0; $pvLooks = 0
$pvUntil = (Get-Date).AddSeconds(12)
while ((Get-Date) -lt $pvUntil) { $pvLooks++; if (Pv-IsOpen) { $pvOver++ }; Start-Sleep -Milliseconds 400 }
$pvLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
$pvNav = [bool](Find-Ui -Name 'Account, ' -Type 'Button' -Contains)
Pv-Shot '2-video-started'
Pv-Check '2: NO prompt is over the playing video (looked for 12 s from its start; at most the first look, while it closes)' ([bool]$pvStarted -and $pvOver -le 1 -and -not (Pv-IsOpen)) `
    "looks with the prompt open: $pvOver of $pvLooks; open at the end: $(Pv-IsOpen)"
Pv-Check '2: the video plays on the player page (its picture, its progress reports, no stop, no top bar)' ($pvLit -gt 20 -and @(Pv-Progress $pvM2).Count -ge 1 -and @(Pv-Stops $pvM2).Count -eq 0 -and -not $pvNav) `
    "$pvLit% not black; progress reports: $(@(Pv-Progress $pvM2).Count); stops: $(@(Pv-Stops $pvM2).Count); the Account button in view: $pvNav"
$pvNotice = Find-Ui -Name 'needs its PIN' -Contains
Say "pin, a video started under it: the player's own words about the PIN while it plays: '$(if ($pvNotice) { $pvNotice.Current.Name })' (the layer's reports are not refused, so none is expected)"

# ---- 3. the player is left: the prompt again, once ----------------------------------------------------------------------------
if (Pv-IsOpen) {
    # the prompt stayed over the video: Back would go to it, not to the player. Closed here so the run can end
    Key 0x1B; [void](Pv-WaitClosed 5)
}
$pvM3 = Get-Mark
Key 0xA6   # the Back key leaves the player
$pvBack = Pv-WaitOpen 30
Start-Sleep -Milliseconds 800
$pvCount = @(Pv-Titles).Count
Pv-Check '3: the player is left: the prompt opens again by itself, one of it, the keyboard in its box, on a browsing page' `
    ($pvBack -and $pvCount -eq 1 -and (Pv-Focus).name -eq 'PIN') "open: $pvBack; prompts: $pvCount; focus: $(Pv-FocusText); the play's stop reports so far: $(@(Pv-Stops $pvM3).Count)"
Pv-Shot '3-prompt-again'

# ---- 4. the right PIN ----------------------------------------------------------------------------------------------------------
if ($pvBack) {
    $pvM4 = Get-Mark
    Set-ElementValue (Pv-Box) $pvPin; Start-Sleep -Milliseconds 400
    Key 0x0D
    $pvClosed = Pv-WaitClosed
    Start-Sleep -Seconds 6
    Pv-Check '4: the right PIN closes it, nothing opens again, and the keyboard is on a named element of the window' `
        ($pvClosed -and -not (Pv-IsOpen) -and @(Pv-PinChecks $pvM4).Count -eq 1 -and (Pv-FocusText) -ne 'nothing' -and (Pv-FocusText) -notlike 'Window*') "closed: $pvClosed; PIN checks: $(@(Pv-PinChecks $pvM4).Count); focus: $(Pv-FocusText)"
    Pv-Shot '4-after-pin'
}
Say "pin, a video started under it ($pvTheme): $($script:pvPassed) of $($script:pvAll) checks passed"
