# The basics gate's Silo profile (Nixie 1.10, class 2, owner silo; native since 1.11): after 2-silo-add.ps1's sign-in at Silo's own
# address (by code or password, Remember me ticked) on the fake server's silo-native profile. What the user has: Home with its rows;
# the server kept at Silo's own address and the native session kept on this PC (DPAPI, never in the clear); then a restart (the
# sign-in method x an app restart, rule 12) opens Home signed in with no page asking, the kept native session in use again, no
# sign-in again, and Home's rows. 1.11 (S10): the sign-in is native, so nothing is kept at Silo's Jellyfin address and the run ends
# with the zero-Jellyfin check (Test-SiloZeroCompat): no request to the layer in the whole run.
#   NIXIE_FAKE_PROFILE=silo-native; run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before tools\gate\checks\2-silo-add.ps1
#       -Then tools\gate\checks\2-silo-add-then.ps1
# Dot-sourced by drive.ps1: every name here starts with gst / Gst (silo111-common.ps1's with s111 / S111-). ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')
$gstId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-add' }
$gstMode = if ($env:GATE_SILO_MODE) { $env:GATE_SILO_MODE } else { 'code' }
function Gst-Lines([string]$Pattern, [double]$Since) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern } | Where-Object {
                $w = [DateTimeOffset]::MinValue
                [DateTimeOffset]::TryParse(($_ -split ' \[(INF|WRN|ERR|DBG)\] ')[0], [ref]$w) -and $w.ToUnixTimeMilliseconds() / 1000.0 -ge $Since
            }
        })
}
function Gst-Wait([string]$Pattern, [double]$Since, [int]$Seconds) {
    $found = Wait-Until { $l = @(Gst-Lines $Pattern $Since); if ($l.Count) { , $l } } -Seconds $Seconds -PollMs 500
    @($found | Where-Object { $_ })   # 1.11 (S10): none found is an empty list (@($null) would count 1)
}
# Silo's home sections as Home names its rows (Continue watching, the libraries' newest)
$gstRowNames = @('Continue Watching', 'Continue watching', 'Recently Added', 'New in', 'New films', 'New shows', 'Next up') # 1.13 (D1): New films, New shows
function Gst-Rows { Wait-Until { foreach ($n in $gstRowNames) { $t = Find-Ui -Name $n -Contains; if ($t) { return $t } } } -Seconds 30 -PollMs 300 }
$gstStart = if ($script:gsaSignedInAt) { $script:gsaSignedInAt - 120 } else { 0 }

# 1. Home, its rows, read natively
Check "${gstId}: Home loads its rows" ([bool](Gst-Rows))
$gstHome = S111-Requests 'native-home*' $gstStart
Check "${gstId}: Home was read natively (GET /home/sections)" ($gstHome.Count -ge 1) "$($gstHome.Count) read(s)"
Shot 'silo-add-home'

# 2. what was kept: the server at Silo's own address, the native session on this PC (DPAPI)
$gstKept = Gst-Wait '\[silo\] the native session is the sign-in' $gstStart 30
Check "${gstId}: the native session is the sign-in, kept on this PC" (@($gstKept | Where-Object { $_ -match 'kept on this PC' }).Count -ge 1) "$(@($gstKept).Count) line(s)"
$gstSettings = Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw -Encoding utf8 | ConvertFrom-Json
$gstServer = @($gstSettings.Servers | Where-Object { $null -ne $_ }) | Select-Object -First 1
$gstUrl = if ($gstServer) { @(foreach ($gstN in 'Url', 'LocalUrl', 'PublicUrl', 'Address') { if ($gstServer.PSObject.Properties[$gstN] -and "$($gstServer.$gstN)") { "$($gstServer.$gstN)" } }) | Select-Object -First 1 } else { '' }
$gstSilo = if ($gstServer -and $gstServer.PSObject.Properties['SiloUrl']) { "$($gstServer.SiloUrl)" } else { '' }
Check "${gstId}: the server is kept at Silo's own address (nothing at its Jellyfin address)" ($gstUrl -match '^http://localhost:\d+/?$' -and $gstUrl -notmatch '127\.0\.0\.1' -and ($gstSilo -eq '' -or $gstSilo -match '^http://localhost:\d+/?$')) `
    ("server {0}; Silo {1}" -f ($gstUrl -replace ':\d+', ':PORT'), ($gstSilo -replace ':\d+', ':PORT'))
$gstSession = S111-KeptSession
Check "${gstId}: the kept native session is DPAPI-protected, no token in the clear in the settings" ($gstSession.Dpapi -and -not $gstSession.Clear) "$($gstSession.Bytes) bytes"

# 3. a restart: Home signed in by itself with the kept session
Start-Sleep -Seconds 3
Step-Close 'restart'
$gstAgain = Get-Epoch
$script:navPane = $null
Start-App 'restart_window_ms'
$gstShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
Check "${gstId} [$gstMode, restart]: Home opens signed in, no page asks" ([bool]$gstShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
if ($gstShell) { $script:navPane = $gstShell; $script:page = 'home' }
$gstUsed = Gst-Wait '\[silo\] the native session is the sign-in' $gstAgain 60
Check "${gstId} [$gstMode, restart]: the kept native session is in use again" ($gstUsed.Count -ge 1)
$gstSignIns = @(Get-Requests $gstAgain | Where-Object { $_.path -match '(?i)^/api/v2/auth/(login|device/start)$' -or $_.route -eq 'authenticate' -or $_.path -match '(?i)/QuickConnect/(Initiate|Connect)' })
Check "${gstId} [$gstMode, restart]: no sign-in again (the kept session; a refresh is fine)" ($gstSignIns.Count -eq 0) "$($gstSignIns.Count) sign-in request(s)"
Check "${gstId} [$gstMode, restart]: Home loads its rows" ([bool](Gst-Rows))
Shot 'silo-add-restart-home'

# 4. 1.11: nothing asked of Silo's Jellyfin layer in the whole run (the sign-in, Home, the restart)
[void](Test-SiloZeroCompat "$gstMode, whole run")
