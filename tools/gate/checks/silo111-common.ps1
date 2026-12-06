# Nixie 1.11 (S8, "Silo, fully native"): what the Silo-native gate jobs (manifest\silo111.psd1) share. They run against the fake
# server's silo-native profile only (NIXIE_FAKE_PROFILE=silo-native: the listener reached as http://localhost:PORT is Silo's own
# address and its /api/v2; reached as 127.0.0.1, Silo's Jellyfin layer), never a real server nor the local Silo QA server.
# Dot-sourced by a check (itself dot-sourced by drive.ps1, so its names are drive.ps1's scope): every name here starts with s111 or
# S111-, and Test-SiloZeroCompat. Dot-sourcing it twice is harmless. ASCII only.
#
# - Test-SiloZeroCompat [-Case <name>] [-SignedInAt <epoch>]: the run's zero-Jellyfin check, a failed Check when Nixie sent ANY
#   request to the Jellyfin layer during the run, made a handoff call (compat/connect-info, approve-handoff: native calls whose only
#   use is the layer; S1's cc4e3eb2 makes neither on a native session), or asked Silo's own address a Jellyfin path after it signed
#   in (a probe before is how an address is told
#   apart). The fake counts each when it arrives (GET /__harness/silo-compat[?since=]; the request log's "compat"). Every silo111 job
#   ends with it. The sign-in time is the native sign-in's 200 (S111-SignedInAt), never when the window first showed Home.
# - S111-SignedInAt <since>: when the app's native sign-in succeeded: the first 200 on /api/v2/auth/login, or the device poll that
#   handed over the tokens, at or after <since> (the request log's report.signin), the harness's own (PowerShell's) left out; 0 if none.
# - S111-KeptSession [<LocalSettings.json>]: the kept native session as 1.10 checked it (then-110-native.ps1, 2-silo-add-then.ps1):
#   @{ Dpapi = a user's Silo blob is a DPAPI blob (01 00 00 00 D0 8C 9D DF); Bytes; Clear = a token in the clear anywhere in the file
#   (access_token, refresh_token, AccessToken, RefreshToken: SiloKept's PascalCase names too) }.
# - S111-Check <case> <what> <ok> <detail>: "<id> [<case>]: <what>", through drive.ps1's Check.
# - S111-Native: the fake's native state (GET /__harness/silo-native: login sessions, plays, sockets, bursts, events; never a token).
# - S111-Modes @{...}: sets the silo modes now (POST /__harness/silo; names in fakeserver\server.py SILO_DEFAULTS).
# - S111-Requests <route-like> [<since>], S111-Wait <route-like> <since> [<seconds>]: the fake's logged requests by route name
#   (native-catalog, native-browse, native-search, native-item, native-playback-start ...: silonative*.py set them).
# - S111-Reports <kind> [<since>]: the fake's playback reports (NativeStart, NativeProgress, NativeReplan, NativeStop, NativeEnded).

$s111Id = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo111' }

function S111-Check([string]$Case, [string]$What, [bool]$Ok, [string]$Detail = '') {
    Check ('{0} [{1}]: {2}' -f $s111Id, $Case, $What) $Ok $Detail
}

function S111-Native { Invoke-Server '/__harness/silo-native' }

function S111-Modes([hashtable]$Modes) { Invoke-Server '/__harness/silo' 'POST' $Modes }

# $Since: an epoch, or (1.12.2) a mark (Get-Mark: the requests that arrived after it, whatever the PC's clock did); a count takes a mark
function S111-Requests([string]$Route, $Since = 0) { @(Get-Requests $Since | Where-Object { $_.route -like $Route }) }

function S111-Wait([string]$Route, $Since, [int]$Seconds = 20) {
    Wait-Until { S111-Requests $Route $Since | Select-Object -First 1 } -Seconds $Seconds -PollMs 250
}

function S111-Reports([string]$Kind, [double]$Since = 0) {
    @((Invoke-Server '/__harness/summary').reports | Where-Object { $_.kind -eq $Kind -and $_.t -ge $Since })
}

# the words of every text in the window (Narrator's names), for "says why in words" and "never says Jellyfin"
function S111-Texts {
    @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | ForEach-Object { try { $_.Cached.Name } catch { } } | Where-Object { $_ })
}

function S111-SignedInAt([double]$Since) {
    $hit = @(Get-Requests $Since | Where-Object {
            $_.status -eq 200 -and $_.report -and $_.report.signin -in @('login', 'device') -and "$($_.ua)" -notmatch 'WindowsPowerShell'
        }) | Sort-Object { [double]$_.t } | Select-Object -First 1
    if ($hit) { [double]$hit.t } else { 0 }
}

function S111-KeptSession([string]$Path = '') {
    if (-not $Path) { $Path = Join-Path $DataDir 'LocalSettings.json' }
    $raw = if (Test-Path -LiteralPath $Path) { Get-Content -LiteralPath $Path -Raw -Encoding utf8 } else { '' }
    $blob = [byte[]]@()
    if ($raw) {
        $settings = $raw | ConvertFrom-Json
        $user = @(@($settings.Servers | Where-Object { $null -ne $_ }) | ForEach-Object { @($_.Users) } | Where-Object { $_ -and $_.Silo }) | Select-Object -First 1
        if ($user) { try { $blob = [Convert]::FromBase64String([string]$user.Silo) } catch { $blob = [byte[]]@() } }
    }
    # a DPAPI blob begins 01 00 00 00 D0 8C 9D DF (its version and provider); the session's JSON in the clear would begin with '{'
    $dpapi = $blob.Length -gt 8 -and $blob[0] -eq 1 -and $blob[4] -eq 0xD0 -and $blob[5] -eq 0x8C -and $blob[6] -eq 0x9D -and $blob[7] -eq 0xDF
    @{ Dpapi = $dpapi; Bytes = $blob.Length; Clear = [bool]($raw -match 'access_token|refresh_token|AccessToken|RefreshToken|"Bearer ') }
}

function Test-SiloZeroCompat([string]$Case = 'whole run', [double]$SignedInAt = 0) {
    if (-not $SignedInAt) { $SignedInAt = if ($script:s1aSignedInAt) { $script:s1aSignedInAt } elseif ($script:signedInAt) { $script:signedInAt } else { 0 } }
    $sum = Invoke-Server ('/__harness/silo-compat?since={0}' -f $SignedInAt.ToString('0.000', [Globalization.CultureInfo]::InvariantCulture))
    $late = [int]$sum.since.probe
    $first = @($sum.first | Select-Object -First 4 | ForEach-Object { "$($_.kind) $($_.method) $($_.path) ($($_.status))" })
    S111-Check $Case 'no Jellyfin-layer request on a native Silo server (the fake''s zero counter)' ([int]$sum.layer -eq 0 -and [int]$sum.handoff -eq 0 -and $late -eq 0) `
        ("layer {0}, handoff calls {1}, Jellyfin paths asked of Silo's own address after the sign-in {2} (before it: {3}){4}" -f [int]$sum.layer,
        [int]$sum.handoff, $late, ([int]$sum.probe - $late), $(if ($first) { '; first: ' + ($first -join '; ') } else { '' }))
    $sum
}
