# The basics gate (Nixie 1.13, the qol stream's #2): Esc and a gamepad's B stop the next episode's countdown. Near the end of S1 E1 (the
# fake server marks the last 40 s as credits) the Next prompt counts down ("Next episode in 10, <S1 E2>") with Keep watching beside it.
# Each way out, in a window and in full screen: Esc, then the gamepad's B (VK 0xC4, which WinUI hands on as Esc with GamepadB as its
# original key). What the user sees: the prompt stays named "Next episode" without "in N", Keep watching goes, the player stays (in
# full screen still), and 14 s on the same episode still plays (no next one started). Then Shift+N, the prompt's own key, plays the
# next episode at once (the way to Play now stays).
#   run-gate.ps1 ... -Checks qol-countdown        (manifest\qol113.psd1)
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\6-qol-countdown.ps1
# Dot-sourced by drive.ps1 after the sign-in (FluentFin's controls, the default). Dev: the keyboard is put on the player by the dev
# build's pointer hook (KM-HomeKeyboard). Every name here starts with qc / Qc-. ASCII only.

$script:g4DefaultId = 'qol-countdown'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

function Qc-Bar([string]$Id) {
    $e = Find-Ui -Id $Id
    if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }
    $e
}
function Qc-Episode { $e = Qc-Bar 'SubtitleText'; if ($e) { $e.Current.Name } else { '' } }
function Qc-Pos { KM-Num 'time-pos' }
function Qc-Pill { $p = Find-Ui -Id 'NextPill'; if ($p -and -not $p.Current.IsOffscreen) { $p } }
function Qc-Full { [bool](Get-WindowState $script:hwnd).FullScreen }
# six seconds before the credits, playing (digit 9: 90 %, then 5 s steps)
function Qc-NearEnd([int]$Before) {
    KM-SetPaused $true
    [void](KM-Press '9'); Start-Sleep -Milliseconds 700
    [void](Wait-Until { if ($null -ne (Qc-Pos)) { $true } } -Seconds 3)
    $want = $qcE1.runtime - 40 - $Before
    for ($i = 0; $i -lt 12 -and (Qc-Pos) -lt $want - 3; $i++) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 300 }
    KM-SetPaused $false
}
# a stop holds for the item it was made on (1.2.0's Keep watching too): a part after one that stopped it starts S1 E1 afresh, by way
# of S1 E2 (another item: its own countdown)
function Qc-Afresh {
    if (-not $script:qcStopped) { return }
    $script:qcStopped = $false
    if ((Qc-Episode) -like "*$($qcE1.name)") {
        [void](KM-Press 'Shift+N')
        [void](Wait-Until { $t = Qc-Episode; if ($t -like "*$($qcE2.name)") { $t } } -Seconds 20 -PollMs 300)
        Start-Sleep -Seconds 2
    }
}
# S1 E1 again, if a case left S1 E2 playing
function Qc-First {
    if ((Qc-Episode) -like "*$($qcE1.name)") { return }
    [void](KM-Press 'Shift+P')
    [void](Wait-Until { $t = Qc-Episode; if ($t -like "*$($qcE1.name)") { $t } } -Seconds 20 -PollMs 300)
    Start-Sleep -Seconds 2
}

# ---- the start: the series not watched yet, its season page, its first episode playing --------------------------------------
$qcSeries = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
$qcEps = @($qcSeries.episodes | Where-Object { $_.season -eq 1 } | Sort-Object index)
$qcE1 = $qcEps[0]; $qcE2 = $qcEps[1]
Say "$(G4-Id): S1 E1 '$($qcE1.name)', S1 E2 '$($qcE2.name)', $([int]$qcE1.runtime) s each"
Step-Season $false
Step-Play
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
$kmKeys['PadB'] = 0xC4
$kmKeys['F'] = 0x46
KM-SetWindowed
KM-HomeKeyboard

foreach ($qcMode in @('window', 'full screen')) {
    foreach ($qcKey in @('Esc', 'PadB')) {
        $qcWord = if ($qcKey -eq 'PadB') { "the gamepad's B" } else { 'Esc' }
        G4-Part "$qcKey-$($qcMode -replace ' ', '')" {
            KM-Ready $true
            Qc-Afresh
            Qc-First
            if ($qcMode -eq 'full screen' -and -not (Qc-Full)) { [void](KM-Press 'F'); [void](Wait-WindowState $script:hwnd $true 6); Start-Sleep -Milliseconds 800 }
            Qc-NearEnd 6
            $pill = Wait-Until { Qc-Pill } -Seconds 20 -PollMs 200
            $was = if ($pill) { $pill.Current.Name } else { '' }
            $keep = Wait-Until { Find-Ui -Id 'CancelNextButton' } -Seconds 5 -PollMs 150
            $fullWas = Qc-Full
            [void](KM-Press $qcKey)
            Start-Sleep -Milliseconds 900
            $now = Qc-Pill
            $name = if ($now) { $now.Current.Name } else { '' }
            $counting = Find-Ui -Id 'CancelNextButton'
            $script:qcStopped = $true
            G4-Check "$qcWord, $qcMode" "$qcWord during the countdown stops it: the prompt says Next episode with no count, and Keep watching goes" `
                ($was -match '^Next episode in \d+' -and [bool]$keep -and $name -match '^Next episode\b' -and $name -notmatch '\bin \d+' -and -not $counting) `
                "before '$was' (Keep watching $([bool]$keep)); after '$name', Keep watching still offered $([bool]$counting)"
            G4-Check "$qcWord, $qcMode" "and nothing else: the player stays$(if ($qcMode -eq 'full screen') { ', in full screen' })" `
                ([bool](Qc-Bar 'PlayPauseButton') -and (Qc-Full) -eq $fullWas) "full screen $fullWas -> $(Qc-Full); $(KM-FocusName)"
            Start-Sleep -Seconds 14
            $still = Qc-Episode
            G4-Check "$qcWord, $qcMode" 'the same episode plays on: no next one started' ($still -like "*$($qcE1.name)") "shown '$still'"
            Shot "qol-countdown-$qcKey-$($qcMode -replace ' ', '')"
            KM-SetWindowed
        }
    }
}

# the way to Play now stays: Shift+N during the countdown plays the next episode at once
G4-Part 'playnow' {
    KM-Ready $true
    Qc-Afresh
    Qc-First
    Qc-NearEnd 6
    $pill = Wait-Until { Qc-Pill } -Seconds 20 -PollMs 200
    $tip = if ($pill) { "$($pill.Current.HelpText)" } else { '' }
    $at = Get-Epoch
    [void](KM-Press 'Shift+N')
    $e2 = Wait-Until { $t = Qc-Episode; if ($t -like "*$($qcE2.name)") { $t } } -Seconds 8 -PollMs 200
    G4-Check 'Shift+N' 'during the countdown the pill says Play now (its tooltip and Narrator''s help text)' ($tip -like 'Play now. *(Shift+N)') "pill help '$tip'"
    G4-Check 'Shift+N' 'during the countdown, Shift+N plays the next episode now' ([bool]$pill -and [bool]$e2) "shown '$(Qc-Episode)' $([int]((Get-Epoch) - $at)) s after"
}

[KeysMatrix]::Close()
