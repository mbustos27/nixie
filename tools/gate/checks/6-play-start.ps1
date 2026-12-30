# The basics gate (124, play start): pressing Play on Home no longer stops the window answering. A log of a real evening showed
# every Play from a Home page (none had an item page before it, so the backend was never started ahead) leaving the window not
# answering for 1.5 to 2.3 s: the backend's process was found and made on the UI thread, and libmpv was loaded and probed there.
# On the fake server's silo-native profile only, after 2-silo111-add.ps1's native sign-in (-Before), in the job's theme.
# PS124_CASE names the case:
#   full  (default) Home arrives: no backend started (Drive-in's own focus on the screen's Play included), libmpv probed off the
#         UI thread. The keyboard given to Home's Play by a program: still none. A key, then the keyboard on Play: the backend is
#         started ahead. No Play follows: it is ended after a minute, no process left. Then a cold Play: the window answers all
#         the way (no round trip of a message over 250 ms, no [freeze] line), the film starts, Back leaves with one stop. The
#         pointer on Play: started ahead again. Play pressed twice: one play, one stop.
#   cold  Home arrives and Play is pressed by the keyboard a few seconds later, nothing before it: the measurement that is the
#         same steps on a build before the fix (in "full" the minute's wait before the cold Play lets the harness's HTTP
#         connection to "localhost" lapse, and the next read takes 2 s to connect: not the app's time)
#   now   Play pressed the moment Home shows it (libmpv may still be being probed): the film starts, no [freeze] line
#   back  a cold Play and the Back key 300 ms later (the start under way): Home again, the window answering, starts and stops
#         even; then Play again plays, and Back leaves with one stop.
#   card  (1.23.1) the mouse first: Home moved down with no key, a poster of a lower row clicked, Back from its page: the
#         keyboard on that card, Home as far down as it was. Then, where Home has a Play button: a row's card used with the
#         keyboard, Up to Play, Enter, Back from the player: the keyboard on Play.
# The numbers (press to backend started to playing, the longest gap) are in each check's detail.
#   NIXIE_FAKE_PROFILE=silo-native NIXIE_LOG_LEVEL=debug; run-offscreen.ps1 ... -Script wait:1 -NoA11y
#       -Before tools\gate\checks\2-silo111-add.ps1 -Then tools\gate\checks\6-play-start.ps1   (a dev build: the pointer hook)
# Dot-sourced by drive.ps1: every name here starts with ps / Ps-. ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')

$psCase = if ($env:PS124_CASE) { $env:PS124_CASE } else { 'full' }
$psLogs = Join-Path $DataDir 'Logs'
$psGapMs = 250

if (-not ('PsProbe' -as [type])) {
    Add-Type @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
public static class PsProbe {
  [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr r);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  // how long the window's thread took to answer an empty message (WM_NULL), in ms; -1: not answered in the time, -2: refused
  public static double Ask(IntPtr h, uint timeoutMs) {
    var sw = Stopwatch.StartNew(); IntPtr r;
    var ok = SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 0, timeoutMs, out r);
    var ms = sw.Elapsed.TotalMilliseconds;
    if (ok != IntPtr.Zero) return ms;
    return ms >= timeoutMs - 50 ? -1 : -2;
  }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  // the dev build's pointer hook (HarnessPointer): kind 4 is a move; x, y on the screen
  public static bool Pointer(IntPtr main, int kind, int x, int y) {
    uint l = (uint)(x & 0xFFFF) | ((uint)(y & 0xFFFF) << 16);
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)(long)(uint)(kind & 0xFFFF), (IntPtr)(long)l);
  }
  public static int Pid(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return (int)pid; }
}
"@
}

function Ps-Lines {
    foreach ($psF in @(Get-ChildItem $psLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        Get-Content -LiteralPath $psF.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' }
    }
}

function Ps-Since([int]$From) { $psAll = @(Ps-Lines); if ($psAll.Count -gt $From) { @($psAll[$From..($psAll.Count - 1)]) } else { @() } }

function Ps-Count { @(Ps-Lines).Count }

function Ps-HomePlay([int]$Seconds = 30, [double]$CardAfter = 0) {
    # Home's Play control in the job's theme, in view: the hero's or screen's Play button; where Home has none (Classic with no
    # hero), the first Continue watching card, whose press plays (-CardAfter: only once no Play button has shown for that long)
    $psSince = [Diagnostics.Stopwatch]::StartNew()
    Wait-Until {
        foreach ($psId in 'PlayButton', 'HeroPlayButton') {
            $psE = Find-Ui -Id $psId
            if ($psE) { try { if (-not $psE.Current.IsOffscreen -and $psE.Current.IsEnabled) { return $psE } } catch { } }
        }
        if ($psSince.Elapsed.TotalSeconds -lt $CardAfter) { return }
        foreach ($psRow in 'Continue watching', 'Continue Watching', 'Up next') {   # Cinematic's row of stills is "Up next"
            $psList = Find-Ui -Name $psRow -Type 'List'
            if (-not $psList) { continue }
            $psCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
            $psCard = $psList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $psCond)
            if ($psCard) { try { if (-not $psCard.Current.IsOffscreen) { return $psCard } } catch { } }
        }
    } -Seconds $Seconds -PollMs 300
}

function Ps-Focused {
    $psCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    $psEl = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $psCond) | Where-Object { try { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } catch { $false } })[0]
    if ($psEl) { "'$([string]$psEl.Cached.Name)' [$([string]$psEl.Cached.AutomationId)]" } else { 'nothing' }
}

function Ps-Backends {
    # the app's own backend processes (its children named python*), read only
    $psPid = [PsProbe]::Pid($script:hwnd)
    @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$psPid" -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'python*' })
}

function Ps-Ahead([int]$From, [double]$Seconds) {
    # Home said "Play is about to be pressed" since a line count: the pre-warm's line, or (the backend started already) its
    # Debug line that there is nothing to start; $null when neither came in the time
    Wait-Until { @(Ps-Since $From | Where-Object { $_.Contains('a Play control of Home is under the pointer or the keyboard') }) | Select-Object -First 1 } -Seconds $Seconds -PollMs 200
}

function Ps-Play($Button, [int]$Presses = 1) {
    # Play pressed; until the film has started (Silo's playback start) and 2 s more, the window is asked an empty message again
    # and again: the longest answer is the longest time it didn't answer. Then the app's own timeline and [freeze] lines
    # the press is posted, never waited for (a UI Automation Invoke comes back only when the app is done with it, which would
    # hide the wait this measures): once, the Enter key with the keyboard on the control (the keyboard first); twice, two clicks
    # of the dev build's pointer on it (the pointer first)
    $psR = [OffscreenUi]::RectOf($Button)
    if ($Presses -le 1) { [void][OffscreenUi]::SetFocus($Button); Start-Sleep -Milliseconds 400 }
    $psFrom = Ps-Count
    $psAt = Get-Epoch
    $psSw = [Diagnostics.Stopwatch]::StartNew()
    if ($Presses -le 1) { Key 0x0D }
    else { for ($psI = 0; $psI -lt $Presses; $psI++) { [void][PsProbe]::Pointer($script:hwnd, 1, [int]($psR.X + $psR.Width / 2), [int]($psR.Y + $psR.Height / 2)); Start-Sleep -Milliseconds 120 } }
    $psWorst = 0; $psWorstAt = 0
    $psAsked = 0; $psLost = 0; $psNext = 0; $psStart = $null; $psEnd = 0; $psStartedMs = 0
    while ($psSw.Elapsed.TotalSeconds -lt 75) {
        $psT = $psSw.Elapsed.TotalMilliseconds
        $psG = [PsProbe]::Ask($script:hwnd, 20000)
        $psAsked++
        if ($psG -lt 0) { $psLost++; if ($psG -eq -1) { $psWorst = [Math]::Max($psWorst, 20000); $psWorstAt = $psT } } elseif ($psG -gt $psWorst) { $psWorst = $psG; $psWorstAt = $psT }
        if ($psSw.Elapsed.TotalMilliseconds -ge $psNext) {
            $psNext = $psSw.Elapsed.TotalMilliseconds + 400
            if (-not $psStart) {
                $psStart = S111-Reports 'NativeStart' $psAt | Select-Object -First 1
                if ($psStart) { $psStartedMs = [int]$psSw.Elapsed.TotalMilliseconds; $psEnd = $psSw.Elapsed.TotalSeconds + 2 }
            }
        }
        if ($psEnd -and $psSw.Elapsed.TotalSeconds -ge $psEnd) { break }
        Start-Sleep -Milliseconds 25
    }
    $psNew = @(Ps-Since $psFrom)
    $psSteps = @($psNew | ForEach-Object { if ($_ -match '\[perf\] play \(generation \d+\): (.+?) at (\d+) ms') { [pscustomobject]@{ Step = $Matches[1]; Ms = [int]$Matches[2] } } })
    $psFreezes = @($psNew | ForEach-Object { if ($_ -match "\[freeze\] (?:the window didn't answer for|a hitch: the window answered after|the window hasn't answered for) (\d+) ms") { [int]$Matches[1] } })
    $psBackend = @($psSteps | Where-Object { $_.Step -like 'backend*' }) | Select-Object -First 1
    $psPlaying = @($psSteps | Where-Object { $_.Step -match 'playing|first frame|position' }) | Select-Object -First 1
    [pscustomobject]@{
        At = $psAt; Start = $psStart; Worst = [int]$psWorst; Asked = $psAsked; Lost = $psLost; Freezes = $psFreezes; Steps = $psSteps; From = $psFrom
        Cold = [bool]($psBackend -and $psBackend.Step -notlike '*already running*')
        Made = @($psNew | Where-Object { $_.Contains('Starting the mpv backend (') }).Count
        Said = ("press to: {0}; Silo heard the start {1} ms after the press (read every 400 ms); the longest the window took to answer: {2} ms ({6} ms after the press) in {3} asks ({4} unanswered); [freeze] lines: {5}" -f `
            $(if ($psSteps.Count) { (@($psSteps | ForEach-Object { "$($_.Step) $($_.Ms) ms" }) -join ', ') } else { 'no timeline' }), $psStartedMs, [int]$psWorst, $psAsked, $psLost,
            $(if ($psFreezes.Count) { (@($psFreezes | ForEach-Object { "$_ ms" }) -join ', ') } else { 'none' }), [int]$psWorstAt)
    }
}

function Ps-Leave([double]$Since) {
    # the Back key leaves the player; the stops Silo heard since, and Home's Play again
    $psAt = Get-Epoch
    Key 0xA6
    [void](Wait-Until { S111-Reports 'NativeStop' $psAt | Select-Object -First 1 } -Seconds 30 -PollMs 300)
    Start-Sleep -Seconds 2
    $script:page = 'home'
    [pscustomobject]@{ Stops = @(S111-Reports 'NativeStop' $Since).Count; Starts = @(S111-Reports 'NativeStart' $Since).Count; Home = [bool](Ps-HomePlay 30) }
}

# ---- Home arrives ----
if ($script:page -ne 'home') { try { Open-Nav 'Home' } catch { }; $script:page = 'home' }
$psPlay = Ps-HomePlay 60
S111-Check $psCase "Home shows its Play control" ([bool]$psPlay) $(if ($psPlay) { "$($psPlay.Current.ControlType.ProgrammaticName -replace '^ControlType\.', '') [$($psPlay.Current.AutomationId)] of class $($psPlay.Current.ClassName)" } else { 'no Play button and no Continue watching card in view' })
Shot "ps124-$psCase-home"
if (-not $psPlay) { return }

if ($psCase -eq 'now') {
    # review m1: Play pressed the moment Home shows it, while libmpv may still be being probed on the thread pool (the player page
    # asked the same question on the UI thread and waited there for the rest of the probe). The press comes 0.4 to 0.7 s after
    # Play is seen (this script's own steps); whether the probe was still running then is in the detail, read from the log
    $psP = Ps-Play $psPlay
    $psWaited = @(Ps-Since $psP.From | Where-Object { $_ -match "the player page waited (\d+) ms for Home's probe of libmpv" } | ForEach-Object { [int]$Matches[1] }) | Select-Object -First 1
    $psWaitSaid = if ($null -ne $psWaited) { "the page waited $psWaited ms for the probe, off the UI thread" } else { 'the probe was done before the press (nothing to wait for)' }
    S111-Check $psCase 'Play the moment Home shows it starts the film' ([bool]$psP.Start) "$psWaitSaid; $($psP.Said)"
    S111-Check $psCase 'and no [freeze] line (1 s or more), no answer lost' ($psP.Lost -eq 0 -and @($psP.Freezes | Where-Object { $_ -ge 1000 }).Count -eq 0) "$psWaitSaid; $($psP.Said)"
    S111-Check $psCase "and the window answers all the way: no answer slower than $psGapMs ms" `
        ($psP.Lost -eq 0 -and $psP.Worst -le $psGapMs -and @($psP.Freezes | Where-Object { $_ -gt $psGapMs }).Count -eq 0) "$psWaitSaid; $($psP.Said)"
    $psL = Ps-Leave $psP.At
    S111-Check $psCase 'Back leaves the player: one start, one stop, Home again' ($psL.Starts -eq 1 -and $psL.Stops -eq 1 -and $psL.Home) "$($psL.Starts) start(s), $($psL.Stops) stop(s)"
    $psAllFreezes = @(Ps-Lines | Where-Object { $_ -match "\[freeze\] the window (didn't answer|hasn't answered)" })
    S111-Check $psCase 'no freeze (1 s or more) in the whole run' ($psAllFreezes.Count -eq 0) "$($psAllFreezes.Count) line(s)"
    return
}

Start-Sleep -Seconds 4
$psArrived = @(Ps-Lines | Where-Object { $_.Contains('Starting the mpv backend (') -or $_.Contains('Pre-warming the mpv backend') })
S111-Check $psCase 'Home arrived, and the focus it gives itself: no backend started (Home idle carries none)' ($psArrived.Count -eq 0 -and @(Ps-Backends).Count -eq 0) `
    ("{0} start line(s), {1} backend process(es); the keyboard on {2}" -f $psArrived.Count, @(Ps-Backends).Count, (Ps-Focused))

if ($psCase -eq 'full') {
    $psProbe = Wait-Until { @(Ps-Lines | Where-Object { $_.Contains('[perf] libmpv probed off the UI thread') }) | Select-Object -First 1 } -Seconds 20 -PollMs 500
    S111-Check $psCase "libmpv is probed off the UI thread once Home's rows are in (Nixie's own controls)" ([bool]$psProbe) `
        $(if ($psProbe) { $psProbe.Substring($psProbe.IndexOf('[perf]')) } else { 'no such line (the controls of mpv itself chosen, or the probe never ran)' })

    # the keyboard given to Play by a program (as a page does on arrival): no key, no click before it
    [void][OffscreenUi]::SetFocus($psPlay)
    Start-Sleep -Milliseconds 2500
    $psAfterFocus = @(Ps-Lines | Where-Object { $_.Contains('Pre-warming the mpv backend') })
    S111-Check $psCase 'the keyboard put on Play by a program, no key before it: still no backend' ($psAfterFocus.Count -eq 0) "$($psAfterFocus.Count) line(s); the keyboard on $(Ps-Focused)"

    # the keyboard first: a key, then the keyboard on Play
    $psFrom = Ps-Count
    $psSw = [Diagnostics.Stopwatch]::StartNew()
    # away and back, as a person goes: along a row (Right, Left), or down to the rows and up again (Drive-in's screen Play has
    # nothing beside it)
    $psLine = $null
    foreach ($psPair in @(@(0x27, 0x25, 'Right, then Left'), @(0x28, 0x26, 'Down, then Up'))) {
        Key $psPair[0]
        Start-Sleep -Milliseconds 300
        Key $psPair[1]
        $psHow = $psPair[2]
        $psLine = Ps-Ahead $psFrom 1.5
        if ($psLine) { break }
    }
    if (-not $psLine) {
        Key 0x25
        [void][OffscreenUi]::SetFocus($psPlay)
        $psHow = 'a key, then the keyboard moved to Play'
        $psLine = Ps-Ahead $psFrom 5
    }
    $psRunning = if ($psLine) { Wait-Until { @(Ps-Since $psFrom | Where-Object { $_.Contains('the mpv backend is pre-warmed') -or $_.Contains('The mpv backend is running') }) | Select-Object -First 1 } -Seconds 20 -PollMs 200 } else { $null }
    $psTook = [int]$psSw.Elapsed.TotalMilliseconds
    S111-Check $psCase 'the keyboard moved to Play by the person: the backend is started ahead' ([bool]$psLine -and [bool]$psRunning -and @(Ps-Backends).Count -ge 1) `
        ("{0}; started ahead {1}; running {2} (seen {3} ms after the first key); {4} backend process(es); the keyboard on {5}" -f $psHow, [bool]$psLine, [bool]$psRunning, $psTook, @(Ps-Backends).Count, (Ps-Focused))
    Shot "ps124-$psCase-ahead"

    # no Play follows: ended after a minute, no process left
    if ($psLine) {
        $psEnded = Wait-Until { @(Ps-Since $psFrom | Where-Object { $_.Contains('[memory] the mpv backend was started ahead from Home and no Play followed') }) | Select-Object -First 1 } -Seconds 90 -PollMs 1000
        $psNone = Wait-Until { if (@(Ps-Backends).Count -eq 0) { $true } } -Seconds 15 -PollMs 1000
        S111-Check $psCase 'no Play follows: the backend started ahead is ended after a minute, and no process of it is left' ([bool]$psEnded -and [bool]$psNone) `
            ("the line {0} ({1} s after it was started); backend processes now: {2}" -f [bool]$psEnded, [int]$psSw.Elapsed.TotalSeconds, @(Ps-Backends).Count)
    }

    # a cold Play: the window answers all the way
    $psPlay = Ps-HomePlay 20
    $psP = Ps-Play $psPlay
    S111-Check $psCase 'a cold Play from Home starts the film (the backend started by the press, not ahead)' ([bool]$psP.Start -and $psP.Made -eq 1) "$($psP.Made) backend start(s) since the press; $($psP.Said)"
    S111-Check $psCase "and the window answers all the way: no answer slower than $psGapMs ms, no [freeze] line, from the press to the film playing" `
        ($psP.Lost -eq 0 -and $psP.Worst -le $psGapMs -and @($psP.Freezes | Where-Object { $_ -gt $psGapMs }).Count -eq 0) $psP.Said
    Shot "ps124-$psCase-playing"
    $psL = Ps-Leave $psP.At
    S111-Check $psCase 'Back leaves the player: one start, one stop, Home again' ($psL.Starts -eq 1 -and $psL.Stops -eq 1 -and $psL.Home) "$($psL.Starts) start(s), $($psL.Stops) stop(s); Home's Play in view: $($psL.Home)"

    # the pointer first: resting on Play
    $psPlay = Ps-HomePlay 20
    if ($psPlay) {
        $psFrom = Ps-Count
        $psR = [OffscreenUi]::RectOf($psPlay)
        [void][PsProbe]::Pointer($script:hwnd, 4, [int]($psR.X + $psR.Width / 2), [int]($psR.Y + $psR.Height / 2))
        $psLine = Ps-Ahead $psFrom 6
        S111-Check $psCase 'the pointer resting on Play: Home says Play is about to be pressed (here the backend is running since the play: nothing more to start)' ([bool]$psLine) "the pointer at $([int]($psR.X + $psR.Width / 2)),$([int]($psR.Y + $psR.Height / 2)); said $([bool]$psLine); $(@(Ps-Backends).Count) backend process(es)"
        $psW = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$psW)
        [void][PsProbe]::Pointer($script:hwnd, 4, [int]($psW.R - 30), [int]($psW.B - 30))   # away again

        # Play pressed twice
        $psD = Ps-Play $psPlay 2
        Start-Sleep -Seconds 4
        $psL = Ps-Leave $psD.At
        S111-Check $psCase 'Play pressed twice: one play (one start, one stop), no second backend, Home again' ([bool]$psD.Start -and $psL.Starts -eq 1 -and $psL.Stops -eq 1 -and $psD.Made -eq 0 -and $psL.Home) `
            "$($psL.Starts) start(s), $($psL.Stops) stop(s); backend starts $($psD.Made); $($psD.Said)"
    }
    else { S111-Check $psCase 'Home shows its Play control again' $false }
}
elseif ($psCase -eq 'cold') {
    # the measurement, the same steps on any build: Home arrived a few seconds ago, Play pressed by the keyboard, nothing before it
    $psP = Ps-Play $psPlay
    S111-Check $psCase 'a cold Play right after Home arrives starts the film' ([bool]$psP.Start -and $psP.Made -eq 1) "$($psP.Made) backend start(s) since the press; $($psP.Said)"
    S111-Check $psCase "and the window answers all the way: no answer slower than $psGapMs ms, no [freeze] line" `
        ($psP.Lost -eq 0 -and $psP.Worst -le $psGapMs -and @($psP.Freezes | Where-Object { $_ -gt $psGapMs }).Count -eq 0) $psP.Said
    $psL = Ps-Leave $psP.At
    S111-Check $psCase 'Back leaves the player: one start, one stop, Home again' ($psL.Starts -eq 1 -and $psL.Stops -eq 1 -and $psL.Home) "$($psL.Starts) start(s), $($psL.Stops) stop(s)"
}
elseif ($psCase -eq 'back') {
    # Back while the start is under way. Twice: 300 ms after a cold Play (the player page is up, the backend's start under way), and
    # (1.23.1) 120 ms after a second Play, before the player page has taken the keyboard
    $psAgain = $psPlay
    foreach ($psDelay in 300, 120) {
        if (-not $psAgain) { break }
        $psWhich = if ($psDelay -eq 300) { 'Back 300 ms after a cold Play' } else { "Back $psDelay ms after a second Play" }
        [void][OffscreenUi]::SetFocus($psAgain)
        Start-Sleep -Milliseconds 400
        $psWas = Ps-Focused
        $psFrom = Ps-Count
        $psAt = Get-Epoch
        Key 0x0D   # posted: the Back key goes in while the start is under way
        Start-Sleep -Milliseconds $psDelay
        Key 0xA6
        # (a card only once no Play button has shown for 2 s: as Home comes back its rows can be read a moment before its screen's
        # Play, and the card found then is not the control this case presses: its press opens the episode's page in Drive-in)
        $psAgain = Ps-HomePlay 30 -CardAfter 2   # never "psHome": that is PowerShell's own read-only $PSHOME
        $psAnswer = [PsProbe]::Ask($script:hwnd, 10000)
        # 1.23.1: and the keyboard is back on the control Play was pressed on, by the app itself (nothing here gives it the focus):
        # it was left in the top bar's Search box, in Drive-in, when Back came before the player page had taken the keyboard
        $psFocusSw = [Diagnostics.Stopwatch]::StartNew()
        $psFocusBack = Wait-Until { if ((Ps-Focused) -eq $psWas) { $true } } -Seconds 6 -PollMs 250
        $psFocusMs = [int]$psFocusSw.Elapsed.TotalMilliseconds
        $psFocusNow = Ps-Focused
        Start-Sleep -Milliseconds ([Math]::Max(0, 6000 - $psFocusMs))
        $psStarts = @(S111-Reports 'NativeStart' $psAt).Count
        $psStops = @(S111-Reports 'NativeStop' $psAt).Count
        $psFreezes = @(Ps-Since $psFrom | Where-Object { $_ -match "\[freeze\] the window (didn't answer|hasn't answered)" })
        S111-Check $psCase "${psWhich}: Home again, the window answering, every start Silo heard stopped" `
            ([bool]$psAgain -and $psAnswer -ge 0 -and $psAnswer -le 1000 -and $psStarts -eq $psStops -and $psFreezes.Count -eq 0 -and @(Ps-Backends).Count -le 1) `
            ("Home's Play in view {0}; the window answered in {1} ms; {2} start(s), {3} stop(s); {4} freeze line(s); {5} backend process(es)" -f [bool]$psAgain, [int]$psAnswer, $psStarts, $psStops, $psFreezes.Count, @(Ps-Backends).Count)
        S111-Check $psCase "${psWhich}: the keyboard is back where Play was pressed (the app put it there, within 6 s)" ([bool]$psFocusBack -and $psWas -ne 'nothing') `
            ("it was on {0}; after Back it is on {1}{2}" -f $psWas, $psFocusNow, $(if ($psFocusBack) { " (seen $psFocusMs ms after Home's Play was in view)" } else { '' }))
    }
    Shot "ps124-$psCase-home-again"
    if ($psAgain) {
        $psP = Ps-Play $psAgain
        S111-Check $psCase 'Play again plays' ([bool]$psP.Start) $psP.Said
        $psL = Ps-Leave $psP.At
        S111-Check $psCase 'and Back leaves with one stop' ($psL.Starts -eq 1 -and $psL.Stops -eq 1 -and $psL.Home) "$($psL.Starts) start(s), $($psL.Stops) stop(s)"
    }
    # review m7: and the backend ends: nothing played for 90 s (or, with no play, unused for 60 s), no process of it left
    $psGoneSw = [Diagnostics.Stopwatch]::StartNew()
    $psGone = Wait-Until { if (@(Ps-Backends).Count -eq 0) { $true } } -Seconds 150 -PollMs 2000
    S111-Check $psCase 'then, with nothing played, the backend is ended: no process of it left' ([bool]$psGone) "$(@(Ps-Backends).Count) backend process(es) $([int]$psGoneSw.Elapsed.TotalSeconds) s after the last Back"
}
elseif ($psCase -eq 'card') {
    # 1.23.1 (the review's M1): the mouse first. Home as it arrived (the keyboard where Home put it: on Play in Drive-in), the page
    # moved down with no key, a poster of a lower row clicked (the dev build's pointer: the row's own press, then the card opens),
    # then Back from the ITEM page. The keyboard is on the clicked card, and Home is as far down as it was.
    $psA = [System.Windows.Automation.AutomationElement]
    function Ps-PageAt {
        # how far down the page's main scroller is, in percent (read only); -1: none
        $psBest = $null; $psArea = 0
        foreach ($psE in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($psA::IsScrollPatternAvailableProperty, $true))))) {
            try {
                $psSp = $psE.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                $psRc = $psE.Current.BoundingRectangle
                if ($psSp.Current.VerticallyScrollable -and -not $psRc.IsEmpty -and ($psRc.Width * $psRc.Height) -gt $psArea) { $psArea = $psRc.Width * $psRc.Height; $psBest = $psSp }
            } catch { }
        }
        if ($psBest) { [double]$psBest.Current.VerticalScrollPercent } else { -1 }
    }
    function Ps-LowerCard {
        # the first card of the row nearest the middle of the window (a row at the window's edge is moved into view when its card
        # takes the keyboard, which is the row's own doing), never a row whose card plays (Continue watching, Up next)
        $psW = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$psW)
        $psPick = $null; $psTop = -1
        $psItem = New-Object System.Windows.Automation.PropertyCondition($psA::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
        foreach ($psList in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($psA::ControlTypeProperty, [System.Windows.Automation.ControlType]::List))))) {
            try {
                $psName = [string]$psList.Current.Name
                if (-not $psName -or $psName -match '^(Continue watching|Up next)$') { continue }
                $psCard = $psList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $psItem)
                if (-not $psCard -or $psCard.Current.IsOffscreen) { continue }
                $psRc = $psCard.Current.BoundingRectangle
                if ($psRc.IsEmpty -or $psRc.Top -lt ($psW.T + 120) -or $psRc.Bottom -gt ($psW.B - 10)) { continue }
                $psOff = [Math]::Abs(($psRc.Top + $psRc.Height / 2) - ($psW.T + $psW.B) / 2)
                if ($psTop -lt 0 -or $psOff -lt $psTop) { $psTop = $psOff; $psPick = [pscustomobject]@{ Card = $psCard; Row = $psName; Name = [string]$psCard.Current.Name; X = [int]($psRc.Left + $psRc.Width / 2); Y = [int]($psRc.Top + $psRc.Height / 2) } }
            } catch { }
        }
        $psPick
    }
    function Ps-FocusedY {
        # the middle of the element that has the keyboard, on the screen; -1: none
        $psCond = New-Object System.Windows.Automation.PropertyCondition($psA::HasKeyboardFocusProperty, $true)
        $psEl = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $psCond) | Where-Object { try { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } catch { $false } })[0]
        if ($psEl) { try { $psRc = $psEl.Current.BoundingRectangle; [int]($psRc.Top + $psRc.Height / 2) } catch { -1 } } else { -1 }
    }
    $psWas = Ps-Focused
    $psLow = $null
    foreach ($psPercent in 55, 75, 35, 100) {
        # UI Automation's scroll: no key. (In Classic, where Home arrives with the keyboard on the top bar's tab, the scroller it
        # moves takes the keyboard to the page's first control, a row's See all: still not a card, and not the poster clicked.)
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $psPercent)
        Start-Sleep -Milliseconds 1200
        $psLow = Ps-LowerCard
        if ($psLow) { break }
    }
    $psDown = Ps-PageAt
    $psBefore = Ps-Focused
    S111-Check $psCase 'Home moved down with no key: a poster of a lower row is in view, and the keyboard is not on it' ([bool]$psLow -and $psDown -gt 1 -and -not $psBefore.StartsWith("'" + $psLow.Name + "'")) `
        $(if ($psLow) { "the first card of '$($psLow.Row)'; the page $([int]$psDown)% down; the keyboard on $psBefore (Home arrived with it on $psWas)" } else { "no card of a lower row in view; the page $([int]$psDown)% down" })
    Shot "ps124-$psCase-down"
    if ($psLow) {
        $psFrom = Ps-Count
        [void][PsProbe]::Pointer($script:hwnd, 1, $psLow.X, $psLow.Y)
        # 1.23.2, Editorial: a click on a poster opens its details in place, under its row, and not a page (EditorialPoster.Open). The
        # page is one more click away, on the details' Full details; Back from it brings Home back with the details open again.
        $psDetails = $null; $psY1 = -1
        if ($(if ($env:GATE_THEME) { $env:GATE_THEME } else { $env:NIXIE_LAYOUT }) -eq 'Editorial') {
            $psFull = Wait-Until { $psB = Find-Ui -Id 'FullDetailsButton'; if ($psB -and -not $psB.Current.IsOffscreen) { $psB } } -Seconds 8 -PollMs 250
            $psNoPage = @(Ps-Since $psFrom | Where-Object { $_ -match '\[nav\] ' }).Count
            $psOnPoster = Ps-Focused
            S111-Check $psCase 'Editorial: a click on the poster opens its details in place (no page, not the player), and the poster has the keyboard' `
                ([bool]$psFull -and $psNoPage -eq 0 -and $psOnPoster.StartsWith("'" + $psLow.Name + "'")) "Full details in view: $([bool]$psFull); $psNoPage page(s) opened; the keyboard on $psOnPoster"
            if ($psFull) {
                Start-Sleep -Milliseconds 1200   # the details came into view (the page may have moved for them)
                $psDetails = $true
                $psY1 = try { $psRc = $psLow.Card.Current.BoundingRectangle; [int]($psRc.Top + $psRc.Height / 2) } catch { -1 }
                $psR = $psFull.Current.BoundingRectangle
                $psFrom = Ps-Count
                [void][PsProbe]::Pointer($script:hwnd, 1, [int]($psR.X + $psR.Width / 2), [int]($psR.Y + $psR.Height / 2))
            }
        }
        $psOpened = Wait-Until { @(Ps-Since $psFrom | ForEach-Object { if ($_ -match '\[nav\] (\w+Page) \(' -and $Matches[1] -notmatch 'HomePage$') { $Matches[1] } }) | Select-Object -First 1 } -Seconds 20 -PollMs 300
        S111-Check $psCase $(if ($psDetails) { 'Editorial: a click on Full details opens the item''s page (not the player)' } else { 'a click on the poster opens its page (not the player)' }) ([bool]$psOpened -and $psOpened -ne 'VideoPlayerPage') "opened: $(if ($psOpened) { $psOpened } else { 'nothing in 20 s' }); the press at $($psLow.X),$($psLow.Y)"
        if ($psOpened -and $psOpened -ne 'VideoPlayerPage') {
            Start-Sleep -Milliseconds 2500   # the item page's own arrival is done (its Play has the keyboard)
            $psOnItem = Ps-Focused
            $psFrom = Ps-Count
            Key 0xA6
            $psHomeAgain = Wait-Until { @(Ps-Since $psFrom | Where-Object { $_ -match '\[nav\] \w*HomePage \(.*Back\)' }) | Select-Object -First 1 } -Seconds 20 -PollMs 250
            $psWant = "'" + $psLow.Name + "'"
            if ($psDetails) {
                # Editorial: the details are open again under the poster, and the keyboard is on the control used last, Full details
                $psAgain = Wait-Until { $psB = Find-Ui -Id 'FullDetailsButton'; if ($psB -and -not $psB.Current.IsOffscreen) { $psB } } -Seconds 8 -PollMs 250
                $psOnFull = Wait-Until { if ((Ps-Focused) -match '\[FullDetailsButton\]$') { $true } } -Seconds 6 -PollMs 250
                Start-Sleep -Milliseconds 1500
                $psNow = Ps-Focused
                $psBackAt = Ps-PageAt
                $psCardY = try { $psRc = $psLow.Card.Current.BoundingRectangle; [int]($psRc.Top + $psRc.Height / 2) } catch { -1 }
                S111-Check $psCase 'Editorial: Back from the item page: the poster''s details are open again, and the keyboard is on Full details, and stays' `
                    ([bool]$psHomeAgain -and [bool]$psAgain -and [bool]$psOnFull -and $psNow -match '\[FullDetailsButton\]$') `
                    ("Home again {0}; the details open again {1}; the keyboard on {2} (on the item page it was on {3})" -f [bool]$psHomeAgain, [bool]$psAgain, $psNow, $psOnItem)
                S111-Check $psCase 'and the poster is where it was: Home did not jump' ($psY1 -ge 0 -and $psCardY -ge 0 -and [Math]::Abs($psCardY - $psY1) -le 24) `
                    ("the poster's middle was {0} px down the screen with its details open, and is {1} px after Back; the page {2:0.0}% down" -f $psY1, $psCardY, $psBackAt)
                Shot "ps124-$psCase-back"
                $psOpened = $null   # (the other themes' two rows below are not Editorial's)
            }
        }
        if ($psOpened -and $psOpened -ne 'VideoPlayerPage') {
            $psOnCard = Wait-Until { if ((Ps-Focused).StartsWith($psWant)) { $true } } -Seconds 6 -PollMs 250
            Start-Sleep -Milliseconds 1500
            $psNow = Ps-Focused
            $psBackAt = Ps-PageAt
            $psCardY = Ps-FocusedY
            S111-Check $psCase 'Back from the item page: the keyboard is on the clicked card, and stays' ([bool]$psHomeAgain -and [bool]$psOnCard -and $psNow.StartsWith($psWant)) `
                ("Home again {0}; the card is {1}; the keyboard on {2} (on the item page it was on {3})" -f [bool]$psHomeAgain, $psWant, $psNow, $psOnItem)
            # (where the card is on the screen, not the scroller's percent: rows that load later make the page longer)
            S111-Check $psCase 'and the card is where it was clicked: Home did not jump' ($psNow.StartsWith($psWant) -and $psCardY -ge 0 -and [Math]::Abs($psCardY - $psLow.Y) -le 24) `
                ("the card's middle was {0} px down the screen when clicked, and is {1} px after Back; the page {2:0.0}% down, then {3:0.0}%" -f $psLow.Y, $psCardY, $psDown, $psBackAt)
            Shot "ps124-$psCase-back"
        }
    }

    # the review's m2 (a theme whose Home has a Play button): a row's card used with the keyboard, Up to Play, Enter, Back from
    # the player: the keyboard is on Play and stays there (the card used earlier does not take it)
    $psBtn = $null
    $psPlayId = try { [string]$psPlay.Current.AutomationId } catch { '' }
    if ($psPlayId -in 'PlayButton', 'HeroPlayButton') {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
        Start-Sleep -Milliseconds 800
        $psBtn = Ps-HomePlay 20
        if ($psBtn -and [string]$psBtn.Current.AutomationId -notin 'PlayButton', 'HeroPlayButton') { $psBtn = $null }
    }
    if ($psBtn) {
        [void][OffscreenUi]::SetFocus($psBtn)
        Start-Sleep -Milliseconds 500
        $psPlayHas = Ps-Focused
        Key 0x28
        Start-Sleep -Milliseconds 700
        $psCardHas = Ps-Focused
        Key 0x26
        Start-Sleep -Milliseconds 700
        $psUp = Ps-Focused
        $psP = Ps-Play $psBtn
        $psL = Ps-Leave $psP.At
        # (1.25.1: the same title's button: "Play X" before, "Resume X" once it has been played for a while)
        $psTitle = { param([string]$Said) $Said -replace "^'(?:Play|Resume) ", "'" }
        $psOnPlay = Wait-Until { if ((& $psTitle (Ps-Focused)) -eq (& $psTitle $psPlayHas)) { $true } } -Seconds 6 -PollMs 250
        Start-Sleep -Milliseconds 1500
        $psNow = Ps-Focused
        S111-Check $psCase "a row's card used with the keyboard, Up to Play, Enter, Back from the player: the keyboard is on Play and stays" `
            ($psCardHas -ne $psPlayHas -and $psUp -eq $psPlayHas -and [bool]$psP.Start -and $psL.Home -and [bool]$psOnPlay -and (& $psTitle $psNow) -eq (& $psTitle $psPlayHas)) `
            ("Play is {0}; Down put the keyboard on {1}, Up on {2}; played {3}; after Back it is on {4}" -f $psPlayHas, $psCardHas, $psUp, [bool]$psP.Start, $psNow)
    }
}

$psAllFreezes = @(Ps-Lines | Where-Object { $_ -match "\[freeze\] the window (didn't answer|hasn't answered)" })
S111-Check $psCase 'no freeze (1 s or more) in the whole run' ($psAllFreezes.Count -eq 0) "$($psAllFreezes.Count) line(s)$(if ($psAllFreezes.Count) { ': ' + ((@($psAllFreezes | ForEach-Object { if ($_ -match '(\d+) ms') { $Matches[1] + ' ms' } }) | Select-Object -First 6) -join ', ') })"
