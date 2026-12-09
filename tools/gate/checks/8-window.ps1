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
#   bars        W-M2: the player's bars from maximised down to 500 x 400: the essentials always there, nothing outside, over or
#               under another control, the seek bar 120 px or more, every action on the bar or in More, and More's items work
#   gamepad     W-M3: a gamepad alone: the D-pad along the bars and up to Back, A presses, the shoulders seek, the triggers the
#               volume, "Skip this every episode?" reached and answered, B closes More's menu and F1's sheet only (the review of
#               wip/1122-window), B out of full screen, off the bars (they hide), shows them, then out of the player
#   pages       W-m2: the season page, the film page, Home, a library and Settings at 1280 x 720, the half, the quarter, 500 x 500
#               and the minimum, 500 x 400 (scrolled through: the controls below the fold too)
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

# ---- the player's bars at every size (W-M2) ---------------------------------------------------------------------------------------
$gwBarIds = @('BackButton', 'VolumeButton', 'StatsButton', 'PreviousButton', 'SkipBackButton', 'PlayPauseButton', 'SkipForwardButton', 'NextButton',
    'SkipPartsButton', 'ChaptersButton', 'SpeedButton', 'QualityButton', 'TracksButton', 'MoreButton', 'FullScreenButton', 'SeekBar')
# the actions that may fold, and the More item that stands for each (its name starts so)
$gwFoldable = [ordered]@{ SkipPartsButton = 'Skip a part'; ChaptersButton = 'Chapters'; SpeedButton = 'Speed'; QualityButton = 'Quality'; TracksButton = 'Audio and subtitles'
    PreviousButton = 'Previous'; NextButton = 'Next'; SkipBackButton = 'Back 10'; SkipForwardButton = 'Forward 10' }
# what a viewer can press or move, as UI Automation types it: a bar control under any of these is covered (Cinematic's tabs over
# Back). UI Automation's FromPoint can't stand in: the video is a child window under the controls, and it answers for the point
$gwTapTypes = @('ControlType.Button', 'ControlType.TabItem', 'ControlType.Slider', 'ControlType.MenuItem', 'ControlType.ListItem', 'ControlType.CheckBox',
    'ControlType.RadioButton', 'ControlType.Edit', 'ControlType.Hyperlink', 'ControlType.ComboBox', 'ControlType.SplitButton')
# the menu items shown now (the window's own System menu item is always there: the caller takes the ones from before away)
function GW-MenuItems { @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.MenuItem' -and -not $_.Cached.IsOffscreen } catch { $false } }) }
# the More menu's items, as shown (opened with a click, read, closed with Esc)
function GW-MoreItems {
    $was = @(GW-MenuItems | ForEach-Object { $_.Cached.Name })
    if (-not (KM-Click 'MoreButton')) { return @() }
    [void](Wait-Until { if (@(GW-MenuItems).Count -gt $was.Count) { $true } } -Seconds 3 -PollMs 150)
    $items = @(GW-MenuItems | ForEach-Object { $_.Cached.Name } | Where-Object { $_ -notin $was })
    [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 500
    $items
}
# in the player: its controls' own element (MpvPlayerControls' peer, there with the bars hidden too) or its bars. The review of
# wip/1122-window: the bars alone turned "left the player" true as soon as they faded (rev-m3 passed with B's way out taken away)
function GW-InPlayer { [bool]((Find-Ui -Id 'MpvControlsView' -OffscreenToo) -or (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -or (Find-Ui -Id 'SeekBar' -OffscreenToo)) }
# out of the player: the page it was opened from is back (the season page's Play: the gate's steps open the episode there) and the
# player is gone
function GW-Left { -not (GW-InPlayer) -and [bool](Find-Ui -Id 'PlayButton' -OffscreenToo) }
function GW-Bars([string]$Case, [int]$X, [int]$Y, [int]$W, [int]$H) {
    $g = GW-Place $X $Y $W $H
    KM-ShowBars; KM-OvMove; Start-Sleep -Milliseconds 900
    $c = [GwWin]::Client($script:hwnd)
    $found = @{}; $taps = @()
    foreach ($e in @([OffscreenUi]::All($script:hwnd, $script:ui.Id))) {
        try {
            $id = $e.Cached.AutomationId
            if ($id -and $gwBarIds -contains $id -and -not $found.ContainsKey($id)) { $found[$id] = $e }
            elseif ($e.Cached.ControlType.ProgrammaticName -in $gwTapTypes -and -not $e.Cached.IsOffscreen -and -not $e.Cached.BoundingRectangle.IsEmpty) { $taps += $e }
        } catch { }
    }
    $rects = @{}
    foreach ($id in $found.Keys) { $r = $found[$id].Cached.BoundingRectangle; if (-not $r.IsEmpty -and $r.Width -gt 0 -and -not $found[$id].Cached.IsOffscreen) { $rects[$id] = $r } }
    $missing = @(@('BackButton', 'SeekBar', 'VolumeButton', 'PlayPauseButton', 'FullScreenButton') | Where-Object { -not $rects.ContainsKey($_) })
    $outside = @(); $over = @(); $hidden = @()
    foreach ($id in $rects.Keys) {
        $r = $rects[$id]
        if ($r.X -lt $c[0] - 1 -or $r.Y -lt $c[1] - 1 -or ($r.X + $r.Width) -gt ($c[0] + $c[2] + 1) -or ($r.Y + $r.Height) -gt ($c[1] + $c[3] + 1)) { $outside += ("{0}@{1:0},{2:0} {3:0}x{4:0}" -f $id, ($r.X - $c[0]), ($r.Y - $c[1]), $r.Width, $r.Height) }
        if ($id -ne 'SeekBar') {
            # drawn where it is with nothing over it: no other control a viewer can press lies across it (a part inside it is its own)
            foreach ($t in $taps) {
                $o = $t.Cached.BoundingRectangle
                if ($o.X -ge $r.X - 1 -and $o.Y -ge $r.Y - 1 -and ($o.X + $o.Width) -le ($r.X + $r.Width + 1) -and ($o.Y + $o.Height) -le ($r.Y + $r.Height + 1)) { continue }
                $ix = [Math]::Min($r.X + $r.Width, $o.X + $o.Width) - [Math]::Max($r.X, $o.X)
                $iy = [Math]::Min($r.Y + $r.Height, $o.Y + $o.Height) - [Math]::Max($r.Y, $o.Y)
                if ($ix -gt 2 -and $iy -gt 2) { $hidden += ("{0} (under {1} '{2}' {3:0}x{4:0} px)" -f $id, $t.Cached.ControlType.ProgrammaticName.Replace('ControlType.', ''), $t.Cached.Name, $ix, $iy) }
            }
        }
    }
    $ids = @($rects.Keys | Where-Object { $_ -ne 'SeekBar' } | Sort-Object)
    for ($i = 0; $i -lt $ids.Count; $i++) {
        for ($j = $i + 1; $j -lt $ids.Count; $j++) {
            $a = $rects[$ids[$i]]; $b = $rects[$ids[$j]]
            $ix = [Math]::Min($a.X + $a.Width, $b.X + $b.Width) - [Math]::Max($a.X, $b.X)
            $iy = [Math]::Min($a.Y + $a.Height, $b.Y + $b.Height) - [Math]::Max($a.Y, $b.Y)
            if ($ix -gt 1 -and $iy -gt 1) { $over += "$($ids[$i]) x $($ids[$j]) ($([int]$ix) px)" }
        }
    }
    $seekW = if ($rects['SeekBar']) { [int]$rects['SeekBar'].Width } else { 0 }
    # every action on the bar or in More
    $more = if ($rects.ContainsKey('MoreButton')) { @(GW-MoreItems) } else { @() }
    $lost = @()
    foreach ($id in $gwFoldable.Keys) {
        if ($rects.ContainsKey($id)) { continue }
        if ($id -in @('PreviousButton', 'NextButton') -and -not (Find-Ui -Id 'PreviousButton' -OffscreenToo) -and -not ($more | Where-Object { $_ -like "$($gwFoldable[$id])*" })) {
            # a film has no Previous and Next: only lost when the item has a queue (an episode: the season's)
            if ($script:gwHasQueue) { $lost += $id }
            continue
        }
        if (-not ($more | Where-Object { $_ -like "$($gwFoldable[$id])*" })) { $lost += $id }
    }
    $ok = $missing.Count -eq 0 -and $outside.Count -eq 0 -and $over.Count -eq 0 -and $hidden.Count -eq 0 -and $seekW -ge 120 -and $lost.Count -eq 0
    $detail = "client $($c[2])x$($c[3]); missing: $(if ($missing) { $missing -join ' ' } else { 'none' }); outside: $(if ($outside) { $outside -join ' ' } else { 'none' }); overlapping: $(if ($over) { $over -join '; ' } else { 'none' }); not hit at their centre: $(if ($hidden) { $hidden -join '; ' } else { 'none' }); seek bar $seekW px; More: $(if ($more) { $more -join ', ' } else { 'not shown' }); lost: $(if ($lost) { $lost -join ' ' } else { 'none' })"
    G4-Check $Case 'every control inside the window, none overlapping or covered, the seek bar 120 px or more, every action on the bar or in More, Back reachable' $ok $detail
    Shot ("w-{0}-bars-{1}" -f $gwTheme.ToLowerInvariant(), ($Case -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant())
    $rects
}

G4-Part 'bars' {
    KM-SetWindowed
    KM-Ready $false
    # an episode with the season after it: Previous and Next are on the bar (or in More)
    $script:gwHasQueue = [bool](Find-Ui -Id 'PreviousButton' -OffscreenToo) -or [bool](Find-Ui -Id 'NextButton' -OffscreenToo)
    $h = GW-Half; $q = GW-Quarter
    $sizes = @(
        @('1280 x 720', 150, 120, 1280, 720), @('1100 x 700', 150, 120, 1100, 700), @('the left half', $h[0], $h[1], $h[2], $h[3]), @('the bottom-right quarter', $q[0], $q[1], $q[2], $q[3]),
        @('800 x 600', 150, 120, 800, 600), @('640 x 520', 150, 120, 640, 520), @('500 x 500', 150, 120, 500, 500), @('the minimum, 500 x 400', 150, 120, 500, 400))
    [void](GW-Max)
    KM-ShowBars; KM-OvMove; Start-Sleep -Milliseconds 900
    $wide = @{}; foreach ($e in @([OffscreenUi]::All($script:hwnd, $script:ui.Id))) { try { $id = $e.Cached.AutomationId; if ($id -eq 'MoreButton' -and -not $e.Cached.IsOffscreen -and -not $e.Cached.BoundingRectangle.IsEmpty) { $wide[$id] = $true } } catch { } }
    G4-Check 'maximised' 'nothing folds at full width (no More button)' (-not $wide['MoreButton']) "More shown: $([bool]$wide['MoreButton'])"
    foreach ($s in $sizes) { [void](GW-Bars $s[0] $s[1] $s[2] $s[3] $s[4]) }

    # an item from More does what its button does: Speed's menu opens (at the narrowest), and nothing else happens
    [void](GW-Place 150 120 500 400)
    KM-ShowBars; KM-OvMove; Start-Sleep -Milliseconds 700
    $gwS0 = [pscustomobject]@{ Pos = KM-Num 'time-pos'; Full = (Get-WindowState $script:hwnd).FullScreen; Paused = KM-Bool 'pause' }
    $opened = $false; $items = @()
    if (KM-Click 'MoreButton') {
        [void](Wait-Until { if (Find-Ui -Name 'Speed' -Type 'MenuItem' -Contains) { $true } } -Seconds 3 -PollMs 150)
        $speed = Find-Ui -Name 'Speed' -Type 'MenuItem' -Contains
        if ($speed) {
            # the menu is a window of its own (a click posted to the player's never reaches it): the item invoked, as Enter on it
            [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($speed))
            $opened = [bool](Wait-Until { if (Find-Ui -Name '1.5' -Type 'MenuItem' -Contains) { $true } } -Seconds 3 -PollMs 150)
            $items = @(GW-MenuItems | ForEach-Object { $_.Cached.Name } | Where-Object { $_ -ne 'System' })
            [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 500
        }
    }
    $gwS1 = [pscustomobject]@{ Pos = KM-Num 'time-pos'; Full = (Get-WindowState $script:hwnd).FullScreen; Paused = KM-Bool 'pause' }
    G4-Check 'More at 500 x 400' 'its Speed item opens the speed menu, and nothing else happens (no full screen, no pause)' ($opened -and $gwS1.Full -eq $gwS0.Full -and $gwS1.Paused -eq $gwS0.Paused -and (GW-InPlayer)) "items: $($items -join ', '); paused $($gwS0.Paused) -> $($gwS1.Paused); full $($gwS0.Full) -> $($gwS1.Full)"
    [void](GW-Place 150 120 1280 720)
}
# ---- a gamepad alone in the player (W-M3) -----------------------------------------------------------------------------------------
$gwPad = @{ A = 0xC3; B = 0xC4; Up = 0xCB; Down = 0xCC; Left = 0xCD; Right = 0xCE; LB = 0xC8; RB = 0xC7; LT = 0xC9; RT = 0xCA }
# a gamepad's press, to the window that has the keyboard (as 6-skip-hide's SH-Vk)
function GW-Pad([string]$Button, [int]$Wait = 450) {
    $t = [KeysMatrix]::FocusWindow($script:hwnd)
    if ($t -eq [IntPtr]::Zero -or [KeysMatrix]::ProcessOf($t) -ne [uint32]$script:ui.Id) { return $false }
    [void][KeysMatrix]::Key($t, $gwPad[$Button], $false, $false, $false, $false)
    Start-Sleep -Milliseconds $Wait
    $true
}
function GW-Pos { $p = KM-Num 'time-pos'; if ($null -eq $p) { -1 } else { [math]::Round($p, 1) } }

G4-Part 'gamepad' {
    KM-SetWindowed
    [void](GW-Place 150 120 960 600)
    KM-Ready $false
    # from the player (the bars hidden): any direction shows them, the keyboard on Play/Pause, and no seek
    [void](KM-OvWaitHidden 8)
    $p0 = GW-Pos
    [void](GW-Pad 'Right' 700)
    $f = KM-FocusName; $p1 = GW-Pos
    G4-Check 'from the player' 'the D-pad shows the bars and puts the keyboard on Play/Pause; no seek' ((KM-Bars) -and $f -eq 'PlayPauseButton' -and [math]::Abs($p1 - $p0) -lt 4) "focus $f; time $p0 -> $p1; bars $(KM-Bars)"

    # along the bar to its right end, then back past Play/Pause to the volume: the keyboard moves, the video doesn't
    $walk = @(); $pa = GW-Pos
    for ($i = 0; $i -lt 10; $i++) { [void](GW-Pad 'Right' 350); $n = KM-FocusName; $walk += $n; if ($n -eq 'FullScreenButton') { break } }
    $pb = GW-Pos
    G4-Check 'D-pad right' 'walks the bar from Play/Pause to Full screen, no seek on the way' ($walk[-1] -eq 'FullScreenButton' -and [math]::Abs($pb - $pa) -lt 6) "walk: $($walk -join ' > '); time $pa -> $pb"
    $walk = @()
    for ($i = 0; $i -lt 14; $i++) { [void](GW-Pad 'Left' 350); $n = KM-FocusName; $walk += $n; if ($n -eq 'VolumeButton') { break } }
    G4-Check 'D-pad left' 'walks back past Play/Pause to the volume' ($walk -contains 'PlayPauseButton' -and $walk[-1] -eq 'VolumeButton') "walk: $($walk -join ' > ')"

    # up to the player's Back (the way out on the bars), through the seek bar
    $walk = @(); $got = $false
    foreach ($b in @('Up', 'Up', 'Up', 'Left', 'Up', 'Left')) { [void](GW-Pad $b 350); $n = KM-FocusName; $walk += $n; if ($n -eq 'BackButton') { $got = $true; break } }
    G4-Check 'D-pad up' 'reaches the player''s Back button' $got "walk: $($walk -join ' > ')"
    $walk = @()
    for ($i = 0; $i -lt 3; $i++) { [void](GW-Pad 'Down' 350); $n = KM-FocusName; $walk += $n; if ($n -ne 'SeekBar' -and $n -ne 'BackButton' -and $n -notlike '*TabItem*') { break } }
    G4-Check 'D-pad down' 'comes back down to the bottom bar' (@($walk | Where-Object { $_ -in $gwBarIds -and $_ -notin @('SeekBar', 'BackButton') }).Count -gt 0) "walk: $($walk -join ' > ')"

    # A on a bar button presses that button (not play and pause): Forward 10 seconds
    for ($i = 0; $i -lt 12 -and (KM-FocusName) -ne 'SkipForwardButton'; $i++) { [void](GW-Pad $(if ($i -lt 6) { 'Right' } else { 'Left' }) 300) }
    $s0 = [pscustomobject]@{ Pos = GW-Pos; Paused = KM-Bool 'pause' }
    [void](GW-Pad 'A' 1200)
    $s1 = [pscustomobject]@{ Pos = GW-Pos; Paused = KM-Bool 'pause' }
    G4-Check 'A on Forward 10 seconds' 'presses it: 10 s on, still playing' ((KM-FocusName) -ne $null -and $s1.Paused -eq $s0.Paused -and ($s1.Pos - $s0.Pos) -ge 8 -and ($s1.Pos - $s0.Pos) -le 14) "focus $(KM-FocusName); time $($s0.Pos) -> $($s1.Pos); paused $($s0.Paused) -> $($s1.Paused)"

    # the shoulders seek 10 s, the triggers change the volume
    $a = GW-Pos; [void](GW-Pad 'LB' 900); $b = GW-Pos; [void](GW-Pad 'RB' 900); $c = GW-Pos
    G4-Check 'the shoulders' 'LB 10 s back, RB 10 s on' (($a - $b) -ge 7 -and ($a - $b) -le 13 -and ($c - $b) -ge 7 -and ($c - $b) -le 13) "time $a -> $b (LB) -> $c (RB)"
    $v0 = KM-Num 'volume'; [void](GW-Pad 'LT' 700); $v1 = KM-Num 'volume'; [void](GW-Pad 'RT' 700); $v2 = KM-Num 'volume'
    G4-Check 'the triggers' 'LT turns the volume down, RT up' ($v1 -lt $v0 -and $v2 -gt $v1) "volume $v0 -> $v1 (LT) -> $v2 (RT)"

    # "Skip this every episode?": the D-pad reaches it, A answers it (Not now), as the other prompts. It asks after the same skip in
    # two episodes (then-keys-matrix's Esc order section sets it up the same way)
    KM-Ready $false
    KM-EscTwoSkips
    [void](KM-Press 'Shift+N')
    [void](Wait-Until { $p = KM-Num 'time-pos'; if ($null -ne $p -and $p -lt 30 -and (GW-InPlayer)) { $true } } -Seconds 20 -PollMs 300)
    Start-Sleep -Seconds 4
    KM-EscTwoSkips
    $q = [bool](Wait-Ui -Id 'SkipSuggestionDetail' -Seconds 14)
    if ($q) {
        KM-HomeKeyboard; Start-Sleep -Milliseconds 400
        $walk = @()
        for ($i = 0; $i -lt 3; $i++) { [void](GW-Pad 'Up' 400); $n = KM-FocusName; $walk += $n; if ($n -like 'SkipSuggestion*') { break } }
        $on = (KM-FocusName) -eq 'SkipSuggestionYes'
        [void](GW-Pad 'Right' 400); $n2 = KM-FocusName
        $st0 = [pscustomobject]@{ Pos = GW-Pos; Paused = KM-Bool 'pause' }
        [void](GW-Pad 'A' 1000)
        $gone = -not (Find-Ui -Id 'SkipSuggestionDetail')
        G4-Check '"Skip this every episode?"' 'Up from the player lands on its Yes, Right on Not now, A answers it there (the card goes; no pause)' ($on -and $n2 -eq 'SkipSuggestionNotNow' -and $gone -and (KM-Bool 'pause') -eq $st0.Paused) "walk: $($walk -join ' > '), then $n2; card gone $gone; paused $($st0.Paused) -> $(KM-Bool 'pause')"
    }
    else { G4-Check '"Skip this every episode?"' 'two skips bring it up (set up)' $false 'the question never came' }

    # The review of wip/1122-window (Major): B is an open menu's or dialog's first. A on More opens its menu, and B closes it only
    # (still in the player, no pause, no full screen); at 640 x 520 More shows in every theme
    [void](GW-Place 150 120 640 520)
    KM-Ready $false
    $walk = @()
    for ($i = 0; $i -lt 12 -and (KM-FocusName) -ne 'MoreButton'; $i++) { [void](GW-Pad $(if ($i -lt 7) { 'Right' } else { 'Left' }) 350); $walk += KM-FocusName }
    $gwM0 = [pscustomobject]@{ Items = @(GW-MenuItems).Count; Full = (Get-WindowState $script:hwnd).FullScreen; Paused = KM-Bool 'pause' }
    [void](GW-Pad 'A' 300)
    $menuUp = [bool](Wait-Until { if (@(GW-MenuItems).Count -gt $gwM0.Items) { $true } } -Seconds 3 -PollMs 150)
    $upItems = @(GW-MenuItems).Count
    [void](GW-Pad 'B' 900)
    $gwM1 = [pscustomobject]@{ Items = @(GW-MenuItems).Count; Full = (Get-WindowState $script:hwnd).FullScreen; Paused = KM-Bool 'pause'; In = GW-InPlayer; Left = GW-Left }
    G4-Check 'A on More, then B' 'A opens More''s menu, B closes it and nothing else (still in the player, no pause, no full screen)' ($menuUp -and $gwM1.Items -le $gwM0.Items -and $gwM1.In -and -not $gwM1.Left -and $gwM1.Full -eq $gwM0.Full -and $gwM1.Paused -eq $gwM0.Paused) "walk: $($walk -join ' > '); menu items $($gwM0.Items) -> $upItems (A) -> $($gwM1.Items) (B); in the player $($gwM1.In), left $($gwM1.Left); full $($gwM0.Full) -> $($gwM1.Full); paused $($gwM0.Paused) -> $($gwM1.Paused); the keyboard on $(KM-FocusName)"
    if ($gwM1.Items -gt $gwM0.Items) { [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 400 }
    if ($gwM1.Left) { G4-Check 'A on More, then B' 'back in the player for the next rows (set up)' $false 'B left the player under the menu'; return }
    [void](GW-Place 150 120 960 600)

    # and F1's sheet over the player, windowed and full screen: B closes the sheet only (it ended full screen, or left the player and
    # stopped the video with the sheet still up)
    foreach ($gwFull in @($false, $true)) {
        $case = if ($gwFull) { 'full screen' } else { 'windowed' }
        KM-Ready $false
        if ($gwFull) { [void](KM-Press 'F'); [void](Wait-WindowState $script:hwnd $true 6); Start-Sleep -Milliseconds 900 }
        $gwF0 = [pscustomobject]@{ Full = (Get-WindowState $script:hwnd).FullScreen; Paused = KM-Bool 'pause' }
        [void](KM-Press 'F1')
        $sheet = [bool](Wait-Until { Find-Ui -Name 'Keyboard shortcuts' } -Seconds 4 -PollMs 150)
        [void](GW-Pad 'B' 1200)
        $gone = -not (Find-Ui -Name 'Keyboard shortcuts')
        $gwF1 = [pscustomobject]@{ Full = (Get-WindowState $script:hwnd).FullScreen; Paused = KM-Bool 'pause'; In = GW-InPlayer; Left = GW-Left }
        G4-Check "F1's sheet, then B ($case)" 'B closes the sheet only: full screen as it was, still in the player, still playing' ($sheet -and $gone -and $gwF1.Full -eq $gwF0.Full -and $gwF1.In -and -not $gwF1.Left -and $gwF1.Paused -eq $gwF0.Paused) "sheet open $sheet, closed after B $gone; full $($gwF0.Full) -> $($gwF1.Full); in the player $($gwF1.In), left $($gwF1.Left); paused $($gwF0.Paused) -> $($gwF1.Paused)"
        if (-not $gone) { [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 500 }
        if ($gwF1.Left) { G4-Check "F1's sheet, then B ($case)" 'back in the player for the next rows (set up)' $false 'B left the player under the sheet'; return }
        KM-SetWindowed
    }

    # B leaves full screen, as Esc
    KM-Ready $false
    [void](KM-Press 'F'); [void](Wait-WindowState $script:hwnd $true 6); Start-Sleep -Milliseconds 900
    $fs = [bool](Get-WindowState $script:hwnd).FullScreen
    [void](GW-Pad 'B' 300); [void](Wait-WindowState $script:hwnd $false 6); Start-Sleep -Milliseconds 900
    G4-Check 'B in full screen' 'leaves full screen, as Esc; the video plays on in the player' ($fs -and -not (Get-WindowState $script:hwnd).FullScreen -and (GW-InPlayer) -and -not (KM-Bool 'pause')) "full screen first $fs; after B: full $((Get-WindowState $script:hwnd).FullScreen), in the player $(GW-InPlayer), paused $(KM-Bool 'pause')"

    # B on the bars: off them, and they hide with it (the review of wip/1122-window: left up, the next B left the player and stopped
    # the video); the next B shows them; only the third leaves the player, as its Back button. The bars' own hide comes 3 s after the
    # last press: the first B's is read well inside that
    KM-ShowBars
    [void](GW-Pad 'Right' 500)
    $onBar = (KM-FocusName) -in $gwBarIds
    [void](GW-Pad 'B' 200)
    $hid = [bool](Wait-Until { if (-not (KM-Bars)) { $true } } -Seconds 1.2 -PollMs 100)
    $f1 = KM-FocusName
    $off = $f1 -notin $gwBarIds -and $hid -and (GW-InPlayer) -and -not (GW-Left)
    [void](GW-Pad 'B' 700)
    $shown = (KM-Bars) -and (GW-InPlayer) -and -not (GW-Left) -and -not (KM-Bool 'pause')
    [void](GW-Pad 'B' 300)
    $left = [bool](Wait-Until { if (GW-Left) { $true } } -Seconds 10 -PollMs 200)
    G4-Check 'B on the bars' 'takes the keyboard off the bars and hides them (still in the player), then shows them, then leaves the player' ($onBar -and $off -and $shown -and $left) "on the bar $onBar; after B: off it and hidden $off (the keyboard on $f1, the bars hid $hid); after the second: shown, still playing $shown; after the third: left the player $left (the season page's Play there; the keyboard then on $(KM-FocusName))"
    Shot "w-$($gwTheme.ToLowerInvariant())-gamepad-left"
}

# ---- the pages at every size (W-m2) -----------------------------------------------------------------------------------------------
# The controls a page must keep inside the window's width and apart (UI Automation gives a clipped control its whole rect, so a cut
# one reaches past the edge): each by automation id or name; of several with one id, the one highest on the page (a card lower down
# can carry the same id: BaseItemDtoCard's PlayButton)
# ('*': every control a viewer can press on the page, below the title bar, each by its automation id or type and name)
function GW-Watched([string[]]$Keys) {
    $c = [GwWin]::Client($script:hwnd)
    $all = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object {
            try { $_.Cached.ControlType.ProgrammaticName -in $gwTapTypes -and -not $_.Cached.IsOffscreen -and -not $_.Cached.BoundingRectangle.IsEmpty -and $_.Cached.BoundingRectangle.Width -gt 0 -and $_.Cached.BoundingRectangle.Y -ge $c[1] + 40 } catch { $false } })
    $got = [ordered]@{}
    if ($Keys -contains '*') {
        foreach ($e in $all) {
            $k = if ($e.Cached.AutomationId) { $e.Cached.AutomationId } else { "$($e.Cached.ControlType.ProgrammaticName.Replace('ControlType.', '')) '$($e.Cached.Name)'" }
            $n = $k; $i = 1; while ($got.Contains($n)) { $i++; $n = "$k#$i" }
            $got[$n] = $e
        }
        return $got
    }
    # a key with a * is every control whose name is like it ('*slide*', Drive-in's 'Feature * of *'); one control is watched once, under
    # the first key that finds it (More info by its id and its name)
    $seen = @{}
    foreach ($k in $Keys) {
        $wild = $k.Contains('*')
        $m = @($all | Where-Object { $_.Cached.AutomationId -eq $k -or $_.Cached.Name -eq $k -or ($wild -and $_.Cached.Name -like $k) } | Sort-Object { $_.Cached.BoundingRectangle.Y })
        if (-not $wild) { $m = @($m | Select-Object -First 1) }
        $i = 0
        foreach ($e in $m) {
            $r = $e.Cached.BoundingRectangle
            $sig = "$($e.Cached.AutomationId)|$($e.Cached.Name)|$([int]$r.X),$([int]$r.Y),$([int]$r.Width),$([int]$r.Height)"
            if ($seen.ContainsKey($sig)) { continue }
            $seen[$sig] = $true
            if ($wild) { $got["$k#$i"] = $e; $i++ } else { $got[$k] = $e }
        }
    }
    $got
}
# one look at the page as it is scrolled now: the watched controls cut by the window's sides, and (not -WidthOnly) over another
function GW-PageView([string[]]$Keys, [string[]]$Apart, [bool]$WidthOnly) {
    $c = [GwWin]::Client($script:hwnd)
    $w = GW-Watched $Keys
    $cut = @(); $over = @()
    foreach ($k in $w.Keys) {
        $r = $w[$k].Cached.BoundingRectangle
        if ($r.X -lt $c[0] - 1 -or ($r.X + $r.Width) -gt ($c[0] + $c[2] + 1)) { $cut += ("{0} x {1:0} to {2:0}" -f $k, ($r.X - $c[0]), ($r.X + $r.Width - $c[0])) }
    }
    # none over another: every pair (Apart: but two parts of the pager, its dots side by side)
    $ks = @($w.Keys)
    for ($i = 0; -not $WidthOnly -and $i -lt $ks.Count; $i++) {
        for ($j = $i + 1; $j -lt $ks.Count; $j++) {
            $a = $ks[$i]; $b = $ks[$j]
            # (Apart) the pager's own parts may touch each other (its dots sit side by side), never anything else
            if ($Apart -and ($Apart -contains ($a -split '#')[0]) -and ($Apart -contains ($b -split '#')[0])) { continue }
            $ra = $w[$a].Cached.BoundingRectangle; $rb = $w[$b].Cached.BoundingRectangle
            $ix = [Math]::Min($ra.X + $ra.Width, $rb.X + $rb.Width) - [Math]::Max($ra.X, $rb.X)
            $iy = [Math]::Min($ra.Y + $ra.Height, $rb.Y + $rb.Height) - [Math]::Max($ra.Y, $rb.Y)
            if ($ix -gt 2 -and $iy -gt 2) { $over += ("{0} x {1} ({2:0}x{3:0} px)" -f $a, $b, $ix, $iy) }
        }
    }
    $shown = ($w.Keys | ForEach-Object { $r = $w[$_].Cached.BoundingRectangle; "{0}@{1:0},{2:0}" -f $_, ($r.X - $c[0]), ($r.Y - $c[1]) }) -join ' '
    [pscustomobject]@{ Seen = @($w.Keys | ForEach-Object { ($_ -split '#')[0] }); Cut = $cut; Over = $over; Shown = $shown; Count = $w.Count }
}
# A page at one size: its controls inside the window's width, none over another, the ones it needs shown, the title bar's account
# button inside. -Scan (the minimum, 500 x 400: the page runs below the fold): looked at from the top to the bottom, each control where
# it scrolls into view
function GW-PageCheck([string]$Page, [string]$Case, [string[]]$Keys, [string[]]$Need = @(), [string[]]$Apart = @(), [switch]$Scan, [switch]$WidthOnly, [int]$AtLeast = 0) {
    Start-Sleep -Milliseconds 900
    $c = [GwWin]::Client($script:hwnd)
    $views = @()
    if ($Scan) {
        foreach ($pct in @(0, 25, 50, 75, 100)) {
            $at = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $pct)
            Start-Sleep -Milliseconds 450
            $views += GW-PageView $Keys $Apart ([bool]$WidthOnly)
            if ($at -lt 0) { break }   # nothing to scroll: one look is all of it
        }
    }
    else { $views += GW-PageView $Keys $Apart ([bool]$WidthOnly) }
    $cut = @($views | ForEach-Object { $_.Cut } | Select-Object -Unique)
    $over = @($views | ForEach-Object { $_.Over } | Select-Object -Unique)
    $seen = @($views | ForEach-Object { $_.Seen } | Select-Object -Unique)
    $most = ($views | Measure-Object -Property Count -Maximum).Maximum
    $missing = @($Need | Where-Object { $_ -notin $seen })
    $acc = GW-RectOf (Find-Ui -Id 'AccountButton')
    $accIn = $acc -and $acc.X -ge $c[0] - 1 -and ($acc.X + $acc.Width) -le ($c[0] + $c[2] + 1) -and $acc.Y -ge $c[1] - 1
    $ok = $cut.Count -eq 0 -and $over.Count -eq 0 -and $missing.Count -eq 0 -and $accIn -and $most -ge $AtLeast
    $what = "its controls inside the window's width$(if (-not $WidthOnly) { ' and none over another' })$(if ($Need) { "; $($Need -join ', ') shown" })$(if ($AtLeast) { "; $AtLeast or more shown" }); the account button inside$(if ($Scan) { '; scrolled top to bottom' })"
    G4-Check "$Page, $Case" $what $ok "client $($c[2])x$($c[3]); cut: $(if ($cut) { $cut -join '; ' } else { 'none' }); over: $(if ($over) { $over -join '; ' } else { 'none' }); missing: $(if ($missing) { $missing -join ' ' } else { 'none' }); account $(if ($acc) { '{0:0},{1:0} {2:0}x{3:0}' -f ($acc.X - $c[0]), ($acc.Y - $c[1]), $acc.Width, $acc.Height } else { 'not found' }); looks $($views.Count), most controls $most; shown (first look): $($views[0].Shown)"
    if ($Scan) { [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0); Start-Sleep -Milliseconds 300 }
    Shot ("w-{0}-{1}-{2}" -f $gwTheme.ToLowerInvariant(), $Page.ToLowerInvariant(), ($Case -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant())
}
# the sizes (the review of wip/1122-window: the minimum is 500 x 400 since W-m3, and pages at it too)
function GW-PageSizes { $h = GW-Half; $q = GW-Quarter; @(@('1280 x 720', 150, 120, 1280, 720), @('the left half', $h[0], $h[1], $h[2], $h[3]), @('the bottom-right quarter', $q[0], $q[1], $q[2], $q[3]), @('500 x 500', 150, 120, 500, 500), @('the minimum, 500 x 400', 150, 120, 500, 400, 'scan')) }
function GW-PageAt([string]$Page, [string[]]$Keys, [string[]]$Need = @(), [string[]]$Apart = @(), [switch]$WidthOnly, [int]$AtLeast = 0) {
    foreach ($s in GW-PageSizes) {
        [void](GW-Place $s[1] $s[2] $s[3] $s[4]); [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
        GW-PageCheck $Page $s[0] $Keys $Need $Apart -Scan:($s.Count -gt 5) -WidthOnly:$WidthOnly -AtLeast $AtLeast
    }
    [void](GW-Place 150 120 1280 720)
}

G4-Part 'pages' {
    KM-SetWindowed
    Key 0xA6   # the Back key leaves the player, to the season page it was opened from
    $season = [bool](Wait-Until { if (GW-Left) { $true } } -Seconds 10 -PollMs 200)
    G4-Check 'the season page' 'the Back key leaves the player to it (set up)' $season "the keyboard on $(KM-FocusName)"
    # the season page (the hunt's list; the review of wip/1122-window put it back): its Play and its season picker
    GW-PageAt 'season' @('PlayButton', 'SeasonPicker') @('PlayButton')
    # the film page: the Audio and Subtitle choosers (Classic, Drive-in, Cinematic) and the title's actions (Editorial's wrap)
    Open-Library $fixture.movie.library
    Open-Card $fixture.movie.name
    $film = [bool](Wait-ItemPage $fixture.movie.name)
    G4-Check 'the film page' 'opens (set up)' $film $fixture.movie.name
    $filmKeys = @('Audio', 'Subtitle', 'TrailerButton', 'WatchedButton', 'FavoriteButton', 'MoreButton')
    $filmNeed = if ($gwTheme -eq 'Editorial') { @('WatchedButton', 'FavoriteButton', 'MoreButton') } else { @('Audio') }
    GW-PageAt 'film' $filmKeys $filmNeed
    # Home: the hero's buttons and its pager apart (the pager lay over More info at 500)
    # (the review round: Drive-in's dots are "Feature n of m", Editorial's hero buttons are its own: the row saw neither, so Drive-in's
    # pager over More info passed; each theme's hero buttons are needed now, and the pager's pause)
    Open-Nav 'Home'
    [void](Wait-Until { if ((Find-Ui -Id 'MoreInfoButton') -or (Find-Ui -Id 'HeroPlayButton')) { $true } } -Seconds 20 -PollMs 200)
    $homePager = @('PauseButton', '*slide*', 'Feature * of *')
    $homeKeys = @('PlayButton', 'MoreInfoButton', 'More info', 'WatchedButton', 'FavoriteButton', 'HeroPlayButton', 'HeroDetailsButton', 'HeroFavoriteButton') + $homePager
    $homeNeed = if ($gwTheme -eq 'Editorial') { @('HeroPlayButton', 'HeroDetailsButton', 'HeroFavoriteButton') } else { @('PlayButton', 'MoreInfoButton', 'PauseButton') }
    GW-PageAt 'Home' $homeKeys $homeNeed -Apart $homePager
    # a library: Sort, its direction, Filter and View, all inside and apart
    Open-Library $fixture.movie.library
    [void](Wait-Until { if (Find-Ui -Id 'FilterButton') { $true } } -Seconds 20 -PollMs 200)
    $libKeys = @('SortButton', 'DirectionButton', 'FilterButton', 'ViewButton')
    GW-PageAt 'library' $libKeys $libKeys
    # Settings (the hunt's list, put back): every control on it inside the window's width (its cards hold controls in controls: no
    # "over another" there)
    $settings = $false
    if (G4-Shell) { try { Open-Nav 'Settings'; $settings = [bool](Wait-Until { if ((GW-Watched @('*')).Count -ge 3) { $true } } -Seconds 15 -PollMs 300) } catch { Say "$(G4-Id): Settings: $_" } }
    G4-Check 'Settings' 'opens (set up)' $settings "the keyboard on $(KM-FocusName)"
    if ($settings) { GW-PageAt 'Settings' @('*') -WidthOnly -AtLeast 3 }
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
