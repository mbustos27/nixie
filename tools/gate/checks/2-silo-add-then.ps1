# The basics gate's Silo profile (Nixie 1.10, class 2, owner silo): after 2-silo-add.ps1's sign-in at Silo's own address (by code
# or password, Remember me ticked) on the fake server's silo profile. What the user has: Home with its rows; the server kept with
# Silo's own address beside its Jellyfin layer and the native session kept on this PC as the Jellyfin token is (DPAPI, never
# in the clear); then a restart (the sign-in method x an app restart, rule 12) opens Home signed in with no page asking, the kept
# native session in use again, no native sign-in again (no login, no device code), and Home's rows.
#   NIXIE_FAKE_PROFILE=silo; run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before tools\gate\checks\2-silo-add.ps1
#       -Then tools\gate\checks\2-silo-add-then.ps1
# Dot-sourced by drive.ps1: every name here starts with gst / Gst. ASCII only.
$gstId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-add' }
$gstMode = if ($env:GATE_SILO_MODE) { $env:GATE_SILO_MODE } else { 'code' }
function Gst-Lines([string]$Pattern, [double]$Since) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern } | Where-Object {
                $w = [DateTimeOffset]::MinValue
                [DateTimeOffset]::TryParse(($_ -split ' \[(INF|WRN|ERR|DBG)\] ')[0], [ref]$w) -and $w.ToUnixTimeMilliseconds() / 1000.0 -ge $Since
            }
        })
}
function Gst-Wait([string]$Pattern, [double]$Since, [int]$Seconds) {
    $found = Wait-Until { $l = @(Gst-Lines $Pattern $Since); if ($l.Count) { , $l } } -Seconds $Seconds -PollMs 500
    @($found)
}
function Gst-Rows { Wait-Until { Find-Ui -Name 'New in' -Contains } -Seconds 30 -PollMs 300 }
$gstStart = if ($script:gsaSignedInAt) { $script:gsaSignedInAt - 120 } else { 0 }

# 1. Home, its rows
Check "${gstId}: Home loads its rows (New in ...)" ([bool](Gst-Rows))
Shot 'silo-add-home'

# 2. what was kept: the server at its layer with Silo's own address beside it, the native session on this PC (DPAPI)
$gstKept = Gst-Wait '\[silo\] the native session is kept beside the Jellyfin sign-in' $gstStart 30
Check "${gstId}: the native session is kept on this PC, with the saved sign-in" (@($gstKept | Where-Object { $_ -match 'on this PC' }).Count -ge 1) "$(@($gstKept).Count) line(s)"
$gstSettings = Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw -Encoding utf8 | ConvertFrom-Json
$gstServer = @($gstSettings.Servers | Where-Object { $null -ne $_ }) | Select-Object -First 1
$gstUrl = if ($gstServer) { @(foreach ($gstN in 'Url', 'LocalUrl', 'PublicUrl', 'Address') { if ($gstServer.PSObject.Properties[$gstN] -and "$($gstServer.$gstN)") { "$($gstServer.$gstN)" } }) | Select-Object -First 1 } else { '' }
$gstSilo = if ($gstServer -and $gstServer.PSObject.Properties['SiloUrl']) { "$($gstServer.SiloUrl)" } else { '' }
Check "${gstId}: the server is kept at its Jellyfin address, with Silo's own address beside it" ($gstUrl -match '127\.0\.0\.1' -and $gstSilo -match '^http://localhost:\d+/?$') ("server {0}; Silo {1}" -f ($gstUrl -replace ':\d+', ':PORT'), ($gstSilo -replace ':\d+', ':PORT'))
$gstUser = @(@($gstServer.Users) | Where-Object { $_ -and $_.Silo }) | Select-Object -First 1
$gstBlob = if ($gstUser) { [Convert]::FromBase64String([string]$gstUser.Silo) } else { [byte[]]@() }
$gstDpapi = $gstBlob.Length -gt 8 -and $gstBlob[0] -eq 1 -and $gstBlob[4] -eq 0xD0 -and $gstBlob[5] -eq 0x8C -and $gstBlob[6] -eq 0x9D -and $gstBlob[7] -eq 0xDF
Check "${gstId}: the kept native session is DPAPI-protected, no token in the clear in the settings" ($gstDpapi -and -not ((Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw) -match 'access_token|refresh_token')) "$($gstBlob.Length) bytes"

# 3. a restart: Home signed in by itself with the kept sessions
Start-Sleep -Seconds 3
Step-Close 'restart'
$gstAgain = Get-Epoch
$script:navPane = $null
Start-App 'restart_window_ms'
$gstShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
Check "${gstId} [$gstMode, restart]: Home opens signed in, no page asks" ([bool]$gstShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
if ($gstShell) { $script:navPane = $gstShell; $script:page = 'home' }
$gstUsed = Gst-Wait '\[silo\] the kept native session of this server and user is in use again' $gstAgain 60
Check "${gstId} [$gstMode, restart]: the kept native session is in use again" ($gstUsed.Count -ge 1)
$gstNative = @(Get-Requests $gstAgain | Where-Object { $_.route -eq 'native' -and $_.path -match '(?i)auth/(login|device)' })
$gstLayer = @(Get-Requests $gstAgain | Where-Object { $_.route -eq 'authenticate' -or $_.path -match '(?i)/QuickConnect/(Initiate|Connect)' })
Check "${gstId} [$gstMode, restart]: no sign-in again on either side (no native login or device code, no Jellyfin sign-in)" ($gstNative.Count -eq 0 -and $gstLayer.Count -eq 0) "native $($gstNative.Count), layer $($gstLayer.Count)"
Check "${gstId} [$gstMode, restart]: Home loads its rows" ([bool](Gst-Rows))
Shot 'silo-add-restart-home'
