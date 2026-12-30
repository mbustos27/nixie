# Nixie 1.14: Settings > Appearance > Palette, as drawn, in the layout theme the run shows (NIXIE_LAYOUT, or the saved one).
# Picks each of the theme's four palettes in Settings (UI Automation's Select on the "Palette" list) and reads what PrintWindow
# draws (composition included) on four pages: Settings, Home, a title page (the fixture's series) and the player bar.
#   - a new install shows the theme's four, its own first and picked ("<name> (default)"); each page's ground (its most common
#     color) recorded;
#   - each other palette: picked, shown selected and saved for the theme (Palette<theme>), the app's log line names it with its
#     tone; on Settings, Home and the title page the theme's own ground is gone (its exact color on a tenth of the pixels at
#     most) and the new ground has the tone's hue (a neutral tone: gray or black; a page over the title's picture, $paOverArt:
#     the dim moved off the own and kept its lightness, the picture's hue showing through); the "Palette" heading's text reads on it
#     (4.5:1 or more, as drawn); the player bar is as it was (Play/Pause the same exact fill: the player stays as it is);
#   - the theme's own picked again puts every page's ground back exactly (the way out);
#   - the keyboard: the arrows move between the chips without picking, Space picks; the pick survives a restart (the page
#     drawn as before it); a live Light/Dark switch of the window (the dev build's hook; the PC's setting untouched) draws
#     the palette's light side (a light ground, the heading readable), and back;
#   - Find a setting: "palette" keeps the Palette chips and hides the rest; emptied, the rest is back;
#   - with PALETTE_SWITCH=1, a layout theme switch shows the other theme's palettes and its own pick (its default), and back
#     the first theme's pick again: each theme keeps its own.
#   - PALETTE_CASE=switch (the gate's palette114switch, NIXIE_LAYOUT removed): only a theme switch with a palette on, the accent
#     built again at each switch (the small case below).
# Rows: <Out>\palette\palette.json; PALETTE_SHOTS: a folder each page's shot is copied to, as <theme>-<palette>-<page>.png.
#   run-offscreen.ps1 ... -Script home -NoA11y -Then offscreen\then-114-palette.ps1   (NIXIE_LAYOUT=<theme>)
# The basics gate runs it in the four themes (tools\gate\manifest\palette114.psd1). Dot-sourced by drive.ps1 after the steps.
# Every name here starts with Pa. Its Add-Type compiles under <Out>\palette\tmp (TEMP and TMP for that call), never in %TEMP%.

$paDir = Join-Path $Out 'palette'
New-Item -ItemType Directory -Force $paDir | Out-Null
$paRows = New-Object System.Collections.ArrayList
$paSettings = Join-Path $DataDir 'LocalSettings.json'

# the four of each theme (ThemePalettes.cs; FluentFin.Core.Tests' ThemePalettesTests pins the same): id and name, its own first
$paSets = @{
    Classic   = @(@('Plum', 'Plum (default)'), @('Charcoal', 'Charcoal'), @('Oled', 'OLED black'), @('Slate', 'Slate'))
    DriveIn   = @(@('Sunset', 'Sunset (default)'), @('Dusk', 'Dusk'), @('Diner', 'Diner'), @('Midnight', 'Midnight'))
    Cinematic = @(@('Velvet', 'Velvet (default)'), @('Noir', 'Noir'), @('Sepia', 'Sepia'), @('Steel', 'Steel'))
    Editorial = @(@('Rose', 'Rose (default)'), @('Paper', 'Paper'), @('Ink', 'Ink'), @('Graphite', 'Graphite'))
}

if (-not ('PaletteProbe' -as [type])) {
    $paTmp = Join-Path $paDir 'tmp'
    New-Item -ItemType Directory -Force $paTmp | Out-Null
    $paTempWas = $env:TEMP, $env:TMP
    $env:TEMP = $paTmp; $env:TMP = $paTmp
    try {
        Add-Type -ReferencedAssemblies System.Drawing @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class PaletteProbe {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);

  // the window as drawn (PrintWindow with PW_RENDERFULLCONTENT: composition included), its pixels (0xRRGGBB) row by row
  public sealed class Picture { public int W, H, Left, Top; public int[] Px; public Bitmap Bmp; }
  public static Picture Grab(IntPtr main) {
    RECT r; if (!GetWindowRect(main, out r)) return null;
    int w = r.R - r.L, h = r.B - r.T; if (w <= 0 || h <= 0 || IsIconic(main)) return null;
    var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); try { PrintWindow(main, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
    var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    var px = new int[w * h];
    try { for (int y = 0; y < h; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), px, y * w, w); }
    finally { bmp.UnlockBits(data); }
    for (int i = 0; i < px.Length; i++) px[i] &= 0xFFFFFF;
    return new Picture { W = w, H = h, Left = r.L, Top = r.T, Px = px, Bmp = bmp };
  }

  // the dev build's hook (HarnessPointer kind 14, NIXIE_HARNESS_POINTER=1 from run-offscreen): the window in Light (1) or Dark (2)
  public static bool WindowTheme(IntPtr main, int high) {
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)(14L | ((long)high << 16)), IntPtr.Zero);
  }

  static void Clip(Picture p, ref int x0, ref int y0, ref int x1, ref int y1) {
    x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(p.W, x1); y1 = Math.Min(p.H, y1);
  }

  // the most common color in a rectangle of the picture (its own coordinates): { rgb, count, all }
  public static int[] Mode(Picture p, int x0, int y0, int x1, int y1) {
    Clip(p, ref x0, ref y0, ref x1, ref y1);
    var seen = new Dictionary<int, int>();
    int all = 0;
    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int k = p.Px[y * p.W + x]; int n; seen.TryGetValue(k, out n); seen[k] = n + 1; all++; }
    int best = 0, most = -1;
    foreach (var kv in seen) if (kv.Value > most) { most = kv.Value; best = kv.Key; }
    return new[] { best, Math.Max(0, most), all };
  }

  // the most common saturated, not dark color (HSV S >= 0.35, V >= 0.25) in a rectangle: { rgb, count } (count 0: none)
  public static int[] ModeSaturated(Picture p, int x0, int y0, int x1, int y1) {
    Clip(p, ref x0, ref y0, ref x1, ref y1);
    var seen = new Dictionary<int, int>();
    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) {
      int k = p.Px[y * p.W + x]; int r = k >> 16 & 255, g = k >> 8 & 255, b = k & 255;
      int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
      if (max < 64 || (max - min) / (double)max < 0.35) continue;
      int n; seen.TryGetValue(k, out n); seen[k] = n + 1;
    }
    int best = 0, most = 0;
    foreach (var kv in seen) if (kv.Value > most) { most = kv.Value; best = kv.Key; }
    return new[] { best, most };
  }

  // the pixels within tol (per channel) of one color, in a rectangle
  public static int Near(Picture p, int x0, int y0, int x1, int y1, int rgb, int tol) {
    Clip(p, ref x0, ref y0, ref x1, ref y1);
    int r0 = rgb >> 16 & 255, g0 = rgb >> 8 & 255, b0 = rgb & 255, n = 0;
    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) {
      int k = p.Px[y * p.W + x];
      if (Math.Abs((k >> 16 & 255) - r0) <= tol && Math.Abs((k >> 8 & 255) - g0) <= tol && Math.Abs((k & 255) - b0) <= tol) n++;
    }
    return n;
  }

  // text as drawn on its ground, in a rectangle round it: the ground is the most common color, the text the color (on 3 pixels
  // or more: a stem of a letter, not one stray pixel) farthest from it in contrast: { ground, text } and the contrast
  public static double Text(Picture p, int x0, int y0, int x1, int y1, out int ground, out int text) {
    Clip(p, ref x0, ref y0, ref x1, ref y1);
    var seen = new Dictionary<int, int>();
    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int k = p.Px[y * p.W + x]; int n; seen.TryGetValue(k, out n); seen[k] = n + 1; }
    ground = 0; int most = -1;
    foreach (var kv in seen) if (kv.Value > most) { most = kv.Value; ground = kv.Key; }
    text = ground; double best = 1;
    foreach (var kv in seen) { if (kv.Value < 3) continue; double c = Contrast(kv.Key, ground); if (c > best) { best = c; text = kv.Key; } }
    return best;
  }

  static double Lin(int c) { double s = c / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
  public static double Luminance(int rgb) { return 0.2126 * Lin(rgb >> 16 & 255) + 0.7152 * Lin(rgb >> 8 & 255) + 0.0722 * Lin(rgb & 255); }
  public static double Contrast(int a, int b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

  // OKLCH: { L, C, h in degrees }
  public static double[] Lch(int rgb) {
    double r = Lin(rgb >> 16 & 255), g = Lin(rgb >> 8 & 255), b = Lin(rgb & 255);
    double l = Math.Pow(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b, 1.0 / 3);
    double m = Math.Pow(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b, 1.0 / 3);
    double s = Math.Pow(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b, 1.0 / 3);
    double L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
    double A = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
    double B = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
    double h = Math.Atan2(B, A) * 180 / Math.PI; if (h < 0) h += 360;
    return new[] { L, Math.Sqrt(A * A + B * B), h };
  }
}
"@
    }
    finally { $env:TEMP, $env:TMP = $paTempWas }
}

function Pa-Hex([int]$Rgb) { '{0:X6}' -f $Rgb }
function Pa-Row([string]$Case, [string]$What, [bool]$Ok, [string]$Detail) {
    [void]$paRows.Add([ordered]@{ case = $Case; check = $What; ok = $Ok; detail = $Detail })
    Check "palette | $Case | $What" $Ok $Detail
}
function Pa-Setting { Get-Content -LiteralPath $paSettings -Raw -Encoding utf8 | ConvertFrom-Json }
function Pa-ThemeKey {
    # the basics gate forces the theme with NIXIE_LAYOUT (the saved one is then not the one shown)
    if ($env:NIXIE_LAYOUT) { return "$env:NIXIE_LAYOUT" }
    $t = (Pa-Setting).LayoutTheme
    if ($t) { "$t" } else { 'Classic' }
}
function Pa-Grab {
    $p = [PaletteProbe]::Grab($script:hwnd)
    $p
}
function Pa-Release($P) { if ($P -and $P.Bmp) { $P.Bmp.Dispose() } }

# the app's last "Palette <id> for the <theme> theme (<why>): tone ..." line: { Id, Theme, Why, Hue (or $null: the theme's own),
# Chroma }
function Pa-LogLine {
    $line = @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Palette \w+ for the \w+ theme \(' }
        }) | Select-Object -Last 1
    if ($line -notmatch 'Palette (\w+) for the (\w+) theme \(([^)]*)\): tone (.+?), \d+ brushes') { return $null }
    $o = [pscustomobject]@{ Id = $Matches[1]; Theme = $Matches[2]; Why = $Matches[3]; Tone = $Matches[4]; Hue = $null; Chroma = 0.0 }
    if ($o.Tone -match 'hue (\d+) chroma ([\d.]+)') { $o.Hue = [double]$Matches[1]; $o.Chroma = [double]::Parse($Matches[2], [Globalization.CultureInfo]::InvariantCulture) }
    $o
}

# --- Settings > Appearance > Palette ---------------------------------------------------------------------------------------
function Pa-Picker {
    $list = Wait-Until { Find-Ui -Name 'Palette' -Type 'List' -OffscreenToo } -Seconds 10 -PollMs 200
    if (-not $list) { throw "no 'Palette' list in Settings" }
    $list
}
function Pa-Options($List) {
    @($List.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { try { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' } catch { $false } })
}
function Pa-IsSelected($Item) { $p = $null; if ($Item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Current.IsSelected } else { $false } }
function Pa-Selected($List) { @(Pa-Options $List | Where-Object { Pa-IsSelected $_ } | ForEach-Object { $_.Current.Name }) -join ', ' }
function Pa-OpenSettings {
    Open-Nav 'Settings'; $script:page = 'nav:Settings'
    Start-Sleep -Milliseconds 1500
    $list = Pa-Picker
    # the chips in view (ScrollItemPattern), so the page's shot and the heading's read show them
    $first = Pa-Options $list | Select-Object -First 1
    $sp = $null; if ($first -and $first.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$sp)) { try { $sp.ScrollIntoView() } catch {} }
    Start-Sleep -Milliseconds 500
    $list
}

# picks $Name; it is shown selected, saved for the theme and named in the app's log
function Pa-Pick([string]$Case, [string]$Id, [string]$Name) {
    $list = Pa-OpenSettings
    $item = Pa-Options $list | Where-Object { $_.Current.Name -eq $Name } | Select-Object -First 1
    if (-not $item) { throw "no '$Name' in the Palette list" }
    ($item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
    Pa-Saved $Case $list $Id $Name 'picked'
}
function Pa-Saved([string]$Case, $List, [string]$Id, [string]$Name, [string]$How) {
    $key = "Palette$(Pa-ThemeKey)"
    $saved = Wait-Until { $v = (Pa-Setting).$key; if ("$v" -eq $Id) { $v } } -Seconds 5 -PollMs 200
    $line = Wait-Until { $l = Pa-LogLine; if ($l -and $l.Id -eq $Id) { $l } } -Seconds 5 -PollMs 200
    $selected = Pa-Selected $List
    Pa-Row $Case "Settings: '$Name' $How, shown selected, saved for the theme and shown by the app" ($selected -eq $Name -and [bool]$saved -and [bool]$line) "selected '$selected'; $key = '$((Pa-Setting).$key)'; the log: $(if ($line) { "$($line.Id) ($($line.Why)), tone $($line.Tone)" } else { "no 'Palette $Id' line" })"
    Start-Sleep -Milliseconds 700
}

# --- what is drawn -----------------------------------------------------------------------------------------------------------
# a page's ground: the most common color below the top bar, short of the window's edges
function Pa-PageRect($P) { @(16, 120, ($P.W - 16), ($P.H - 16)) }
$paOwn = @{}      # page -> { Rgb, Count } with the theme's own palette (start)
# pages a theme draws over the title's own picture (the window's ambient backdrop, under its dim): the picture's hue shows
# through the dim there (pictures stay as they are), so the check is the dim's: the page's ground moved off the own (exactly the
# own again = the palette left the dim alone) and kept its lightness (text over the picture reads as before)
$paOverArt = @{ Classic = @('Home', 'the title page') }
function Pa-Lab($Rgb) { $l = [PaletteProbe]::Lch($Rgb); $h = $l[2] * [Math]::PI / 180; @($l[0], ($l[1] * [Math]::Cos($h)), ($l[1] * [Math]::Sin($h))) }

function Pa-Page([string]$Case, [string]$Page, [string]$Id, $Line) {
    Start-Sleep -Milliseconds 600
    $p = Pa-Grab
    if (-not $p) { Pa-Row $Case "$Page is drawn" $false 'no grab (minimized?)'; return }
    try {
        $r = Pa-PageRect $p
        $mode = [PaletteProbe]::Mode($p, $r[0], $r[1], $r[2], $r[3])
        $hex = Pa-Hex $mode[0]
        $share = [Math]::Round(100.0 * $mode[1] / [Math]::Max(1, $mode[2]), 1)
        if ($Case -eq 'start') {
            $paOwn[$Page] = @{ Rgb = $mode[0]; Count = $mode[1] }
            Pa-Row $Case "${Page}: the theme's own ground recorded" ($mode[1] -gt 0) "#$hex on $share % of the page"
            return
        }
        $own = $paOwn[$Page]
        if (-not $own) { Pa-Row $Case "${Page}: drawn in the palette" $false 'no ground recorded at the start'; return }
        $ownLeft = [PaletteProbe]::Near($p, $r[0], $r[1], $r[2], $r[3], $own.Rgb, 2)
        if ($Id -eq $paOwnId) {
            # the way out: the theme's own exactly, as at the start
            $ok = $mode[0] -eq $own.Rgb -and $ownLeft -ge [int]($own.Count * 0.8)
            Pa-Row $Case "${Page}: the theme's own ground is back, exactly" $ok "now #$hex ($share %), #$(Pa-Hex $own.Rgb) on $ownLeft px (at the start $($own.Count))"
            return
        }
        if ($paOverArt[(Pa-ThemeKey)] -contains $Page) {
            $a = Pa-Lab $own.Rgb; $b = Pa-Lab $mode[0]
            $dist = [Math]::Sqrt([Math]::Pow($a[0] - $b[0], 2) + [Math]::Pow($a[1] - $b[1], 2) + [Math]::Pow($a[2] - $b[2], 2))
            $dl = [Math]::Abs($a[0] - $b[0])
            Pa-Row $Case "${Page} (over the title's picture): the dim over it is the palette's, the lightness kept" ($dist -ge 0.008 -and $dl -le 0.06) ("now #{0} ({1} %), {2:0.000} from the own #{3} (0.008 or more), lightness {4:0.000} apart (0.06 at most)" -f $hex, $share, $dist, (Pa-Hex $own.Rgb), $dl)
            return
        }
        $gone = $ownLeft -le [Math]::Max(200, [int]($own.Count / 10))
        $lch = [PaletteProbe]::Lch($mode[0])
        $hueOk = $true; $hueSays = ''
        if ($Line -and $null -ne $Line.Hue -and $Line.Chroma -ge 0.01) {
            if ($lch[1] -ge 0.012) {
                $d = [Math]::Abs($lch[2] - $Line.Hue) % 360; $d = [Math]::Min($d, 360 - $d)
                $hueOk = $d -le 40
                $hueSays = "hue $([int]$lch[2]) (the tone's $([int]$Line.Hue), $([int]$d) apart)"
            }
            else { $hueSays = "near gray (chroma $([Math]::Round($lch[1], 3)))" }
        }
        else {
            # a neutral tone (OLED black, Noir, Graphite): a gray or black ground
            $hueOk = $lch[1] -lt 0.02
            $hueSays = "chroma $([Math]::Round($lch[1], 3)) (a neutral tone: gray)"
        }
        Pa-Row $Case "${Page}: the theme's own ground is gone and the new one has the palette's tone" ($gone -and $hueOk) "now #$hex ($share %), $hueSays; the own #$(Pa-Hex $own.Rgb) left on $ownLeft px (at the start $($own.Count))"
    }
    finally { Pa-Release $p }
}

# the "Palette" heading's text on the page as drawn: 4.5:1 or more
function Pa-Heading([string]$Case) {
    $heading = Wait-Until { Find-Ui -Name 'Palette' -Type 'Text' } -Seconds 5 -PollMs 200
    if (-not $heading) { Pa-Row $Case "Settings: the 'Palette' heading reads on its ground (4.5:1)" $false 'no heading on screen'; return }
    $rect = [OffscreenUi]::RectOf($heading)
    $p = Pa-Grab
    if (-not $p) { Pa-Row $Case "Settings: the 'Palette' heading reads on its ground (4.5:1)" $false 'no grab'; return }
    try {
        $x0 = [int]($rect.X - $p.Left) - 4; $y0 = [int]($rect.Y - $p.Top) - 3
        $ground = 0; $text = 0
        $c = [PaletteProbe]::Text($p, $x0, $y0, $x0 + [int]$rect.Width + 8, $y0 + [int]$rect.Height + 6, [ref]$ground, [ref]$text)
        Pa-Row $Case "Settings: the 'Palette' heading reads on its ground (4.5:1)" ($c -ge 4.5) ("text #{0} on #{1}: {2:0.00}:1" -f (Pa-Hex $text), (Pa-Hex $ground), $c)
    }
    finally { Pa-Release $p }
}

function Pa-Shot([string]$Id, [string]$Page) {
    $name = "palette-$Id-$Page".ToLowerInvariant()
    Shot $name
    if ($env:PALETTE_SHOTS -and $shots[$name]) {
        New-Item -ItemType Directory -Force $env:PALETTE_SHOTS | Out-Null
        $dest = Join-Path $env:PALETTE_SHOTS ("{0}-{1}-{2}.png" -f (Pa-ThemeKey), $Id, $Page).ToLowerInvariant()
        Copy-Item -LiteralPath $shots[$name] -Destination $dest -Force
    }
}

# the player bar as it was: Play/Pause drawn in the same exact fill as with the theme's own palette (the player stays)
$paPlayer = $null
function Pa-Player([string]$Case, [string]$Id) {
    Step-Play
    $pp = Wait-Ui -Id 'PlayPauseButton' -Seconds 8
    $hex = ''
    if ($pp) {
        Start-Sleep -Milliseconds 900
        $r = [OffscreenUi]::RectOf($pp)
        $p = Pa-Grab
        if ($p) {
            try { $m = [PaletteProbe]::ModeSaturated($p, [int]($r.X - $p.Left), [int]($r.Y - $p.Top), [int]($r.X - $p.Left + $r.Width), [int]($r.Y - $p.Top + $r.Height)); if ($m[1] -gt 0) { $hex = Pa-Hex $m[0] } }
            finally { Pa-Release $p }
        }
    }
    if ($Case -eq 'start') {
        $script:paPlayer = $hex
        Pa-Row $Case "the player bar's Play/Pause recorded" ([bool]$hex) "#$hex"
    }
    else {
        Pa-Row $Case "the player bar's Play/Pause is as it was (the player stays as it is)" ([bool]$hex -and $hex -eq $script:paPlayer) "now #$hex, with the theme's own #$($script:paPlayer)"
    }
    Pa-Shot $Id 'player'
    Step-Leave
}

# one palette shown: Settings (its ground, the heading, a shot), Home, the title page and the player bar
function Pa-Visit([string]$Case, [string]$Id, [switch]$Player) {
    $line = Pa-LogLine
    [void](Pa-OpenSettings)
    Pa-Page $Case 'Settings' $Id $line
    Pa-Heading $Case
    Pa-Shot $Id 'settings'
    Open-Nav 'Home'; $script:page = 'home'
    # Home, not Settings still on its way out: the Palette chips gone (a read of Settings as Home passed once)
    [void](Wait-Until { if (-not (Find-Ui -Name 'Palette' -Type 'List' -OffscreenToo)) { $true } } -Seconds 10 -PollMs 200)
    Start-Sleep -Milliseconds 1500
    Pa-Page $Case 'Home' $Id $line
    Pa-Shot $Id 'home'
    Step-Series $false
    Pa-Page $Case 'the title page' $Id $line
    Pa-Shot $Id 'title'
    if ($Player) { Pa-Player $Case $Id }
}

# a layout theme switch in Settings (its tile selected); waits until it is saved, then for the new theme's page
function Pa-SwitchTheme([string]$To) {
    [void](Pa-OpenSettings)
    $themes = Wait-Until { Find-Ui -Name 'Theme' -Type 'List' -OffscreenToo } -Seconds 10 -PollMs 200
    if (-not $themes) { throw "no 'Theme' list in Settings" }
    $label = @{ DriveIn = 'Drive-in'; Cinematic = 'Cinematic'; Editorial = 'Editorial'; Classic = 'Classic' }[$To]
    $tile = Pa-Options $themes | Where-Object { $_.Current.Name -like "$label*" } | Select-Object -First 1
    if (-not $tile) { throw "no theme tile '$label'" }
    ($tile.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
    [void](Wait-Until { if ("$((Pa-Setting).LayoutTheme)" -eq $To) { $true } } -Seconds 8 -PollMs 200)
    Start-Sleep -Seconds 3
}

# the app's "Accent <choice> for the <theme> theme (<why>): ... dark fill <x>, light fill <y>" lines, in order
$paAccentLine = 'Accent "?(\w+)"? for the "?(\w+)"? theme \(([^)]*)\): \d+ brushes in \d+ ms; dark fill "?([#\w]+)"?, light fill "?([#\w]+)"?'
function Pa-Accents {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $paAccentLine } | ForEach-Object {
                [void]($_ -match $paAccentLine)
                [pscustomobject]@{ Choice = $Matches[1]; Theme = $Matches[2]; Why = $Matches[3]; Dark = $Matches[4]; Light = $Matches[5] }
            }
        })
}
function Pa-AccentSays($A) { if ($A) { "$($A.Choice) for $($A.Theme) ($($A.Why)), fills $($A.Dark) / $($A.Light)" } else { 'no Accent line' } }
# Settings opened anew (left for Home and opened again): what the page shown through a switch must look like
function Pa-FreshSettings {
    Open-Nav 'Home'; $script:page = 'home'
    [void](Wait-Until { if (-not (Find-Ui -Name 'Palette' -Type 'List' -OffscreenToo)) { $true } } -Seconds 10 -PollMs 200)
    Start-Sleep -Milliseconds 800
    Pa-OpenSettings
}
# Settings as it is, never left (the list read where it is, its chips scrolled into view)
function Pa-HereSettings {
    $list = Pa-Picker
    $first = Pa-Options $list | Select-Object -First 1
    $sp = $null; if ($first -and $first.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$sp)) { try { $sp.ScrollIntoView() } catch {} }
    Start-Sleep -Milliseconds 800
    $list
}
function Pa-GroundNow {
    $p = Pa-Grab; $g = $null
    if ($p) { try { $r = Pa-PageRect $p; $m = [PaletteProbe]::Mode($p, $r[0], $r[1], $r[2], $r[3]); $g = @{ Rgb = $m[0]; Count = $m[1] } } finally { Pa-Release $p } }
    $g
}
# 1.14 (the stale shared page): Settings, never left since the switch, against Settings opened anew: the new page's ground on
# half its pixels or more here too (a page left in the outgoing theme's dress has none of it). Ends on the page opened anew.
function Pa-InPlace([string]$Case, [string]$What, [string]$Shot) {
    [void](Pa-HereSettings)
    $here = Pa-Grab
    Pa-Shot $Shot 'settings-in-place'
    [void](Pa-FreshSettings)
    $fresh = Pa-GroundNow
    $near = 0; $hereMode = $null
    if ($here) {
        try {
            $r = Pa-PageRect $here
            if ($fresh) { $near = [PaletteProbe]::Near($here, $r[0], $r[1], $r[2], $r[3], $fresh.Rgb, 2) }
            $hereMode = ([PaletteProbe]::Mode($here, $r[0], $r[1], $r[2], $r[3]))[0]
        }
        finally { Pa-Release $here }
    }
    $ok = [bool]$fresh -and $fresh.Count -gt 0 -and $near -ge [int]($fresh.Count * 0.5)
    Pa-Row $Case "Settings, never left through the switch, is drawn as Settings opened anew ($What)" $ok ("in place #{0}, the new ground on {1} px of it; opened anew #{2} on {3} px" -f $(if ($null -ne $hereMode) { Pa-Hex $hereMode }), $near, $(if ($fresh) { Pa-Hex $fresh.Rgb }), $(if ($fresh) { $fresh.Count }))
    $fresh
}

# --- the small case: a theme switch with a palette on (PALETTE_CASE=switch) ----------------------------------------------------
# The gate's palette114switch (Classic and Drive-in; the review's Minor 3: the four-theme row runs under NIXIE_LAYOUT, which
# shows one theme whatever is chosen, so it never switches). NIXIE_LAYOUT removed, the job's theme (GATE_THEME) is chosen in
# Settings when the install did not start on it; its second palette picked (Charcoal, Dusk: their accent backgrounds differ
# from every theme's own, so each switch has the accent built again); another theme: its own palettes, pick and accent; back:
# the pick again, Settings drawn as before the switch, and the accent built again against the pick, its fills as before.
if ($env:PALETTE_CASE -eq 'switch') {
    if ($env:NIXIE_LAYOUT) { throw "palette: the switch case needs NIXIE_LAYOUT removed (it shows one theme, so no switch shows another)" }
    $paTheme = if ($env:GATE_THEME) { "$env:GATE_THEME" } else { Pa-ThemeKey }
    $paSet = $paSets[$paTheme]
    if (-not $paSet) { throw "palette: no palettes listed for the theme '$paTheme'" }
    $paOwnId = $paSet[0][0]; $paMine = $paSet[1]
    $paOtherTheme = if ($paTheme -eq 'Editorial') { 'Classic' } else { 'Editorial' }
    $paOtherSet = $paSets[$paOtherTheme]
    $paStarted = "$((Pa-Setting).LayoutTheme)"
    if ($paStarted -ne $paTheme) {
        Say "palette: the install started on $paStarted; $paTheme chosen in Settings"
        Pa-SwitchTheme $paTheme
        [void](Pa-InPlace 'switch' "$paStarted to $paTheme" 'own')
    }
    $l = Pa-LogLine
    Pa-Row 'switch' "the $paTheme theme is shown with its own palette" ("$((Pa-Setting).LayoutTheme)" -eq $paTheme -and $l -and $l.Theme -eq $paTheme -and $l.Id -eq $paOwnId) $(if ($l) { "$($l.Id) for $($l.Theme) ($($l.Why))" } else { 'no Palette line' })

    # a palette on: picked, its accent built against it
    Pa-Pick 'switch' $paMine[0] $paMine[1]
    $paAccentMine = @(Pa-Accents | Where-Object { $_.Theme -eq $paTheme }) | Select-Object -Last 1
    Pa-Row 'switch' "the accent built against '$($paMine[1])' when it was picked" ($paAccentMine -and $paAccentMine.Why -eq "palette $($paMine[0])") (Pa-AccentSays $paAccentMine)
    [void](Pa-HereSettings)
    $paDrawn = Pa-GroundNow
    Pa-Shot $paMine[0] 'settings-before-switch'

    # another theme: its own palettes, its own picked, its accent built against its own palette
    $paMark = @(Pa-Accents).Count
    Pa-SwitchTheme $paOtherTheme
    $list = Pa-HereSettings
    $otherWant = @($paOtherSet | ForEach-Object { $_[1] })
    $names = @(Pa-Options $list | ForEach-Object { $_.Current.Name })
    Pa-Row 'switch' "Settings: $paOtherTheme lists its own palettes with its own picked" (($names -join '|') -eq ($otherWant -join '|') -and (Pa-Selected $list) -eq $otherWant[0]) "$($names -join ', '); selected '$(Pa-Selected $list)'"
    $l = Pa-LogLine
    Pa-Row 'switch' "$paOtherTheme is shown in its own palette" ($l -and $l.Theme -eq $paOtherTheme -and $l.Id -eq $paOtherSet[0][0]) $(if ($l) { "$($l.Id) for $($l.Theme) ($($l.Why))" } else { 'no Palette line' })
    $paSince = @(Pa-Accents | Select-Object -Skip $paMark)
    $paLast = $paSince | Select-Object -Last 1
    Pa-Row 'switch' "the accent built again for $paOtherTheme against its own palette" ($paLast -and $paLast.Theme -eq $paOtherTheme -and $paLast.Why -eq "palette $($paOtherSet[0][0])") ("{0} line(s) since the switch, the last: {1}" -f $paSince.Count, (Pa-AccentSays $paLast))
    [void](Pa-InPlace 'switch' "$paTheme in '$($paMine[1])' to $paOtherTheme" $paOtherSet[0][0])

    # back: the pick again, drawn as before, the accent built against it again
    $paMark = @(Pa-Accents).Count
    Pa-SwitchTheme $paTheme
    $list = Pa-HereSettings
    Pa-Row 'switch-back' "Settings: back in $paTheme, '$($paMine[1])' still picked" ((Pa-Selected $list) -eq $paMine[1]) "selected '$(Pa-Selected $list)'"
    $s = Pa-Setting
    Pa-Row 'switch-back' "each theme keeps its own pick" ("$($s."Palette$paTheme")" -eq $paMine[0] -and "$($s."Palette$paOtherTheme")" -in @('', $paOtherSet[0][0])) "Palette$paTheme = '$($s."Palette$paTheme")', Palette$paOtherTheme = '$($s."Palette$paOtherTheme")'"
    $l = Pa-LogLine
    Pa-Row 'switch-back' "$paTheme is shown in '$($paMine[1])' again" ($l -and $l.Theme -eq $paTheme -and $l.Id -eq $paMine[0]) $(if ($l) { "$($l.Id) for $($l.Theme) ($($l.Why))" } else { 'no Palette line' })
    $paSince = @(Pa-Accents | Select-Object -Skip $paMark)
    $paLast = $paSince | Select-Object -Last 1
    Pa-Row 'switch-back' "the accent built again against '$($paMine[1])', its fills as before the switch" ($paLast -and $paLast.Theme -eq $paTheme -and $paLast.Why -eq "palette $($paMine[0])" -and $paAccentMine -and $paLast.Dark -eq $paAccentMine.Dark -and $paLast.Light -eq $paAccentMine.Light) ("{0} line(s) since the switch, the last: {1}; before: {2}" -f $paSince.Count, (Pa-AccentSays $paLast), (Pa-AccentSays $paAccentMine))
    $paAfter = Pa-InPlace 'switch-back' "$paOtherTheme to $paTheme in '$($paMine[1])'" $paMine[0]
    Pa-Row 'switch-back' "Settings: drawn in '$($paMine[1])' as before the switch" ($paDrawn -and $paAfter -and $paDrawn.Rgb -eq $paAfter.Rgb) "before #$(if ($paDrawn) { Pa-Hex $paDrawn.Rgb }), after #$(if ($paAfter) { Pa-Hex $paAfter.Rgb })"

    # the theme's own again (the next run on this data starts as a new install would)
    Pa-Pick 'end' $paOwnId $paSet[0][1]
    [IO.File]::WriteAllText((Join-Path $paDir 'palette.json'), (ConvertTo-Json @($paRows) -Depth 4), [Text.UTF8Encoding]::new($false))
    Say ("palette (switch): {0}/{1} checks passed" -f @($paRows | Where-Object { $_.ok }).Count, $paRows.Count)
    return
}

# --- the run -----------------------------------------------------------------------------------------------------------------
$paTheme = Pa-ThemeKey
$paSet = $paSets[$paTheme]
if (-not $paSet) { throw "palette: no palettes listed for the theme '$paTheme'" }
$paOwnId = $paSet[0][0]
Say "palette: the $paTheme theme, its own $paOwnId"

# 0. a new install: the theme's four, its own first and picked; every page's ground recorded
$list = Pa-OpenSettings
$names = @(Pa-Options $list | ForEach-Object { $_.Current.Name })
$want = @($paSet | ForEach-Object { $_[1] })
Pa-Row 'start' "Settings: the theme's four palettes in order, its own first" (($names -join '|') -eq ($want -join '|')) ($names -join ', ')
Pa-Row 'start' "Settings: the theme's own is the palette on a new install" ((Pa-Selected $list) -eq $want[0]) "selected '$(Pa-Selected $list)'"
$l = Pa-LogLine
Pa-Row 'start' "the app showed the theme's own at start" ($l -and $l.Id -eq $paOwnId -and $l.Theme -eq $paTheme) $(if ($l) { "$($l.Id) for $($l.Theme) ($($l.Why)), tone $($l.Tone)" } else { 'no Palette line' })
Pa-Visit 'start' $paOwnId -Player

# 1. each other palette: every page in it, the player as it was
foreach ($pal in $paSet | Select-Object -Skip 1) {
    Pa-Pick $pal[0] $pal[0] $pal[1]
    Pa-Visit $pal[0] $pal[0] -Player
}

# 2. the way out: the theme's own again, every page exactly as at the start
Pa-Pick 'own' $paOwnId $want[0]
Pa-Visit 'own' $paOwnId

# 3. the keyboard: the arrows move without picking, Space picks (the third palette: two steps right)
$list = Pa-OpenSettings
$sel = Pa-Options $list | Where-Object { Pa-IsSelected $_ } | Select-Object -First 1
[void][OffscreenUi]::SetFocus($sel)
Start-Sleep -Milliseconds 400
Key 0x27; Start-Sleep -Milliseconds 300; Key 0x27; Start-Sleep -Milliseconds 700
$key = "Palette$paTheme"
$still = "$((Pa-Setting).$key)"
Pa-Row 'keys' "Settings: the arrows move between the chips and pick nothing" (($still -eq '' -or $still -eq $paOwnId) -and (Pa-Selected $list) -eq $want[0]) "selected '$(Pa-Selected $list)'; $key = '$still'"
Key 0x20
Pa-Saved 'keys' $list $paSet[2][0] $paSet[2][1] 'picked with Space'

# 4. a restart: the pick is there from the start, the page drawn as before it
[void](Pa-OpenSettings)
$p = Pa-Grab; $paBefore = $null
if ($p) { try { $r = Pa-PageRect $p; $paBefore =([PaletteProbe]::Mode($p, $r[0], $r[1], $r[2], $r[3]))[0] } finally { Pa-Release $p } }
Step-Relaunch
$script:page = 'home'
$list = Pa-OpenSettings
Pa-Row 'restart' "Settings: '$($paSet[2][1])' still picked after a restart" ((Pa-Selected $list) -eq $paSet[2][1]) "selected '$(Pa-Selected $list)'"
$p = Pa-Grab; $after = $null
if ($p) { try { $r = Pa-PageRect $p; $after = ([PaletteProbe]::Mode($p, $r[0], $r[1], $r[2], $r[3]))[0] } finally { Pa-Release $p } }
Pa-Row 'restart' "Settings: drawn as before the restart" ($null -ne $paBefore -and $paBefore -eq $after) "before #$(if ($null -ne $paBefore) { Pa-Hex $paBefore }), after #$(if ($null -ne $after) { Pa-Hex $after })"

# 5. a live Light/Dark switch with the palette on: the light side's ground, the heading readable; and back
$paMode = if ($env:NIXIE_THEME -eq 'Light') { 'Light' } else { 'Dark' }
$paOther = if ($paMode -eq 'Light') { 'Dark' } else { 'Light' }
function Pa-WindowTheme([string]$Case, [string]$To) {
    [void][PaletteProbe]::WindowTheme($script:hwnd, $(if ($To -eq 'Light') { 1 } else { 2 }))
    $pattern = "\[harness\] the window's theme: `"?$To`"? \(shown `"?$To`"?\)"
    $line = Wait-Until {
        @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
                Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $pattern }
            }) | Select-Object -Last 1
    } -Seconds 8 -PollMs 250
    Start-Sleep -Milliseconds 1000
    Pa-Row $Case "the window switched to $To in place (as Windows' own switch; the PC's setting untouched)" ([bool]$line) $(if ($line) { 'the hook''s line' } else { 'no "[harness] the window''s theme" line (a dev build? NIXIE_HARNESS_POINTER=1?)' })
}
[void](Pa-OpenSettings)
Pa-WindowTheme 'mode' $paOther
$p = Pa-Grab
if ($p) {
    try {
        $r = Pa-PageRect $p; $m = [PaletteProbe]::Mode($p, $r[0], $r[1], $r[2], $r[3])
        $lum = [PaletteProbe]::Luminance($m[0])
        $okSide = if ($paOther -eq 'Light') { $lum -ge 0.5 } else { $lum -le 0.1 }
        Pa-Row 'mode' "Settings: the palette's $paOther side is drawn" $okSide ("ground #{0}, luminance {1:0.00}" -f (Pa-Hex $m[0]), $lum)
    }
    finally { Pa-Release $p }
}
Pa-Heading 'mode'
Pa-Shot $paSet[2][0] ("settings-" + $paOther)
Pa-WindowTheme 'mode-back' $paMode
Pa-Heading 'mode-back'

# 6. Find a setting: "palette" keeps the chips and hides the rest; emptied, the rest is back
[void](Pa-OpenSettings)
$box = Wait-Ui -Name 'Find a setting' -Type 'Edit' -Seconds 5
$vp = $null
if ($box -and $box.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp)) {
    $vp.SetValue('palette')
    Start-Sleep -Milliseconds 1200
    $chips = Find-Ui -Name 'Palette' -Type 'List' -OffscreenToo
    $other = Find-Ui -Name 'Accent color' -Type 'List' -OffscreenToo
    Pa-Row 'find' "Find a setting: 'palette' finds the Palette chips and hides the other settings" ([bool]$chips -and -not $other) "Palette list: $([bool]$chips); Accent color list still there: $([bool]$other)"
    $vp.SetValue('')
    Start-Sleep -Milliseconds 1200
    $back = Find-Ui -Name 'Accent color' -Type 'List' -OffscreenToo
    Pa-Row 'find' "Find a setting emptied: the other settings are back" ([bool]$back) "Accent color list: $([bool]$back)"
}
else { Pa-Row 'find' "Find a setting: 'palette' finds the Palette chips" $false 'no Find a setting box' }

# 7. (PALETTE_SWITCH=1) another layout theme shows its own palettes and pick; back, this theme's pick again
if ($env:PALETTE_SWITCH -eq '1') {
    $other = if ($paTheme -eq 'Editorial') { 'Classic' } else { 'Editorial' }
    if ($env:NIXIE_LAYOUT) { Say 'palette: the theme switch needs the saved theme (NIXIE_LAYOUT forces one): skipped' }
    else {
        Pa-SwitchTheme $other
        $list = Pa-OpenSettings
        $otherWant = @($paSets[$other] | ForEach-Object { $_[1] })
        $names = @(Pa-Options $list | ForEach-Object { $_.Current.Name })
        Pa-Row 'switch' "Settings: $other lists its own palettes with its own picked" (($names -join '|') -eq ($otherWant -join '|') -and (Pa-Selected $list) -eq $otherWant[0]) "$($names -join ', '); selected '$(Pa-Selected $list)'"
        Pa-SwitchTheme $paTheme
        $list = Pa-OpenSettings
        Pa-Row 'switch-back' "Settings: back in $paTheme, '$($paSet[2][1])' again" ((Pa-Selected $list) -eq $paSet[2][1]) "selected '$(Pa-Selected $list)'"
        $s = Pa-Setting
        Pa-Row 'switch-back' "each theme keeps its own pick" ("$($s."Palette$paTheme")" -eq $paSet[2][0] -and "$($s."Palette$other")" -in @('', $paSets[$other][0][0])) "Palette$paTheme = '$($s."Palette$paTheme")', Palette$other = '$($s."Palette$other")'"
    }
}

# 8. the theme's own again: the next run on this data starts as a new install would
Pa-Pick 'end' $paOwnId $want[0]

[IO.File]::WriteAllText((Join-Path $paDir 'palette.json'), (ConvertTo-Json @($paRows) -Depth 4), [Text.UTF8Encoding]::new($false))
Say ("palette: {0}/{1} checks passed" -f @($paRows | Where-Object { $_.ok }).Count, $paRows.Count)
