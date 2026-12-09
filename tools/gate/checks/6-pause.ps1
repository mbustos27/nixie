# Nixie 1.12.4 hotfix (a user on 1.12.3: "clicking to pause and unpause is unresponsive"; their log had three pairs of
# toggle_pause back to back, 56 to 344 ms apart, no full screen, no absolute pause or play), the basics gate: one gesture is
# exactly one play or pause.
#   run-gate.ps1 ... -Checks player-pause-once -Themes Classic,Editorial      (manifest\pause1124.psd1)
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then tools\gate\checks\6-pause.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls). Names start with pz / PZ-.
#
# Every case is one gesture, counted where it lands: the play and pause commands the backend took (its log's "<- toggle_pause",
# "<- pause", "<- unpause"), mpv's own pause (its IPC pipe), what the screen says (Play/Pause's Narrator name, read until it
# follows) and the app's "[player] pause asked by ..." lines. The gestures: Space, Enter and a gamepad's A with the keyboard on
# Play/Pause (Tab put it there), each tapped and held (auto-repeats), Space and A with the keyboard on the player, a click on
# Play/Pause and on the video (the dev build's pointer hook: posted clicks never reach WinUI off-screen), a double click on
# Play/Pause and one where Play/Pause comes under its second press (the bars hidden: the user's pairs; 1.12.3 played and paused
# again), and two presses in a row further apart than a double click (two plays or pauses: none lost, none merged).
# PZ_PARTS (comma-separated) picks parts: keys, pad, clicks, doubles, repeats; all by default.

$script:g4DefaultId = 'player-pause-once'
. (Join-Path $PSScriptRoot 'g4-common.ps1')
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-ConnectPipe

if (-not ('PzKeys' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class PzKeys {
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
  // a key down (repeat: the key was already down, bit 30) or up, posted to the window that has the keyboard
  public static void Down(IntPtr t, int vk, bool repeat) { uint s = MapVirtualKey((uint)vk, 0); PostMessage(t, 0x0100, (IntPtr)vk, (IntPtr)(long)(1u | (s << 16) | (repeat ? (1u << 30) : 0u))); }
  public static void Up(IntPtr t, int vk) { uint s = MapVirtualKey((uint)vk, 0); PostMessage(t, 0x0101, (IntPtr)vk, (IntPtr)(long)(1u | (s << 16) | (1u << 30) | (1u << 31))); }
  [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
}
"@
}
# two clicks this far apart are two clicks to Windows, whatever its double-click time is set to
$pzApartMs = [int][PzKeys]::GetDoubleClickTime() + 200

$pzTheme = Get-GateTheme
$pzBackendLog = Join-Path $DataDir 'Logs\mpv-backend.log'
$pzVk = @{ Space = 0x20; Enter = 0x0D; A = 0xC3; Tab = 0x09; K = 0x4B }
$pzRows = New-Object System.Collections.ArrayList

function PZ-Wanted([string]$Part) { -not $env:PZ_PARTS -or (@($env:PZ_PARTS -split ',' | ForEach-Object { $_.Trim() }) -contains $Part) }

# the play and pause commands the backend has taken so far (its log: "bridge: <- toggle_pause (id 87)")
function PZ-Sent {
    $lines = @(Select-String -LiteralPath $pzBackendLog -Pattern '<- (toggle_pause|pause|unpause) \(id' -ErrorAction SilentlyContinue)
    [pscustomobject]@{ All = $lines.Count; Toggle = @($lines | Where-Object { $_.Line -match '<- toggle_pause' }).Count }
}
# what the screen says: Play/Pause's name ("Pause" while it plays, "Play" while paused); $null when the bars are not there
function PZ-Shown { $b = Find-Ui -Id 'PlayPauseButton' -OffscreenToo; if ($b) { try { $b.Current.Name } catch { $null } } else { $null } }
function PZ-Says([bool]$Paused) { if ($Paused) { 'Play' } else { 'Pause' } }
# the app's play and pause lines (the hotfix's own log line), counted
function PZ-LogLines([double]$Since) { @(G4-Log $Since '\[player\] (pause|play) asked by ') }

# the window that has the keyboard, as a real key goes
function PZ-Target { $t = [KeysMatrix]::FocusWindow($script:hwnd); if ($t -ne [IntPtr]::Zero -and [KeysMatrix]::ProcessOf($t) -eq [uint32]$script:ui.Id) { $t } else { $null } }
# a key pressed and held $HoldMs (auto-repeats every 33 ms after the first 500 ms, as Windows repeats a held key), then let go
function PZ-Press([string]$Key, [int]$HoldMs = 30) {
    $t = PZ-Target
    if (-not $t) { return $false }
    $vk = $pzVk[$Key]
    [PzKeys]::Down($t, $vk, $false)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nextRepeat = 500
    while ($watch.ElapsedMilliseconds -lt $HoldMs) {
        Start-Sleep -Milliseconds 10
        if ($watch.ElapsedMilliseconds -ge $nextRepeat -and $watch.ElapsedMilliseconds -lt $HoldMs) { [PzKeys]::Down($t, $vk, $true); $nextRepeat += 33 }
    }
    [PzKeys]::Up($t, $vk)
    $true
}

# the keyboard on Play/Pause, as Tab puts it there (from the player, along the bars), the bars up
function PZ-KeyboardOnButton {
    # twice: the bars can hide during the first walk (a held key's case before it ended with them going)
    foreach ($try in 1..2) {
        KM-ShowBars
        if ((KM-FocusName) -eq 'PlayPauseButton') { return $true }
        KM-HomeKeyboard
        for ($i = 0; $i -lt 24 -and (KM-FocusName) -ne 'PlayPauseButton'; $i++) { [void](PZ-Press 'Tab'); Start-Sleep -Milliseconds 150 }
        if ((KM-FocusName) -eq 'PlayPauseButton') { return $true }
    }
    $false
}
# a double click (the dev build's hook: two clicks 90 ms apart, each hit-tested where it lands) at $At
function PZ-Double([int[]]$At) { [void][KeysMatrix]::Pointer($script:hwnd, 2, $At[0], $At[1], 0); Start-Sleep -Milliseconds 300; $true }
# Play/Pause's centre while the bars are up, then the bars hidden (playing, nothing moving): the spot it comes back at
function PZ-WhereButtonComes {
    KM-SetPaused $false
    KM-ShowBars
    $b = Find-Ui -Id 'PlayPauseButton'
    if (-not $b) { return $null }
    $script:pzButtonAt = KM-Centre $b
    if (-not (KM-WaitBarsHidden)) { return $null }
    $true
}
# the keyboard on the player itself (a click on an empty spot of the bar: no control, no play or pause)
function PZ-KeyboardOnPlayer { KM-HomeKeyboard; Start-Sleep -Milliseconds 300; (KM-FocusName) -notin @('PlayPauseButton') }

# one gesture: what it sent, what mpv did, what the screen says and how soon. $Want: the plays and pauses it must make (1; 2 for
# two presses in a row). $Ready: puts the keyboard or the bars where the case needs them; false = the case can't run (a failed row)
function PZ-Case([string]$Case, [scriptblock]$Ready, [scriptblock]$Do, [int]$Want = 1) {
    $how = & $Ready
    if (-not $how) { G4-Check $Case 'set up' $false "the keyboard on $(KM-FocusName), bars $(KM-Bars)"; return }
    Start-Sleep -Milliseconds 400
    $c0 = PZ-Sent; $p0 = KM-Bool 'pause'; $since = Get-Epoch
    $watch = [Diagnostics.Stopwatch]::StartNew()
    [void](& $Do)
    $doneMs = $watch.ElapsedMilliseconds
    # how soon the screen says the state the gesture asked for (two presses: the state after both), polled
    $first = PZ-Says $(if ($Want % 2) { -not $p0 } else { $p0 })
    $shownMs = $null
    while ($watch.ElapsedMilliseconds -lt $doneMs + 1500) { if ((PZ-Shown) -eq $first) { $shownMs = $watch.ElapsedMilliseconds - $doneMs; break }; Start-Sleep -Milliseconds 15 }
    Start-Sleep -Milliseconds 1400
    $c1 = PZ-Sent; $p1 = KM-Bool 'pause'; $shown = PZ-Shown
    $sent = $c1.All - $c0.All
    $wantPaused = if ($Want % 2) { -not $p0 } else { $p0 }
    $lines = PZ-LogLines $since
    $ok = $sent -eq $Want -and $p1 -eq $wantPaused -and $shown -eq (PZ-Says $p1) -and $lines.Count -eq $Want
    $detail = "sent $sent play/pause ($($c1.Toggle - $c0.Toggle) toggle_pause), want $Want; mpv paused $p0 -> $p1; the screen says $shown$(if ($null -ne $shownMs) { " ($first $shownMs ms after the gesture)" } else { " ($first never shown within 1.5 s)" }); log lines $($lines.Count)$(if ($lines.Count) { ': ' + (($lines | ForEach-Object { ($_ -split '\] ', 2)[-1] }) -join ' | ') })"
    [void]$pzRows.Add([ordered]@{ theme = $pzTheme; case = $Case; sent = $sent; want = $Want; paused = "$p0 -> $p1"; shown = $shown; shownMs = $shownMs; logLines = $lines.Count; ok = $ok })
    G4-Check $Case "$(if ($Want -eq 1) { 'one play or pause, the screen with it' } else { "$Want plays or pauses, none lost or merged, the screen with them" })" $ok $detail
}

KM-SetWindowed
KM-SetPaused $false

G4-Part 'keys' {
    foreach ($hold in @(30, 150, 350)) {
        PZ-Case "Space on Play/Pause, held $hold ms" { PZ-KeyboardOnButton } { PZ-Press 'Space' $hold }
    }
    PZ-Case 'Space on Play/Pause, held 1.2 s (auto-repeats)' { PZ-KeyboardOnButton } { PZ-Press 'Space' 1200 }
    PZ-Case 'Enter on Play/Pause' { PZ-KeyboardOnButton } { PZ-Press 'Enter' 40 }
    PZ-Case 'Enter on Play/Pause, held 1.2 s (auto-repeats)' { PZ-KeyboardOnButton } { PZ-Press 'Enter' 1200 }
    PZ-Case 'Space on the player' { PZ-KeyboardOnPlayer } { PZ-Press 'Space' 60 }
    PZ-Case 'Space on the player, held 1.2 s (auto-repeats)' { PZ-KeyboardOnPlayer } { PZ-Press 'Space' 1200 }
}

G4-Part 'pad' {
    PZ-Case "a gamepad's A on Play/Pause" { PZ-KeyboardOnButton } { PZ-Press 'A' 90 }
    PZ-Case "a gamepad's A on Play/Pause, held 1.2 s" { PZ-KeyboardOnButton } { PZ-Press 'A' 1200 }
    PZ-Case "a gamepad's A on the player" { PZ-KeyboardOnPlayer } { PZ-Press 'A' 90 }
}

G4-Part 'clicks' {
    PZ-Case 'a click on Play/Pause' { KM-ShowBars; $true } { KM-Click 'PlayPauseButton' }
    # the keyboard left on Play/Pause by Tab, then the mouse clicks it
    PZ-Case 'a click on Play/Pause with the keyboard on it' { PZ-KeyboardOnButton } { KM-Click 'PlayPauseButton' }
    PZ-Case 'a click on the video' { KM-ShowBars; $true } { KM-Click -At (KM-VideoPoint) }
}

G4-Part 'doubles' {
    # a double click is one gesture: Play/Pause under both presses, or under the second only (the bars hidden, the first press the
    # video's: it played or paused and brought the bars). 1.12.3: two toggle_pause back to back, the user's pairs
    PZ-Case 'a double click on Play/Pause' { KM-ShowBars; $script:pzAt = KM-Centre (Find-Ui -Id 'PlayPauseButton'); [bool]$script:pzAt } { PZ-Double $script:pzAt }
    PZ-Case 'a double click whose second press lands on Play/Pause (the bars hidden)' { PZ-WhereButtonComes } { PZ-Double $script:pzButtonAt }
    PZ-Case 'a double click on Play/Pause, paused' { KM-SetPaused $true; KM-ShowBars; $script:pzAt = KM-Centre (Find-Ui -Id 'PlayPauseButton'); [bool]$script:pzAt } { PZ-Double $script:pzAt }
}

G4-Part 'repeats' {
    KM-SetWindowed   # a double click the video took (a build without the hook's second hit test) went full screen
    # two presses are two: pause and play again, each on the screen ($pzApartMs: further apart than a double click)
    PZ-Case "two clicks on Play/Pause, $pzApartMs ms apart" { KM-ShowBars; $true } { $w = [Diagnostics.Stopwatch]::StartNew(); KM-Click 'PlayPauseButton'; while ($w.ElapsedMilliseconds -lt $pzApartMs) { Start-Sleep -Milliseconds 10 }; KM-Click 'PlayPauseButton' } -Want 2
    PZ-Case 'Space twice on Play/Pause, 400 ms apart' { PZ-KeyboardOnButton } { PZ-Press 'Space' 60; Start-Sleep -Milliseconds 340; PZ-Press 'Space' 60 } -Want 2
    PZ-Case 'a click on Play/Pause, then Space on it' { PZ-KeyboardOnButton } { KM-Click 'PlayPauseButton'; PZ-Press 'Space' 60 } -Want 2
    # 1.12.4's review: a click on Play/Pause, K, and a click on the same spot again within the double-click time: three gestures
    # (the key in between makes the second click one of its own)
    PZ-Case 'a click on Play/Pause, K, a click again within the double-click time' { KM-ShowBars; $script:pzAt = KM-Centre (Find-Ui -Id 'PlayPauseButton'); [bool]$script:pzAt } {
        [void][KeysMatrix]::Pointer($script:hwnd, 1, $script:pzAt[0], $script:pzAt[1], 0); Start-Sleep -Milliseconds 110
        [void](PZ-Press 'K' 30); Start-Sleep -Milliseconds 60
        [void][KeysMatrix]::Pointer($script:hwnd, 1, $script:pzAt[0], $script:pzAt[1], 0); $true } -Want 3
    # a click on the video, then one on Play/Pause soon after: apart on the screen, two gestures
    PZ-Case 'a click on the video, then one on Play/Pause 300 ms later' { KM-ShowBars; $true } { $p = KM-VideoPoint; [void][KeysMatrix]::Pointer($script:hwnd, 1, $p[0], $p[1], 0); Start-Sleep -Milliseconds 300; [void](KM-Click 'PlayPauseButton') } -Want 2
}

$pzRows | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 (Join-Path $Out "pause-$($pzTheme.ToLowerInvariant()).json")
if (KM-Bool 'pause') { KM-SetPaused $false }
