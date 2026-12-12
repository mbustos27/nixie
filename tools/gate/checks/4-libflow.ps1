# Nixie 1.14.3 (the owner, 2026-12-10, 1.14.1 in Editorial: a Silo library of 10,500 shows read 1,000 titles a page; 15 hitches of
# 280 to 770 ms and one freeze of 1.2 s while it loaded, the working set 1.7 to 3.1 GB in 18 s, sort and filter clicks dead): a big
# library loads smoothly. The fake server's Archive (FAKESERVER_BIG_LIBRARY titles, its pages as fast as the fake answers) is opened
# by the top bar, and while every page comes in:
#   - the window's thread is timed from outside: a WM_NULL sent every LF_EVERY_MS (15) with SendMessageTimeout, each round trip
#     the time the thread held its queue (no UI Automation read during the load: its reads run on the window's thread too);
#   - the app's working set is read every 250 ms;
#   - the app's own "[freeze]" lines in the time are counted (a hitch is 250 ms or more, said in a detailed run).
# The load ends with the reader's "Library Archive: N titles in M requests" line, and 3 s more (the last page's whole rebuild).
# Two parts: the first screen (from the click to LF_SETTLE_MS (1000) after the app's "[perf] library: first card" line: the page
# made and its first rows drawn, a cost of its own whatever the library's size) and the load (every page after it).
# Checks: while it loads, the longest hold at most LF_MAX_MS (200 ms) and no [freeze] hitch; the first screen's at most
# LF_FIRST_MS (1000: no freeze); the working set's growth per 1,000 titles at most LF_MB_PER_K (MB; 0: not checked). The details
# give every number always, for a before and after.
#   FAKESERVER_BIG_LIBRARY=20000 run-offscreen.ps1 ... -Setting DetailedLogs=true -Script wait:1 -NoA11y -Then tools\gate\checks\4-libflow.ps1
# (NIXIE_LAYOUT the theme.) Dot-sourced by drive.ps1: every name here starts with lf / Lf. ASCII only.
$lfId = if ($env:GATE_ID) { $env:GATE_ID } else { 'libflow' }
$lfTheme = if (Get-Command Get-GateTheme -ErrorAction SilentlyContinue) { Get-GateTheme } elseif ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
# Nixie 1.14.4: LF_LIBRARY the library opened (the Archive of FAKESERVER_BIG_LIBRARY films, else e.g. 'Shows Archive' of FAKESERVER_BIG_SHOWS
# shows on the silo-native profile: Silo's own catalog, its titles real-sized with their pictures); LF_TITLES its size when not the Archive
$lfLibrary = if ($env:LF_LIBRARY) { $env:LF_LIBRARY } else { 'Archive' }
$lfBig = if ($env:LF_TITLES) { [int]$env:LF_TITLES } elseif ($lfLibrary -eq 'Shows Archive' -and $env:FAKESERVER_BIG_SHOWS) { [int]$env:FAKESERVER_BIG_SHOWS } elseif ($env:FAKESERVER_BIG_LIBRARY) { [int]$env:FAKESERVER_BIG_LIBRARY } else { 0 }
$lfDoneLine = 'Library ' + [regex]::Escape($lfLibrary) + ': (\d+) titles in (\d+) requests'
$lfTag = ($lfLibrary -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
$lfMaxMs = if ($env:LF_MAX_MS) { [double]$env:LF_MAX_MS } else { 200 }
$lfMbPerK = if ($null -ne $env:LF_MB_PER_K -and $env:LF_MB_PER_K -ne '') { [double]$env:LF_MB_PER_K } else { 0 }
$lfEvery = if ($env:LF_EVERY_MS) { [int]$env:LF_EVERY_MS } else { 15 }
$lfSeconds = if ($env:LF_SECONDS) { [int]$env:LF_SECONDS } else { 600 }
$lfSettle = if ($env:LF_SETTLE_MS) { [double]$env:LF_SETTLE_MS } else { 1000 }
$lfFirstMs = if ($env:LF_FIRST_MS) { [double]$env:LF_FIRST_MS } else { 1000 }

if (-not ('LfProbe' -as [type])) {
    Add-Type @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
public static class LfProbe {
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  static Thread _thread;
  static volatile bool _run;
  public static List<double> Holds = new List<double>();      // every round trip over 50 ms
  public static List<string> When = new List<string>();       // "the epoch second it began;ms" for each over 100 ms
  public static List<string> Memory = new List<string>();     // "seconds;working set MB;private MB"
  public static double Max, Total;
  public static int Samples, Over100, Over200, Over250, Unanswered;
  public static long WorkingStart, WorkingEnd, WorkingPeak, PrivateStart, PrivateEnd;
  public static void Start(IntPtr hwnd, int pid, int everyMs) {
    uint p; GetWindowThreadProcessId(hwnd, out p);
    if (p != (uint)pid) throw new InvalidOperationException("not the app's window");
    Holds.Clear(); When.Clear(); Memory.Clear(); Max = Total = 0; Samples = Over100 = Over200 = Over250 = Unanswered = 0;
    var proc = Process.GetProcessById(pid);
    proc.Refresh(); WorkingStart = WorkingPeak = proc.WorkingSet64; PrivateStart = proc.PrivateMemorySize64;
    _run = true;
    _thread = new Thread(() => {
      var clock = Stopwatch.StartNew();
      var lastMemory = -1000L;
      while (_run) {
        var sent = clock.Elapsed.TotalMilliseconds;
        var sentAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        IntPtr r;
        var ok = SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero, 0x0002, 10000, out r) != IntPtr.Zero;
        var held = clock.Elapsed.TotalMilliseconds - sent;
        lock (Holds) {
          Samples++; Total += held;
          if (!ok) Unanswered++;
          if (held > Max) Max = held;
          if (held > 50) Holds.Add(Math.Round(held));
          if (held > 100) { Over100++; When.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.000};{1:0}", sentAt, held)); }
          if (held > 200) Over200++;
          if (held > 250) Over250++;
        }
        if (clock.ElapsedMilliseconds - lastMemory >= 250) {
          lastMemory = clock.ElapsedMilliseconds;
          try {
            proc.Refresh();
            var ws = proc.WorkingSet64;
            if (ws > WorkingPeak) WorkingPeak = ws;
            lock (Holds) Memory.Add(string.Format("{0:0.0};{1};{2}", clock.Elapsed.TotalSeconds, ws / 1048576, proc.PrivateMemorySize64 / 1048576));
          } catch { }
        }
        Thread.Sleep(everyMs);
      }
      try { proc.Refresh(); WorkingEnd = proc.WorkingSet64; PrivateEnd = proc.PrivateMemorySize64; } catch { }
    }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "libflow probe" };
    _thread.Start();
  }
  public static void Stop() { _run = false; if (_thread != null) _thread.Join(15000); }
}
"@
}

# a log line's time (epoch seconds), or $null
function Lf-At([string]$Line) {
    $w = [DateTimeOffset]::MinValue
    if ([DateTimeOffset]::TryParse(($Line -split ' \[[A-Z]{3}\] ')[0], [ref]$w)) { $w.ToUnixTimeMilliseconds() / 1000.0 } else { $null }
}
function Lf-LogLines([double]$Since) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
        Get-Content -LiteralPath $_.FullName -Encoding utf8 | ForEach-Object {
            $line = $_ -replace ' \{[\w.-]+ t\d+\}$', ''
            $w = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParse(($line -split ' \[[A-Z]{3}\] ')[0], [ref]$w) -and $w.ToUnixTimeMilliseconds() / 1000.0 -ge $Since) { $line }
        }
    })
}

if ($lfBig -lt 1000) { Check "$lfId [$lfTheme]: the library's size is set (FAKESERVER_BIG_LIBRARY, FAKESERVER_BIG_SHOWS or LF_TITLES; at least 1,000)" $false "it is '$lfBig'"; return }
Start-Sleep -Seconds 3   # (Home's own work settles)
[GC]::Collect()
$lfStart = Get-Epoch
[LfProbe]::Start($script:hwnd, [int]$script:ui.Id, $lfEvery)
try {
    Open-Library $lfLibrary
    # the reader's own line once the last page is in (read from the log file: nothing asked of the window)
    $lfDone = Wait-Until { Lf-LogLines $lfStart | Where-Object { $_ -match $lfDoneLine } | Select-Object -Last 1 } -Seconds $lfSeconds -PollMs 500
    Start-Sleep -Seconds 3
}
finally { [LfProbe]::Stop() }
$lfTook = [Math]::Round((Get-Epoch) - $lfStart, 1)
$lfTitles = if ("$lfDone" -match $lfDoneLine) { [int]$Matches[1] } else { 0 }
$lfRequests = if ($lfTitles) { [int]$Matches[2] } else { 0 }
$lfFreezes = @(Lf-LogLines $lfStart | Where-Object { $_ -match '\[freeze\] (a hitch|the window didn.t answer)' })
# the first screen: up to LF_SETTLE_MS after the first card was made (the app's own line); the load: every hold that began after it
$lfFirstLine = Lf-LogLines $lfStart | Where-Object { $_ -match '\[perf\] library: first card' } | Select-Object -First 1
$lfLoadFrom = $(if ($lfFirstLine) { (Lf-At $lfFirstLine) + $lfSettle / 1000.0 } else { $lfStart })
$lfTimed = @([LfProbe]::When | ForEach-Object { $p = $_ -split ';'; [pscustomobject]@{ At = [double]::Parse($p[0], [Globalization.CultureInfo]::InvariantCulture); Ms = [double]$p[1] } })
$lfLoadHolds = @($lfTimed | Where-Object { $_.At -ge $lfLoadFrom })
$lfFirstHolds = @($lfTimed | Where-Object { $_.At -lt $lfLoadFrom })
$lfLoadMax = [double](@($lfLoadHolds | ForEach-Object { $_.Ms }) + 0 | Measure-Object -Maximum).Maximum
$lfFirstMax = [double](@($lfFirstHolds | ForEach-Object { $_.Ms }) + 0 | Measure-Object -Maximum).Maximum
# a FreezeWatch line in the load (it ended after the load began, and began after it too)
$lfLoadFreezes = @($lfFreezes | Where-Object { $at = Lf-At $_; $ms = if ($_ -match '(answered after|didn.t answer for) (\d+) ms') { [double]$Matches[2] } else { 0 }; $at -and ($at - $ms / 1000.0) -ge $lfLoadFrom })
$lfHolds = @([LfProbe]::Holds | Sort-Object -Descending)
$lfWsStart = [Math]::Round([LfProbe]::WorkingStart / 1MB); $lfWsEnd = [Math]::Round([LfProbe]::WorkingEnd / 1MB); $lfWsPeak = [Math]::Round([LfProbe]::WorkingPeak / 1MB)
$lfPrStart = [Math]::Round([LfProbe]::PrivateStart / 1MB); $lfPrEnd = [Math]::Round([LfProbe]::PrivateEnd / 1MB)
$lfPerK = if ($lfTitles) { [Math]::Round(($lfWsEnd - $lfWsStart) / ($lfTitles / 1000.0), 1) } else { $null }
$lfPeakPerK = if ($lfTitles) { [Math]::Round(($lfWsPeak - $lfWsStart) / ($lfTitles / 1000.0), 1) } else { $null }
$lfMean = if ([LfProbe]::Samples) { [Math]::Round([LfProbe]::Total / [LfProbe]::Samples, 1) } else { 0 }
$lfSummary = [ordered]@{
    theme = $lfTheme; titles = $lfTitles; requests = $lfRequests; seconds = $lfTook
    max_hold_ms = [Math]::Round([LfProbe]::Max); mean_hold_ms = $lfMean; samples = [LfProbe]::Samples
    first_screen_max_ms = $lfFirstMax; load_max_ms = $lfLoadMax; load_over_100 = @($lfLoadHolds).Count; load_freeze_lines = $lfLoadFreezes.Count
    load_from = $(if ($lfFirstLine) { [DateTimeOffset]::FromUnixTimeMilliseconds([long]($lfLoadFrom * 1000)).ToLocalTime().ToString('HH:mm:ss.fff') } else { 'the click (no first-card line)' })
    over_100 = [LfProbe]::Over100; over_200 = [LfProbe]::Over200; over_250 = [LfProbe]::Over250; unanswered = [LfProbe]::Unanswered
    top_holds = @($lfHolds | Select-Object -First 20)
    holds_over_100 = @([LfProbe]::When | ForEach-Object { $p = $_ -split ';'; '{0} {1} ms' -f [DateTimeOffset]::FromUnixTimeMilliseconds([long]([double]$p[0] * 1000)).ToLocalTime().ToString('HH:mm:ss.fff'), $p[1] })
    ws_start_mb = $lfWsStart; ws_end_mb = $lfWsEnd; ws_peak_mb = $lfWsPeak; private_start_mb = $lfPrStart; private_end_mb = $lfPrEnd
    ws_mb_per_1000 = $lfPerK; ws_peak_mb_per_1000 = $lfPeakPerK
    freeze_lines = @($lfFreezes | ForEach-Object { if ($_.Length -gt 400) { $_.Substring(0, 400) } else { $_ } })
}
[IO.File]::WriteAllText((Join-Path $Out "libflow-$lfTag-$($lfTheme.ToLowerInvariant())-$lfBig.json"), (ConvertTo-Json -InputObject $lfSummary -Depth 4), [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllLines((Join-Path $Out "libflow-$lfTag-$($lfTheme.ToLowerInvariant())-$lfBig-memory.csv"), [string[]]@('seconds;working_set_mb;private_mb') + [string[]][LfProbe]::Memory)
$lfDetail = "{0:N0} titles in {1} requests, {2} s; while it loaded the window held {15} ms at most ({16} holds over 100 ms; [freeze] lines {17}); the first screen {18} ms; in all {3} ms at most (mean {4} ms over {5} looks; {6} over 100 ms, {7} over 200 ms; top: {8}); working set {9} to {10} MB (peak {11}): {12} MB per 1,000 titles (peak {13}); [freeze] lines in all {14}" -f `
    $lfTitles, $lfRequests, $lfTook, $lfSummary.max_hold_ms, $lfMean, $lfSummary.samples, $lfSummary.over_100, $lfSummary.over_200, (($lfHolds | Select-Object -First 8) -join ','), $lfWsStart, $lfWsEnd, $lfWsPeak, $lfPerK, $lfPeakPerK, $lfFreezes.Count, `
    $lfLoadMax, @($lfLoadHolds).Count, $lfLoadFreezes.Count, $lfFirstMax
Say "$lfId [$lfTheme]: $lfDetail"
Check "$lfId [$lfTheme]: every page of the $lfLibrary came in ($('{0:N0}' -f $lfBig) titles)" ($lfTitles -ge $lfBig) "$lfDone"
# Nixie 1.14.5: LF_HOLDS=report says the holds without failing on them (the 190,000-title checks: holds the paging doesn't make remain there,
# see LF_LAST_MS and LF_PAGE_MS for what it does make)
if ($env:LF_HOLDS -eq 'report') { Say "$lfId [$lfTheme]: holds reported, not checked (LF_HOLDS=report): the longest $lfLoadMax ms, [freeze] lines $($lfLoadFreezes.Count)" }
else { Check "$lfId [$lfTheme]: while a library of $('{0:N0}' -f $lfBig) loads, the window never holds over $lfMaxMs ms" ($lfTitles -ge $lfBig -and [bool]$lfFirstLine -and $lfLoadMax -le $lfMaxMs -and $lfLoadFreezes.Count -eq 0) $lfDetail }
Check "$lfId [$lfTheme]: its first screen holds the window at most $lfFirstMs ms" ([bool]$lfFirstLine -and $lfFirstMax -le $lfFirstMs -and -not @($lfFreezes | Where-Object { $_ -match 'didn.t answer' }).Count) $lfDetail
# 1.4.1/1.7.5's promises, kept: right after the last page the poster with the keyboard (the first, given it as the library opened)
# still has it and says "n of <every title>" as Narrator reads it (the last page no longer makes the lines again for it)
$lfIds = [System.Windows.Automation.AutomationElementIdentifiers]
$lfKey = Wait-Until {
    $cond = New-Object System.Windows.Automation.PropertyCondition($lfIds::HasKeyboardFocusProperty, $true)
    $el = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond)) | Where-Object { $_.Cached.ControlType -eq [System.Windows.Automation.ControlType]::ListItem } | Select-Object -First 1
    if ($el) {
        $size = [int]$el.GetCurrentPropertyValue($lfIds::SizeOfSetProperty)
        if ($size -eq $lfTitles) { [pscustomobject]@{ Name = $el.Cached.Name; Pos = [int]$el.GetCurrentPropertyValue($lfIds::PositionInSetProperty); Size = $size } }
    }
} -Seconds 10 -PollMs 500
Check "$lfId [$lfTheme]: after the last page the poster with the keyboard says its place of every title" ([bool]$lfKey -and $lfKey.Pos -eq 1) $(if ($lfKey) { "'$($lfKey.Name)': $($lfKey.Pos) of $($lfKey.Size)" } else { "no poster with the keyboard says of $lfTitles" })
if ($lfMbPerK -gt 0) {
    Check "$lfId [$lfTheme]: the working set grows at most $lfMbPerK MB per 1,000 titles while it loads" ($null -ne $lfPerK -and $lfPerK -le $lfMbPerK -and $lfPeakPerK -le 2 * $lfMbPerK) $lfDetail
}
# Nixie 1.14.5 (LF_LAST_MS, LF_PAGE_MS): the app's own work on the window, from its [perf] lines (detailed logging), apart from holds the window
# has for other reasons. In 1.14.4 at 190,000 titles a page's time grew with the library (12 ms a page under 20,000 titles, 50 to 65 ms past
# 150,000: the A to Z read every title again) and the last page held the window 1 to 1.5 s (the Filter menu's lists made from every title).
#   - LF_LAST_MS: "every page in" at most this long on the window;
#   - LF_PAGE_MS: the median of the pages' own times over the last fifth of the library at most this long (a page's work grows with the page,
#     not the library).
if ($env:LF_LAST_MS -or $env:LF_PAGE_MS) {
    $lfPerf = @(Lf-LogLines $lfStart)
    $lfLast = $lfPerf | Where-Object { $_ -match '\[perf\] library: every page in, (\d+) titles: (\d+) ms on the window' } | Select-Object -Last 1
    $lfLastMs = if ("$lfLast" -match ': (\d+) ms on the window') { [double]$Matches[1] } else { $null }
    $lfPages = @($lfPerf | ForEach-Object { if ($_ -match '\[perf\] library page: \d+ titles in \((\d+) in all\), ([\d.]+) ms') { [pscustomobject]@{ All = [int]$Matches[1]; Ms = [double]::Parse($Matches[2], [Globalization.CultureInfo]::InvariantCulture) } } })
    $lfTail = @($lfPages | Where-Object { $_.All -ge 0.8 * $lfBig } | Sort-Object Ms)
    $lfTailMedian = if ($lfTail.Count) { $lfTail[[int][Math]::Floor($lfTail.Count / 2)].Ms } else { $null }
    $lfHead = @($lfPages | Where-Object { $_.All -lt 0.2 * $lfBig -and $_.All -ge 1000 } | Sort-Object Ms)
    $lfHeadMedian = if ($lfHead.Count) { $lfHead[[int][Math]::Floor($lfHead.Count / 2)].Ms } else { $null }
    $lfPerfDetail = "every page in: {0} ms on the window; a page's own time, the median: {1} ms in the first fifth ({2} pages), {3} ms in the last fifth ({4} pages)" -f $(if ($null -ne $lfLastMs) { $lfLastMs } else { 'no line' }), $lfHeadMedian, $lfHead.Count, $lfTailMedian, $lfTail.Count
    Say "$lfId [$lfTheme]: $lfPerfDetail"
    if ($env:LF_LAST_MS) {
        Check "$lfId [$lfTheme]: once every page is in, the app's own work holds the window at most $($env:LF_LAST_MS) ms" ($null -ne $lfLastMs -and $lfLastMs -le [double]$env:LF_LAST_MS) $lfPerfDetail
    }
    if ($env:LF_PAGE_MS) {
        Check "$lfId [$lfTheme]: a page's own work past 80 % of the library is at most $($env:LF_PAGE_MS) ms (the median)" ($null -ne $lfTailMedian -and $lfTail.Count -ge 3 -and $lfTailMedian -le [double]$env:LF_PAGE_MS) $lfPerfDetail
    }
}

# Nixie 1.14.4 (LF_DRAWN=1, Editorial): what the window drew, from the app's own "[perf] library drawn" lines (each says what came since the
# lines before: rows prepared, posters made, posters given a title, pictures asked). In 1.14.3 every page of a Silo library whose titles
# begin with punctuation ('Til Death: among the T titles in Silo's order, among the numbers and signs in Nixie's) re-flowed the grid from its
# first title and made the rows in view anew (10 rows, 160 posters, 320 pictures a page), and each poster asked for two pictures.
#   - after the first screen no page made a row anew (the lines whose time since the lines before lies wholly in the load);
#   - each poster given a title asked for one picture at most (all the lines).
if ($env:LF_DRAWN -eq '1') {
    $lfDrawn = @(Lf-LogLines $lfStart | ForEach-Object {
            if ($_ -match '\[perf\] library drawn since the lines before: rows prepared (\d+), cleared (\d+); posters made (\d+), given a title (\d+); pictures asked (\d+)') {
                [pscustomobject]@{ At = (Lf-At $_); Prepared = [int]$Matches[1]; Made = [int]$Matches[3]; Applied = [int]$Matches[4]; Asked = [int]$Matches[5] }
            }
        } | Sort-Object At)
    $lfLaterRows = 0; $lfLaterPosters = 0; $lfLaterLines = 0
    for ($i = 1; $i -lt $lfDrawn.Count; $i++) {
        if ($lfDrawn[$i - 1].At -ge $lfLoadFrom) { $lfLaterLines++; $lfLaterRows += $lfDrawn[$i].Prepared; $lfLaterPosters += $lfDrawn[$i].Made }
    }
    $lfApplied = [int](@($lfDrawn | ForEach-Object { $_.Applied }) + 0 | Measure-Object -Sum).Sum
    $lfAsked = [int](@($lfDrawn | ForEach-Object { $_.Asked }) + 0 | Measure-Object -Sum).Sum
    $lfDrawnDetail = "{0} [perf] library drawn lines; in the load ({1} of them): rows prepared {2}, posters made {3}; in all: posters given a title {4}, pictures asked {5}" -f $lfDrawn.Count, $lfLaterLines, $lfLaterRows, $lfLaterPosters, $lfApplied, $lfAsked
    Say "$lfId [$lfTheme]: $lfDrawnDetail"
    Check "$lfId [$lfTheme]: after the first screen no page made the rows in view anew" ($lfLaterLines -gt 0 -and $lfLaterRows -eq 0) $lfDrawnDetail
    Check "$lfId [$lfTheme]: each poster given a title asked for one picture at most" ($lfApplied -gt 0 -and $lfAsked -le $lfApplied) $lfDrawnDetail
}
# Nixie 1.14.5 (LF_CARDS=1: Classic, Drive-in, Cinematic, whose grid is an ItemsRepeater of cards): what the grid drew, from the app's own
# "[perf] library cards" lines (each says what came since the lines before, after the layout a change of the grid's titles brought: cards
# made, moved, let go). In 1.14.4 each fold of later pages into the grid's order landed as a reset that made every card in view again, and
# the window held 150 to 260 ms after it. After the first screen (the lines whose time since the lines before lies wholly in the load) the
# cards made are at most LF_CARDS_MOST (12: a page's titles that land among the cards drawn are new cards; a whole screen again is not).
if ($env:LF_CARDS -eq '1') {
    $lfCardsMost = if ($env:LF_CARDS_MOST) { [int]$env:LF_CARDS_MOST } else { 12 }
    $lfCards = @(Lf-LogLines $lfStart | ForEach-Object {
            if ($_ -match '\[perf\] library cards since the lines before: made (\d+), moved (\d+), let go (\d+)') {
                [pscustomobject]@{ At = (Lf-At $_); Made = [int]$Matches[1]; Moved = [int]$Matches[2]; Cleared = [int]$Matches[3] }
            }
        } | Sort-Object At)
    $lfCardLines = 0; $lfCardsMade = 0; $lfCardsMoved = 0; $lfCardsCleared = 0
    for ($i = 1; $i -lt $lfCards.Count; $i++) {
        if ($lfCards[$i - 1].At -ge $lfLoadFrom) { $lfCardLines++; $lfCardsMade += $lfCards[$i].Made; $lfCardsMoved += $lfCards[$i].Moved; $lfCardsCleared += $lfCards[$i].Cleared }
    }
    $lfCardsFirst = [int](@($lfCards | Select-Object -First 1 | ForEach-Object { $_.Made }) + 0 | Measure-Object -Sum).Sum
    $lfCardsDetail = "{0} [perf] library cards lines; in the load ({1} of them): cards made {2}, moved {3}, let go {4}; the first line's made {5}" -f $lfCards.Count, $lfCardLines, $lfCardsMade, $lfCardsMoved, $lfCardsCleared, $lfCardsFirst
    Say "$lfId [$lfTheme]: $lfCardsDetail"
    Check "$lfId [$lfTheme]: after the first screen no fold or page made the cards in view anew (at most $lfCardsMost made)" ($lfCardLines -gt 0 -and $lfCardsMade -le $lfCardsMost) $lfCardsDetail
}
