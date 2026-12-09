<#
  Nixie 1.12.2, the basics gate (manifest\monitor2k.psd1): the simulated 2560 x 1440 monitor (the owner: "just simulate 2k").
  run-offscreen.ps1 asks a dev build for a work area (-Monitor 2560x1392, which this entry's NIXIE_HARNESS_MONITOR gives: 1.12.3,
  the real monitor otherwise; NIXIE_HARNESS_WORKAREA in the app), and the dev build's
  hook (ui\FluentFin\Services\HarnessMonitor.cs) maximises the window to it whatever the PC's displays are, so the row checks run
  at the 2560 monitor's size with the monitors off (the PC's only display is then a 1920 x 1080 one). This check says what the
  window got and fails when it isn't the simulated monitor's:
    - opened maximised at the work area (the client area exactly the work area, the window that plus its hidden borders);
    - Home laid out across it: the rows' See all links at its right, as wide as the work area;
    - on each other monitor smaller than the work area (when the PC has one on), maximised there: the same size;
    - restored to 1280 x 720: that size (the hook keeps only a maximised window's size), and maximised again: the work area again.
  Each "the simulated size" needs 96 dpi too (the rows review): on a display scaled to 150 % the same 2560 x 1392 pixels hold a
  layout of 1707 x 928, far narrower than the 2560 monitor's, so the check fails and names the DPI.
  The display's own settings are never touched. Dot-sourced by drive.ps1 (its $script:hwnd, $script:ui, Check, Say, Shot, Find-Ui).
#>

. (Join-Path $PSScriptRoot '..\gate-common.ps1')
$m2Id = if ($env:GATE_ID) { $env:GATE_ID } else { 'monitor2k' }

if (-not ('Mon2k' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class Mon2k {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
  delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, IntPtr rect, IntPtr data);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
  [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr hMon, ref MONITORINFO info);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  // each monitor's work area: left, top, width, height, 1 when primary
  public static List<int[]> WorkAreas() {
    var l = new List<int[]>();
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, r, d) => {
      var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
      if (GetMonitorInfoW(h, ref mi)) l.Add(new[] { mi.rcWork.L, mi.rcWork.T, mi.rcWork.R - mi.rcWork.L, mi.rcWork.B - mi.rcWork.T, (int)(mi.dwFlags & 1) });
      return true;
    }, IntPtr.Zero);
    return l;
  }
  // only this run's Nixie window: placed (restored) at x, y with its size; SWP_NOZORDER | SWP_NOACTIVATE
  public static void Place(IntPtr h, int pid, int x, int y, int w, int hh) {
    uint p; GetWindowThreadProcessId(h, out p); if (p != (uint)pid) throw new InvalidOperationException("not this run's Nixie window");
    SetWindowPos(h, IntPtr.Zero, x, y, w, hh, 0x0004 | 0x0010);
  }
  [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
  // the work area's corner of the monitor the window is on (MONITOR_DEFAULTTONEAREST)
  public static int[] WorkCorner(IntPtr h) {
    var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
    GetMonitorInfoW(MonitorFromWindow(h, 2), ref mi);
    return new[] { mi.rcWork.L, mi.rcWork.T };
  }
}
'@
}

function M2-Size { $s = Get-GateWindowState; $s.Label = 'now'; $s.Client = [GateWindow]::ClientOnScreen($script:hwnd); $s }
function M2-Text($S) {
    "{0}x{1} (client {2}x{3} at {4},{5}{6}, {7} dpi)" -f $S.W, $S.H, $S.ClientW, $S.ClientH, $S.Client[0], $S.Client[1],
        $(if ($S.Simulated) { ', a normal window as the simulated monitor''s maximise' } elseif ($S.Max) { ', maximised' } else { '' }), $S.Dpi
}

$m2Asked = "$env:NIXIE_HARNESS_WORKAREA"
Say "$($m2Id): monitors now: $([OffscreenUi]::Monitors() -join ' | '); the simulated work area asked: $(if ($m2Asked) { $m2Asked } else { 'none' })"
Check "$($m2Id): the run asks the dev build for the simulated monitor (run-offscreen.ps1 -Monitor; NIXIE_HARNESS_WORKAREA)" ($m2Asked -match '^\d+x\d+$') "NIXIE_HARNESS_WORKAREA='$m2Asked'"
if ($m2Asked -notmatch '^(\d+)x(\d+)$') { return }
$m2W = [int]$Matches[1]; $m2H = [int]$Matches[2]
# maximised (on a monitor whose work area is the one asked) or the dev build's simulated maximise, the client area exactly the work
# area, at the corner of the work area of the monitor it is on
# (and at 96 dpi: the 2560 monitor's layout; at another DPI the same pixels hold a narrower one)
function M2-IsAsked($S, [int[]]$Corner) { $S.Max -and $S.ClientW -eq $m2W -and $S.ClientH -eq $m2H -and $S.Client[0] -eq $Corner[0] -and $S.Client[1] -eq $Corner[1] -and [int]$S.Dpi -eq 96 }

# 1. as it opened (ActivationService maximises it), on Home
Open-Nav 'Home'
[void](Wait-Ui -Name 'See all' -Contains -Seconds 20)
Start-Sleep -Seconds 2
$m2Open = M2-Size
$m2Corner = [Mon2k]::WorkCorner($script:hwnd)
Check "$($m2Id): opened maximised as on the simulated monitor (the client area $m2Asked, at the work area's corner $($m2Corner -join ','), 96 dpi)" (M2-IsAsked $m2Open $m2Corner) (M2-Text $m2Open)
# the rows review: said plainly, a scaled display (125 %, 150 %) lays the page out narrower than the 2560 monitor at 100 %
Check "$($m2Id): the window's DPI is 96 (100 %), the 2560 monitor's: at another the simulated pixels hold a narrower layout" ([int]$m2Open.Dpi -eq 96) `
    $(if ([int]$m2Open.Dpi -eq 96) { "96 dpi on $([OffscreenUi]::MonitorOf($script:hwnd))" } else { "$($m2Open.Dpi) dpi ($([int]($m2Open.Dpi * 100 / 96)) %) on $([OffscreenUi]::MonitorOf($script:hwnd)): the $m2Asked pixels hold a $([int]($m2W * 96 / $m2Open.Dpi)) x $([int]($m2H * 96 / $m2Open.Dpi)) layout, not 2560 x 1392" })

# 2. Home laid out across it: the rows' See all links at its right edge (UI Automation's rectangles are on the screen)
$m2Client = [GateWindow]::ClientOnScreen($script:hwnd)
$m2Links = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Hyperlink))) |
    Where-Object { try { $_.Cached.Name -like 'See all*' } catch { $false } })
$m2Right = 0
foreach ($l in $m2Links) { try { $r = $l.Current.BoundingRectangle; if (-not $r.IsEmpty -and $r.Right -gt $m2Right) { $m2Right = $r.Right } } catch {} }
$m2Reach = $m2Right - $m2Client[0]
Check "$($m2Id): Home is laid out across the simulated width (its See all links at the right, at least $([int]($m2W * 0.9)) px in)" ($m2Links.Count -gt 0 -and $m2Reach -ge 0.9 * $m2W) `
    ("{0} See all link(s); the rightmost ends {1} px into the {2} px client area" -f $m2Links.Count, [int]$m2Reach, ($m2Client[2] - $m2Client[0]))
Shot "$m2Id-open"

# the rows review: the simulated window is wider than a 1920 monitor (as with the 2560 monitor off), so part of the page is
# past the display's right edge. There UI Automation must still count the cards as on screen (the row checks leave out what it
# flags off screen), and a click must still land (the dev build's pointer hook): a row's right arrow, past the edge, moves the row
if (-not ('M2Hook' -as [type])) {
    Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class M2Hook {
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  // kind 1 a click, 4 a move, at a screen point; only this run's window
  public static bool Post(IntPtr main, int pid, int kind, int x, int y) {
    uint p; GetWindowThreadProcessId(main, out p); if (p != (uint)pid) throw new InvalidOperationException("not this run's Nixie window");
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)kind, (IntPtr)(long)((uint)(x & 0xFFFF) | ((uint)(y & 0xFFFF) << 16)));
  }
}
"@
}
function M2-PastEdge($A) {
    $edge = $A[0] + $A[2]
    $at = "on the $($A[2])x$($A[3]) monitor at $($A[0]),$($A[1])"
    $ct = [System.Windows.Automation.AutomationElement]::ControlTypeProperty
    $items = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($ct, [System.Windows.Automation.ControlType]::ListItem))))
    $past = @($items | Where-Object { try { $r = $_.Current.BoundingRectangle; -not $r.IsEmpty -and $r.Left -ge $edge } catch { $false } })
    $flagged = @($past | Where-Object { try { $_.Current.IsOffscreen } catch { $true } })
    Check "$($m2Id) [$at]: the cards past the display's right edge (x $edge) are on screen for UI Automation" ($past.Count -gt 0 -and $flagged.Count -eq 0) `
        "$($past.Count) cards drawn past it, $($flagged.Count) flagged off screen$(if ($flagged.Count) { ": '$($flagged[0].Current.Name -replace ',.*$', '')'" })"
    # a row with a card past the edge: the pointer over it, then a click on its right arrow (past the edge too)
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $row = $null
    foreach ($c in $past) {
        for ($e = $walker.GetParent($c); $e; $e = $walker.GetParent($e)) { if ($e.Current.ControlType -eq [System.Windows.Automation.ControlType]::List) { $row = $e; break } }
        if ($row) { break }
    }
    if (-not $row) { Check "$($m2Id) [$at]: a click past the display's right edge lands (a row's right arrow)" $false 'no row with a card past the edge'; return }
    $name = $row.Current.Name; $rr = $row.Current.BoundingRectangle
    $scroller = $null
    for ($e = $row; $e; $e = $walker.GetParent($e)) { $sp = $null; if ($e.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp) -and $sp.Current.HorizontallyScrollable) { $scroller = $sp; break } }
    [void][M2Hook]::Post($script:hwnd, $script:ui.Id, 4, [int]($rr.Left + $rr.Width / 2), [int]($rr.Top + $rr.Height / 2)); Start-Sleep -Milliseconds 600
    $arrow = Find-Ui -Name "Scroll $name right" -Type 'Button'
    $ar = if ($arrow) { $arrow.Current.BoundingRectangle } else { $null }
    $h0 = if ($scroller) { $scroller.Current.HorizontalScrollPercent } else { -1 }
    if ($ar -and -not $ar.IsEmpty) { [void][M2Hook]::Post($script:hwnd, $script:ui.Id, 1, [int]($ar.Left + $ar.Width / 2), [int]($ar.Top + $ar.Height / 2)); Start-Sleep -Milliseconds 1200 }
    $h1 = if ($scroller) { $scroller.Current.HorizontalScrollPercent } else { -1 }
    Check "$($m2Id) [$at]: a click past the display's right edge lands (the dev build's pointer hook on '$name''s right arrow)" ($ar -and -not $ar.IsEmpty -and $ar.Left -ge $edge -and $h1 -gt $h0 + 0.1) `
        "the arrow $(if ($ar -and -not $ar.IsEmpty) { "at $([int]$ar.Left)..$([int]$ar.Right)$(if ($ar.Left -lt $edge) { ', NOT past the edge' })" } else { 'not shown' }); the row $([Math]::Round($h0, 1)) % -> $([Math]::Round($h1, 1)) %"
    Shot "$m2Id-past-edge-$($A[2])x$($A[3])-at-$($A[0])-$($A[1])"
    if ($scroller) { try { $scroller.SetScrollPercent(0, [System.Windows.Automation.ScrollPattern]::NoScroll) } catch { } }
}

# 3. on every other monitor smaller than the work area (with the monitors on), maximised there: the same size
$m2Areas = @([Mon2k]::WorkAreas())
$m2Small = @($m2Areas | Where-Object { $_[4] -eq 0 -and ($_[2] -lt $m2W -or $_[3] -lt $m2H) })
if (-not $m2Small.Count) { Say "$($m2Id): no other monitor smaller than $m2Asked is on (work areas: $(@($m2Areas | ForEach-Object { "$($_[0]),$($_[1]) $($_[2])x$($_[3])$(if ($_[4]) { ' primary' })" }) -join '; '))" }
foreach ($a in $m2Small) {
    [GateWindow]::Restore($script:hwnd, $script:ui.Id); Start-Sleep -Milliseconds 400
    [Mon2k]::Place($script:hwnd, $script:ui.Id, $a[0] + 40, $a[1] + 40, 1200, 800); Start-Sleep -Milliseconds 600
    [GateWindow]::Maximize($script:hwnd, $script:ui.Id); Start-Sleep -Milliseconds 1500
    $s = M2-Size
    Check "$($m2Id) [on the $($a[2])x$($a[3]) monitor at $($a[0]),$($a[1])]: maximised there, the simulated size (from the monitor's work area's corner, 96 dpi)" `
        (M2-IsAsked $s @($a[0], $a[1])) (M2-Text $s)
    Shot "$m2Id-other-$($a[2])x$($a[3])-at-$($a[0])-$($a[1])"
    if ($a[2] -lt $m2W -and (M2-IsAsked $s @($a[0], $a[1]))) { M2-PastEdge $a }
}
if ($m2Small.Count) {
    $p = @($m2Areas | Where-Object { $_[4] -eq 1 })[0]
    [GateWindow]::Restore($script:hwnd, $script:ui.Id); Start-Sleep -Milliseconds 400
    [Mon2k]::Place($script:hwnd, $script:ui.Id, $p[0] + 40, $p[1] + 40, 1200, 800); Start-Sleep -Milliseconds 400
}

# 4. restored to 1280 x 720 (the hook keeps only a maximised window's size), then maximised again
$m2Small720 = Set-GateSize '1280x720'
$m2Small720.Client = [GateWindow]::ClientOnScreen($script:hwnd)
Check "$($m2Id): restored to 1280 x 720, the window is that size (not maximised, not the simulated size)" (-not $m2Small720.Max -and $m2Small720.W -eq 1280 -and $m2Small720.H -eq 720) (M2-Text $m2Small720)
$m2Again = Set-GateSize 'max'
$m2Again.Client = [GateWindow]::ClientOnScreen($script:hwnd)
Check "$($m2Id): maximised again, the simulated monitor's size again" (M2-IsAsked $m2Again ([Mon2k]::WorkCorner($script:hwnd))) (M2-Text $m2Again)
Shot "$m2Id-again"
