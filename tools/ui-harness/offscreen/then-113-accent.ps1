# Nixie 1.13: Settings > Appearance > Accent color, as drawn. Picks a swatch in Settings (UI Automation's Select on the
# "Accent color" list), then reads what PrintWindow draws (composition included): the top bar's picked tab (its line), the
# player bar's Play/Pause (its fill) and the seek bar's played part each take the swatch's colour; "Theme's own" puts them
# back; the swatch picked again survives a restart (the relaunch step). With ACCENT_SWITCH=1, also a layout theme switch:
# the other theme shows its own choice (Theme's own) and the swatch comes back with the first theme.
#   run-offscreen.ps1 ... -Script home -NoA11y -Setting LayoutTheme=Classic -Then offscreen\then-113-accent.ps1
# accent-gate.ps1 runs it in the four layout themes. Dot-sourced by drive.ps1 after the steps. Every name here starts with Ac.
# ACCENT_SWATCH (default Teal): the swatch picked; ACCENT_SHOTS: a folder the player shot (swatch on, bar up) is copied to, as
# <theme>-<swatch>-player.png. Rows: <Out>\accent\accent.json. A colour counts by its hue (HSV, saturated and not dark): the
# chosen swatch's against the theme's own pink, so glows, DPI and the exact ramp step don't matter.

$acSwatch = if ($env:ACCENT_SWATCH) { $env:ACCENT_SWATCH } else { 'Teal' }
$acHex = @{ Red = 'E5484D'; Orange = 'F76B15'; Amber = 'FFB224'; Green = '30A46C'; Teal = '12A594'; Blue = '3E63DD'; Violet = '8E4EC6'; Pink = 'D6409F' }[$acSwatch]
if (-not $acHex) { throw "ACCENT_SWATCH: no swatch '$acSwatch'" }
$acDir = Join-Path $Out 'accent'
New-Item -ItemType Directory -Force $acDir | Out-Null
$acRows = New-Object System.Collections.ArrayList
$acSettings = Join-Path $DataDir 'LocalSettings.json'

if (-not ('AccentProbe' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class AccentProbe {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

  // the window as drawn (PrintWindow with PW_RENDERFULLCONTENT: composition included); null when it cannot be had
  public static Bitmap Grab(IntPtr main) {
    RECT r; if (!GetWindowRect(main, out r)) return null;
    int w = r.R - r.L, h = r.B - r.T; if (w <= 0 || h <= 0 || IsIconic(main)) return null;
    var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); try { PrintWindow(main, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
    return bmp;
  }

  public static double Hue(int r, int g, int b) {
    int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)); double d = max - min;
    if (d == 0) return -1;
    double h = max == r ? ((g - b) / d) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
    h *= 60; return h < 0 ? h + 360 : h;
  }

  // in a screen rectangle: { pixels of hue a, pixels of hue b, all pixels }; a pixel counts when saturated (HSV S >= 0.35)
  // and not dark (V >= 0.25) and its hue within tol degrees
  public static int[] Count(Bitmap bmp, IntPtr main, int x0, int y0, int x1, int y1, double a, double b, double tol) {
    RECT r; GetWindowRect(main, out r);
    int na = 0, nb = 0, n = 0;
    for (int y = Math.Max(0, y0 - r.T); y < Math.Min(bmp.Height, y1 - r.T); y++)
      for (int x = Math.Max(0, x0 - r.L); x < Math.Min(bmp.Width, x1 - r.L); x++) {
        var c = bmp.GetPixel(x, y); n++;
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 64 || max == 0 || (max - min) / (double)max < 0.35) continue;
        double h = Hue(c.R, c.G, c.B);
        if (Near(h, a, tol)) na++; else if (Near(h, b, tol)) nb++;
      }
    return new[] { na, nb, n };
  }
  static bool Near(double h, double want, double tol) { double d = Math.Abs(h - want) % 360; return Math.Min(d, 360 - d) <= tol; }
}
"@
}

function Ac-HueOf([string]$Hex) { [AccentProbe]::Hue([Convert]::ToInt32($Hex.Substring(0, 2), 16), [Convert]::ToInt32($Hex.Substring(2, 2), 16), [Convert]::ToInt32($Hex.Substring(4, 2), 16)) }
$acHue = Ac-HueOf $acHex
$acOwnHue = Ac-HueOf 'F96985'   # the theme's own pink (crimson #BC1E47 on light is within the tolerance)
$acTol = 25

function Ac-Row([string]$Case, [string]$What, [bool]$Ok, [string]$Detail) {
    [void]$acRows.Add([ordered]@{ case = $Case; check = $What; ok = $Ok; detail = $Detail })
    Check "accent | $Case | $What" $Ok $Detail
}

# what a rectangle of the window is drawn in now: { swatch, own, all } pixels (Count)
function Ac-Read($Rect, [string]$Save) {
    $bmp = [AccentProbe]::Grab($script:hwnd)
    if (-not $bmp) { return $null }
    try {
        if ($Save) { $bmp.Save((Join-Path $acDir (($Save -replace '[^A-Za-z0-9]+', '-') + '.png')), [System.Drawing.Imaging.ImageFormat]::Png) }
        [AccentProbe]::Count($bmp, $script:hwnd, [int]$Rect.X, [int]$Rect.Y, [int]($Rect.X + $Rect.Width), [int]($Rect.Y + $Rect.Height), $acHue, $acOwnHue, $acTol)
    }
    finally { $bmp.Dispose() }
}

# a part drawn in the colour wanted ('swatch' or 'own'): at least $Min of its pixels in that hue, at most a fifth as many in the other
function Ac-Expect([string]$Case, [string]$Part, $Rect, [string]$Want, [int]$Min) {
    if (-not $Rect -or $Rect.Width -le 0) { Ac-Row $Case "$Part is drawn in the $(if ($Want -eq 'swatch') { $acSwatch } else { "theme's own" }) colour" $false 'not found on screen'; return }
    $c = $null
    $ok = $false
    # a redraw can take a frame or two after the pick
    $deadline = (Get-Date).AddSeconds(3)
    do {
        $c = Ac-Read $Rect
        if ($c) {
            $mine, $other = if ($Want -eq 'swatch') { $c[0], $c[1] } else { $c[1], $c[0] }
            $ok = $mine -ge $Min -and $other -le [Math]::Max(3, [int]($mine / 5))
        }
        if (-not $ok) { Start-Sleep -Milliseconds 250 }
    } while (-not $ok -and (Get-Date) -lt $deadline)
    if (-not $ok) { [void](Ac-Read $Rect "$Case-$Part") }
    $detail = if ($c) { "$acSwatch-hue px $($c[0]), own-pink px $($c[1]), of $($c[2]) (rect $([int]$Rect.X),$([int]$Rect.Y) $([int]$Rect.Width)x$([int]$Rect.Height))" } else { 'no grab (minimized?)' }
    Ac-Row $Case "$Part is drawn in the $(if ($Want -eq 'swatch') { $acSwatch } else { "theme's own" }) colour" $ok $detail
}

function Ac-Setting {
    $s = Get-Content -LiteralPath $acSettings -Raw -Encoding utf8 | ConvertFrom-Json
    $s
}
function Ac-ThemeKey {
    $t = (Ac-Setting).LayoutTheme
    if ($t) { "$t" } else { 'Classic' }
}

# --- Settings > Appearance > Accent color ----------------------------------------------------------------------------------
function Ac-Picker {
    $list = Wait-Until { Find-Ui -Name 'Accent color' -Type 'List' -OffscreenToo } -Seconds 10 -PollMs 200
    if (-not $list) { throw "no 'Accent color' list in Settings" }
    $list
}
function Ac-Options($List) {
    @($List.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { try { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' } catch { $false } })
}
function Ac-IsSelected($Item) { $p = $null; if ($Item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Current.IsSelected } else { $false } }
function Ac-Selected($List) { @(Ac-Options $List | Where-Object { Ac-IsSelected $_ } | ForEach-Object { $_.Current.Name }) -join ', ' }

function Ac-OpenSettings {
    Open-Nav 'Settings'; $script:page = 'nav:Settings'
    Start-Sleep -Milliseconds 1500
    Ac-Picker
}

# picks $Name in the picker; the choice is shown selected and saved for the theme shown
function Ac-Pick([string]$Case, [string]$Name) {
    $list = Ac-OpenSettings
    $item = Ac-Options $list | Where-Object { $_.Current.Name -eq $Name } | Select-Object -First 1
    if (-not $item) { throw "no '$Name' in the Accent color list" }
    ($item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
    $id = if ($Name -eq "Theme's own") { 'ThemeOwn' } else { $Name }
    $key = "Accent$(Ac-ThemeKey)"
    $saved = Wait-Until { $v = (Ac-Setting).$key; if ("$v" -eq $id) { $v } } -Seconds 5 -PollMs 200
    $selected = Ac-Selected $list
    Ac-Row $Case "Settings: '$Name' picked, shown selected and saved for the theme" ($selected -eq $Name -and [bool]$saved) "selected '$selected'; $key = '$((Ac-Setting).$key)'"
    Start-Sleep -Milliseconds 600
    if ($Case -eq 'pick') {
        # the picker in view, for the eye (the list scrolled to: ScrollItemPattern)
        $sp = $null; if ($item.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$sp)) { try { $sp.ScrollIntoView() } catch {} }
        Start-Sleep -Milliseconds 500
        Shot "accent-settings-$Case"
    }
}

# --- what is drawn -----------------------------------------------------------------------------------------------------------
# the top bar's picked tab (Home on Home): its line and glow at the bottom of the tab
function Ac-HomeTab([string]$Case, [string]$Want) {
    Open-Nav 'Home'; $script:page = 'home'
    Start-Sleep -Milliseconds 1500
    $pane = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id)
    $tab = if ($pane) { [OffscreenUi]::NavItem($pane, 'Home') } else { $null }
    $rect = if ($tab) { [OffscreenUi]::RectOf($tab) } else { $null }
    # the tab's lower half, short of its last 4 px: the line sits 8 px up, and Editorial's sunset rule (decoration, its own
    # colours) runs along the bar's bottom edge, where the tab ends
    if ($rect) { $rect = [System.Windows.Rect]::new($rect.X, $rect.Y + $rect.Height / 2, $rect.Width, $rect.Height / 2 - 4) }
    Ac-Expect $Case 'the top bar''s picked tab (Home)' $rect $Want 12
    if ($Case -in @('pick', 'start')) { Shot "accent-home-$Case" }
}

# plays the fixture's episode (the bars up, paused), puts the seek bar at the middle and reads Play/Pause and the played part
function Ac-Player([string]$Case, [string]$Want, [switch]$Shot) {
    Step-Season $false
    Step-Play
    $pp = Wait-Ui -Id 'PlayPauseButton' -Seconds 8
    $seek = Find-Ui -Id 'SeekBar'
    if (-not $seek) { $seek = Find-Ui -Name 'Seek' -Type 'Slider' }
    if ($seek) {
        $rv = $null
        if ($seek.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$rv) -and $rv.Current.Maximum -gt 0) {
            try { $rv.SetValue($rv.Current.Maximum * 0.6) } catch { Say "seek bar: SetValue refused ($($_.Exception.Message))" }
        }
        Start-Sleep -Milliseconds 600
    }
    $ppRect = if ($pp) { [OffscreenUi]::RectOf($pp) } else { $null }
    Ac-Expect $Case 'the player bar''s Play/Pause' $ppRect $Want 60
    # the played part's line only (the middle 5 rows, the first half): the bar is see-through, and the test video's colour bars
    # behind it have red and magenta
    $seekRect = if ($seek) { $r = [OffscreenUi]::RectOf($seek); [System.Windows.Rect]::new($r.X + 6, $r.Y + $r.Height / 2 - 2, $r.Width * 0.5, 5) } else { $null }
    Ac-Expect $Case 'the seek bar''s played part' $seekRect $Want 150
    if ($Shot) {
        Shot "accent-$Case"
        if ($env:ACCENT_SHOTS) {
            New-Item -ItemType Directory -Force $env:ACCENT_SHOTS | Out-Null
            $dest = Join-Path $env:ACCENT_SHOTS ("{0}-{1}-player.png" -f (Ac-ThemeKey), $acSwatch.ToLowerInvariant())
            Copy-Item -LiteralPath $shots["accent-$Case"] -Destination $dest -Force
            Say "accent: the player shot -> $dest"
        }
    }
    Step-Leave
}

# --- the run -----------------------------------------------------------------------------------------------------------------
$acTheme = Ac-ThemeKey
Say "accent: $acSwatch (#$acHex, hue $([int]$acHue)) in the $acTheme theme"

# 0. the theme's own to begin with: the picker on "Theme's own", the tab in pink
$list = Ac-OpenSettings
$names = @(Ac-Options $list | ForEach-Object { $_.Current.Name })
Ac-Row 'start' "Settings: the nine choices in order" (($names -join '|') -eq "Theme's own|Red|Orange|Amber|Green|Teal|Blue|Violet|Pink") ($names -join ', ')
Ac-Row 'start' "Settings: Theme's own is the choice on a new install" ((Ac-Selected $list) -eq "Theme's own") "selected '$(Ac-Selected $list)'"
Ac-HomeTab 'start' 'own'

# 1. a swatch: at once, the tab, Play and the seek bar (and the owner's shot)
Ac-Pick 'pick' $acSwatch
Ac-HomeTab 'pick' 'swatch'
Ac-Player 'pick' 'swatch' -Shot

# 2. Theme's own puts it back
Ac-Pick 'own' "Theme's own"
Ac-HomeTab 'own' 'own'
Ac-Player 'own' 'own'

# 3. the swatch again, then a restart: it is there from the start
Ac-Pick 'again' $acSwatch
Step-Relaunch
$script:page = 'home'
Ac-HomeTab 'restart' 'swatch'
$list = Ac-OpenSettings
Ac-Row 'restart' "Settings: '$acSwatch' still picked after the restart" ((Ac-Selected $list) -eq $acSwatch) "selected '$(Ac-Selected $list)'"
Ac-Player 'restart' 'swatch'

# 4. (ACCENT_SWITCH=1) another layout theme shows its own choice; back, the swatch again
if ($env:ACCENT_SWITCH -eq '1') {
    $other = if ($acTheme -eq 'Editorial') { 'Classic' } else { 'Editorial' }
    function Ac-SwitchTheme([string]$To) {
        $list = Ac-OpenSettings
        $themes = Wait-Until { Find-Ui -Name 'Theme' -Type 'List' -OffscreenToo } -Seconds 10 -PollMs 200
        if (-not $themes) { throw "no 'Theme' list in Settings" }
        $label = @{ DriveIn = 'Drive-in'; Cinematic = 'Cinematic'; Editorial = 'Editorial'; Classic = 'Classic' }[$To]
        $tile = Ac-Options $themes | Where-Object { $_.Current.Name -like "$label*" } | Select-Object -First 1
        if (-not $tile) { throw "no theme tile '$label'" }
        ($tile.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
        [void](Wait-Until { if ("$((Ac-Setting).LayoutTheme)" -eq $To) { $true } } -Seconds 8 -PollMs 200)
        Start-Sleep -Seconds 3
    }
    Ac-SwitchTheme $other
    $list = Ac-OpenSettings
    Ac-Row 'switch' "Settings: $other shows its own choice (Theme's own)" ((Ac-Selected $list) -eq "Theme's own") "selected '$(Ac-Selected $list)'"
    Ac-HomeTab 'switch' 'own'
    Ac-SwitchTheme $acTheme
    $list = Ac-OpenSettings
    Ac-Row 'switch-back' "Settings: back in $acTheme, '$acSwatch' again" ((Ac-Selected $list) -eq $acSwatch) "selected '$(Ac-Selected $list)'"
    Ac-HomeTab 'switch-back' 'swatch'
    $s = Ac-Setting
    Ac-Row 'switch-back' "each theme saved its own choice" ("$($s."Accent$acTheme")" -eq $acSwatch -and "$($s."Accent$other")" -in @('', 'ThemeOwn')) "Accent$acTheme = '$($s."Accent$acTheme")', Accent$other = '$($s."Accent$other")'"
}

[IO.File]::WriteAllText((Join-Path $acDir 'accent.json'), (ConvertTo-Json @($acRows) -Depth 4), [Text.UTF8Encoding]::new($false))
Say ("accent: {0}/{1} checks passed" -f @($acRows | Where-Object { $_.ok }).Count, $acRows.Count)
