# Nixie 1.10 (silo, B3): Silo's own intro marker in the player, end to end against the fake server's silo-native profile and the real
# backend, off-screen and silent. Run with the -Before script that signs in at Silo's own address (both sessions kept):
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_NO_SEGMENTS='1'
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-110-markers.ps1
# The fake's episodes have Silo's intro at 0:12-0:52 (found by Silo) and its credits (the last 45 s). FAKESERVER_NO_SEGMENTS=1: the
# Jellyfin layer serves no segments, so only the native read can give that intro; the file's own chapters would give one at
# 0:00-1:40 (the fake's "Opening" chapter), which Silo's takes the place of. Checks:
#   1. one native read of the played file's markers, with the profile (route native-markers, 200), soon after the play;
#   2. the UI hands them to the player (its log) and the backend lays them over the item's segments (its log);
#   3. at 0:00 no Skip button: Silo's intro starts at 0:12 (the chapters' would offer it from 0:00);
#   4. at 0:30 (Shift+Right) the Skip intro button shows, named "Skip intro";
#   5. S skips to Silo's end, 0:52 (the chapters' would land at 1:40), and the button goes.
# Shots (<Out>\shots): 110-markers-pill, 110-markers-after. Durations and counts only. Dot-sourced by drive.ps1 after the play step
# (FluentFin's controls; paused at the start, the bars up). Every name here starts with SM / Sm. ASCII only.

. (Join-Path $PSScriptRoot 'skip-common.ps1')

function Sm-Lines([string]$File, [string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter $File -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}
function Sm-Position {
    $bar = Find-Ui -Id 'SeekBar' -OffscreenToo
    if (-not $bar) { return $null }
    try { [double]$bar.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value } catch { $null }
}
function Sm-Pill { $p = Find-Ui -Id 'SkipSegmentButton'; if ($p) { $p.Current.Name } else { '' } }

$smSince = if ($script:signedInAt) { $script:signedInAt } else { 0 }

# 1. the native read, with the profile
$smRead = Wait-Until { @(Get-Requests $smSince | Where-Object { $_.route -eq 'native-markers' }) | Select-Object -First 1 } -Seconds 20 -PollMs 250
$smReads = @(Get-Requests $smSince | Where-Object { $_.route -eq 'native-markers' })
Check "markers: Silo's markers of the played file read natively, with the profile (200)" ([bool]$smRead -and @($smReads | Where-Object { $_.status -eq 200 }).Count -ge 1) "$($smReads.Count) read(s), statuses: $(@($smReads | ForEach-Object { $_.status }) -join ',')"
Check 'markers: one read per file (no repeat while it plays)' ($smReads.Count -eq 1) "$($smReads.Count)"
Check "markers: run with the layer's own segments off (FAKESERVER_NO_SEGMENTS=1), so only the native read gives Silo's intro" ($env:FAKESERVER_NO_SEGMENTS -eq '1') "FAKESERVER_NO_SEGMENTS=$env:FAKESERVER_NO_SEGMENTS"

# 2. handed over, laid over
$smHanded = Wait-Until { $l = Sm-Lines 'log*.txt' "\[silo\] Silo's markers handed to the player"; if ($l) { $l } } -Seconds 20 -PollMs 300
Check "markers: the UI handed Silo's markers to the player" ([bool]$smHanded) ($smHanded | Select-Object -First 1)
$smLaid = Wait-Until { $l = Sm-Lines 'mpv-backend.log' "Silo's markers laid over the item's segments"; if ($l) { $l } } -Seconds 20 -PollMs 300
Check "markers: the backend laid them over the item's segments" ([bool]$smLaid) ($smLaid | Select-Object -First 1)
foreach ($l in @(Sm-Lines 'log*.txt' '\[silo\] markers of file')) { Say "TIMING $l" }

# 3. at 0:00: no Skip button (Silo's intro starts at 0:12)
[void](SK-Press 'Home'); Start-Sleep -Milliseconds 2500
$smAtStart = Sm-Pill
Check "markers: at 0:00 no Skip button (Silo's intro starts at 0:12, the chapters' would show)" ($smAtStart -eq '') "pill: '$smAtStart', position $(Sm-Position)"

# 4. at 0:30: Skip intro
[void](SK-Press 'Shift+Right')
$smPill = Wait-Until { if ((Sm-Pill) -eq 'Skip intro') { $true } } -Seconds 8 -PollMs 200
$smAt = Sm-Position
Check "markers: inside Silo's intro the Skip intro button shows" ([bool]$smPill) "pill: '$(Sm-Pill)', position $smAt"
if ($smPill) { Start-Sleep -Milliseconds 600; Shot '110-markers-pill' }

# 5. S: to Silo's end, 0:52
[void](SK-Press 'S')
$smLanded = Wait-Until { $p = Sm-Position; if ($null -ne $p -and $p -ge 50 -and -not (Find-Ui -Id 'SkipSegmentButton')) { $p } } -Seconds 8 -PollMs 200
$smEnd = Sm-Position
Check "markers: S skips to Silo's end (0:52), not the chapters' (1:40)" ($null -ne $smEnd -and $smEnd -ge 50 -and $smEnd -le 57) "landed at $smEnd"
Check 'markers: the button goes once skipped' (-not (Find-Ui -Id 'SkipSegmentButton'))
Shot '110-markers-after'
Check 'markers: no busy answer (429, 503) on either side' (@(Get-Requests $smSince | Where-Object { $_.status -in 429, 503 }).Count -eq 0)
