# The basics gate (124, the memory tidy-up): over the memory limit, moving between Home and a library, the tidy-up no longer
# stops the window answering. The all-themes hunt measured one full collection at 200 MB of heap holding the window 0.9 to 1.1 s,
# and with the limit Low three tidy-ups in a row (502, 548 and 329 ms) while moving between Home and Movies: the collection was a
# blocking, compacting one, run inside a timer's tick on the window's thread, and "idle" was Windows' last-input time alone.
# On the fake server's silo-native profile, after 2-silo111-add.ps1's native sign-in (-Before), in the job's theme, with
# NIXIE_MEMORY_BUDGET_MB=128 (a dev build's switch: always over the limit, as Low is on a real library):
#   a thread of this script asks the window an empty message every 25 ms while: for 20 s the pages change Home -> library ->
#   Home with a key on each; then on the library page only keys (Down, Up) until the tidy-up for the limit has run (at most
#   TW124_SECONDS - 20, default 130 s); then the pages change again for 15 s. Then: a tidy-up for the limit ran; each one was
#   the light kind (a background collection, "the app in use"); the window never took over 250 ms to answer within 2 s of one
#   of the keys-only time. The answers over 250 ms of the whole run (a page's own first build takes 250 to 800 ms in a debug
#   build, and the runtime's own full collections 200 to 250 ms) are in the detail, not judged here.
#   NIXIE_FAKE_PROFILE=silo-native NIXIE_LOG_LEVEL=debug NIXIE_MEMORY_BUDGET_MB=128; run-offscreen.ps1 ... -Script wait:1 -NoA11y
#       -Before tools\gate\checks\2-silo111-add.ps1 -Then tools\gate\checks\6-trim-window.ps1
# Dot-sourced by drive.ps1: every name here starts with tw / Tw-. ASCII only.
$twLogs = Join-Path $DataDir 'Logs'
$twGapMs = 250
$twSeconds = if ($env:TW124_SECONDS -match '^\d+$') { [int]$env:TW124_SECONDS } else { 150 }

if (-not ('TwProbe' -as [type])) {
    Add-Type @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
public static class TwProbe {
  [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr r);
  static Thread thread; static volatile bool stop; static readonly List<string> gaps = new List<string>(); static int asked; static double worst;
  // asks the window's thread an empty message (WM_NULL) every 25 ms on a thread of its own; an answer slower than floorMs is kept
  // as "<when, UTC ticks>|<ms>" (-1: not answered in 20 s)
  public static void Start(IntPtr h, double floorMs) {
    stop = false; asked = 0; worst = 0; lock (gaps) gaps.Clear();
    thread = new Thread(() => {
      while (!stop) {
        var at = DateTime.UtcNow; var sw = Stopwatch.StartNew(); IntPtr r;
        var ok = SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 0, 20000, out r);
        var ms = ok != IntPtr.Zero ? sw.Elapsed.TotalMilliseconds : -1;
        asked++;
        if (ms > worst) worst = ms;
        if (ms < 0 || ms >= floorMs) lock (gaps) gaps.Add(at.Ticks + "|" + (int)ms);
        Thread.Sleep(25);
      }
    });
    thread.IsBackground = true; thread.Start();
  }
  public static string[] Stop() { stop = true; if (thread != null) thread.Join(25000); lock (gaps) return gaps.ToArray(); }
  public static int Asked { get { return asked; } }
  public static double Worst { get { return worst; } }
}
"@
}

function Tw-Lines {
    foreach ($twF in @(Get-ChildItem $twLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        Get-Content -LiteralPath $twF.FullName -Encoding utf8 -ErrorAction SilentlyContinue
    }
}

function Tw-When([string]$Line) {
    # the line's own time, UTC; $null when it has none
    if ($Line -match '^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} [+-]\d\d:\d\d)') {
        try { return [DateTimeOffset]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture).UtcDateTime } catch { }
    }
    $null
}

$twLibrary = $null
foreach ($twName in 'Movies', 'Films', 'Shows', 'TV Shows') {
    try { Open-Nav $twName; $twLibrary = $twName; break } catch { }
}
Check 'tidy-up: a library page opens from the top bar' ([bool]$twLibrary) "$twLibrary"
if ($twLibrary) {
    Start-Sleep -Seconds 2
    $twFrom = @(Tw-Lines).Count
    $twBegan = [DateTime]::UtcNow
    [TwProbe]::Start($script:hwnd, 100)
    $twSw = [Diagnostics.Stopwatch]::StartNew()
    $twTrips = 0
    function Tw-Trips([double]$Until) {
        while ($twSw.Elapsed.TotalSeconds -lt $Until) {
            try {
                Open-Nav 'Home'; Start-Sleep -Milliseconds 1500; Key 0x28; Start-Sleep -Milliseconds 1000
                Open-Nav $twLibrary; Start-Sleep -Milliseconds 1500; Key 0x28; Start-Sleep -Milliseconds 1000
                $script:twTrips++
            }
            catch { Say "tidy-up: a page change failed ($($_.Exception.Message))"; Start-Sleep -Seconds 1 }
        }
    }
    $script:twTrips = 0
    Tw-Trips 20
    # on the library page, keys only (the person still there: Down, Up, every 700 ms) until the tidy-up for the limit has run:
    # a page's first build takes the window 250 to 800 ms in a debug build by itself, every trip, and would be counted as the
    # tidy-up's. What is asked here is what the tidy-up costs
    $twQuietFrom = [DateTime]::UtcNow.AddSeconds(2)
    $twKey = 0x28
    $twSeen = $null
    while ($twSw.Elapsed.TotalSeconds -lt ($twSeconds - 20)) {
        Key $twKey; $twKey = if ($twKey -eq 0x28) { 0x26 } else { 0x28 }
        Start-Sleep -Milliseconds 700
        if (-not $twSeen -and (@(Tw-Lines).Count -gt $twFrom) -and @(Tw-Lines | Select-Object -Skip $twFrom | Where-Object { $_.Contains('[memory] trimmed') }).Count) { $twSeen = $twSw.Elapsed.TotalSeconds }
        if ($twSeen -and $twSw.Elapsed.TotalSeconds -ge $twSeen + 4) { break }
    }
    $twQuietTo = [DateTime]::UtcNow
    Tw-Trips ($twSw.Elapsed.TotalSeconds + 15)
    $twTrips = $script:twTrips
    $twGaps = @([TwProbe]::Stop() | ForEach-Object { $twP = $_ -split '\|'; [pscustomobject]@{ At = [DateTime]::new([long]$twP[0], [DateTimeKind]::Utc); Ms = [int]$twP[1] } })
    Start-Sleep -Seconds 2
    $twAll = @(Tw-Lines)
    $twNew = if ($twAll.Count -gt $twFrom) { @($twAll[$twFrom..($twAll.Count - 1)]) } else { @() }
    $twTrims = @($twNew | Where-Object { $_.Contains('[memory] trimmed') } | ForEach-Object {
            [pscustomobject]@{ At = (Tw-When $_); Light = $_.Contains('trimmed lightly'); Budget = $_.Contains('(budget'); Text = (($_ -replace '^.*?\[memory\] ', '') -replace ' \{[\w.-]+ t\d+\}$', '') }
        })
    $twHitches = @($twNew | ForEach-Object { if ($_ -match "\[freeze\] (?:the window didn't answer for|a hitch: the window answered after) (\d+) ms") { [int]$Matches[1] } })
    # an answer slower than the limit within 2 s of a tidy-up's line (the line is written when the tidy-up is asked for or done)
    $twJudged = @($twTrims | Where-Object { $_.At -and $_.At -ge $twQuietFrom -and $_.At -le $twQuietTo })   # those of the keys-only time
    $twNear = @(foreach ($twG in $twGaps) {
            if ($twG.Ms -ge 0 -and $twG.Ms -le $twGapMs) { continue }
            foreach ($twT in $twJudged) { if ([Math]::Abs(($twG.At.AddMilliseconds([Math]::Max(0, $twG.Ms)) - $twT.At).TotalSeconds) -le 2) { $twG; break } }
        })
    $twOver = @($twGaps | Where-Object { $_.Ms -lt 0 -or $_.Ms -gt $twGapMs })
    # the slowest answer within 2 s of a tidy-up of the keys-only time, whatever its size (answers under 100 ms are not kept)
    $twBy = @(@(foreach ($twG in $twGaps) { foreach ($twT in $twJudged) { if ([Math]::Abs(($twG.At.AddMilliseconds([Math]::Max(0, $twG.Ms)) - $twT.At).TotalSeconds) -le 2) { $twG.Ms; break } } }) | Sort-Object -Descending)
    $twBySaid = if ($twBy.Count) { "$($twBy[0]) ms" } else { 'under 100 ms' }
    $twSaid = "{0} trips Home <-> {1} in {2} s, {3} asks; tidy-ups: {4}; answers over {5} ms: {6} ({7}); of them within 2 s of a tidy-up: {8}; the longest answer {9} ms; [freeze] lines: {10}" -f `
        $twTrips, $twLibrary, [int]$twSw.Elapsed.TotalSeconds, [TwProbe]::Asked,
        $(if ($twTrims.Count) { (@($twTrims | ForEach-Object { "[$(if ($_.At) { [int]($_.At - $twBegan).TotalSeconds } else { '?' }) s] $($_.Text)" }) -join ' / ') } else { 'none' }),
        $twGapMs, $twOver.Count, $(if ($twOver.Count) { (@($twOver | ForEach-Object { "$($_.Ms) ms at $([int]($_.At - $twBegan).TotalSeconds) s" }) -join ', ') } else { 'none' }),
        $(if ($twNear.Count) { (@($twNear | ForEach-Object { "$($_.Ms) ms" }) -join ', ') } else { 'none' }), [int][TwProbe]::Worst,
        $(if ($twHitches.Count) { (@($twHitches | ForEach-Object { "$_ ms" }) -join ', ') } else { 'none' })
    $twBudget = @($twTrims | Where-Object { $_.Budget })
    Check 'tidy-up: over the memory limit, one ran while the pages changed' ($twBudget.Count -ge 1) $twSaid
    Check 'tidy-up: every one that ran while the app was in use was the light kind (a background collection)' ($twTrims.Count -ge 1 -and @($twTrims | Where-Object { -not $_.Light }).Count -eq 0) $twSaid
    Check "tidy-up: the window answered within $twGapMs ms around each one (keys only then, no page being built)" ($twJudged.Count -ge 1 -and $twNear.Count -eq 0) "$($twJudged.Count) in the keys-only time, the slowest answer within 2 s of it $twBySaid; $twSaid"
    Say "tidy-up numbers: $twSaid"

    # the promise kept: nobody there for a minute (no key, no page), still over the limit: the full tidy-up runs, off the
    # window's thread (NIXIE_TRIM_IDLE_SECONDS=0 in the job: this PC's own keyboard and mouse are not asked about)
    $twIdleFrom = @(Tw-Lines).Count
    $twIdleSw = [Diagnostics.Stopwatch]::StartNew()
    $twFull = Wait-Until { @(Tw-Lines | Select-Object -Skip $twIdleFrom | Where-Object { $_.Contains('[memory] trimmed (budget') -and $_.Contains("off the window's thread") }) | Select-Object -First 1 } -Seconds 120 -PollMs 2000
    Check 'tidy-up: nobody there for a minute, still over the limit: the full tidy-up runs, off the window''s thread' ([bool]$twFull) `
        $(if ($twFull) { "$([int]$twIdleSw.Elapsed.TotalSeconds) s after the last page change: " + (($twFull -replace '^.*?\[memory\] ', '') -replace ' \{[\w.-]+ t\d+\}$', '') } else { "no such line in $([int]$twIdleSw.Elapsed.TotalSeconds) s" })
}
