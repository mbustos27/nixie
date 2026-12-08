# The basics gate's Silo profile (Nixie 1.10, class 8, owner silo): Silo's native catalog in the library index on a small
# library, against the fake server's silo-native profile (never a real server). offscreen\then-110-native.ps1 as it is (its
# checks: the native session kept on this PC, DPAPI; the index's whole read, then Silo's whole native read behind it, one page
# per 200 titles; box sets within the day's lookups; no busy answer (429, 503) on either side; a relaunch signs in with the kept
# sessions and reads no whole native catalog again (at most once a day); the Silo card in Settings), with SN_SCROLL=0 (the
# Collections scroll at scale is s190's), and then what it doesn't check: every title of the index is tied to Silo's catalog
# (B1: by provider ids; a title tied to none gets no keywords, critics or box set).
#   NIXIE_FAKE_PROFILE=silo-native SN_SCROLL=0; run-offscreen.ps1 ... -Script wait:1 -NoA11y
#       -Before offscreen\before-110-silo-native.ps1 -Then tools\gate\checks\8-silo-native.ps1
# Dot-sourced by drive.ps1: every name here starts with gn / Gn (then-110-native.ps1's with sn / Sn). ASCII only.
. (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-110-native.ps1')
. (Join-Path $PSScriptRoot 'silo111-common.ps1')   # 1.11 (S10): Test-SiloZeroCompat

$gnId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-native' }
function Gn-First([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        }) | Select-Object -First 1
}
# the first start's lines: the index's titles, and Silo's whole read ("... read whole: <seen> titles, <tied> index titles with
# its facts, <untied> tied to none, ...")
$gnTitlesLine = Gn-First 'Library index: \d+ titles in \d+ libraries'
$gnTitles = if ($gnTitlesLine -match 'Library index: (\d+) titles in') { [int]$Matches[1] } else { -1 }
$gnWholeLine = Gn-First "Library index: Silo's catalog read whole: \d+ titles"
$gnTied = -1; $gnUntied = -1; $gnSeen = -1
if ($gnWholeLine -match "read whole: (\d+) titles, (\d+) index titles with its facts, (\d+) tied to none") { $gnSeen = [int]$Matches[1]; $gnTied = [int]$Matches[2]; $gnUntied = [int]$Matches[3] }
if (Gn-First '\[silo\] the native session is the sign-in') {
    # 1.11 (S10, S3's design): on a native sign-in the index IS Silo's catalog (no tie step): it holds every film and show Silo lists,
    # counted here from Silo's own API as the fake account (the harness's session, signed out at once)
    $gnOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $gnCreds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $gnLogin = Invoke-RestMethod -Method Post -Uri "$gnOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $gnCreds.username; password = $gnCreds.password } | ConvertTo-Json)
    $gnH = @{ Authorization = "Bearer $($gnLogin.access_token)"; 'X-Profile-Id' = 'prof-main' }
    try {
        $gnSilo = 0
        foreach ($gnType in 'movie', 'series') { $gnSilo += [int](Invoke-RestMethod -Uri "$gnOwn/api/v2/catalog?type=$gnType&limit=1" -Headers $gnH -TimeoutSec 20).total }
    }
    finally { [void](Invoke-RestMethod -Method Post -Uri "$gnOwn/api/v2/auth/logout" -Headers @{ Authorization = $gnH.Authorization } -TimeoutSec 10); $gnLogin = $null; $gnH = $null; $gnCreds = $null }
    Check "${gnId}: the index holds every film and show of Silo's own catalog (native: the index is the catalog)" ($gnTitles -gt 0 -and $gnTitles -eq $gnSilo) "index $gnTitles titles; Silo lists $gnSilo"
}
else {
    Check "${gnId}: every title of the index is tied to Silo's catalog (its facts on each, none tied to none)" ($gnTitles -gt 0 -and $gnTied -eq $gnTitles -and $gnUntied -eq 0 -and $gnSeen -ge $gnTitles) `
        "index $gnTitles titles; Silo's catalog $gnSeen titles, $gnTied index titles tied, $gnUntied tied to none"
}
# 1.11 (S10): the sign-in is native (before-110-silo-native.ps1): nothing asked of Silo's Jellyfin layer in the whole run, the
# relaunch included (silo111-common.ps1, dot-sourced by the -Before script)
[void](Test-SiloZeroCompat 'whole run')
