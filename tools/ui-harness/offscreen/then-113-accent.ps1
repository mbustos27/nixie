# Nixie 1.13: Settings > Appearance > Accent color, as drawn. Picks a swatch in Settings (UI Automation's Select on the
# "Accent color" list), then reads what PrintWindow draws (composition included): the top bar's picked tab (its line), the
# player bar's Play/Pause (its fill), the seek bar's played part and a WinUI control, the focused search box's underline (a
# gradient), each take the swatch's color, by hue and then exactly: the part's most common color is the fill the app's log
# says it gave the swatch (either side's, within 3 per channel), so Red is told from the theme's own pink.
# 1.13 brand: a new install starts in Nixie (the default, the logo's tube glow #FF801C), checked the same way; "Theme's own"
# is picked first and each part's exact color recorded, and "Theme's own" picked again later puts each part back to exactly
# it. The tube follows the choice: the window's icon as Windows has it (WM_GETICON, big and small: its N in the choice's
# hue) and the app's log line for it ("[tube] the window's icon glows #RRGGBB"), and About's logo in Settings (its card's
# icon, read by PrintWindow), after each pick and after the restart (the icon then from the saved copy). Last, Nixie picked
# again gives the shipped icon back. The swatch picked again survives a restart (the relaunch step),
# and a live Light/Dark switch of the window (the dev build's hook, HarnessPointer kind 14, as Windows' switch does it: the
# PC's own setting is never changed) shows the other side's fill on a Settings toggle at once, and back. With
# ACCENT_SWITCH=1, also a layout theme switch: the other theme shows its own choice (Theme's own) and the swatch comes back
# with the first theme (the other theme, never given a choice, shows Nixie).
#   run-offscreen.ps1 ... -Script home -NoA11y -Setting LayoutTheme=Classic -Then offscreen\then-113-accent.ps1
# accent-gate.ps1 runs it in the four layout themes, and the basics gate (tools\gate\manifest\brand113.psd1, NIXIE_LAYOUT) too.
# Dot-sourced by drive.ps1 after the steps. Every name here starts with Ac. Its Add-Type compiles under <Out>\accent\tmp
# (TEMP and TMP for that call), never in %TEMP%.
# ACCENT_SWATCH (default Teal): the swatch picked; ACCENT_SHOTS: a folder the player shot (swatch on, bar up) is copied to, as
# <theme>-<swatch>-player.png. Rows: <Out>\accent\accent.json. A color counts by its hue first (HSV, saturated and not dark:
# the chosen swatch's against the theme's own pink), then by the part's exact color (its most common saturated one).

$acSwatch = if ($env:ACCENT_SWATCH) { $env:ACCENT_SWATCH } else { 'Teal' }
$acHex = @{ Red = 'E5484D'; Amber = 'FFB224'; Green = '30A46C'; Teal = '12A594'; Blue = '3E63DD'; Violet = '8E4EC6'; Pink = 'D6409F' }[$acSwatch]
if (-not $acHex) { throw "ACCENT_SWATCH: no swatch '$acSwatch' (Nixie, the default, is checked by itself)" }
$acNixieHex = 'FF801C'           # Nixie (the default): the logo's tube glow
$acOwnGlowHex = 'F96985'         # the tube's glow for the theme's own: the theme's own dark accent
$acDir = Join-Path $Out 'accent'
New-Item -ItemType Directory -Force $acDir | Out-Null
$acRows = New-Object System.Collections.ArrayList
$acSettings = Join-Path $DataDir 'LocalSettings.json'

if (-not ('AccentProbe' -as [type])) {
    $acTmp = Join-Path $acDir 'tmp'
    New-Item -ItemType Directory -Force $acTmp | Out-Null
    $acTempWas = $env:TEMP, $env:TMP
    $env:TEMP = $acTmp; $env:TMP = $acTmp
    try {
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

  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);

  // the dev build's hook (HarnessPointer kind 14, NIXIE_HARNESS_POINTER=1 from run-offscreen): the window in Light (1) or Dark (2)
  public static bool WindowTheme(IntPtr main, int high) {
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)(14L | ((long)high << 16)), IntPtr.Zero);
  }

  // the most common color of the saturated, not dark pixels (as Count's) in a screen rectangle: "RRGGBB n", "" when none
  public static string Mode(Bitmap bmp, IntPtr main, int x0, int y0, int x1, int y1) {
    RECT r; GetWindowRect(main, out r);
    var seen = new System.Collections.Generic.Dictionary<int, int>();
    for (int y = Math.Max(0, y0 - r.T); y < Math.Min(bmp.Height, y1 - r.T); y++)
      for (int x = Math.Max(0, x0 - r.L); x < Math.Min(bmp.Width, x1 - r.L); x++) {
        var c = bmp.GetPixel(x, y);
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 64 || (max - min) / (double)max < 0.35) continue;
        int k = (c.R << 16) | (c.G << 8) | c.B; int n; seen.TryGetValue(k, out n); seen[k] = n + 1;
      }
    int best = -1, most = 0;
    foreach (var kv in seen) if (kv.Value > most) { most = kv.Value; best = kv.Key; }
    return best < 0 ? "" : string.Format("{0:X6} {1}", best, most);
  }

  public static double Hue(int r, int g, int b) {
    int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)); double d = max - min;
    if (d == 0) return -1;
    double h = max == r ? ((g - b) / d) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
    h *= 60; return h < 0 ? h + 360 : h;
  }

  // in a screen rectangle: { pixels of hue a, pixels of hue b, all pixels }; a pixel counts when saturated (HSV S >= 0.35)
  // and not dark (V >= 0.25), for the nearer of the two hues, when within tol degrees of it (Red and the theme's own pink are
  // 12 degrees apart: each pixel goes to the one it is nearer)
  public static int[] Count(Bitmap bmp, IntPtr main, int x0, int y0, int x1, int y1, double a, double b, double tol) {
    RECT r; GetWindowRect(main, out r);
    int na = 0, nb = 0, n = 0;
    for (int y = Math.Max(0, y0 - r.T); y < Math.Min(bmp.Height, y1 - r.T); y++)
      for (int x = Math.Max(0, x0 - r.L); x < Math.Min(bmp.Width, x1 - r.L); x++) {
        var c = bmp.GetPixel(x, y); n++;
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 64 || max == 0 || (max - min) / (double)max < 0.35) continue;
        double h = Hue(c.R, c.G, c.B);
        double da = Dist(h, a), db = Dist(h, b);
        if (Math.Min(da, db) > tol) continue;
        if (da < db) na++; else nb++;
      }
    return new[] { na, nb, n };
  }
  static double Dist(double h, double want) { double d = Math.Abs(h - want) % 360; return Math.Min(d, 360 - d); }

  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
  [DllImport("user32.dll")] static extern IntPtr GetClassLongPtr(IntPtr h, int index);

  // 1.13 brand: the window's icon as Windows has it (WM_GETICON: 1 big, 0 small, 2 small or the one Windows made for it);
  // null when it has none
  public static Bitmap Icon(IntPtr main, int which) {
    IntPtr h;
    if (SendMessageTimeout(main, 0x7F, (IntPtr)which, IntPtr.Zero, 2, 2000, out h) == IntPtr.Zero) h = IntPtr.Zero;
    if (h == IntPtr.Zero) h = GetClassLongPtr(main, which == 1 ? -14 : -34);
    if (h == IntPtr.Zero) return null;
    try { using (var icon = System.Drawing.Icon.FromHandle(h)) return icon.ToBitmap(); } catch (Exception) { return null; }
  }

  // in a screen rectangle: as Count, but only lit pixels (HSV V >= 0.55): a logo's glowing N on a card whose glass is a dark,
  // saturated tint of the theme's own pink (Classic's dusk #631B32, hue 346)
  public static int[] CountLit(Bitmap bmp, IntPtr main, int x0, int y0, int x1, int y1, double a, double b, double tol) {
    RECT r; GetWindowRect(main, out r);
    int na = 0, nb = 0, n = 0;
    for (int y = Math.Max(0, y0 - r.T); y < Math.Min(bmp.Height, y1 - r.T); y++)
      for (int x = Math.Max(0, x0 - r.L); x < Math.Min(bmp.Width, x1 - r.L); x++) {
        var c = bmp.GetPixel(x, y); n++;
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 140 || (max - min) / (double)max < 0.35) continue;
        double h = Hue(c.R, c.G, c.B), da = Dist(h, a), db = Dist(h, b);
        if (Math.Min(da, db) > tol) continue;
        if (da < db) na++; else nb++;
      }
    return new[] { na, nb, n };
  }

  // in the picture's own coordinates: the pixels within tol (per channel) of one exact color
  public static int Near(Bitmap bmp, int x0, int y0, int x1, int y1, int r, int g, int b, int tol) {
    int n = 0;
    for (int y = Math.Max(0, y0); y < Math.Min(bmp.Height, y1); y++)
      for (int x = Math.Max(0, x0); x < Math.Min(bmp.Width, x1); x++) {
        var c = bmp.GetPixel(x, y);
        if (Math.Abs(c.R - r) <= tol && Math.Abs(c.G - g) <= tol && Math.Abs(c.B - b) <= tol) n++;
      }
    return n;
  }

  // in a whole picture (an icon): { pixels of hue a, pixels of hue b, all opaque pixels }, as Count's
  public static int[] CountAll(Bitmap bmp, double a, double b, double tol) {
    int na = 0, nb = 0, n = 0;
    for (int y = 0; y < bmp.Height; y++)
      for (int x = 0; x < bmp.Width; x++) {
        var c = bmp.GetPixel(x, y); if (c.A < 128) continue; n++;
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 64 || (max - min) / (double)max < 0.35) continue;
        double h = Hue(c.R, c.G, c.B), da = Dist(h, a), db = Dist(h, b);
        if (Math.Min(da, db) > tol) continue;
        if (da < db) na++; else nb++;
      }
    return new[] { na, nb, n };
  }
}
"@
    }
    finally { $env:TEMP, $env:TMP = $acTempWas }
}

function Ac-HueOf([string]$Hex) { [AccentProbe]::Hue([Convert]::ToInt32($Hex.Substring(0, 2), 16), [Convert]::ToInt32($Hex.Substring(2, 2), 16), [Convert]::ToInt32($Hex.Substring(4, 2), 16)) }
$acHue = Ac-HueOf $acHex
# the theme's own: between its pink (#F96985, 348) and the crimson it is on light (#BC1E47, 344)
$acOwnHue = ((Ac-HueOf 'F96985') + (Ac-HueOf 'BC1E47')) / 2
# Nixie: its glow (#FF801C, 27) and its deeper shade on light (#A54D00, 28)
$acNixieHue = Ac-HueOf $acNixieHex
# what a part is drawn in ('swatch', 'own' or 'nixie'): its hue, the hue it is told from, and its name in the rows
function Ac-Want([string]$Want) {
    switch ($Want) {
        'swatch' { @{ Hue = $acHue; Other = $acOwnHue; Name = $acSwatch } }
        'own' { @{ Hue = $acOwnHue; Other = $acHue; Name = "theme's own" } }
        'nixie' { @{ Hue = $acNixieHue; Other = $acOwnHue; Name = 'Nixie' } }
        default { throw "Ac-Want: '$Want'" }
    }
}
$acTol = 25                      # each pixel to the nearer hue, within this; the exact check after it tells Red from the pink too
$acExactTol = 3                  # a swatch's part against the fill the log names (per channel)
$acOwn = @{}                     # each part's exact color with "Theme's own" first picked ('own1'): picked again, it must be back
$acMode = if ($env:NIXIE_THEME -eq 'Light') { 'Light' } else { 'Dark' }

function Ac-Row([string]$Case, [string]$What, [bool]$Ok, [string]$Detail) {
    [void]$acRows.Add([ordered]@{ case = $Case; check = $What; ok = $Ok; detail = $Detail })
    Check "accent | $Case | $What" $Ok $Detail
}

# what a rectangle of the window is drawn in now: { swatch, own, all } pixels (Count) and [3] its most common saturated color
# ("RRGGBB n")
function Ac-Read($Rect, [string]$Save, [double]$HueA = $acHue, [double]$HueB = $acOwnHue) {
    $bmp = [AccentProbe]::Grab($script:hwnd)
    if (-not $bmp) { return $null }
    try {
        if ($Save) { $bmp.Save((Join-Path $acDir (($Save -replace '[^A-Za-z0-9]+', '-') + '.png')), [System.Drawing.Imaging.ImageFormat]::Png) }
        $x0 = [int]$Rect.X; $y0 = [int]$Rect.Y; $x1 = [int]($Rect.X + $Rect.Width); $y1 = [int]($Rect.Y + $Rect.Height)
        $c = [AccentProbe]::Count($bmp, $script:hwnd, $x0, $y0, $x1, $y1, $HueA, $HueB, $acTol)
        $mode = [AccentProbe]::Mode($bmp, $script:hwnd, $x0, $y0, $x1, $y1)
        , @($c[0], $c[1], $c[2], $mode)   # one array, not its items
    }
    finally { $bmp.Dispose() }
}

# the fills the app gave the choice shown, from its log's last "Accent <id> for the <theme> theme (...): ... dark fill #X, light
# fill #Y" line: { Id, Dark, Light } (hex without #; 'own' for the theme's own)
function Ac-Fills {
    $line = @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Accent \w+ for the \w+ theme \(' }
        }) | Select-Object -Last 1
    if ($line -notmatch 'Accent (\w+) for the (\w+) theme \([^)]*\): .* dark fill #?(\w+), light fill #?(\w+)') { return $null }
    [pscustomobject]@{ Id = $Matches[1]; Theme = $Matches[2]; Dark = $Matches[3]; Light = $Matches[4] }
}

function Ac-Near([string]$A, [string]$B, [int]$Tol) {
    if ($A.Length -ne 6 -or $B.Length -ne 6) { return $false }
    foreach ($i in 0, 2, 4) { if ([Math]::Abs([Convert]::ToInt32($A.Substring($i, 2), 16) - [Convert]::ToInt32($B.Substring($i, 2), 16)) -gt $Tol) { return $false } }
    $true
}

# the part's exact color: a swatch's (Nixie's too) is the fill the log names for it (either side: a part's side is its bar's or
# page's), the theme's own the color the part had when "Theme's own" was first picked (recorded then, case 'own1')
function Ac-Exact([string]$Case, [string]$Part, [string]$Want, [string]$Mode) {
    $hex, $n = "$Mode".Split(' ')
    if ($Want -eq 'own') {
        if ($Case -eq 'own1') { $acOwn[$Part] = $hex; return }
        if ($Case -like 'switch*') { return } # another theme's own: its own colors
        $was = $acOwn[$Part]
        Ac-Row $Case "$Part is exactly its color with Theme's own first picked" ([bool]$was -and $hex -eq $was) "now #$hex ($n px), then #$was"
        return
    }
    $id = if ($Want -eq 'nixie') { 'Nixie' } else { $acSwatch }
    $fills = Ac-Fills
    $ok = $fills -and $fills.Id -eq $id -and ((Ac-Near $hex $fills.Dark $acExactTol) -or (Ac-Near $hex $fills.Light $acExactTol))
    $side = if ($fills -and (Ac-Near $hex $fills.Dark $acExactTol)) { 'dark' } elseif ($fills -and (Ac-Near $hex $fills.Light $acExactTol)) { 'light' } else { 'neither' }
    Ac-Row $Case "$Part is exactly the $id fill the app gave it" ([bool]$ok) "#$hex ($n px) = the $side fill; the log: $(if ($fills) { "$($fills.Id) dark #$($fills.Dark), light #$($fills.Light)" } else { 'no Accent line' })"
}

# a part drawn in the color wanted ('swatch' or 'own'): at least $Min of its pixels in that hue, at most a fifth as many in the other
function Ac-Expect([string]$Case, [string]$Part, $Rect, [string]$Want, [int]$Min) {
    $w = Ac-Want $Want
    if (-not $Rect -or $Rect.Width -le 0) { Ac-Row $Case "$Part is drawn in the $($w.Name) color" $false 'not found on screen'; return }
    $c = $null
    $ok = $false
    # a redraw can take a frame or two after the pick
    $deadline = (Get-Date).AddSeconds(3)
    do {
        $c = Ac-Read $Rect '' $w.Hue $w.Other
        if ($c) {
            $mine, $other = $c[0], $c[1]
            $ok = $mine -ge $Min -and $other -le [Math]::Max(3, [int]($mine / 5))
        }
        if (-not $ok) { Start-Sleep -Milliseconds 250 }
    } while (-not $ok -and (Get-Date) -lt $deadline)
    if (-not $ok) { [void](Ac-Read $Rect "$Case-$Part" $w.Hue $w.Other) }
    if ($ok) {
        # the exact check wants the settled color: the player's controls slide and fade in, and a read in their last frames
        # is a step off (#F86884 for #F96985, a row of the seek bar apart). Read until two reads 300 ms apart agree.
        $until = (Get-Date).AddSeconds(2)
        do {
            Start-Sleep -Milliseconds 300
            $again = Ac-Read $Rect '' $w.Hue $w.Other
            $steady = $again -and $again[3] -eq $c[3]
            if ($again -and $again[3]) { $c = $again }
        } while (-not $steady -and (Get-Date) -lt $until)
    }
    $detail = if ($c) { "$($w.Name)-hue px $($c[0]), other-hue px $($c[1]), of $($c[2]) (rect $([int]$Rect.X),$([int]$Rect.Y) $([int]$Rect.Width)x$([int]$Rect.Height)); most #$($c[3])" } else { 'no grab (minimized?)' }
    Ac-Row $Case "$Part is drawn in the $($w.Name) color" $ok $detail
    if ($c) { Ac-Exact $Case $Part $Want $c[3] }
}

# --- a WinUI control: the search box focused (its underline is WinUI's TextControlElevationBorderFocusedBrush, a gradient) ---
function Ac-SearchBox([string]$Case, [string]$Want) {
    $edit = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 5
    if (-not $edit) { Ac-Row $Case "the focused search box's underline is drawn in the $((Ac-Want $Want).Name) color" $false 'no search box'; return }
    [void][OffscreenUi]::SetFocus($edit)
    Start-Sleep -Milliseconds 700
    $r = [OffscreenUi]::RectOf($edit)
    # its last 3 rows, short of the rounded corners: the 2 px line WinUI draws there when it has the focus
    $rect = [System.Windows.Rect]::new($r.X + 12, $r.Y + $r.Height - 3, [Math]::Max(0, $r.Width - 24), 3)
    Ac-Expect $Case 'the focused search box''s underline' $rect $Want 100
    Key 0x1B   # Esc: nothing typed, the box keeps no text
}

# --- a live Light/Dark switch: a Settings toggle (WinUI's ToggleSwitchFillOn) takes the side's fill at once -----------------------
function Ac-ToggleFill([string]$Case, [string]$Side) {
    $toggle = Wait-Ui -Name "Include shows I'm rewatching" -Type 'Button' -Seconds 5
    $what = "Settings: the 'Include shows I'm rewatching' switch (on) is the $Side side's $acSwatch fill"
    if (-not $toggle) { Ac-Row $Case $what $false 'no switch'; return }
    $fills = Ac-Fills
    $want = if ($fills) { if ($Side -eq 'Light') { $fills.Light } else { $fills.Dark } } else { '' }
    $hex = ''; $n = 0
    $deadline = (Get-Date).AddSeconds(4)
    do {
        $c = Ac-Read ([OffscreenUi]::RectOf($toggle))
        if ($c) { $hex, $n = "$($c[3])".Split(' ') }
        if (Ac-Near $hex $want $acExactTol) { break }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    Ac-Row $Case $what ([bool]$want -and (Ac-Near $hex $want $acExactTol)) "#$hex ($n px); the log's $Side fill #$want"
}
function Ac-WindowTheme([string]$Case, [string]$To) {
    [void][AccentProbe]::WindowTheme($script:hwnd, $(if ($To -eq 'Light') { 1 } else { 2 }))
    # the hook's line, the theme asked for and the one the window's content shows ('[harness] the window's theme: "Light"
    # (shown "Light")': the log quotes them). Each side is asked for once in a run, so a line there is this switch's
    $pattern = "\[harness\] the window's theme: `"?$To`"? \(shown `"?$To`"?\)"
    $line = Wait-Until {
        @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
                Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $pattern }
            }) | Select-Object -Last 1
    } -Seconds 8 -PollMs 250
    Start-Sleep -Milliseconds 800
    Ac-Row $Case "the window switched to $To in place (as Windows' own switch; the PC's setting untouched)" ([bool]$line) $(if ($line) { "$line".Substring([Math]::Max(0, "$line".IndexOf('[harness]'))) } else { 'no "[harness] the window''s theme" line (a dev build? NIXIE_HARNESS_POINTER=1?)' })
}

function Ac-Setting {
    $s = Get-Content -LiteralPath $acSettings -Raw -Encoding utf8 | ConvertFrom-Json
    $s
}
function Ac-ThemeKey {
    # the basics gate forces the theme with NIXIE_LAYOUT (the saved one is then not the one shown)
    if ($env:NIXIE_LAYOUT) { return "$env:NIXIE_LAYOUT" }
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
    $id = if ($Name -eq "Theme's own") { 'ThemeOwn' } elseif ($Name -like 'Nixie*') { 'Nixie' } else { $Name }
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
    # the bar can be missing from the accessibility tree for a moment while Home loads (Drive-in's, under load): look again
    $rect = $null
    $until = (Get-Date).AddSeconds(6)
    do {
        $pane = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id)
        $tab = if ($pane) { [OffscreenUi]::NavItem($pane, 'Home') } else { $null }
        $rect = if ($tab) { [OffscreenUi]::RectOf($tab) } else { $null }
        if (-not $rect -or $rect.Width -le 0) { $rect = $null; Start-Sleep -Milliseconds 400 }
    } while (-not $rect -and (Get-Date) -lt $until)
    # the tab's lower half, short of its last 4 px: the line sits 8 px up, and Editorial's sunset rule (decoration, its own
    # colors) runs along the bar's bottom edge, where the tab ends
    if ($rect) { $rect = [System.Windows.Rect]::new($rect.X, $rect.Y + $rect.Height / 2, $rect.Width, $rect.Height / 2 - 4) }
    Ac-Expect $Case 'the top bar''s picked tab (Home)' $rect $Want 12
    if ($Case -in @('pick', 'start', 'own1')) { Shot "accent-home-$Case" }   # own1: the look before 1.13's default, for the eye
    if ($Case -in @('start', 'own1', 'pick', 'own', 'restart', 'nixie')) { Ac-CineProgress $Case $Want }
}

# 1.13 brand, found by this run's Cinematic shots once Nixie was the default: Home in orange, the cards' progress bars still the
# theme's own pink. A card takes its brushes from the copy of Cards.xaml in the app's own resources (CinematicResources), which
# the accent never recolored. Read: Home below the top bar, the pixels exactly the bars' own #F96985: many with Theme's own
# (the bars are on screen), none to speak of under any other choice (read for 3 s: a bar drawn late is seen too).
function Ac-CineProgress([string]$Case, [string]$Want) {
    if ((Ac-ThemeKey) -ne 'Cinematic') { return }
    $own = $Want -eq 'own'
    $most = -1
    $until = (Get-Date).AddSeconds($(if ($own) { 6 } else { 3 }))
    do {
        $bmp = [AccentProbe]::Grab($script:hwnd)
        if ($bmp) {
            try { $n = [AccentProbe]::Near($bmp, 0, 80, $bmp.Width, $bmp.Height, 0xF9, 0x69, 0x85, 2) } finally { $bmp.Dispose() }
            $most = [Math]::Max($most, $n)
        }
        if ($own -and $most -ge 150) { break }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $until)
    $w = Ac-Want $Want
    $ok = if ($own) { $most -ge 150 } else { $most -ge 0 -and $most -le 20 }
    if (-not $ok) { [void](Ac-Read ([System.Windows.Rect]::new(0, 0, 1, 1)) "$Case-cine-progress") }
    Ac-Row $Case "Cinematic's card progress bars are in the $($w.Name) color, not left the theme's own pink" ([bool]$ok) "px exactly #F96985 on Home: $(if ($most -lt 0) { 'no grab' } else { $most }) ($(if ($own) { 'want 150 or more: the bars are on screen' } else { 'want 20 at most' }))"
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
    # the played part's line only (the middle 5 rows, the first half): the bar is see-through, and the test video's color bars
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

# --- 1.13 brand: the tube follows the choice ------------------------------------------------------------------------------------
# the glow the tube should have: Nixie's own, the theme's own dark accent, or the swatch's dark fill (the log's)
function Ac-GlowWanted([string]$Want) {
    switch ($Want) {
        'nixie' { $acNixieHex }
        'own' { $acOwnGlowHex }
        default { $f = Ac-Fills; if ($f -and $f.Id -eq $acSwatch) { "$($f.Dark)".ToUpperInvariant() } else { '' } }
    }
}

# the app's last "[tube] the window's icon glows #RRGGBB (why, how)" line: { Glow, Why, How, Line }
function Ac-TubeLine {
    $line = @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match "\[tube\] the window's icon glows" }
        }) | Select-Object -Last 1
    if ($line -notmatch "\[tube\] the window's icon glows `"?#([0-9A-Fa-f]{6})`"? \(`"?(\w+)`"?, `"?([^)`"]*)`"?\)") { return $null }
    [pscustomobject]@{ Glow = $Matches[1].ToUpperInvariant(); Why = $Matches[2]; How = $Matches[3]; Line = "$line".Substring([Math]::Max(0, "$line".IndexOf('[tube]'))) }
}

# the window's icon: the log says the glow wanted, and the icon Windows has for the window (big and small) has its N in that
# hue, not the other (Nixie's orange for a swatch or the theme's own; the theme's own pink for Nixie); $How: the log's how
# ('shipped', 'saved copy', 'made in')
function Ac-Icon([string]$Case, [string]$Want, [string]$How) {
    $w = Ac-Want $Want
    $glow = Ac-GlowWanted $Want
    $glowHue = if ($glow) { Ac-HueOf $glow } else { $w.Hue }
    $otherHue = if ($Want -eq 'nixie') { $acOwnHue } else { $acNixieHue }
    $tube = Wait-Until { $t = Ac-TubeLine; if ($t -and $t.Glow -eq $glow) { $t } } -Seconds 10 -PollMs 250
    if (-not $tube) { $tube = Ac-TubeLine }
    $howOk = -not $How -or ($tube -and $tube.How -like "$How*")
    Ac-Row $Case "the window's icon glows in $($w.Name) (#$glow), the log$(if ($How) { ", from the $How" })" ([bool]$glow -and $tube -and $tube.Glow -eq $glow -and $howOk) $(if ($tube) { $tube.Line } else { 'no "[tube]" line' })
    foreach ($which in @(@{ Kind = 1; Name = 'big' }, @{ Kind = 0; Name = 'small' })) {
        $c = $null; $size = ''; $ok = $false
        $deadline = (Get-Date).AddSeconds(4)
        do {
            $bmp = [AccentProbe]::Icon($script:hwnd, $which.Kind)
            if ($bmp) {
                try {
                    $c = [AccentProbe]::CountAll($bmp, $glowHue, $otherHue, $acTol); $size = "$($bmp.Width)x$($bmp.Height)"
                    $ok = $c[0] -ge 3 -and $c[1] -le [Math]::Max(1, [int]($c[0] / 5))
                    if (-not $ok -and (Get-Date) -ge $deadline.AddMilliseconds(-300)) { $bmp.Save((Join-Path $acDir ("$Case-icon-$($which.Name).png")), [System.Drawing.Imaging.ImageFormat]::Png) }
                }
                finally { $bmp.Dispose() }
            }
            if (-not $ok) { Start-Sleep -Milliseconds 300 }
        } while (-not $ok -and (Get-Date) -lt $deadline)
        Ac-Row $Case "the window's $($which.Name) icon, as Windows has it, has its N in $($w.Name)'s hue" ([bool]$ok) $(if ($c) { "$size`: $([int]$glowHue)-degree px $($c[0]), $([int]$otherHue)-degree px $($c[1]), of $($c[2]) opaque" } else { 'no icon (WM_GETICON)' })
    }
}

# About's logo in Settings: the card's icon (the tube, 20 view pixels) is drawn in the choice's glow, read by PrintWindow
function Ac-About([string]$Case, [string]$Want) {
    $w = Ac-Want $Want
    [void](Ac-OpenSettings)
    $link = Wait-Ui -Name 'License: GPL-3.0' -OffscreenToo -Seconds 8
    if (-not $link) { Ac-Row $Case "About's logo is the tube in $($w.Name)" $false 'no About card (its License link)'; return }
    $si = $null; if ($link.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$si)) { try { $si.ScrollIntoView() } catch {} }
    [void][OffscreenUi]::SetFocus($link)
    Start-Sleep -Milliseconds 800
    $card = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($link)
    $r = if ($card) { [OffscreenUi]::RectOf($card) } else { $null }
    if (-not $r -or $r.Width -le 0) { Ac-Row $Case "About's logo is the tube in $($w.Name)" $false 'the About card has no place on screen'; return }
    # the card's left 64 view pixels, its whole height: the header icon and nothing else in color
    $glow = Ac-GlowWanted $Want
    $glowHue = if ($glow) { Ac-HueOf $glow } else { $w.Hue }
    $otherHue = if ($Want -eq 'nixie') { $acOwnHue } else { $acNixieHue }
    $rect = [System.Windows.Rect]::new($r.X, $r.Y, [Math]::Min(64, $r.Width), $r.Height)
    $c = $null; $ok = $false
    $deadline = (Get-Date).AddSeconds(4)
    do {
        # its lit pixels only: the card's glass is a dark tint of the theme's own pink in Classic
        $bmp = [AccentProbe]::Grab($script:hwnd)
        if ($bmp) {
            try { $c = [AccentProbe]::CountLit($bmp, $script:hwnd, [int]$rect.X, [int]$rect.Y, [int]($rect.X + $rect.Width), [int]($rect.Y + $rect.Height), $glowHue, $otherHue, $acTol) }
            finally { $bmp.Dispose() }
        }
        $ok = $c -and $c[0] -ge 4 -and $c[1] -le [Math]::Max(1, [int]($c[0] / 5))
        if (-not $ok) { Start-Sleep -Milliseconds 300 }
    } while (-not $ok -and (Get-Date) -lt $deadline)
    if (-not $ok) { [void](Ac-Read $rect "$Case-about" $glowHue $otherHue) }
    Ac-Row $Case "About's logo is the tube in $($w.Name) (#$glow)" ([bool]$ok) $(if ($c) { "lit $([int]$glowHue)-degree px $($c[0]), lit $([int]$otherHue)-degree px $($c[1]), of $($c[2]) (rect $([int]$rect.X),$([int]$rect.Y) $([int]$rect.Width)x$([int]$rect.Height))" } else { 'no grab' })
    if ($Case -in @('start', 'pick')) { Shot "accent-about-$Case" }
}

# --- the run -----------------------------------------------------------------------------------------------------------------
$acTheme = Ac-ThemeKey
Say "accent: $acSwatch (#$acHex, hue $([int]$acHue)) in the $acTheme theme; Nixie #$acNixieHex (hue $([int]$acNixieHue)) the default"

# 0. a new install: Nixie, the default (1.13 brand): the picker on it, every part in its fill, the shipped icon, About's tube
$list = Ac-OpenSettings
$names = @(Ac-Options $list | ForEach-Object { $_.Current.Name })
Ac-Row 'start' "Settings: the nine choices in order, Nixie first" (($names -join '|') -eq "Nixie (default)|Theme's own|Red|Amber|Green|Teal|Blue|Violet|Pink") ($names -join ', ')
Ac-Row 'start' "Settings: Nixie (default) is the choice on a new install" ((Ac-Selected $list) -eq 'Nixie (default)') "selected '$(Ac-Selected $list)'"
Ac-Icon 'start' 'nixie' 'shipped'
Ac-About 'start' 'nixie'
Ac-SearchBox 'start' 'nixie'
Ac-HomeTab 'start' 'nixie'
Ac-Player 'start' 'nixie'

# 1. Theme's own: the look before 1.13's default; each part's exact color recorded for "Theme's own" to be held to
Ac-Pick 'own1' "Theme's own"
Ac-Icon 'own1' 'own'
Ac-SearchBox 'own1' 'own'
Ac-HomeTab 'own1' 'own'
Ac-Player 'own1' 'own'

# 2. a swatch: at once, the icon, About's tube, the search box, the tab, Play and the seek bar (and the owner's shot)
Ac-Pick 'pick' $acSwatch
Ac-Icon 'pick' 'swatch'
Ac-About 'pick' 'swatch'
Ac-SearchBox 'pick' 'swatch'
Ac-HomeTab 'pick' 'swatch'
Ac-Player 'pick' 'swatch' -Shot

# 3. Theme's own puts each back, exactly
Ac-Pick 'own' "Theme's own"
Ac-Icon 'own' 'own'
Ac-SearchBox 'own' 'own'
Ac-HomeTab 'own' 'own'
Ac-Player 'own' 'own'

# 4. the swatch again, then a restart: it is there from the start, the icon from the saved copy
Ac-Pick 'again' $acSwatch
Step-Relaunch
$script:page = 'home'
Ac-Icon 'restart' 'swatch' 'saved copy'
Ac-HomeTab 'restart' 'swatch'
$list = Ac-OpenSettings
Ac-Row 'restart' "Settings: '$acSwatch' still picked after the restart" ((Ac-Selected $list) -eq $acSwatch) "selected '$(Ac-Selected $list)'"
Ac-About 'restart' 'swatch'
Ac-Player 'restart' 'swatch'

# 4b. a live Light/Dark switch with the swatch on: the other side's brushes were recolored too, and back
$acOther = if ($acMode -eq 'Light') { 'Dark' } else { 'Light' }
[void](Ac-OpenSettings)
Ac-ToggleFill 'mode' $acMode
Ac-WindowTheme 'mode' $acOther
Ac-ToggleFill 'mode' $acOther
Ac-SearchBox 'mode' 'swatch'
Shot "accent-mode-$($acOther.ToLowerInvariant())"
Ac-HomeTab 'mode' 'swatch'
[void](Ac-OpenSettings)
Ac-WindowTheme 'mode-back' $acMode
Ac-ToggleFill 'mode-back' $acMode

# 5. (ACCENT_SWITCH=1) another layout theme shows its own choice, Nixie (never given one); back, the swatch again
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
    Ac-Row 'switch' "Settings: $other shows its own choice (Nixie, never given one)" ((Ac-Selected $list) -eq 'Nixie (default)') "selected '$(Ac-Selected $list)'"
    Ac-Icon 'switch' 'nixie'
    Ac-HomeTab 'switch' 'nixie'
    Ac-SwitchTheme $acTheme
    $list = Ac-OpenSettings
    Ac-Row 'switch-back' "Settings: back in $acTheme, '$acSwatch' again" ((Ac-Selected $list) -eq $acSwatch) "selected '$(Ac-Selected $list)'"
    Ac-Icon 'switch-back' 'swatch'
    Ac-HomeTab 'switch-back' 'swatch'
    $s = Ac-Setting
    Ac-Row 'switch-back' "each theme saved its own choice" ("$($s."Accent$acTheme")" -eq $acSwatch -and "$($s."Accent$other")" -in @('', 'Nixie')) "Accent$acTheme = '$($s."Accent$acTheme")', Accent$other = '$($s."Accent$other")'"
}

# 6. Nixie picked again: the shipped icon back, About's tube and the tab in its glow
Ac-Pick 'nixie' 'Nixie (default)'
Ac-Icon 'nixie' 'nixie' 'shipped'
Ac-About 'nixie' 'nixie'
Ac-HomeTab 'nixie' 'nixie'

[IO.File]::WriteAllText((Join-Path $acDir 'accent.json'), (ConvertTo-Json @($acRows) -Depth 4), [Text.UTF8Encoding]::new($false))
Say ("accent: {0}/{1} checks passed" -f @($acRows | Where-Object { $_.ok }).Count, $acRows.Count)
