# Nixie 1.12.3 (the window stream, Part 2a; the hunt: docs\bughunt\window-2026-12-08.md, never committed), the basics gate: the
# window. The owner (2026-12-06): "there are just issues in windowed mode sometimes so we need to test more for that".
#   run-gate.ps1 ... -Checks window-restart,window-fullscreen,window-edges      (manifest\window.psd1)
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then tools\gate\checks\8-window.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls). Names start with gw / GW-. G4_PARTS picks the parts, run in
# this order when several are named (the gate runs each alone):
#   fullscreen  W-m1: full screen and back by F, Esc, F11, a double click and the button, from maximised, a normal window, the left
#               half's and the bottom-right quarter's snap rectangles, the other monitor (normal and maximised) and through a
#               minimise: the very same rectangle (0 px), maximised state and monitor
#   minsize     W-m3: the window takes a quarter snap of a 1080p screen at 125 % (779 x 418 view pixels, at this PC's 96 dpi) and
#               stops at its minimum, 500 x 400; the player's top and bottom bars don't meet at either
#   restart     W-M1: closed and started again, the window opens as it was: a normal window (two sizes, the left half's snap
#               rectangle), maximised (and restored to its size before), minimised (normal or maximised before), closed in full
#               screen (the rectangle before it), on the other monitor (normal and maximised) and, its saved monitor gone and its
#               place off every screen, on the main monitor inside its work area
#   edges       W-M4's guard: at 1280 x 720, 640 x 520 and 779 x 418, in the player and on Settings (and on the other monitor):
#               every edge and corner resizes (WM_NCHITTEST, asked as Windows asks: the deepest window first), the top bar's blank
#               drags and its buttons click. A DPI change can't be made off-screen (the display's settings are never touched): on a
#               PC with a 100 % and a 150 % monitor it is a hand check (HANDOFF of wip/1122-window)
# Snapping is the rectangle Windows' snap gives (simulated with SetWindowPos), as in the hunt; the PC's monitors are its own.

$script:g4DefaultId = 'window'
. (Join-Path $PSScriptRoot 'g4-common.ps1')
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-ConnectPipe
$gwTheme = Get-GateTheme

if (-not ('GwWin' -as [type])) {
    Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class GwWin {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct MONITORINFOEX { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFOEX i);
  delegate bool MonEnum(IntPtr m, IntPtr dc, ref RECT r, IntPtr d);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonEnum f, IntPtr d);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
  public static int[] Win(IntPtr h) { RECT r; GetWindowRect(h, out r); return new[] { r.L, r.T, r.R - r.L, r.B - r.T }; }
  public static int[] Client(IntPtr h) { RECT c; GetClientRect(h, out c); var p = new POINT(); ClientToScreen(h, ref p); return new[] { p.X, p.Y, c.R - c.L, c.B - c.T }; }
  static MONITORINFOEX Info(IntPtr m) { var i = new MONITORINFOEX(); i.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)); GetMonitorInfoW(m, ref i); return i; }
  // the window's monitor: its device name, then its work area (x, y, w, h)
  public static string Device(IntPtr h) { return Info(MonitorFromWindow(h, 2)).szDevice; }
  public static int[] Work(IntPtr h) { var i = Info(MonitorFromWindow(h, 2)); return new[] { i.rcWork.L, i.rcWork.T, i.rcWork.R - i.rcWork.L, i.rcWork.B - i.rcWork.T }; }
  // every monitor: device, work x, y, w, h, primary (1/0)
  public static List<object[]> Monitors() {
    var l = new List<object[]>();
    MonEnum f = (IntPtr m, IntPtr dc, ref RECT r, IntPtr d) => { var i = Info(m); l.Add(new object[] { i.szDevice, i.rcWork.L, i.rcWork.T, i.rcWork.R - i.rcWork.L, i.rcWork.B - i.rcWork.T, i.dwFlags & 1 }); return true; };
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, f, IntPtr.Zero);
    GC.KeepAlive(f);
    return l;
  }
  static int Ask(IntPtr h, int x, int y) { return (int)SendMessage(h, 0x84, IntPtr.Zero, (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF))); }
  // WM_NCHITTEST as Windows asks it: the deepest window under the point first, then its parents while they answer HTTRANSPARENT;
  // -100 + the top window's answer when the point isn't over one of its windows
  public static int Hit(IntPtr top, int x, int y) {
    var p = new POINT { X = x, Y = y };
    var w = WindowFromPoint(p);
    if (w == IntPtr.Zero || GetAncestor(w, 2) != top) { return -100 + Ask(top, x, y); }
    for (int i = 0; i < 8 && w != IntPtr.Zero; i++) { int r = Ask(w, x, y); if (r != -1 || w == top) { return r; } w = GetParent(w); }
    return Ask(top, x, y);
  }
}
"@
}

# ---- the window ---------------------------------------------------------------------------------------------------------------
function GW-Geo {
    $w = [GwWin]::Win($script:hwnd)
    [pscustomobject]@{
        Rect = "$($w[0]),$($w[1]) $($w[2])x$($w[3])"; R = $w; Zoomed = [GwWin]::IsZoomed($script:hwnd); Iconic = [GwWin]::IsIconic($script:hwnd)
        Full = [bool](Get-WindowState $script:hwnd).FullScreen; Device = [GwWin]::Device($script:hwnd); Work = [GwWin]::Work($script:hwnd)
    }
}
function GW-Desc($G) { "$($G.Rect)$(if ($G.Zoomed) { ', maximised' })$(if ($G.Iconic) { ', minimised' })$(if ($G.Full) { ', full screen' }) on $($G.Device)" }
function GW-Same($A, $B) { $A.Rect -eq $B.Rect -and $A.Zoomed -eq $B.Zoomed -and $A.Device -eq $B.Device -and -not $B.Full -and -not $B.Iconic }
# a normal window at x, y, w x h (restored first when maximised or minimised)
function GW-Place([int]$X, [int]$Y, [int]$W, [int]$H) {
    if ([GwWin]::IsZoomed($script:hwnd) -or [GwWin]::IsIconic($script:hwnd)) { [void][GwWin]::ShowWindow($script:hwnd, 9); Start-Sleep -Milliseconds 700 }
    [void][GwWin]::SetWindowPos($script:hwnd, [IntPtr]::Zero, $X, $Y, $W, $H, 0x14)
    Start-Sleep -Milliseconds 1100
    GW-Geo
}
function GW-Max { [void][GwWin]::ShowWindow($script:hwnd, 3); Start-Sleep -Milliseconds 1100; GW-Geo }
$gwMonitors = @([GwWin]::Monitors())
$gwMain = @($gwMonitors | Where-Object { $_[5] -eq 1 })[0]
$gwOther = @($gwMonitors | Where-Object { $_[5] -ne 1 }) | Select-Object -First 1
Say "$(G4-Id): theme $gwTheme; monitors $(($gwMonitors | ForEach-Object { "$($_[0]) work $($_[1]),$($_[2]) $($_[3])x$($_[4])$(if ($_[5]) { ' (main)' })" }) -join '; ')"
# the snap rectangles on the main monitor (Windows' own: the invisible borders stand out 7 px left, right and below)
function GW-Half { @(($gwMain[1] - 7), $gwMain[2], ([int]($gwMain[3] / 2) + 14), ($gwMain[4] + 7)) }
function GW-Quarter { @(($gwMain[1] + [int]($gwMain[3] / 2) - 7), ($gwMain[2] + [int]($gwMain[4] / 2)), ([int]($gwMain[3] / 2) + 14), ([int]($gwMain[4] / 2) + 7)) }

# ---- full screen ----------------------------------------------------------------------------------------------------------------
function GW-Full([string]$How, [bool]$On) {
    switch ($How) {
        'F' { [void](KM-Press 'F') }
        'Esc' { [void](KM-Press 'Esc') }
        'F11' { [void](KM-Press 'F11') }
        'double click' { $p = KM-VideoPoint; [void](KM-Click -At $p -Double) }
        'button' { KM-ShowBars; [void](KM-Click 'FullScreenButton') }
    }
    $st = @(Wait-WindowState $script:hwnd $On 8) | Where-Object { $_ -and $_.PSObject.Properties['FullScreen'] } | Select-Object -Last 1
    Start-Sleep -Milliseconds 1500   # the reveal, and the window put back after it
    [bool]$st.FullScreen
}
function GW-RoundTrip([string]$Case, [string]$InBy, [string]$OutBy) {
    KM-Ready $false
    $gwWas = GW-Geo
    $gwIn = GW-Full $InBy $true
    $mid = GW-Geo
    $gwOut = -not (GW-Full $OutBy $false)
    $after = GW-Geo
    G4-Check $Case "full screen by $InBy, then out by ${OutBy}: the very same rectangle, maximised state and monitor (0 px)" ($gwIn -and $gwOut -and (GW-Same $gwWas $after)) "before $(GW-Desc $gwWas); full screen: $gwIn ($($mid.Rect)); after $(GW-Desc $after)"
    Shot ("w-{0}-{1}" -f $gwTheme.ToLowerInvariant(), ($Case -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant())
}

G4-Part 'fullscreen' {
    [void](GW-Max)
    GW-RoundTrip 'maximised' 'F' 'Esc'
    [void](GW-Place 150 120 1280 720)
    GW-RoundTrip 'a normal 1280 x 720 window' 'F' 'Esc'
    [void](GW-Place 150 120 1280 720)
    GW-RoundTrip 'a normal 1280 x 720 window, F11' 'F11' 'F11'
    $h = GW-Half; [void](GW-Place $h[0] $h[1] $h[2] $h[3])
    GW-RoundTrip 'the left half (its snap rectangle)' 'F' 'Esc'
    $h = GW-Half; [void](GW-Place $h[0] $h[1] $h[2] $h[3])
    GW-RoundTrip 'the left half, a double click' 'double click' 'double click'
    $q = GW-Quarter; [void](GW-Place $q[0] $q[1] $q[2] $q[3])
    GW-RoundTrip 'the bottom-right quarter (its snap rectangle)' 'F' 'Esc'
    $q = GW-Quarter; [void](GW-Place $q[0] $q[1] $q[2] $q[3])
    GW-RoundTrip 'the bottom-right quarter, the button' 'button' 'Esc'
    # minimised while full screen, restored: still full screen; then out: the rectangle before it
    $q = GW-Quarter; [void](GW-Place $q[0] $q[1] $q[2] $q[3])
    KM-Ready $false
    $gwWas = GW-Geo
    $gwIn = GW-Full 'F' $true
    [void][GwWin]::ShowWindow($script:hwnd, 6); Start-Sleep -Milliseconds 1500
    [void][GwWin]::ShowWindow($script:hwnd, 9); [void][GwWin]::SetForegroundWindow($script:hwnd); Start-Sleep -Milliseconds 1500
    $mid = GW-Geo
    $gwOut = -not (GW-Full 'Esc' $false)
    $after = GW-Geo
    G4-Check 'the quarter, full screen, minimised and restored' 'still full screen after the restore, then Esc: the very same rectangle' ($gwIn -and $mid.Full -and $gwOut -and (GW-Same $gwWas $after)) "before $(GW-Desc $gwWas); restored $(GW-Desc $mid); after $(GW-Desc $after)"
    if ($gwOther) {
        [void](GW-Place ($gwOther[1] + 120) ($gwOther[2] + 100) 1280 720)
        $g = GW-Geo
        G4-Check 'the other monitor' 'the window is there' ($g.Device -eq $gwOther[0]) (GW-Desc $g)
        GW-RoundTrip 'the other monitor, a normal window' 'F' 'Esc'
        [void](GW-Max)
        GW-RoundTrip 'the other monitor, maximised' 'F' 'Esc'
        [void](GW-Place 150 120 1280 720)
    }
    else { Say "$(G4-Id): one monitor: the other monitor's round trips are left out" }
}

# ---- the minimum ----------------------------------------------------------------------------------------------------------------
# the player's top band (its Back) and its bottom bar (the seek bar, Play/Pause): one above the other, both inside the window
function GW-BarsApart([string]$Case) {
    KM-ShowBars; Start-Sleep -Milliseconds 500
    $c = [GwWin]::Client($script:hwnd)
    $rects = @{}
    foreach ($id in @('BackButton', 'SeekBar', 'PlayPauseButton')) {
        $e = Find-Ui -Id $id
        if ($e) { $r = [OffscreenUi]::RectOf($e); if (-not $r.IsEmpty -and $r.Width -gt 0) { $rects[$id] = $r } }
    }
    $have = $rects.ContainsKey('BackButton') -and $rects.ContainsKey('SeekBar') -and $rects.ContainsKey('PlayPauseButton')
    $apart = $have -and ($rects['BackButton'].Bottom -le $rects['SeekBar'].Top) -and ($rects['BackButton'].Bottom -le $rects['PlayPauseButton'].Top)
    $inside = $have -and @($rects.Values | Where-Object { $_.Top -lt $c[1] - 1 -or $_.Bottom -gt $c[1] + $c[3] + 1 }).Count -eq 0
    $desc = ($rects.Keys | Sort-Object | ForEach-Object { $r = $rects[$_]; "{0} y {1:0} to {2:0}" -f $_, ($r.Top - $c[1]), ($r.Bottom - $c[1]) }) -join ', '
    G4-Check $Case 'the player''s Back above its seek bar and Play/Pause, all inside the window' ($apart -and $inside) "client $($c[2])x$($c[3]); $desc"
    Shot ("w-{0}-{1}" -f $gwTheme.ToLowerInvariant(), ($Case -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant())
}

G4-Part 'minsize' {
    KM-Ready $false
    # a quarter of a 1080p screen at 125 %: (1920 / 2 + 14) / 1.25 x ((1080 - 60) / 2 + 7) / 1.25 view pixels, here at 96 dpi
    $g = GW-Place 960 500 779 418
    G4-Check 'a quarter snap at 125 % (779 x 418 view pixels)' 'the window takes it as asked' ($g.R[2] -eq 779 -and $g.R[3] -eq 418) (GW-Desc $g)
    GW-BarsApart 'a quarter snap at 125 % (779 x 418 view pixels)'
    $g = GW-Place 150 120 500 300
    G4-Check 'asked for 500 x 300' 'the window stops at its minimum, 500 x 400' ($g.R[2] -eq 500 -and $g.R[3] -eq 400) (GW-Desc $g)
    GW-BarsApart 'the minimum, 500 x 400'
    [void](GW-Place 150 120 1280 720)
}

# ---- the restart ------------------------------------------------------------------------------------------------------------------
function GW-Restart([string]$Case) {
    $r = G4-Restart $Case
    Start-Sleep -Milliseconds 1200
    if ($r.Code -ne 0) { G4-Check $Case 'closed cleanly (exit code 0)' $false "exit $($r.Code)" }
    GW-Geo
}
function GW-Opens([string]$Case, [string]$What, $gwWas, [scriptblock]$Ok) {
    $after = GW-Restart $Case
    G4-Check $Case $What ([bool](& $Ok $gwWas $after)) "closed $(GW-Desc $gwWas) | opened $(GW-Desc $after)"
    Shot ("w-restart-{0}" -f ($Case -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant())
    $after
}
$gwSame = { param($b, $a) GW-Same $b $a }

G4-Part 'restart' {
    # closed in full screen (the player): the rectangle before it, not full screen
    if (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) {
        [void](GW-Place 150 120 1280 720)
        KM-Ready $false
        $gwWas = GW-Geo
        $gwIn = GW-Full 'F' $true
        G4-Check 'closed in full screen' 'full screen first' $gwIn (GW-Desc (GW-Geo))
        [void](GW-Opens 'closed in full screen' 'it opens as the window it was before full screen, not full screen' $gwWas $gwSame)
    }
    else { G4-Check 'closed in full screen' 'the player is open to start from' $false 'no player (run it after the play step)' }

    $b = GW-Place 210 160 1280 760
    [void](GW-Opens 'a normal 1280 x 760 window at 210,160' 'it opens at the same size and place, not maximised' $b $gwSame)
    $b = GW-Place 600 300 900 600
    [void](GW-Opens 'a normal 900 x 600 window at 600,300' 'it opens at the same size and place, not maximised' $b $gwSame)
    $h = GW-Half; $b = GW-Place $h[0] $h[1] $h[2] $h[3]
    [void](GW-Opens 'the left half (its snap rectangle)' 'it opens there, to the pixel' $b $gwSame)

    # maximised from 900 x 600 at 600,300: maximised on the main monitor, and Restore gives that window back
    [void](GW-Place 600 300 900 600)
    $b = GW-Max
    $a = GW-Opens 'maximised on the main monitor' 'it opens maximised on the same monitor' $b { param($x, $y) $y.Zoomed -and $y.Device -eq $x.Device -and -not $y.Full }
    # and again, never restored in between: the window it goes back to is still the one before maximising (the first build kept
    # a default one after a start that opened maximised)
    $a = GW-Opens 'maximised, a second restart' 'it opens maximised on the same monitor again' $a { param($x, $y) $y.Zoomed -and $y.Device -eq $x.Device -and -not $y.Full }
    [void][GwWin]::ShowWindow($script:hwnd, 9); Start-Sleep -Milliseconds 1100
    $r = GW-Geo
    G4-Check 'maximised on the main monitor' 'Restore after two restarts gives the window it was before maximising (600,300 900 x 600)' ($r.Rect -eq '600,300 900x600' -and -not $r.Zoomed) (GW-Desc $r)

    # minimised, from a normal window and from maximised: never opens minimised
    $b = GW-Place 300 200 1000 640
    [void][GwWin]::ShowWindow($script:hwnd, 6); Start-Sleep -Milliseconds 1000
    [void](GW-Opens 'minimised from a normal 1000 x 640 window' 'it opens as that normal window, not minimised' $b $gwSame)
    $b = GW-Max
    [void][GwWin]::ShowWindow($script:hwnd, 6); Start-Sleep -Milliseconds 1000
    [void](GW-Opens 'minimised from maximised' 'it opens maximised, not minimised' $b { param($x, $y) $y.Zoomed -and $y.Device -eq $x.Device -and -not $y.Iconic })

    if ($gwOther) {
        $b = GW-Place ($gwOther[1] + 100) ($gwOther[2] + 80) 1200 700
        [void](GW-Opens 'a normal window on the other monitor' 'it opens there at the same size and place' $b $gwSame)
        $b = GW-Max
        [void](GW-Opens 'maximised on the other monitor' 'it opens maximised on that monitor' $b { param($x, $y) $y.Zoomed -and $y.Device -eq $x.Device -and $y.Device -eq $gwOther[0] })
    }
    else { Say "$(G4-Id): one monitor: the other monitor's restarts are left out" }

    # its monitor gone and its place off every screen: the settings file says so, between the close and the start
    $b = GW-Place 300 200 1000 640
    $old = $script:ui
    [OffscreenUi]::Close($script:hwnd, $old.Id)
    [void](Wait-Until { $old.Refresh(); if ($old.HasExited) { $true } } -Seconds $CloseSeconds -PollMs 50)
    $gwFile = Join-Path $DataDir 'LocalSettings.json'
    $gwSettings = Get-Content -LiteralPath $gwFile -Raw -Encoding utf8 | ConvertFrom-Json
    $gwKept = $gwSettings.WindowPlacement
    $gwWasKept = [bool]$gwKept -and "$($gwKept.X),$($gwKept.Y) $($gwKept.Width)x$($gwKept.Height)" -eq $b.Rect
    G4-Check 'its monitor gone' 'the close kept the window''s place in the app''s settings' $gwWasKept "kept: $(if ($gwKept) { "$($gwKept.X),$($gwKept.Y) $($gwKept.Width)x$($gwKept.Height) on $($gwKept.Monitor)" } else { 'nothing' })"
    if ($gwKept) {
        $gwKept.Monitor = '\\.\DISPLAY99'; $gwKept.X = 30000; $gwKept.Y = 30000; $gwKept.WorkX = 29000; $gwKept.WorkY = 29000
        [IO.File]::WriteAllText($gwFile, ($gwSettings | ConvertTo-Json -Depth 20), [Text.UTF8Encoding]::new($false))
    }
    $script:navPane = $null; $script:hwnd = [IntPtr]::Zero
    Start-App 'gw_gone_window_ms'
    [void](G4-WaitPage)
    Start-Sleep -Milliseconds 1200
    $a = GW-Geo
    $wk = [GwWin]::Work($script:hwnd)
    $inside = $a.R[0] -ge $wk[0] - 8 -and $a.R[1] -ge $wk[1] -and ($a.R[0] + $a.R[2]) -le ($wk[0] + $wk[2] + 8) -and ($a.R[1] + $a.R[3]) -le ($wk[1] + $wk[3] + 8)
    G4-Check 'its monitor gone' 'it opens on the main monitor, inside its work area, at its size, not maximised' ($a.Device -eq $gwMain[0] -and $inside -and $a.R[2] -eq 1000 -and $a.R[3] -eq 640 -and -not $a.Zoomed) "opened $(GW-Desc $a); the main monitor's work area $($wk -join ',')"
    Shot 'w-restart-its-monitor-gone'
}

# ---- the edges ----------------------------------------------------------------------------------------------------------------------
$gwHtNames = @{ 0 = 'nowhere'; 1 = 'client'; 2 = 'caption'; 8 = 'min'; 9 = 'max'; 10 = 'left'; 11 = 'right'; 12 = 'top'; 13 = 'topleft'; 14 = 'topright'; 15 = 'bottom'; 16 = 'bottomleft'; 17 = 'bottomright'; 20 = 'close'; -1 = 'transparent' }
function GW-Ht([int]$X, [int]$Y) {
    $v = [GwWin]::Hit($script:hwnd, $X, $Y)
    if ($v -lt -50) { $v += 100; return "not ours (the window says $(if ($gwHtNames.ContainsKey($v)) { $gwHtNames[$v] } else { $v }))" }
    if ($gwHtNames.ContainsKey($v)) { $gwHtNames[$v] } else { "$v" }
}
function GW-RectOf($Element) { if ($Element) { $r = [OffscreenUi]::RectOf($Element); if (-not $r.IsEmpty -and $r.Width -gt 0) { return $r } }; $null }
function GW-Edges([string]$Where, [int]$W, [int]$H, [int]$X = 210, [int]$Y = 160) {
    $g = GW-Place $X $Y $W $H
    Start-Sleep -Milliseconds 700
    $wr = $g.R; $c = [GwWin]::Client($script:hwnd)
    $x0 = $c[0]; $y0 = $c[1]; $cw = $c[2]
    $pts = [ordered]@{
        'the top edge, left' = @(($x0 + 30), ($y0 + 1), 'top'); 'the top edge, middle' = @(($x0 + [int]($cw / 2)), ($y0 + 1), 'top')
        'the top-left corner' = @(($wr[0] + 2), ($wr[1] + 2), 'topleft'); 'the top-right corner' = @(($wr[0] + $wr[2] - 3), ($wr[1] + 2), @('topright', 'close'))
        'the left edge' = @(($wr[0] + 3), ($wr[1] + [int]($wr[3] / 2)), 'left'); 'the right edge' = @(($wr[0] + $wr[2] - 3), ($wr[1] + [int]($wr[3] / 2)), 'right')
        'the bottom edge' = @(($wr[0] + [int]($wr[2] / 2)), ($wr[1] + $wr[3] - 3), 'bottom'); 'the bottom-left corner' = @(($wr[0] + 3), ($wr[1] + $wr[3] - 3), 'bottomleft')
        'the bottom-right corner' = @(($wr[0] + $wr[2] - 3), ($wr[1] + $wr[3] - 3), 'bottomright')
    }
    if ($Where -like 'the player*') {
        # the player's 48 px band drags, all of it
        $pts['the band, middle'] = @(($x0 + [int]($cw / 2)), ($y0 + 20), 'caption')
        $pts['the band, a third in'] = @(($x0 + [int]($cw / 3)), ($y0 + 20), 'caption')
    }
    else {
        # the bar's parts click (passthrough), its blank drags: between the search box and the account, else between the tabs and the search box
        $acc = GW-RectOf (Find-Ui -Id 'AccountButton')
        $search = GW-RectOf (Find-Ui -Name 'Search' -Type 'Edit' -Contains)
        if (-not $search) { $search = GW-RectOf (Find-Ui -Name 'Search' -Type 'Button') }
        $tabs = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.TabItem' -and -not $_.Cached.IsOffscreen -and $_.Cached.BoundingRectangle.Y -lt $y0 + 48 } catch { $false } } | ForEach-Object { $_.Cached.BoundingRectangle })
        if ($acc) { $pts['the bar, the account'] = @([int]($acc.X + $acc.Width / 2), [int]($acc.Y + $acc.Height / 2), 'client'); $pts['the top edge, over the account'] = @([int]($acc.X + $acc.Width / 2), ($y0 + 1), 'top') }
        if ($search) { $pts['the bar, search'] = @([int]($search.X + $search.Width / 2), [int]($search.Y + $search.Height / 2), 'client'); $pts['the top edge, over search'] = @([int]($search.X + $search.Width / 2), ($y0 + 1), 'top') }
        if ($tabs.Count) { $t = $tabs | Sort-Object X | Select-Object -First 1; $pts['the bar, a tab'] = @([int]($t.X + $t.Width / 2), [int]($t.Y + $t.Height / 2), 'client') }
        $blank = $null
        if ($acc -and $search -and ($acc.X - $search.Right) -ge 16) { $blank = [int](($search.Right + $acc.X) / 2) }
        elseif ($search -and $tabs.Count) { $end = ($tabs | ForEach-Object { $_.Right } | Measure-Object -Maximum).Maximum; if (($search.X - $end) -ge 16) { $blank = [int](($end + $search.X) / 2) } }
        if ($blank) { $pts['the bar, its blank'] = @($blank, ($y0 + 24), 'caption') } else { Say "$(G4-Id): $Where at ${W}x${H}: no blank of 16 px in the bar to drag" }
    }
    $bad = @(); $all = @()
    foreach ($k in $pts.Keys) {
        $ht = GW-Ht $pts[$k][0] $pts[$k][1]
        $want = @($pts[$k][2])
        $all += "${k}: $ht"
        if ($ht -notin $want) { $bad += "$k ($ht, not $($want -join '/'))" }
    }
    G4-Check "$Where, ${W} x ${H}" 'every edge and corner resizes; the bar''s blank drags and its buttons click' ($bad.Count -eq 0) ("wrong: {0} | {1}" -f $(if ($bad) { $bad -join '; ' } else { 'none' }), ($all -join '; '))
}

G4-Part 'edges' {
    if (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) {
        KM-SetWindowed
        foreach ($s in @(@(1280, 720), @(640, 520), @(779, 418))) { GW-Edges 'the player' $s[0] $s[1] }
        Key 0xA6   # the Back key leaves the player
        [void](Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton' -OffscreenToo)) { $true } } -Seconds 15 -PollMs 200)
        Start-Sleep -Milliseconds 1200
    }
    if (G4-Shell) {
        try { Open-Nav 'Settings'; $script:page = 'settings'; Start-Sleep -Seconds 2 } catch { Say "$(G4-Id): Settings: $_" }
    }
    foreach ($s in @(@(1280, 720), @(640, 520), @(779, 418))) { GW-Edges 'a page' $s[0] $s[1] }
    if ($gwOther) { GW-Edges 'a page on the other monitor' 1280 720 ($gwOther[1] + 120) ($gwOther[2] + 100) }
    [void](GW-Place 150 120 1280 720)
}
