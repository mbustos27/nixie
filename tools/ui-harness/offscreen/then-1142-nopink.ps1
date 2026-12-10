# Nixie 1.14.2 (the owner, Editorial, accent Nixie: "the pink top bar is still there"): with the accent Nixie (a new install's
# default) no theme pink is left in the chrome. Visits Home, a title page (the fixture's series), the player and Settings, and in
# each reads what PrintWindow draws (composition included) for pixels in the themes' own accent hue: OKLCH hue 330 to 35 degrees
# (Classic's #F96985 is 11, Editorial's rose #E6385F 13, the peach #F7AA9C 31; Nixie's orange is 51, and its hills seen through
# Classic's glass over the plum ground blend to about 40: the first run's Settings), chroma 0.06 or more and lightness 0.35 or
# more (the dark grounds and panels are the palette's, not the accent's):
#   - the top bar and the rule under it: the band from the window's top to 14 px under the top bar's nav items;
#   - every text element (UI Automation's raw view): its glyphs' color (the color farthest in contrast from its ground) is not in
#     that hue (kickers, headings, numbers, "min left", timecodes);
#   - the whole page, in Classic, Editorial and Cinematic, on Home, the title page and Settings (the horizon line, the arc, the
#     hills): at most 60 pixels of hue 330 to 28 (Settings: the Theme, Accent color and Palette lists' pictures left out). A
#     narrower window: an accent-colored shape seen through glass over the plum ground blends to hue 33-38 (the second run's
#     Classic Settings: its hills, now orange, under a card read #713022, rust to the eye); the 1.14.1 pinks it must catch are
#     hue 5 to 15 (the hills #671F34 and #5B1028, the horizon #813F49, the rule's bands). Not the player's (the video).
#   - 1.14.3 (the owner: "Drive-in's background should change too", no pink left in it): Drive-in's Home, its sky, sun, stars,
#     hills and lot: of the page's lit colored pixels (lightness 0.35+, chroma 0.06+; 400,000 of them under 1.14.2, the scene's),
#     at most 1% in hue 330-28 (1.14.2: 96%; the sun and sparkles alone, before they followed: 6.8%; the board's tube digits'
#     glow is the rest) and at least half within 15 degrees of the accent's hue (Nixie's #FF801C, 52); the title page and
#     Settings hold the 60 pixels as the other themes do.
# Run with FAKESERVER_ART=black (every poster and backdrop black: pictures never count), NIXIE_THEME=Dark, NIXIE_LAYOUT=<theme>:
#   run-offscreen.ps1 ... -Script home -NoA11y -Then offscreen\then-1142-nopink.ps1
# The basics gate runs it in the four themes (tools\gate\manifest\nopink1142.psd1). Rows: <Out>\nopink\nopink.json.
# Dot-sourced by drive.ps1 after the steps. Every name here starts with Np. Its Add-Type compiles under <Out>\nopink\tmp.

$npDir = Join-Path $Out 'nopink'
New-Item -ItemType Directory -Force $npDir | Out-Null
$npRows = New-Object System.Collections.ArrayList

if (-not ('NoPinkProbe' -as [type])) {
    $npTmp = Join-Path $npDir 'tmp'
    New-Item -ItemType Directory -Force $npTmp | Out-Null
    $npTempWas = $env:TEMP, $env:TMP
    $env:TEMP = $npTmp; $env:TMP = $npTmp
    try {
        Add-Type -ReferencedAssemblies System.Drawing @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class NoPinkProbe {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

  public sealed class Picture { public int W, H, Left, Top; public int[] Px; public bool[] Pink, Deep; }

  public static Picture Grab(IntPtr main, string save) {
    RECT r; if (!GetWindowRect(main, out r)) return null;
    int w = r.R - r.L, h = r.B - r.T; if (w <= 0 || h <= 0 || IsIconic(main)) return null;
    using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
      using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); try { PrintWindow(main, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
      var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
      var px = new int[w * h];
      try { for (int y = 0; y < h; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), px, y * w, w); }
      finally { bmp.UnlockBits(data); }
      var pink = new bool[px.Length];
      var deep = new bool[px.Length];
      var memo = new Dictionary<int, int>();
      for (int i = 0; i < px.Length; i++) {
        int k = px[i] & 0xFFFFFF; px[i] = k; int v;
        if (!memo.TryGetValue(k, out v)) { v = (IsPink(k, 35) ? 1 : 0) | (IsPink(k, 28) ? 2 : 0); memo[k] = v; }
        pink[i] = (v & 1) != 0; deep[i] = (v & 2) != 0;
      }
      if (!string.IsNullOrEmpty(save)) {
        // the hue map: magenta where the theme's accent hue is, the picture dimmed elsewhere
        using (var map = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
          var md = map.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
          var o = new int[w];
          try {
            for (int y = 0; y < h; y++) {
              for (int x = 0; x < w; x++) { int k = px[y * w + x]; o[x] = pink[y * w + x] ? unchecked((int)0xFFFF00FF) : unchecked((int)0xFF000000) | ((k >> 16 & 255) / 3 << 16) | ((k >> 8 & 255) / 3 << 8) | ((k & 255) / 3); }
              Marshal.Copy(o, 0, IntPtr.Add(md.Scan0, y * md.Stride), w);
            }
          }
          finally { map.UnlockBits(md); }
          map.Save(save, ImageFormat.Png);
        }
      }
      return new Picture { W = w, H = h, Left = r.L, Top = r.T, Px = px, Pink = pink, Deep = deep };
    }
  }

  static double Lin(int c) { double s = c / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
  public static double Luminance(int rgb) { return 0.2126 * Lin(rgb >> 16 & 255) + 0.7152 * Lin(rgb >> 8 & 255) + 0.0722 * Lin(rgb & 255); }
  public static double Contrast(int a, int b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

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

  // in the themes' own accent hue: hue 330..<upTo> (35: a glyph's or the rule's own color; 28: a page's blends), chroma >= 0.06,
  // lightness >= 0.35
  public static bool IsPink(int rgb) { return IsPink(rgb, 35); }
  public static bool IsPink(int rgb, double upTo) {
    var c = Lch(rgb);
    return c[0] >= 0.35 && c[1] >= 0.06 && (c[2] >= 330 || c[2] <= upTo);
  }

  // 1.14.3: the lit colored pixels (lightness 0.35+, chroma 0.06+) outside <skip>: { lit, in hue 330-28, within <width> degrees
  // of <hue> }
  static readonly Dictionary<int, double[]> lchs = new Dictionary<int, double[]>();
  public static int[] Share(Picture p, int[] skip, double hue, double width) {
    int lit = 0, deep = 0, near = 0;
    for (int y = 0; y < p.H; y++) for (int x = 0; x < p.W; x++) {
      int k = p.Px[y * p.W + x]; double[] c;
      if (!lchs.TryGetValue(k, out c)) { c = Lch(k); lchs[k] = c; }
      if (c[0] < 0.35 || c[1] < 0.06) continue;
      bool skipped = false;
      for (int s = 0; skip != null && s + 3 < skip.Length; s += 4) if (x >= skip[s] && x < skip[s + 2] && y >= skip[s + 1] && y < skip[s + 3]) { skipped = true; break; }
      if (skipped) continue;
      lit++;
      if (c[2] >= 330 || c[2] <= 28) deep++;
      double d = Math.Abs(c[2] - hue) % 360; if (d > 180) d = 360 - d;
      if (d <= width) near++;
    }
    return new[] { lit, deep, near };
  }

  static void Clip(Picture p, ref int x0, ref int y0, ref int x1, ref int y1) {
    x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(p.W, x1); y1 = Math.Min(p.H, y1);
  }

  // the pink pixels in a rectangle, those inside any of the <skip> rectangles (x0, y0, x1, y1 each) not counted; { count, x, y } of the first
  public static int[] Count(Picture p, int x0, int y0, int x1, int y1, int[] skip) { return Count(p, x0, y0, x1, y1, skip, false); }
  public static int[] Count(Picture p, int x0, int y0, int x1, int y1, int[] skip, bool deep) {
    Clip(p, ref x0, ref y0, ref x1, ref y1);
    var mask = deep ? p.Deep : p.Pink;
    int n = 0, fx = -1, fy = -1;
    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) {
      if (!mask[y * p.W + x]) continue;
      bool skipped = false;
      for (int s = 0; skip != null && s + 3 < skip.Length; s += 4) if (x >= skip[s] && x < skip[s + 2] && y >= skip[s + 1] && y < skip[s + 3]) { skipped = true; break; }
      if (skipped) continue;
      if (n == 0) { fx = x; fy = y; }
      n++;
    }
    return new[] { n, fx, fy };
  }

  // a text element's glyph color: the ground is the most common color in its rectangle, the text the color on 3 pixels or more
  // farthest from it in contrast; { text rgb, ground rgb } (text = ground: nothing drawn)
  public static int[] TextColor(Picture p, int x0, int y0, int x1, int y1) {
    Clip(p, ref x0, ref y0, ref x1, ref y1);
    var seen = new Dictionary<int, int>();
    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int k = p.Px[y * p.W + x]; int n; seen.TryGetValue(k, out n); seen[k] = n + 1; }
    int ground = 0, most = -1;
    foreach (var kv in seen) if (kv.Value > most) { most = kv.Value; ground = kv.Key; }
    int text = ground; double best = 1;
    foreach (var kv in seen) { if (kv.Value < 3) continue; double c = Contrast(kv.Key, ground); if (c > best) { best = c; text = kv.Key; } }
    return new[] { text, ground };
  }
}
"@
    }
    finally { $env:TEMP, $env:TMP = $npTempWas }
}

function Np-Hex([int]$Rgb) { '{0:X6}' -f $Rgb }
function Np-Row([string]$Page, [string]$What, [bool]$Ok, [string]$Detail) {
    [void]$npRows.Add([ordered]@{ page = $Page; check = $What; ok = $Ok; detail = $Detail })
    Check "nopink | $Page | $What" $Ok $Detail
}
function Np-Theme {
    if ($env:NIXIE_LAYOUT) { return $env:NIXIE_LAYOUT }
    $f = Join-Path $DataDir 'LocalSettings.json'
    $t = if (Test-Path -LiteralPath $f) { "$((Get-Content -LiteralPath $f -Raw -Encoding utf8 | ConvertFrom-Json).LayoutTheme)" }
    if ($t) { $t } else { 'DriveIn' }
}

# the rectangles of the window's elements of a control type (raw view: the kickers are Raw to Narrator), in the picture's coordinates
function Np-Rects($P, $Type, [string]$Name) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $Type)
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    foreach ($e in $all) {
        try {
            $c = $e.Current
            if ($Name -and $c.Name -ne $Name) { continue }
            $r = $c.BoundingRectangle
            if ($r.IsEmpty -or $r.Width -lt 4 -or $r.Height -lt 4) { continue }
            $x0 = [int]($r.X - $P.Left); $y0 = [int]($r.Y - $P.Top); $x1 = [int]($x0 + $r.Width); $y1 = [int]($y0 + $r.Height)
            if ($x1 -le 0 -or $y1 -le 0 -or $x0 -ge $P.W -or $y0 -ge $P.H) { continue }
            [pscustomobject]@{ Name = $c.Name; X0 = $x0; Y0 = $y0; X1 = $x1; Y1 = $y1 }
        }
        catch { }
    }
}

# the bottom of the top bar: the lowest of its nav items ("Home", "Settings": in the window's top fifth)
function Np-TopBarBottom($P) {
    $bottom = 0
    foreach ($name in @('Home', 'Settings', 'Search')) {
        foreach ($t in @([System.Windows.Automation.ControlType]::ListItem, [System.Windows.Automation.ControlType]::Button, [System.Windows.Automation.ControlType]::TabItem, [System.Windows.Automation.ControlType]::Hyperlink)) {
            foreach ($r in @(Np-Rects $P $t $name)) { if ($r.Y1 -lt $P.H / 5 -and $r.Y1 -gt $bottom) { $bottom = $r.Y1 } }
        }
    }
    if ($bottom -le 0) { $bottom = 64 }
    $bottom
}

function Np-Page([string]$Page, [switch]$Whole, [switch]$SkipPreviews, [switch]$Scene) {
    Start-Sleep -Milliseconds 1500
    $map = Join-Path $npDir ("{0}-{1}-map.png" -f (Np-Theme), $Page).ToLowerInvariant()
    $p = [NoPinkProbe]::Grab($script:hwnd, $map)
    if (-not $p) { Np-Row $Page 'the page is drawn' $false 'no grab (minimized?)'; return }
    Shot ("nopink-$Page")
    # 1. the top bar and its rule
    $bar = Np-TopBarBottom $p
    $c = [NoPinkProbe]::Count($p, 0, 0, $p.W, $bar + 14, $null)
    Np-Row $Page "the top bar and the rule under it hold no theme pink" ($c[0] -le 8) ("{0} px in the band 0..{1} (8 at most){2}; map {3}" -f $c[0], ($bar + 14), $(if ($c[0]) { " first at $($c[1]),$($c[2]) #$(Np-Hex $p.Px[$c[2] * $p.W + $c[1]])" }), $map)
    # 2. every text element's glyphs
    $texts = @(Np-Rects $p ([System.Windows.Automation.ControlType]::Text) $null)
    $pinkTexts = New-Object System.Collections.ArrayList
    foreach ($t in $texts) {
        if (($t.X1 - $t.X0) * ($t.Y1 - $t.Y0) -gt 400000) { continue } # a text block bigger than a paragraph: a container
        $tc = [NoPinkProbe]::TextColor($p, $t.X0, $t.Y0, $t.X1, $t.Y1)
        if ($tc[0] -ne $tc[1] -and [NoPinkProbe]::IsPink($tc[0])) { [void]$pinkTexts.Add("'$($t.Name)' #$(Np-Hex $tc[0]) on #$(Np-Hex $tc[1])") }
    }
    Np-Row $Page "no text is drawn in theme pink (kickers, headings, numbers, highlights)" ($pinkTexts.Count -eq 0 -and $texts.Count -gt 0) ("{0} text elements read; in pink: {1}" -f $texts.Count, $(if ($pinkTexts.Count) { ($pinkTexts | Select-Object -First 8) -join '; ' } else { 'none' }))
    # 3. the whole page (no pictures: the art is black)
    if ($Whole) {
        $skip = @()
        if ($SkipPreviews) {
            # the pickers' own pictures: the theme previews, the accent swatches (Red, Pink, Theme's own), the palette chips
            foreach ($name in @('Theme', 'Accent color', 'Palette')) {
                foreach ($r in @(Np-Rects $p ([System.Windows.Automation.ControlType]::List) $name)) { $skip += @($r.X0, $r.Y0, $r.X1, $r.Y1) }
            }
        }
        $w = [NoPinkProbe]::Count($p, 0, 0, $p.W, $p.H, [int[]]$skip, $true)
        Np-Row $Page "the page holds no theme pink outside pictures (rules, lines, arcs, hills)" ($w[0] -le 60) ("{0} px of hue 330-28 (60 at most){1}{2}" -f $w[0], $(if ($w[0]) { " first at $($w[1]),$($w[2]) #$(Np-Hex $p.Px[$w[2] * $p.W + $w[1]])" }), $(if ($SkipPreviews) { "; the pickers' pictures left out ($($skip.Count / 4) lists)" }))
    }
    # 4. 1.14.3: Drive-in's scene (the sky, the sun, the stars, the hills, the lot) in the accent's hue
    if ($Scene) {
        $s = [NoPinkProbe]::Share($p, $null, 52, 15)
        $lit, $deep, $near = $s[0], $s[1], $s[2]
        $pinkShare = if ($lit) { $deep / $lit } else { 1 }
        $hueShare = if ($lit) { $near / $lit } else { 0 }
        Np-Row $Page "Drive-in's sky, sun, stars, hills and lot take the accent's hue" ($lit -ge 100000 -and $pinkShare -le 0.01 -and $hueShare -ge 0.5) ("{0} lit colored px (100,000 at least: the scene is drawn); {1:P2} in hue 330-28 (1% at most), {2:P1} within 15 degrees of Nixie's hue 52 (half at least)" -f $lit, $pinkShare, $hueShare)
    }
}

# --- the run -----------------------------------------------------------------------------------------------------------------
$npTheme = Np-Theme
$npDriveIn = $npTheme -eq 'DriveIn'
Say "nopink: the $npTheme theme, accent Nixie (a new install's), FAKESERVER_ART '$env:FAKESERVER_ART'"
if ($env:FAKESERVER_ART -ne 'black') { Np-Row 'setup' 'the art is black (FAKESERVER_ART=black), so pictures never count' $false "FAKESERVER_ART '$env:FAKESERVER_ART'" }

Open-Nav 'Home'; $script:page = 'home'
Start-Sleep -Milliseconds 2500
Np-Page 'home' -Whole:(-not $npDriveIn) -Scene:$npDriveIn

Step-Series $false
Np-Page 'title' -Whole

Step-Play
Np-Page 'player'
Step-Leave

Open-Nav 'Settings'; $script:page = 'nav:Settings'
[void](Wait-Until { Find-Ui -Name 'Accent color' -Type 'List' -OffscreenToo } -Seconds 15 -PollMs 200)
Np-Page 'settings' -Whole -SkipPreviews

[IO.File]::WriteAllText((Join-Path $npDir 'nopink.json'), (ConvertTo-Json @($npRows) -Depth 4), [Text.UTF8Encoding]::new($false))
Say ("nopink: {0}/{1} checks passed" -f @($npRows | Where-Object { $_.ok }).Count, $npRows.Count)
