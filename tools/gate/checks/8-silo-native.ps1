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

$gnId = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo-native' }
function Gn-First([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        }) | Select-Object -First 1
}
# the first start's lines: the index's titles, and Silo's whole read ("... read whole: <seen> titles, <tied> index titles with
# its facts, <untied> tied to none, ...")
$gnTitlesLine = Gn-First 'Library index: \d+ titles in \d+ libraries'
$gnTitles = if ($gnTitlesLine -match 'Library index: (\d+) titles in') { [int]$Matches[1] } else { -1 }
$gnWholeLine = Gn-First "Library index: Silo's catalog read whole: \d+ titles"
$gnTied = -1; $gnUntied = -1; $gnSeen = -1
if ($gnWholeLine -match "read whole: (\d+) titles, (\d+) index titles with its facts, (\d+) tied to none") { $gnSeen = [int]$Matches[1]; $gnTied = [int]$Matches[2]; $gnUntied = [int]$Matches[3] }
Check "${gnId}: every title of the index is tied to Silo's catalog (its facts on each, none tied to none)" ($gnTitles -gt 0 -and $gnTied -eq $gnTitles -and $gnUntied -eq 0 -and $gnSeen -ge $gnTitles) `
    "index $gnTitles titles; Silo's catalog $gnSeen titles, $gnTied index titles tied, $gnUntied tied to none"
