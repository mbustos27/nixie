# Nixie 1.23.6, the permanent checks of the text-over-picture hunt's findings (tools\gate\manifest\overlap1236.psd1), in the theme
# the run is in. What a reader sees, from the window's own pixels and the UI Automation tree:
#   words   DI-2, CI-1, ED-1: the hero's and the long film's words over a white picture, to the end of every line (3:1 the title,
#           4.5:1 the rest), at 1920 and 1100 wide. Dark mode (the words on art are light there in every theme).
#   bar     CL-1, CI-2: the top bar's tabs (4.5:1) and the window's buttons (3:1) while a long show's page scrolls under the bar.
#   season  SEASON-1, ED-2: on a 14-season show the current season is on screen among the seasons, the keyboard still on Play;
#           after a resize too; a walk along the seasons with the keyboard is not pulled back; Editorial's first episode is on
#           the first screen at 1920x1080.
#   seasonends, seasonadded  Nixie 1.23.7, Drive-in: with the first or the last season picked no season's number is cut to
#           another at window widths from 1100 to 2560; after a refresh that adds a season (and one that takes it away) the
#           current season is still whole among the seasons.
#   seasonwalk, seasonmiddle, seasonkeypick, seasonmouse  Nixie 1.23.8. Editorial: Enter on a season line and three Downs at once
#           leave the keyboard where it walked to. Drive-in: a middle season is whole and no number is cut at window widths from
#           1000 to 2000, on the fixture's 14 seasons and with seasons 15 to 24 added (Season 20 picked); a season picked with the
#           keyboard has the strip settled around its own tube at five widths. seasonmouse (only with OF_POINTER=1, the gate's
#           overlap1238 entry, on a dev build: the pointer hook): a season picked with the mouse moves nothing under the mouse, a
#           second click is on the same season, and the strip (Editorial: the list) settles once the mouse has left it, at later
#           window widths, and a moment after a tap. seasonpad judges Up from the first line at 1920 too (it goes to the top bar),
#           and words judges that Editorial's shade fades out (no step, a fade of 40 px or more).
#   seasonbrowse  (OF_POINTER=1, with seasonmouse) the review of 1.23.8's first cut: seasons browsed after a mouse pick (the
#           scroller's own scroll, as the wheel and a drag do it; in Drive-in the strip's arrow too) stay where they were browsed
#           to when the mouse leaves. seasonmouse also checks the mouse between two tubes, and a part of it that finds nothing
#           to click fails; seasonmiddle checks that a trim is not left behind with the keyboard on another season.
#   seasonkept, seasonglide  Nixie 1.23.9 (OF_POINTER=1). seasonglide: a season clicked while the seasons still glide from the
#           wheel (the hook's kind 20) is whole once the mouse has left; with the wheel going on right after the click the seasons
#           stay where it took them; Drive-in: a strip dragged with no pick waiting stays there when the picked season's late
#           episodes come. seasonkept (Drive-in): a strip left where it was browsed has no room of an earlier resting place left
#           at its ends once the late episodes gave it another width. seasonpad also judges that one Down key on the top bar
#           comes back to the season line the Up key left from (Editorial at 1920).
#   letters DI-3: # and A to Z are all on screen at 1100 wide.
#   seeall  ALL-1: See all opens with the keyboard on its first card (opened by the keyboard and by Invoke), and Back goes Home.
# Fake server only:
#   $env:NIXIE_LAYOUT='DriveIn'; $env:NIXIE_THEME='Dark'; $env:FAKESERVER_ART='white'; $env:FAKESERVER_OVERLAP='1'
#   $env:FAKESERVER_REAL_SHAPE='1'; $env:FAKESERVER_LONG_EPISODE='1'; [$env:OF_PARTS='words,bar']
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-1236-overlap.ps1
# Output: <Out>\overlap1236\*.png (the window at each measure, and a crop of each label that failed) and measures.json.
# Dot-sourced by drive.ps1: every name here starts with of / Of-. ASCII only.
$script:g4DefaultId = 'overlap1236'
. (Join-Path $PSScriptRoot '..\..\gate\checks\g2-common.ps1')
. (Join-Path $PSScriptRoot '..\..\gate\checks\g3-common.ps1')
. (Join-Path $PSScriptRoot '..\..\gate\checks\g4-common.ps1')
. (Join-Path $PSScriptRoot 'chord-keys.ps1')

$ofDir = Join-Path $Out 'overlap1236'
New-Item -ItemType Directory -Force $ofDir | Out-Null
$ofTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$ofMode = if ($env:NIXIE_THEME) { $env:NIXIE_THEME } else { 'Dark' }
$ofArt = if ($env:FAKESERVER_ART) { $env:FAKESERVER_ART.ToLowerInvariant() } else { 'own' }
$ofTag = "$($ofTheme.ToLowerInvariant())-$($ofMode.ToLowerInvariant())"
$ofSizes = @($(if ($env:OF_SIZES) { $env:OF_SIZES } else { '1920x1080,1100x900' }) -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$ofFx = $fixture.overlap
if (-not $ofFx) { throw 'overlap1236: run with FAKESERVER_OVERLAP=1' }
$ofSeason = [int]$ofFx.episode.season
$ofRows = New-Object System.Collections.ArrayList
$script:ofSize = ''

if (-not ('OfPx' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing, UIAutomationClient, UIAutomationTypes, WindowsBase, System.Core @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
public static class OfPx {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  // the window as drawn (every layer composited); where its top left corner is on the screen
  public static Bitmap Grab(IntPtr h, out int left, out int top) {
    RECT r; GetWindowRect(h, out r); left = r.L; top = r.T;
    var bmp = new Bitmap(r.R - r.L, r.B - r.T, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); try { PrintWindow(h, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
    return bmp;
  }
  public static int[] Client(IntPtr h) { RECT r; GetClientRect(h, out r); var p = new POINT(); ClientToScreen(h, ref p); return new[] { p.X, p.Y, r.R - r.L, r.B - r.T }; }
  static double Lin(int v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
  public static double Lum(int argb) { return 0.2126 * Lin((argb >> 16) & 255) + 0.7152 * Lin((argb >> 8) & 255) + 0.0722 * Lin(argb & 255); }
  static int[] Pixels(Bitmap bmp, Rectangle rect) {
    var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    var px = new int[rect.Width * rect.Height];
    try { for (int j = 0; j < rect.Height; j++) Marshal.Copy(data.Scan0 + j * data.Stride, px, j * rect.Width, rect.Width); }
    finally { bmp.UnlockBits(data); }
    return px;
  }
  static Rectangle Clamp(Bitmap bmp, int x, int y, int w, int h) {
    int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(bmp.Width, x + w), y1 = Math.Min(bmp.Height, y + h);
    return new Rectangle(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
  }
  // the mean luminance of a box (0 to 1), or -1 for an empty one
  public static double Mean(Bitmap bmp, int x, int y, int w, int h) {
    var rect = Clamp(bmp, x, y, w, h);
    if (rect.Width < 2 || rect.Height < 2) return -1;
    double sum = 0; var px = Pixels(bmp, rect);
    foreach (var p in px) sum += Lum(p);
    return sum / px.Length;
  }
  // the mean of a box: { luminance (0 to 1), red, green, blue (0 to 255) }, null for an empty one
  public static double[] MeanColor(Bitmap bmp, int x, int y, int w, int h) {
    var rect = Clamp(bmp, x, y, w, h);
    if (rect.Width < 2 || rect.Height < 2) return null;
    double l = 0, r = 0, g = 0, b = 0; var px = Pixels(bmp, rect);
    foreach (var p in px) { l += Lum(p); r += (p >> 16) & 255; g += (p >> 8) & 255; b += p & 255; }
    return new[] { l / px.Length, r / px.Length, g / px.Length, b / px.Length };
  }
  public static void Crop(Bitmap bmp, int x, int y, int w, int h, string file) {
    var rect = Clamp(bmp, x, y, w, h);
    if (rect.Width < 2 || rect.Height < 2) return;
    using (var crop = bmp.Clone(rect, PixelFormat.Format32bppArgb)) crop.Save(file, ImageFormat.Png);
  }
  // the project's label measure (then-140-contrast.ps1): the ground is the median of the box's edge, the ink the pixel farthest
  // from it. { ratio, ink luminance, ground luminance }, null for an empty box.
  public static double[] Label(Bitmap bmp, int x, int y, int w, int h) {
    var rect = Clamp(bmp, x, y, w, h);
    if (rect.Width < 4 || rect.Height < 4) return null;
    var px = Pixels(bmp, rect);
    var edge = new List<double>();
    for (int j = 0; j < rect.Height; j++) for (int i = 0; i < rect.Width; i++)
      if (i == 0 || j == 0 || i == rect.Width - 1 || j == rect.Height - 1) edge.Add(Lum(px[j * rect.Width + i]));
    edge.Sort();
    double ground = edge[edge.Count / 2], far = -1, ink = ground;
    foreach (var p in px) { double l = Lum(p); if (Math.Abs(l - ground) > far) { far = Math.Abs(l - ground); ink = l; } }
    double hi = Math.Max(ink, ground), lo = Math.Min(ink, ground);
    return new[] { (hi + 0.05) / (lo + 0.05), ink, ground };
  }
  // A line of words over a picture, to its end. The ink is the lightest pixel of the box's left third, where every theme's scrim
  // is deepest and the line starts; the line is held to the last column of its box with a pixel of the ink's own lightness (its
  // last glyph, or a ground as light as the ink: both are the reader's). For every 24 px up to there the ground is the 20th percentile of that stretch (glyphs cover less of a stretch than the rest), and the result is the
  // lowest contrast of the ink against a stretch's ground. Over a white picture with no scrim the ground under the line's end is
  // as light as the ink or lighter, and the ratio is about 1: what a reader sees.
  // { lowest ratio, ink luminance, ground luminance there, x of that stretch in the bitmap, the ratio at the line's start }.
  public static double[] Words(Bitmap bmp, int x, int y, int w, int h) {
    var rect = Clamp(bmp, x, y, w, h);
    if (rect.Width < 8 || rect.Height < 6) return null;
    var px = Pixels(bmp, rect);
    var lum = new double[px.Length];
    int third = Math.Min(rect.Width, Math.Max(48, rect.Width / 3));
    double ink = 0;
    for (int k = 0; k < px.Length; k++) { lum[k] = Lum(px[k]); if (k % rect.Width < third && lum[k] > ink) ink = lum[k]; }
    double tol = Math.Max(0.03, 0.12 * ink);
    int last = -1;
    for (int i = 0; i < rect.Width; i++) for (int j = 0; j < rect.Height; j++) if (Math.Abs(ink - lum[j * rect.Width + i]) <= tol) { last = i; break; }
    if (last < 0) return null;
    double worst = double.MaxValue, worstGround = 0, start = -1; int worstX = rect.X;
    var part = new List<double>();
    for (int a = 0; a <= last; a += 12) {
      int b = Math.Min(rect.Width, a + 24);
      if (b - a < 12 && a > 0) break;
      part.Clear();
      for (int i = a; i < b; i++) for (int j = 0; j < rect.Height; j++) part.Add(lum[j * rect.Width + i]);
      part.Sort();
      double ground = part[part.Count / 5];
      double ratio = (Math.Max(ink, ground) + 0.05) / (Math.Min(ink, ground) + 0.05);
      if (start < 0) start = ratio;
      if (ratio < worst) { worst = ratio; worstGround = ground; worstX = rect.X + a; }
    }
    return new[] { worst, ink, worstGround, worstX, start };
  }
  static string Q(string s) {
    var b = new StringBuilder("\"");
    foreach (var ch in s ?? "") { if (ch == '"' || ch == '\\') b.Append('\\').Append(ch); else if (ch < 32 || ch > 126) b.AppendFormat("\\u{0:x4}", (int)ch); else b.Append(ch); }
    return b.Append('"').ToString();
  }
  // the raw tree (what a theme keeps from Narrator too): i, p(arent), t(ype), n(ame), id, r(ect in screen pixels, null when it
  // has none), o(ffscreen), e(nabled)
  public static string Raw(IntPtr h) {
    Exception last = null;
    for (int attempt = 0; attempt < 4; attempt++) {
      try {
        var c = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.RawViewCondition, AutomationElementMode = AutomationElementMode.None };
        foreach (var p in new AutomationProperty[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.AutomationIdProperty,
            AutomationElement.IsEnabledProperty, AutomationElement.IsOffscreenProperty, AutomationElement.BoundingRectangleProperty }) c.Add(p);
        AutomationElement root; using (c.Activate()) root = AutomationElement.FromHandle(h);
        var rows = new List<string>(); Add(root, -1, rows);
        return "[" + string.Join(",\n", rows) + "]";
      } catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(200 + 200 * attempt); }
    }
    throw new InvalidOperationException("the raw tree could not be read: " + last.Message, last);
  }
  static void Add(AutomationElement e, int parent, List<string> rows) {
    var c = e.Cached; var r = c.BoundingRectangle; int me = rows.Count;
    rows.Add(string.Format("{{\"i\":{0},\"p\":{1},\"t\":{2},\"n\":{3},\"id\":{4},\"r\":{5},\"o\":{6},\"e\":{7}}}", me, parent,
      Q(c.ControlType == null ? "" : c.ControlType.ProgrammaticName.Replace("ControlType.", "")), Q(c.Name), Q(c.AutomationId),
      r.IsEmpty || double.IsInfinity(r.X) ? "null" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "[{0:0.#},{1:0.#},{2:0.#},{3:0.#}]", r.X, r.Y, r.Width, r.Height),
      c.IsOffscreen ? 1 : 0, c.IsEnabled ? 1 : 0));
    foreach (AutomationElement k in e.CachedChildren) Add(k, me, rows);
  }
}
"@
}

function Of-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "$(G4-Id) ($ofTag, $($script:ofSize)): $What" $Ok $Detail }
function Of-Part([string]$Name, [scriptblock]$Body) {
    if ($env:OF_PARTS -and @($env:OF_PARTS -split '[,+]' | ForEach-Object { $_.Trim() }) -notcontains $Name) { return }   # '+' too: run-gate's -JobEnv splits at commas
    Say "overlap1236: part $Name at $($script:ofSize)"
    try { & $Body; Of-Check "part $Name ran to its end" $true }
    catch { Of-Check "part $Name ran to its end" $false "$($_.Exception.Message) @ $($_.InvocationInfo.ScriptLineNumber)" }
    try { G2-CloseFlyouts } catch { }
}
function Of-Win { $c = [OfPx]::Client($script:hwnd); [pscustomobject]@{ Left = $c[0]; Top = $c[1]; Width = $c[2]; Height = $c[3] } }
# every element on screen, its box in the window's client pixels
function Of-Elements {
    $win = Of-Win
    @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | ForEach-Object {
            try {
                $c = $_.Current
                if ($c.IsOffscreen) { return }
                $r = $c.BoundingRectangle
                if ($r.IsEmpty -or $r.Width -lt 4 -or $r.Height -lt 4) { return }
                [pscustomobject]@{ E = $_; Name = "$($c.Name)"; Id = $c.AutomationId; Type = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''
                    Enabled = $c.IsEnabled; X = $r.Left - $win.Left; Y = $r.Top - $win.Top; W = $r.Width; H = $r.Height }
            } catch { }
        })
}
function Of-Focus { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { $f | ConvertFrom-Json } }
function Of-FocusText($f) { if ($f) { "$($f.type) '$("$($f.name)" -replace '^(.{40}).+$', '$1...')' #$($f.automationId)" } else { 'nothing' } }
# the window as drawn, kept as <Out>\overlap1236\<tag>-<size>-<name>.png; $Use gets the bitmap and the client area's offset in it
function Of-Drawn([string]$Name, [scriptblock]$Use) {
    [void](Resolve-WindowsMinimize "overlap1236 $Name")
    $left = 0; $top = 0
    $bmp = [OfPx]::Grab($script:hwnd, [ref]$left, [ref]$top)
    try {
        $win = Of-Win
        $bmp.Save((Join-Path $ofDir ("{0}-{1}-{2}.png" -f $ofTag, $script:ofSize, (Safe-Name $Name))), [System.Drawing.Imaging.ImageFormat]::Png)
        & $Use $bmp ($win.Left - $left) ($win.Top - $top)
    }
    finally { $bmp.Dispose() }
}
function Of-Row([string]$Page, [string]$Label, [double]$Min, $Ratio, [string]$Detail) {
    [void]$ofRows.Add([pscustomobject][ordered]@{ theme = $ofTheme; mode = $ofMode; art = $ofArt; size = $script:ofSize; page = $Page; label = $Label; min = $Min
            ratio = $(if ($null -ne $Ratio) { [Math]::Round([double]$Ratio, 2) }); detail = $Detail })
}

function Of-OnFilm([string]$Name) { [bool](Wait-ItemPage $Name 0.3) -and [bool][OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $Name as ", '') }
function Of-OpenFilm {
    Open-Nav 'Home'; Start-Sleep -Milliseconds 700
    Open-Library $fixture.movie.library
    Start-Sleep -Milliseconds 1500
    Open-Card $ofFx.film.name
    if (-not (Wait-Until { Of-OnFilm $ofFx.film.name } -Seconds 25 -PollMs 250)) { throw 'the long film did not open' }
    Start-Sleep -Milliseconds 3500
}
function Of-OnSeries { [bool][OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $($ofFx.series.name) as ", '') }
function Of-OpenSeries {
    Open-Nav 'Home'; Start-Sleep -Milliseconds 700
    Open-Library $fixture.series.library
    Start-Sleep -Milliseconds 1500
    Open-Card $ofFx.series.name
    if (-not (Wait-Until { Of-OnSeries } -Seconds 25 -PollMs 250)) { throw 'the long show did not open' }
    Start-Sleep -Milliseconds 3500
}

# ---- words: DI-2, CI-1, ED-1 ---------------------------------------------------------------------------------------------------
# The lines of the words that start where the title starts (the kicker, the title, the facts, the overview), each to its end.
function Of-Words([string]$Page, [string]$Title) {
    $els = Of-Elements
    $win = Of-Win
    $head = @($els | Where-Object { $_.Type -eq 'Text' -and $_.Name -eq $Title -and $_.H -ge 24 -and $_.Y -ge 40 } | Sort-Object { - $_.H })[0]
    if (-not $head) { Of-Check "${Page}: the title is drawn to measure" $false "no text '$Title'"; return }
    $lines = @($els | Where-Object { $_.Type -eq 'Text' -and $_.Name.Trim() -and [Math]::Abs($_.X - $head.X) -le 6 -and $_.Y -ge ($head.Y - 140) -and $_.Y -le ($head.Y + $head.H + 190) -and $_.W -ge 20 })
    Of-Drawn "words-$Page" {
        param($bmp, $dx, $dy)
        foreach ($l in $lines) {
            $isTitle = [object]::ReferenceEquals($l, $head)
            $min = if ($isTitle -or $l.H -ge 44) { 3.0 } else { 4.5 }   # large text (WCAG 1.4.3): 3:1
            $label = if ($isTitle) { 'the title' } else { "'$(($l.Name -replace '\s+', ' ').Trim() -replace '^(.{26}).+$', '$1...')'" }
            $m = [OfPx]::Words($bmp, [int]($l.X + $dx), [int]($l.Y + $dy), [int][Math]::Min($l.W, $win.Width - $l.X), [int]$l.H)
            if (-not $m) { Say "overlap1236 ($ofTag, $($script:ofSize)) ${Page}: $label has no ink to measure"; continue }
            $detail = "{0:N2}:1 at x {1} (ground {2:N3}, ink {3:N3}; {4:N2}:1 where the line starts); box {5},{6} {7}x{8}" -f $m[0], [int]($m[3] - $dx), $m[2], $m[1], $m[4], [int]$l.X, [int]$l.Y, [int]$l.W, [int]$l.H
            Of-Row $Page $label $min $m[0] $detail
            $ok = $m[0] -ge $min
            if (-not $ok) { [OfPx]::Crop($bmp, [int]($l.X + $dx), [int]($l.Y + $dy), [int]$l.W, [int]$l.H, (Join-Path $ofDir ("{0}-{1}-low-{2}-{3}.png" -f $ofTag, $script:ofSize, $Page, (Safe-Name $label).Substring(0, [Math]::Min(30, (Safe-Name $label).Length))))) }
            Of-Check "${Page}: $label keeps $($min):1 to the end of its line over a white picture" $ok $detail
        }
    }
    Of-Check "${Page}: the words are there to measure" ($lines.Count -ge 2) "$($lines.Count) lines"
}

# The second review: Drive-in's scrim shades its words and no more of the picture than that. Over a white picture, the part of
# the screen past the words and past the shade's fade (the 110 px up to the last page dot, the title's own height) keeps the
# brightness it had in 1.23.5: 0.53 there and now, 0.28 with the scrim stretched whole. Only where there is such a part (at
# 1100 px the words run nearly the screen's width).
function Of-PastWords([string]$Title, [string]$Page = 'home') {
    $els = Of-Elements
    $head = @($els | Where-Object { $_.Type -eq 'Text' -and $_.Name -eq $Title -and $_.H -ge 24 -and $_.Y -ge 40 } | Sort-Object { - $_.H })[0]
    $pause = @($els | Where-Object { $_.Type -eq 'Button' -and "$($_.Name)" -match '^(Pause|Resume|Play) the feature rotation' })[0]
    if (-not $head -or -not $pause) { Of-Check "${Page}: the title and the pause mark are there to place the picture past the words" $false "title: $([bool]$head), pause: $([bool]$pause)"; return }
    $from = [int]($head.X + $head.W + 120); $to = [int]($pause.X + $pause.W + 150)
    if ($to - $from -lt 100) { Say "overlap1236 ($ofTag, $($script:ofSize)) ${Page}: no wordless part of the screen to measure ($from to $to)"; return }
    $from = $to - 110   # past the shade's fade (19 % of the screen past the words): the far right of the picture
    Of-Drawn "past-words-$Page" {
        param($bmp, $dx, $dy)
        $mean = [OfPx]::Mean($bmp, $from + $dx, [int]($head.Y - 100 + $dy), $to - $from, [int]($head.H + 100))
        Of-Check "${Page}: the picture past the words is not shaded (a white picture keeps 0.45 of its light there)" ($mean -ge 0.45) ("mean luminance {0:N3} in x {1} to {2}, y {3} to {4}" -f $mean, $from, $to, [int]($head.Y - 100), [int]($head.Y + $head.H))
    }
}

# 1.23.7: Editorial's Home tile shades its words, not the wordless rest of its picture. Under 1400 px the tile runs the page's
# width (40 px margins) and the words end about two thirds across; over a white picture the tile's far right (110 px, at the
# title's lines: above the tile's foot scrim) keeps its light. Stretched whole (1.23.6) the shade's fade ran to the tile's edge.
# And where the two parts of the shade meet (the words' right edge) no line shows: no column there differs from both neighbors.
function Of-EditorialPastWords([string]$Title) {
    if ($ofWide -ge 1400) { Say "overlap1236 ($ofTag, $($script:ofSize)) home: the tile is beside Up next here (its shade is not stretched)"; return }
    $els = Of-Elements; $win = Of-Win
    $head = @($els | Where-Object { $_.Type -eq 'Text' -and $_.Name -eq $Title -and $_.H -ge 24 -and $_.Y -ge 40 } | Sort-Object { - $_.H })[0]
    if (-not $head) { Of-Check 'home: the title is there to place the picture past the words' $false "no text '$Title'"; return }
    $to = [int]($win.Width - 40 - 10); $from = $to - 110
    Of-Drawn 'past-words-home' {
        param($bmp, $dx, $dy)
        $top = [int]($head.Y - 20); $tall = [int]($head.H + 20)
        $mean = [OfPx]::Mean($bmp, $from + $dx, $top + $dy, $to - $from, $tall)
        Of-Check 'home: the picture past the words is not shaded (a white picture keeps 0.95 of its light at the tile''s far right)' ($mean -ge 0.95) ("mean luminance {0:N3} in x {1} to {2}, y {3} to {4}" -f $mean, $from, $to, $top, ($top + $tall))
        # the seam: from the title's start to the far right, each 2 px column's light never jumps against both its neighbors
        $m = Of-Seam $bmp ([int]($head.X + 100) + $dx) ([int]($head.Y - 64) + $dy) ($to + $dx)   # a band over the kicker: no words in it
        Of-Check 'home: the shade has no line where its two parts meet' ($m.Line -le 0.02) ("the largest jump of a column against both neighbors: {0:N3} at x {1}" -f $m.Line, ($m.LineAt - $dx))
        # 1.23.8 (the 1.23.7 review's item 5): and no step. A line differs from both its neighbors; a shade that ends at once
        # (its second part not drawn: the picture clear right past the words) differs from one, and passed the check above.
        Of-Check 'home: the shade has no step where its two parts meet (it fades out, it does not end at once)' ($m.Step -le $ofSeamStep) ("the largest jump from one column to the next: {0:N3} at x {1}; the floor for a step is {2}" -f $m.Step, ($m.StepAt - $dx), $ofSeamStep)
        # the fade is there to be measured: from the words' end to the tile's far right the picture goes from shaded to clear
        Of-Check 'home: past the words the shade fades over a stretch of the picture (shaded, then half light, then clear)' ($m.FadePx -ge 40) ("{0} px from under 0.5 of the light to over 0.9 of it (from x {1} to x {2}); the darkest column {3:N3}, the lightest {4:N3}" -f $m.FadePx, ($m.DarkAt - $dx), ($m.ClearAt - $dx), $m.Darkest, $m.Lightest)
    }
}
# The light of a band of the drawn window (8 px tall, 2 px columns from $X to $To): the largest jump of a column against both
# its neighbors (a line), the largest from one column to the next (a step), and how many pixels the light takes to go from under
# half to over nine tenths, reading from the left (a fade's length; 0 when it never does, or does so within one column).
$ofSeamStep = 0.08
function Of-Seam($Bmp, [int]$X, [int]$Y, [int]$To) {
    $cols = @(); for ($cx = $X; $cx -lt $To; $cx += 2) { $cols += [OfPx]::Mean($Bmp, $cx, $Y, 2, 8) }
    $line = 0.0; $lineAt = $X; $step = 0.0; $stepAt = $X
    for ($i = 1; $i -lt $cols.Count; $i++) {
        $d = [Math]::Abs($cols[$i] - $cols[$i - 1])
        if ($d -gt $step) { $step = $d; $stepAt = $X + (2 * $i) }
        if ($i -lt $cols.Count - 1) {
            $jump = [Math]::Min($d, [Math]::Abs($cols[$i] - $cols[$i + 1]))
            if ($jump -gt $line) { $line = $jump; $lineAt = $X + (2 * $i) }
        }
    }
    # the last column under half of the light, and the first after it over nine tenths
    $dark = -1; for ($i = 0; $i -lt $cols.Count; $i++) { if ($cols[$i] -lt 0.5) { $dark = $i } }
    $clear = -1; if ($dark -ge 0) { for ($i = $dark + 1; $i -lt $cols.Count; $i++) { if ($cols[$i] -gt 0.9) { $clear = $i; break } } }
    [pscustomobject]@{ Line = $line; LineAt = $lineAt; Step = $step; StepAt = $stepAt
        FadePx = $(if ($dark -ge 0 -and $clear -gt $dark) { 2 * ($clear - $dark - 1) } else { 0 })
        DarkAt = $X + (2 * [Math]::Max(0, $dark)); ClearAt = $X + (2 * [Math]::Max(0, $clear))
        Darkest = [double]($cols | Measure-Object -Minimum).Minimum; Lightest = [double]($cols | Measure-Object -Maximum).Maximum }
}

# The final review: Drive-in's scrim has two owners, the words (where its stops lie) and the palette (their colors, written by
# place on every load of the screen and on every palette change). Home is a kept page, so film then Back loads the screen again:
# with stops rebuilt in code, the stop at the words' right edge got a clear stop's color back and the end of the words lost its
# shade. So the shade is read where the words end (a box across the title's right edge, in the empty line above it), before
# and after Back, and under another palette: { luminance, red, green, blue }, or $null.
function Of-ShadeAtWordsEnd([string]$Title, [string]$Name) {
    $head = @(Of-Elements | Where-Object { $_.Type -eq 'Text' -and $_.Name -eq $Title -and $_.H -ge 24 -and $_.Y -ge 40 } | Sort-Object { - $_.H })[0]
    if (-not $head) { return $null }
    $script:ofShade = $null
    Of-Drawn $Name {
        param($bmp, $dx, $dy)
        $script:ofShade = [OfPx]::MeanColor($bmp, [int]($head.X + $head.W - 6 + $dx), [int]($head.Y - 34 + $dy), 16, 28)
    }
    $script:ofShade
}
function Of-ShadeText($m) { if ($m) { "luminance {0:N3}, rgb {1:N0},{2:N0},{3:N0}" -f $m[0], $m[1], $m[2], $m[3] } else { 'not read' } }
# Settings > Appearance > Palette: the theme's palette number $Index picked (0: its own). Its name, '' when there is none.
function Of-Palette([int]$Index) {
    Open-Nav 'Settings'; Start-Sleep -Milliseconds 1500
    $list = Wait-Until { Find-Ui -Name 'Palette' -Type 'List' -OffscreenToo } -Seconds 10 -PollMs 200
    if (-not $list) { return '' }
    $items = @($list.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { try { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' } catch { $false } })
    if ($items.Count -le $Index) { return '' }
    try { ($items[$Index].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { return '' }
    Start-Sleep -Milliseconds 1500
    "$($items[$Index].Current.Name)"
}
# Home's hero on the long film, its details opened from the hero and Back pressed: Home again, the same film on the screen
function Of-FilmThenBack {
    $more = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "More info about $($ofFx.film.name)", '')
    if (-not $more) { $more = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'More info', '') }
    if (-not $more) { return 'no More info on the hero' }
    try { [void](Invoke-Element $more) } catch { return "More info: $($_.Exception.Message)" }
    if (-not (Wait-Until { Of-OnFilm $ofFx.film.name } -Seconds 25 -PollMs 250)) { return 'the film did not open from the hero' }
    Start-Sleep -Milliseconds 2500
    G3-Back
    if (-not (G3-Wait { G3-OnHome } 25)) { return 'Back did not come to Home' }
    if (-not (Wait-Until { Find-Ui -Name $ofFx.film.name -Type 'Text' } -Seconds 50 -PollMs 200)) { return 'Home came back without the long film on its screen' }
    Start-Sleep -Milliseconds 2500
    ''
}
# the hero after film then Back: its words, the picture past them, and the shade at the words' end as it was before
function Of-HeroAfterBack([string]$Page, $Before) {
    $why = Of-FilmThenBack
    Of-Check "${Page}: the film opens from the hero and Back comes to Home with it on the screen" ($why -eq '') $why
    if ($why) { return }
    Of-Words $Page $ofFx.film.name
    Of-PastWords $ofFx.film.name $Page
    $after = Of-ShadeAtWordsEnd $ofFx.film.name "shade-$Page"
    $same = $Before -and $after -and [Math]::Abs($after[0] - $Before[0]) -le 0.03 -and [Math]::Abs($after[1] - $Before[1]) -le 4 -and [Math]::Abs($after[2] - $Before[2]) -le 4 -and [Math]::Abs($after[3] - $Before[3]) -le 4
    Of-Check "${Page}: the shade at the words' end is as it was before the film and Back (strength and tint)" ([bool]$same) ("before: $(Of-ShadeText $Before); after: $(Of-ShadeText $after)")
}

# ---- bar: CL-1, CI-2 -----------------------------------------------------------------------------------------------------------
function Of-Bar([string]$Page) {
    $worst = @{}
    $seen = 0
    $own = $null
    foreach ($pct in 0, 8, 16, 24, 32, 40, 50, 60, 70, 80, 90, 100) {
        $at = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $pct)
        # a page that fits its window has nothing to scroll under the bar: it is measured once, as it stands
        if ($at -lt 0 -and $pct -gt 0) { Say "overlap1236 ($ofTag, $($script:ofSize)): $Page does not scroll here; its bar is measured at rest"; break }
        Start-Sleep -Milliseconds 1300
        $els = @(Of-Elements | Where-Object { ($_.Y + $_.H / 2) -lt 48 -and $_.Y -ge -2 })
        # the bar's own tabs are those there before the page scrolls; a page's own tabs pass under the bar later (Cinematic's seasons)
        if ($null -eq $own) { $own = @($els | Where-Object { $_.Type -eq 'TabItem' } | ForEach-Object { $_.Name }) }
        Of-Drawn "bar-$Page-$pct" {
            param($bmp, $dx, $dy)
            foreach ($e in $els) {
                $label = $null; $min = 4.5; $inset = 3; $band = 22
                if ($e.Type -eq 'TabItem') { if ($own -notcontains $e.Name) { continue }; $label = "tab '$($e.Name -replace ('\s*' + [char]0x25BE), '')'" }
                elseif ($e.Id -eq 'Wordmark') { $label = 'the wordmark'; $inset = 2; $band = 26 }
                elseif ($e.Type -eq 'Button' -and $e.Name -match '^(Minimize|Maximize|Restore|Close)$') { $label = "the window's $($e.Name)"; $min = 3.0; $inset = 8; $band = 0 }
                if (-not $label) { continue }
                $x = $e.X + $inset; $y = $e.Y + $inset; $w = $e.W - 2 * $inset; $h = $e.H - 2 * $inset
                if ($band -gt 0 -and $h -gt $band) { $y = $e.Y + ($e.H - $band) / 2; $h = $band }
                $m = [OfPx]::Label($bmp, [int]($x + $dx), [int]($y + $dy), [int]$w, [int]$h)
                if (-not $m) { continue }
                $script:ofBarSeen++
                Of-Row "$Page@$pct" $label $min $m[0] ''
                if (-not $worst.ContainsKey($label) -or $m[0] -lt $worst[$label].Ratio) {
                    $worst[$label] = [pscustomobject]@{ Ratio = $m[0]; Min = $min; At = $pct; Box = @([int]($x + $dx), [int]($y + $dy), [int]$w, [int]$h) }
                    if ($m[0] -lt $min) { [OfPx]::Crop($bmp, [int]($e.X + $dx) - 30, [int]$dy, [int]$e.W + 60, 48, (Join-Path $ofDir ("{0}-{1}-low-bar-{2}-{3}.png" -f $ofTag, $script:ofSize, $Page, (Safe-Name $label)))) }
                }
            }
        }
    }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0); Start-Sleep -Milliseconds 700
    foreach ($label in @($worst.Keys | Sort-Object)) {
        $w = $worst[$label]
        Of-Check "${Page}, scrolled: $label keeps $($w.Min):1 at every place of the page" ($w.Ratio -ge $w.Min) ("{0:N2}:1 at its lowest ({1}% down)" -f $w.Ratio, $w.At)
    }
    Of-Check "${Page}: the bar's tabs and the window's buttons are there to measure" (@($worst.Keys | Where-Object { $_ -like 'tab *' }).Count -ge 1 -and @($worst.Keys | Where-Object { $_ -like "the window's *" }).Count -ge 3) (($worst.Keys | Sort-Object) -join '; ')
}
$script:ofBarSeen = 0

# ---- season: SEASON-1, ED-2 -----------------------------------------------------------------------------------------------------
function Of-SeasonEl([int]$Season) { G3-SeasonTab $Season }
function Of-InView($El, [switch]$BarToo) {
    if (-not $El) { return $null }
    try {
        $c = $El.Current
        if ($c.IsOffscreen) { return 'off screen' }
        $r = $c.BoundingRectangle
        if ($r.IsEmpty) { return 'no rectangle' }
        $win = Of-Win
        $top = if ($BarToo) { -1 } else { 47 }   # the page starts under the top bar; -BarToo: the bar's own controls count
        if ($r.Left -lt $win.Left - 1 -or $r.Right -gt $win.Left + $win.Width + 1 -or $r.Top -lt $win.Top + $top -or $r.Bottom -gt $win.Top + $win.Height + 1) { return "outside the window ($([int]($r.Left - $win.Left)),$([int]($r.Top - $win.Top)) $([int]$r.Width)x$([int]$r.Height))" }
        ''
    } catch { "gone ($($_.Exception.Message))" }
}
function Of-SeasonShown([string]$Page) {
    $tab = Wait-Until { Of-SeasonEl $ofSeason } -Seconds 12 -PollMs 250
    if (-not $tab) { Of-Check "${Page}: Season $ofSeason is among the seasons" $false 'no such tab, pill or line'; return $null }
    $why = Of-InView $tab
    Of-Check "${Page}: the current season (Season $ofSeason of 14) is on screen among the seasons" ($why -eq '') $why
    $tab
}

# ---- the seasons' own scroller: Drive-in's and Cinematic's strip, Editorial's list (the release review's M1, m3, m4, m5) -------
# every season among the seasons: its number, its element and its box on the screen (whole, also where the scroller cuts it)
function Of-Seasons {
    foreach ($type in 'TabItem', 'ListItem', 'Button') {
        $ct = [System.Windows.Automation.ControlType]::$type
        $hits = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ct))) |
                ForEach-Object {
                    if ("$($_.Cached.Name)" -match '^Season (\d+)(,|$)') {
                        $n = [int]$Matches[1]
                        try { $r = $_.Current.BoundingRectangle; $off = $_.Current.IsOffscreen } catch { return }
                        if ($r.IsEmpty) { return }
                        [pscustomobject]@{ N = $n; E = $_; X = $r.X; Y = $r.Y; W = $r.Width; H = $r.Height; Off = $off }
                    }
                })
        if ($hits.Count) { return $hits }
    }
    @()
}
# the scroller the seasons are in: the smallest one that scrolls their way and holds a season
function Of-SeasonScroller {
    $vertical = $ofTheme -eq 'Editorial'
    $seasons = @(Of-Seasons)
    $best = $null
    foreach ($e in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty, $true))))) {
        try {
            $r = $e.Current.BoundingRectangle
            if ($r.IsEmpty) { continue }
            $p = $e.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
            if ($vertical -and -not $p.Current.VerticallyScrollable) { continue }
            if (-not $vertical -and -not $p.Current.HorizontallyScrollable) { continue }
            $holds = @($seasons | Where-Object { ($_.X + $_.W / 2) -ge $r.X -and ($_.X + $_.W / 2) -le ($r.X + $r.Width) -and ($_.Y + $_.H / 2) -ge $r.Y -and ($_.Y + $_.H / 2) -le ($r.Y + $r.Height) }).Count
            if ($holds -lt 1) { continue }
            if (-not $best -or ($r.Width * $r.Height) -lt ($best.W * $best.H)) { $best = [pscustomobject]@{ E = $e; P = $p; X = $r.X; Y = $r.Y; W = $r.Width; H = $r.Height; Vertical = $vertical } }
        } catch { }
    }
    $best
}
function Of-ScrollerAt($S) { if ($S.Vertical) { [double]$S.P.Current.VerticalScrollPercent } else { [double]$S.P.Current.HorizontalScrollPercent } }
function Of-ScrollerTo($S, [double]$Percent) {
    $none = [System.Windows.Automation.ScrollPattern]::NoScroll
    if ($S.Vertical) { $S.P.SetScrollPercent($none, $Percent) } else { $S.P.SetScrollPercent($Percent, $none) }
    Start-Sleep -Milliseconds 900
}
# '' when Season $N is whole inside the seasons' scroller, else why not
function Of-WholeInList([int]$N) {
    $s = Of-SeasonScroller
    if (-not $s) { return 'the seasons do not scroll here' }
    $it = @(Of-Seasons | Where-Object { $_.N -eq $N })[0]
    # in the tree with an empty rectangle (not drawn: scrolled out of the list) is not the same as not in the tree
    if (-not $it) { return $(if (Of-SeasonEl $N) { "Season $N has an empty rectangle (in the list, not drawn)" } else { "no Season $N" }) }
    if ($it.Off) { return 'off screen' }
    $full = Of-FullSize $N $s.Vertical
    $shown = if ($s.Vertical) { $it.H } else { $it.W }
    if ($shown -lt $full - 3) { return ("cut by the list's edge ({0:N0} of its {1:N0} px show)" -f $shown, $full) }
    ''
}
# A season's whole size along its scroller (its height in a list, its width in a strip). UI Automation gives a season cut by the
# scroller's edge the box of the part that shows, so a season's whole size is that of the largest with as many digits.
function Of-FullSize([int]$N, [bool]$Vertical) {
    $like = @(Of-Seasons | Where-Object { -not $_.Off -and "$($_.N)".Length -eq "$N".Length })
    if ($Vertical) { [double]($like | Measure-Object H -Maximum).Maximum } else { [double]($like | Measure-Object W -Maximum).Maximum }
}
function Of-KeyTo([string]$What, [int]$Vk, [int]$Want) {
    Key $Vk; Start-Sleep -Milliseconds 650
    $f = Of-Focus
    $on = $f -and "$($f.name)" -match "^Season $Want(,|$)"
    Of-Check "the seasons: $What puts the keyboard on Season $Want" ([bool]$on) (Of-FocusText $f)
    if ($on) { $why = Of-WholeInList $Want; Of-Check "the seasons: Season $Want, where $What put the keyboard, is whole in the list" ($why -eq '') $why }
}
# m3: a season of two tubes cut at the strip's edge so that one whole tube shows reads as another season ("13" as "1"). At an
# edge a season shows whole, or less than most of one tube (the narrowest season is one tube wide).
function Of-TubesCut([string]$Page) {
    $s = Of-SeasonScroller
    if (-not $s) { Say "overlap1236 ($ofTag, $($script:ofSize)): ${Page}: the seasons fit (no edge cuts one)"; return }
    $bad = @(Of-TubesBad $s $Page)
    Of-Check "${Page}: no season's number is cut to another number at the strip's edges" ($bad.Count -eq 0) ($bad -join '; ')
}
# the seasons cut to another number at the strip's edges, each as a line of words (none: an empty list); $S: the strip's scroller
function Of-TubesBad($S, [string]$Page = '') {
    $s = $S
    $all = @(Of-Seasons | Where-Object { -not $_.Off } | Sort-Object N)
    # one tube: a season of one digit that shows whole (the widest of them: a cut one is narrower)
    $unit = [double](($all | Where-Object { $_.N -lt 10 } | Measure-Object W -Maximum).Maximum)
    if (-not ($unit -gt 0)) { $unit = [double](($all | Measure-Object W -Maximum).Maximum) / 2 }
    # 1.23.7: when the only one-tube season showing is itself cut, half of the widest season of two (they overlap by 2 px)
    $two = [double](($all | Where-Object { $_.N -ge 10 } | Measure-Object W -Maximum).Maximum)
    if ($two -gt 0) { $unit = [Math]::Max($unit, [Math]::Min(($two + 2) / 2, 42)) }
    $bad = @()
    foreach ($it in @($all | Where-Object { $_.N -ge 10 })) {
        # 1.23.7: at least two tubes less their overlap (when every two-tube season showing is cut, none gives its whole size)
        $full = [Math]::Max((Of-FullSize $it.N $false), 2 * $unit - 2)
        if ($it.W -lt $full - 1.5 -and $it.W -gt 0.6 * $unit) { $bad += ("Season {0} shows {1:N0} of its {2:N0} px (one tube is {3:N0})" -f $it.N, $it.W, $full, $unit) }
    }
    if ($Page) { Say ("overlap1236 ($ofTag, $($script:ofSize)): ${Page}: the strip {0:N0}+{1:N0}, one tube {2:N0}; seasons {3}" -f $s.X, $s.W, $unit, (($all | ForEach-Object { "{0}:{1:N0}+{2:N0}" -f $_.N, ($_.X - $s.X), $_.W }) -join ' ')) }
    $bad
}
# an entry of an episode's own menu, by the menu key on its row ($Like: its name's pattern)
function Of-EpisodeMenu([string]$Like, [string]$Item) {
    $el = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
            Where-Object { $_.Cached.Name -match $Like })[0]
    if (-not $el) { throw "no episode named like $Like" }
    [void][OffscreenUi]::SetFocus($el); Start-Sleep -Milliseconds 600
    Key 0x5D
    $names = @(Wait-Until { $n = @(G2-MenuNames); if ($n.Count) { , $n } } -Seconds 6 -PollMs 200)
    $it = Wait-Until { $i = G2-PopupItem $Item; if (-not $i) { $i = @(G2-MenuItems | Where-Object { try { $_.Current.Name -eq $Item } catch { $false } })[0] }; $i } -Seconds 5 -PollMs 150
    if (-not $it) { G2-CloseFlyouts; throw "the episode's menu has no '$Item' ($($names -join ' | '))" }
    [void](Invoke-Element $it)
}
function Of-OnSeason($f) { [bool]($f -and "$($f.name)" -match '^Season \d+(,|$)') }

# ---- Nixie 1.23.8: the season shown, and the mouse on the seasons -------------------------------------------------------------
# the number of the season shown, as the seasons say it: Drive-in's tube is named "Season 12, current season, ..."; Editorial's
# line is the selected one of its list. 0 when none says so.
function Of-CurrentSeason {
    foreach ($it in @(Of-Seasons)) {
        try {
            if ("$($it.E.Current.Name)" -match '^Season \d+, current season') { return [int]$it.N }
            $p = $null
            if ($it.E.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p) -and $p.Current.IsSelected) { return [int]$it.N }
        } catch { }
    }
    0
}
# The dev build's pointer hook (HarnessPointer; g4-common's [G4Win]::Pointer): the mouse moves to a point of the screen (4: what
# it is over is hovered, what it left is not) or clicks there (1: the press takes the keyboard as a mouse's does, then the click).
function Of-Mouse([int]$Kind, [double]$X, [double]$Y) { [void][G4Win]::Pointer($script:hwnd, $Kind, [int]$X, [int]$Y, 0) }
# a place for the mouse away from the seasons: the middle of Play
function Of-MouseAway {
    $play = Find-Ui -Id 'PlayButton' -OffscreenToo
    if (-not $play) { throw 'no Play button to move the mouse to' }
    $r = $play.Current.BoundingRectangle
    Of-Mouse 4 ($r.X + $r.Width / 2) ($r.Y + $r.Height / 2)
    Start-Sleep -Milliseconds 1500
}
# whether Season $It (one of Of-Seasons) shows whole along its scroller
function Of-ShowsWhole($It, [bool]$Vertical) {
    if (-not $It -or $It.Off) { return $false }
    $full = Of-FullSize $It.N $Vertical
    $(if ($Vertical) { $It.H } else { $It.W }) -ge $full - 1.5
}
# Drive-in's seasons browsed (the wheel's and a drag's way: the strip alone moves) to where a number is cut at the strip's edge,
# with a season that shows whole and is not the current one to click. $null when the strip has no such place.
function Of-BrowseToCut {
    $s = Of-SeasonScroller
    if (-not $s) { return $null }
    foreach ($to in 100, 92, 84, 76, 68, 60, 52, 44, 36, 28, 20, 12, 4, 0) {
        Of-ScrollerTo $s $to
        $bad = @(Of-TubesBad $s)
        if (-not $bad.Count) { continue }
        $now = Of-CurrentSeason
        $pick = @(Of-Seasons | Where-Object { $_.N -ne $now -and (Of-ShowsWhole $_ $false) } | Sort-Object N)[-1]
        if ($pick) { return [pscustomobject]@{ S = $s; At = (Of-ScrollerAt $s); Pick = $pick; Bad = ($bad -join '; ') } }
    }
    $null
}
# Drive-in: a season picked with the mouse. Nothing moves under the mouse at the click (a second click lands on the same season);
# the strip settles once the mouse has left it, and at a new window width after that. 1.23.7 left the strip as it was for as long
# as the clicked tube kept the mouse's focus: a number cut at its edge stayed cut, at every later width too.
function Of-MouseTubes {
    Of-OpenSeries
    if (-not (Of-SeasonScroller)) {
        # (the review's m4: the 14 seasons fit only in the wide window; at the narrow one a part not run is no pass)
        if ($ofWide -lt 1400) { Of-Check 'the mouse: the 14 seasons scroll at this width (the part needs them to)' $false 'no scroller holds a season' }
        else { Say "overlap1236 ($ofTag, $($script:ofSize)): the 14 seasons fit here (no pick leaves a number cut)" }
        return
    }
    $b = Of-BrowseToCut
    if (-not $b) { throw 'the seasons were browsed to no place with a number cut at the strip''s edge and a whole season to click' }
    $n = $b.Pick.N; $x = $b.Pick.X + $b.Pick.W / 2; $y = $b.Pick.Y + $b.Pick.H / 2
    Say "overlap1236 ($ofTag, $($script:ofSize)): the seasons browsed to $('{0:N1}' -f $b.At)% ($($b.Bad)); the mouse goes to Season $n at $([int]$x),$([int]$y)"
    Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
    Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2500
    $now = Of-CurrentSeason
    Of-Check "the mouse: a click on Season $n picks it" ($now -eq $n) "the season shown: $now"
    $f = Of-Focus
    Of-Check "the mouse: the click took the keyboard to Season $n's tube" ($f -and "$($f.name)" -match "^Season $n(,|$)") (Of-FocusText $f)
    $s = Of-SeasonScroller; $it = @(Of-Seasons | Where-Object { $_.N -eq $n })[0]
    $still = $s -and $it -and [Math]::Abs((Of-ScrollerAt $s) - $b.At) -le 0.5 -and [Math]::Abs($it.X - $b.Pick.X) -le 1
    Of-Check 'the mouse: nothing moved under it at the click (the seasons are where they were)' ([bool]$still) ("the strip at {0:N1}% before, {1:N1}% after; Season $n at x {2:N0} before, {3:N0} after" -f $b.At, $(if ($s) { Of-ScrollerAt $s } else { -1 }), $b.Pick.X, $(if ($it) { $it.X } else { -1 }))
    Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2000
    $now = Of-CurrentSeason; $s = Of-SeasonScroller
    Of-Check 'the mouse: a second click at the same place is on the same season, and the seasons still have not moved' ($now -eq $n -and $s -and [Math]::Abs((Of-ScrollerAt $s) - $b.At) -le 0.5) ("the season shown: $now; the strip at {0:N1}%" -f $(if ($s) { Of-ScrollerAt $s } else { -1 }))
    # the review's question: the mouse between two tubes (the 6 px between Season $n and the one before) is still over the seasons:
    # the hook's move hit-tests the point as WinUI does, and a point that is not the seasons' would end the wait and settle the strip
    $gapX = $b.Pick.X - 3
    Of-Mouse 4 $gapX $y; Start-Sleep -Milliseconds 1500
    $s = Of-SeasonScroller; $it = @(Of-Seasons | Where-Object { $_.N -eq $n })[0]
    Of-Check 'the mouse between two tubes is still over the seasons: nothing settles' ($s -and $it -and [Math]::Abs((Of-ScrollerAt $s) - $b.At) -le 0.5 -and [Math]::Abs($it.X - $b.Pick.X) -le 1) ("the mouse at {0:N0},{1:N0}; the strip at {2:N1}% (it was at {3:N1}%)" -f $gapX, $y, $(if ($s) { Of-ScrollerAt $s } else { -1 }), $b.At)
    Of-MouseAway
    $why = Of-WholeInList $n
    Of-Check "the mouse gone from the seasons: Season $n, picked with it, is whole among them" ($why -eq '') $why
    Of-TubesCut 'series, a season picked with the mouse, the mouse gone'
    Shot "$ofTag-$($script:ofSize)-mouse-pick"
    # another window width after the pick (the tube still has the mouse's focus): the strip settles there too
    $later = 0
    foreach ($w in 1180, 1280, 1366) {
        $got = Set-GateSize "${w}x900"; Start-Sleep -Milliseconds 1500
        if ([Math]::Abs([int]$got.W - $w) -gt 40 -or -not (Of-SeasonScroller)) { Say "overlap1236 ($ofTag): at $w px after a mouse pick: not checked (the window is $($got.W) px wide, or the seasons fit)"; continue }
        $later++
        $why = Of-WholeInList $n
        Of-Check "series at $w px after a mouse pick: Season $n is whole among the seasons" ($why -eq '') $why
        Of-TubesCut "series at $w px after a mouse pick"
    }
    Of-Check 'after a mouse pick: the later window widths were checked (a part not run is no pass)' ($later -ge 2) "$later of 3 widths"
    [void](Set-GateSize $script:ofSize); Start-Sleep -Milliseconds 1500
    # the keyboard's way out: the mouse stays over the picked tube and Enter is pressed on it: the strip settles then (a key is
    # no second click to wait for)
    $b = Of-BrowseToCut
    if ($b) {
        $n = $b.Pick.N; $x = $b.Pick.X + $b.Pick.W / 2; $y = $b.Pick.Y + $b.Pick.H / 2
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2500
        Key 0x0D; Start-Sleep -Milliseconds 2000
        $now = Of-CurrentSeason; $why = Of-WholeInList $n
        Of-Check "the mouse still over the seasons, Enter on the picked Season ${n}: it is whole among them" ($now -eq $n -and $why -eq '') "the season shown: $now; $why"
        Of-TubesCut 'series, a mouse pick then Enter, the mouse still over the seasons'
        Of-MouseAway
    }
    else { Of-Check 'the mouse still over the seasons, Enter: the seasons have a place with a number cut and a whole season to click (a part not run is no pass)' $false 'none found' }
    # the window's way out: the mouse stays over the picked tube and the window gets another width (snapped, or resized with the
    # keyboard): the strip settles there, as at any new width
    $b = Of-BrowseToCut
    if ($b) {
        $n = $b.Pick.N; $x = $b.Pick.X + $b.Pick.W / 2; $y = $b.Pick.Y + $b.Pick.H / 2
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2500
        $got = Set-GateSize '1180x900'; Start-Sleep -Milliseconds 1800
        if ([Math]::Abs([int]$got.W - 1180) -le 40 -and (Of-SeasonScroller)) {
            $now = Of-CurrentSeason; $why = Of-WholeInList $n
            Of-Check "the mouse still over the seasons, the window at 1180 px: the picked Season $n is whole among them" ($now -eq $n -and $why -eq '') "the season shown: $now; $why"
            Of-TubesCut 'series at 1180 px, a mouse pick, the mouse still over the seasons'
        }
        else { Of-Check 'the mouse still over the seasons, the window at 1180 px: the window went there and the seasons scroll (a part not run is no pass)' $false "the window is $($got.W) px wide, or the seasons fit" }
        Of-MouseAway
        [void](Set-GateSize $script:ofSize); Start-Sleep -Milliseconds 1500
    }
    else { Of-Check 'the mouse still over the seasons, another window width: the seasons have a place with a number cut and a whole season to click (a part not run is no pass)' $false 'none found' }
    # a press with no pointer over the strip before it (a finger's tap): the strip settles a moment after the pick
    $b = Of-BrowseToCut
    if (-not $b) { Of-Check 'a tap: the seasons have a place with a number cut and a whole season to tap (a part not run is no pass)' $false 'none found'; return }
    $n = $b.Pick.N
    Of-Mouse 1 ($b.Pick.X + $b.Pick.W / 2) ($b.Pick.Y + $b.Pick.H / 2); Start-Sleep -Milliseconds 3000
    $now = Of-CurrentSeason
    Of-Check "a tap: Season $n is picked" ($now -eq $n) "the season shown: $now"
    $why = Of-WholeInList $n
    Of-Check "a tap: a moment later Season $n is whole among the seasons" ($why -eq '') $why
    Of-TubesCut 'series, a season picked with a tap'
    $back = Of-SeasonEl $ofSeason
    if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
}
# Editorial: a half-shown season line picked with the mouse. The list does not move under the mouse at the click; it shows the
# picked line whole once the mouse has left the list, and at another window width after that. 1.23.7 left the list as it was for
# as long as the clicked line kept the mouse's focus.
function Of-MouseLines {
    Of-OpenSeries
    $s = Of-SeasonScroller
    if (-not $s) { throw 'the Seasons list of a 14-season show does not scroll' }
    foreach ($turn in @(@{ To = 0; Say = 'a click'; Hover = $true }, @{ To = 100; Say = 'a tap'; Hover = $false }, @{ To = 0; Say = 'a click, then Enter'; Hover = $true; Enter = $true })) {
        # the list at its start: the last line showing is cut mid-line; at its end: the first line showing is
        $s = Of-SeasonScroller
        Of-ScrollerTo $s $turn.To
        $at = Of-ScrollerAt $s
        $shown = Of-CurrentSeason
        $cut = @(Of-Seasons | Where-Object { -not $_.Off -and $_.N -ne $shown -and $_.H -ge 12 -and $_.H -lt 58 } | Sort-Object Y)
        $cut = if ($turn.To -eq 0) { $cut[-1] } else { $cut[0] }
        if (-not $cut) { Of-Check "$($turn.Say): a season line is cut by the list's edge to click" $false "the list at $('{0:N1}' -f $at)%"; continue }
        $n = $cut.N; $x = $cut.X + $cut.W / 2; $y = $cut.Y + $cut.H / 2
        Say ("overlap1236 ($ofTag, $($script:ofSize)): $($turn.Say): the list at {0:N1}%; Season $n shows {1:N0} of its 62 px; the press at {2:N0},{3:N0}" -f $at, $cut.H, $x, $y)
        if ($turn.Hover) { Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500 }
        Of-Mouse 1 $x $y
        if ($turn.Enter) {
            # the keyboard's way out: the mouse stays over the picked line and Enter is pressed on it: the list shows it whole
            # then (a key is no second click to wait for)
            Start-Sleep -Milliseconds 3000
            Key 0x0D; Start-Sleep -Milliseconds 2000
            $now = Of-CurrentSeason; $why = Of-WholeInList $n
            Of-Check "the mouse still over the list, Enter on the picked Season ${n}: it is whole in the list" ($now -eq $n -and $why -eq '') "the season shown: $now; $why"
            Of-MouseAway
        }
        elseif ($turn.Hover) {
            Start-Sleep -Milliseconds 3000
            $now = Of-CurrentSeason
            Of-Check "the mouse: a click on the half-shown Season $n picks it" ($now -eq $n) "the season shown: $now"
            $s = Of-SeasonScroller; $it = @(Of-Seasons | Where-Object { $_.N -eq $n })[0]
            $still = $s -and $it -and [Math]::Abs((Of-ScrollerAt $s) - $at) -le 0.5 -and [Math]::Abs($it.Y - $cut.Y) -le 1
            Of-Check 'the mouse: nothing moved under it at the click (the list is where it was)' ([bool]$still) ("the list at {0:N1}% before, {1:N1}% after; Season $n at y {2:N0} before, {3:N0} after" -f $at, $(if ($s) { Of-ScrollerAt $s } else { -1 }), $cut.Y, $(if ($it) { $it.Y } else { -1 }))
            Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2000
            $now = Of-CurrentSeason; $s = Of-SeasonScroller
            Of-Check 'the mouse: a second click at the same place is on the same season, and the list still has not moved' ($now -eq $n -and $s -and [Math]::Abs((Of-ScrollerAt $s) - $at) -le 0.5) ("the season shown: $now; the list at {0:N1}%" -f $(if ($s) { Of-ScrollerAt $s } else { -1 }))
            Of-MouseAway
            $why = Of-WholeInList $n
            Of-Check "the mouse gone from the list: Season $n, picked with it, is whole in the list" ($why -eq '') $why
            Shot "$ofTag-$($script:ofSize)-mouse-pick"
            # another window width after the pick (the line still has the mouse's focus): the list shows it whole there too
            $other = if ($ofWide -ge 1400) { '1100x900' } else { '1920x1080' }
            [void](Set-GateSize $other); Start-Sleep -Milliseconds 1800
            $why = Of-WholeInList $n
            Of-Check "the window at $other after a mouse pick: Season $n is whole in the list" ($why -eq '') $why
            [void](Set-GateSize $script:ofSize); Start-Sleep -Milliseconds 1800
            $why = Of-WholeInList $n
            Of-Check "and back at $($script:ofSize): Season $n is whole in the list" ($why -eq '') $why
        }
        else {
            Start-Sleep -Milliseconds 3500
            $now = Of-CurrentSeason
            Of-Check "a tap: the half-shown Season $n is picked" ($now -eq $n) "the season shown: $now"
            $why = Of-WholeInList $n
            Of-Check "a tap: a moment later Season $n is whole in the list" ($why -eq '') $why
        }
    }
    $back = Of-SeasonEl $ofSeason
    if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
}
# Nixie 1.23.8 (the review's M1): seasons browsed after a mouse pick stay where they were browsed to. The pick's settle waits for
# the mouse to leave; as first written, nothing the user did to the strip ended that wait, so the mouse leaving pulled the
# strip back to the picked season (1.23.7 never did). The seasons are dragged, then moved with the strip's own arrow; the mouse
# leaves; the seasons are where they were browsed to.
# What each browse drives (the second review's Minor 2). No wheel input is sent anywhere: nothing can post one to a window on a
# desktop nobody sees.
#   'a drag' (Drive-in): the dev build's pointer hook, kind 3, over the strip: EdgeScroller.HarnessDrag, which calls the row's
#       own drag code (the same DragTo a mouse's drag calls, in 8 steps) with no press or release event. The keyboard stays
#       where the click put it, as with a real drag or the wheel.
#   'the arrow' (Drive-in): the pointer hook's click on the strip's own arrow.
#   'the scroller's own scroll (SetScrollPercent)' (Editorial's list): UI Automation's ScrollPattern.SetScrollPercent, what a
#       screen reader's scroll does. Drive-in's strip is not browsed with it any more: in the strip it also takes the keyboard to
#       the first season, and a strip with the keyboard on another season than the current one is left alone by an older rule,
#       so that check passed on the code that had the bug whichever season was clicked.
# The season clicked is one in the middle of the show (not its first or last), out of view where the strip is browsed to.
$ofOwnScroll = 'the scroller''s own scroll (SetScrollPercent)'
function Of-MidPick([bool]$Back = $true) {
    $now = Of-CurrentSeason
    $all = @(Of-Seasons)
    $last = @($all | ForEach-Object { $_.N } | Sort-Object)[-1]
    $mid = @($all | Where-Object { $_.N -ne $now -and $_.N -gt 1 -and $_.N -lt $last -and (Of-ShowsWhole $_ $false) } | Sort-Object N)
    if ($Back) { $mid[-1] } else { $mid[0] }
}
# Drive-in's seasons dragged (the pointer hook's kind 3: the row's own drag code): $Back toward the first season, else the last
function Of-DragTubes([bool]$Back, [double]$Far = 0) {
    $s = Of-SeasonScroller
    if (-not $s) { return }
    $y = $s.Y + $s.H / 2
    $far = if ($Far -gt 0) { [Math]::Min($Far, $s.W - 50) } else { [Math]::Max(60, $s.W - 50) }
    $from = if ($Back) { $s.X + 25 } else { $s.X + $s.W - 25 }
    $to = if ($Back) { $from + $far } else { $from - $far }
    [void][G4Win]::Pointer($script:hwnd, 3, [int]$from, [int]$y, [int]$to)
    Start-Sleep -Milliseconds 1300
}
# whether Season $N shows any of itself in the seasons' scroller
function Of-InStrip([int]$N) {
    $s = Of-SeasonScroller
    $it = @(Of-Seasons | Where-Object { $_.N -eq $N })[0]
    [bool]($s -and $it -and -not $it.Off -and $it.W -gt 0 -and ($it.X + $it.W) -gt $s.X -and $it.X -lt ($s.X + $s.W))
}
function Of-BrowseTubes {
    Of-OpenSeries
    if (-not (Of-SeasonScroller)) {
        if ($ofWide -lt 1400) { Of-Check 'browsing after a pick: the 14 seasons scroll at this width (the part needs them to)' $false 'no scroller holds a season' }
        else { Say "overlap1236 ($ofTag, $($script:ofSize)): the 14 seasons fit here (nothing to browse)" }
        return
    }
    foreach ($way in 'a drag', 'the arrow') {
        $b = Of-BrowseToCut
        $back = $b -and $b.At -gt 50
        $pick = if ($b) { Of-MidPick $back } else { $null }
        if (-not $pick) { Of-Check "browsing after a pick ($way): the seasons have a place with a number cut and a whole season in the middle of the show to click (a part not run is no pass)" $false 'none found'; continue }
        $n = $pick.N; $x = $pick.X + $pick.W / 2; $y = $pick.Y + $pick.H / 2
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2500
        $now = Of-CurrentSeason
        if ($way -eq 'a drag') {
            Of-DragTubes $back
        }
        else {
            # the strip's own arrow, shown while the mouse is over the seasons: the one in the strip's band
            $s = Of-SeasonScroller
            $id = if ($back) { 'RowBackButton' } else { 'RowNextButton' }
            $arrow = $null
            foreach ($e in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id))))) {
                try { $r = $e.Current.BoundingRectangle } catch { continue }
                if ($r.IsEmpty) { continue }
                $cy = $r.Y + $r.Height / 2
                if ($cy -ge $s.Y -and $cy -le ($s.Y + $s.H) -and ($r.X + $r.Width / 2) -ge ($s.X - 60) -and ($r.X + $r.Width / 2) -le ($s.X + $s.W + 60)) { $arrow = $r; break }
            }
            if (-not $arrow) { Of-Check "browsing after a pick (the arrow): the strip shows its $id while the mouse is over the seasons" $false 'no such arrow in the strip''s band'; Of-MouseAway; continue }
            $ax = $arrow.X + $arrow.Width / 2; $ay = $arrow.Y + $arrow.Height / 2
            Of-Mouse 4 $ax $ay; Start-Sleep -Milliseconds 400
            Of-Mouse 1 $ax $ay; Start-Sleep -Milliseconds 1800
        }
        $s = Of-SeasonScroller; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
        Of-Check "a click on Season $n, then $way with the mouse still over the seasons: the strip goes where it is browsed to" ($now -eq $n -and $s -and [Math]::Abs($at1 - $b.At) -gt 5) ("the season shown: $now; the strip at {0:N1}% at the click, {1:N1}% browsed" -f $b.At, $at1)
        # the clicked season is out of view there, so a strip pulled back to it shows (the check can fail)
        Of-Check "browsed with ${way}: the clicked Season $n is out of view where the strip was browsed to" (-not (Of-InStrip $n)) "the strip at $('{0:N1}' -f $at1)%"
        Of-MouseAway
        Start-Sleep -Milliseconds 1200
        $s = Of-SeasonScroller; $at2 = if ($s) { Of-ScrollerAt $s } else { -1 }
        Of-Check "the mouse gone: the seasons browsed with $way after a pick stay where they were browsed to" ($s -and [Math]::Abs($at2 - $at1) -le 0.5) ("the strip at {0:N1}% browsed, {1:N1}% once the mouse has left" -f $at1, $at2)
    }
    $first = Of-SeasonEl $ofSeason
    if ($first) { [void](Invoke-Element $first); Start-Sleep -Milliseconds 2500 }
}
# Editorial: a line clicked, the list browsed to its other end with the mouse still over it, the mouse gone: the list stays there.
function Of-BrowseLines {
    Of-OpenSeries
    $s = Of-SeasonScroller
    if (-not $s) { throw 'the Seasons list of a 14-season show does not scroll' }
    Of-ScrollerTo $s 0
    $at = Of-ScrollerAt $s
    $shown = Of-CurrentSeason
    $line = @(Of-Seasons | Where-Object { -not $_.Off -and $_.N -ne $shown -and $_.H -ge 58 } | Sort-Object Y)[0]
    if (-not $line) { Of-Check 'browsing after a pick: a whole season line to click at the list''s start (a part not run is no pass)' $false "the list at $('{0:N1}' -f $at)%"; return }
    $n = $line.N; $x = $line.X + $line.W / 2; $y = $line.Y + $line.H / 2
    Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
    Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 3000
    $now = Of-CurrentSeason
    Of-ScrollerTo (Of-SeasonScroller) 100
    $s = Of-SeasonScroller; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
    Of-Check "a click on Season $n, then $ofOwnScroll with the mouse still over the list: the list goes where it is browsed to" ($now -eq $n -and $s -and $at1 -gt 50) ("the season shown: $now; the list at {0:N1}% at the click, {1:N1}% browsed" -f $at, $at1)
    Of-MouseAway
    Start-Sleep -Milliseconds 1200
    $s = Of-SeasonScroller; $at2 = if ($s) { Of-ScrollerAt $s } else { -1 }
    Of-Check 'the mouse gone: the list browsed after a pick stays where it was browsed to' ($s -and [Math]::Abs($at2 - $at1) -le 0.5) ("the list at {0:N1}% browsed, {1:N1}% once the mouse has left" -f $at1, $at2)
    $first = Of-SeasonEl $ofSeason
    if ($first) { [void](Invoke-Element $first); Start-Sleep -Milliseconds 2500 }
}
# The second review's Major: a season's episodes that arrive after the seasons were browsed. The server answers a season's
# episodes 4 s late (its latency rule); a season not asked for yet in this run is clicked and the seasons are browsed at once,
# before the answer. In Drive-in the answer changes the words beside the strip (the season's summary), and with them the strip's
# width: as first fixed, that pass found nothing waiting and pulled the strip back to the clicked season, under the mouse.
# Drive-in starts from the last season (no episode watched: a shorter summary), so the answer for a watched season changes the
# strip's width for certain, and browses to the middle of the strip, where a new width moves nothing by itself.
# (a season's episodes are asked as /Items?ParentId=<season>, not recursive; the server reads the JSON's \\? as \?)
$ofLateRule = '^/Items\\?.*ParentId='
function Of-Late([bool]$On, [int]$Ms = 4000) {
    # (built in place: an array of one rule assigned from an if statement is unrolled to the rule's two strings)
    $body = if ($On) { '{"rules":[["' + $ofLateRule + '",' + $Ms + ']]}' } else { '{"rules":[]}' }
    $answer = Invoke-WebRequest -Uri "$($script:serverUrl)/__harness/latency" -Method POST -Body $body -ContentType 'application/json' -UseBasicParsing -TimeoutSec 10
    Say "overlap1236: the server's latency rules: $(($answer.Content | ConvertFrom-Json).rules | ConvertTo-Json -Compress)"
}
# Nixie 1.23.9: every season in the tree, shown or scrolled out of view (Of-Seasons leaves out those with no box): its number and
# whether it says it is the season shown (Drive-in's tube by its name, Editorial's line by its selection)
function Of-AllSeasons {
    foreach ($type in 'TabItem', 'ListItem', 'Button') {
        $ct = [System.Windows.Automation.ControlType]::$type
        $hits = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ct))) |
                ForEach-Object {
                    if ("$($_.Cached.Name)" -match '^Season (\d+)(,|$)') {
                        $n = [int]$Matches[1]; $shown = $false
                        try {
                            if ("$($_.Current.Name)" -match '^Season \d+, current season') { $shown = $true }
                            else { $p = $null; if ($_.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p) -and $p.Current.IsSelected) { $shown = $true } }
                        } catch { }
                        [pscustomobject]@{ N = $n; Shown = $shown }
                    }
                })
        if ($hits.Count) { return $hits }
    }
    @()
}
# the number of the season shown, also when its tube or line is scrolled out of view (Of-CurrentSeason reads only what shows); 0: none
function Of-ShownSeason { $it = @(Of-AllSeasons | Where-Object { $_.Shown })[0]; if ($it) { [int]$it.N } else { 0 } }
# Nixie 1.23.9 (item 3): Drive-in's seasons dragged to one end, with the mouse over them: the season at that end is whole and the
# strip ends right at it (no room of an earlier resting place, nothing held back at its far end).
function Of-EndOfTubes([string]$Page, [bool]$Start) {
    $s = Of-SeasonScroller
    if (-not $s) { Of-Check "${Page}: the seasons still scroll (a part not run is no pass)" $false 'no scroller holds a season'; return }
    Of-Mouse 4 ($s.X + $s.W / 2) ($s.Y + $s.H / 2); Start-Sleep -Milliseconds 300
    foreach ($n in 1..3) { Of-DragTubes $Start }
    $s = Of-SeasonScroller
    $ends = @(Of-AllSeasons | ForEach-Object { $_.N } | Sort-Object)
    $want = if ($Start) { $ends[0] } else { $ends[-1] }
    $it = @(Of-Seasons | Where-Object { $_.N -eq $want })[0]
    $gap = if (-not ($s -and $it) -or $it.Off) { -1 } elseif ($Start) { $it.X - $s.X } else { ($s.X + $s.W) - ($it.X + $it.W) }
    $whole = $it -and (Of-ShowsWhole $it $false)
    $end = if ($Start) { 'start' } else { 'end' }
    Of-Check "${Page}: Season $want is whole at the strip's $end, with no room left between them (8 px at most)" ($s -and $whole -and $gap -ge -1 -and $gap -le 8) ("the strip at {0:N1}%; Season $want {1}; {2:N0} px between it and the strip's $end" -f $(if ($s) { Of-ScrollerAt $s } else { -1 }), $(if ($whole) { 'is whole' } else { 'is cut or not shown' }), $gap)
}
# Nixie 1.23.9 (item 3): a strip left where it was browsed is still tidied for its new width. At some window widths Season 1 rests with room
# before it (1.23.7: the strip's far edge would cut a number). The last season, whose episodes come 4 s late, is clicked at the
# strip's end and the strip is dragged back to its middle; when the episodes come the strip is wider and stays where it was
# browsed to (1.23.8). 1.23.8 kept the room before Season 1 too: dragged back to its start, the strip began with that much of
# nothing. Run before any other part clicks a season (the last one's episodes must not be kept yet).
function Of-KeptRoomTubes {
    try {
        Of-OpenSeries
        $one = Of-SeasonEl 1
        if ($one) { [void](Invoke-Element $one); Start-Sleep -Milliseconds 3500 }
        # the first window width where Season 1 rests with room before it (it depends on the words beside the strip)
        $lead = -1; $seen = @()
        foreach ($w in 1180, 1240, 1280, 1320, 1366, 1420, 1480, 1536, 1600) {
            $got = Set-GateSize "${w}x900"; Start-Sleep -Milliseconds 1500
            $s = Of-SeasonScroller; $first = @(Of-Seasons | Where-Object { $_.N -eq 1 })[0]
            $lead = if ($s -and $first) { $first.X - $s.X } else { -1 }
            $seen += ("{0}: {1:N0}" -f $w, $lead)
            if ($lead -gt 12) { break }
        }
        $s = Of-SeasonScroller
        Of-Check 'a browsed strip tidied: Season 1 rests with room before it at some window width from 1180 to 1600 px (the case this part is for; a part not run is no pass)' ($s -and (Of-ShownSeason) -eq 1 -and $lead -gt 12) ("the season shown: $(Of-ShownSeason); px before Season 1 by width: $($seen -join ', ')")
        if (-not $s -or $lead -le 12) { return }
        Of-ScrollerTo $s 100
        $pick = @(Of-Seasons | Where-Object { Of-ShowsWhole $_ $false } | Sort-Object N)[-1]
        if (-not $pick) { Of-Check 'a browsed strip tidied: a whole season at the strip''s end to click (a part not run is no pass)' $false 'none'; return }
        $n = $pick.N; $x = $pick.X + $pick.W / 2; $y = $pick.Y + $pick.H / 2
        try {
            Of-Late $true
            Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 400
            Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 700
            Of-DragTubes $true 260
            $now = Of-ShownSeason
            $s = Of-SeasonScroller; $w1 = if ($s) { $s.W } else { -1 }; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
            $mark = @(Of-Seasons | Where-Object { Of-ShowsWhole $_ $false } | Sort-Object { [Math]::Abs(($_.X + $_.W / 2) - ($s.X + $s.W / 2)) })[0]
            $one = @(Of-Seasons | Where-Object { $_.N -eq 1 })[0]
            Of-Check "a browsed strip tidied: a click on Season $n, then a drag back at once: the strip is browsed away from both its ends before the episodes come" ($now -eq $n -and $s -and $mark -and $at1 -gt 10 -and $at1 -lt 90) ("the season shown: $now; the strip at {0:N1}%, {1:N0} px wide" -f $at1, $w1)
            Start-Sleep -Milliseconds 6500
            $s = Of-SeasonScroller; $w2 = if ($s) { $s.W } else { -1 }
            $then = if ($mark) { @(Of-Seasons | Where-Object { $_.N -eq $mark.N })[0] } else { $null }
            Of-Check 'a browsed strip tidied: the answer came after the browse and gave the strip another width (the case this part is for; a part not run is no pass)' ($w1 -gt 0 -and $w2 -gt 0 -and [Math]::Abs($w2 - $w1) -gt 2) ("the strip {0:N0} px wide browsed, {1:N0} px once the episodes came" -f $w1, $w2)
            Of-Check 'a browsed strip tidied: no season moved when the episodes came (the strip stays where it was browsed to)' ($mark -and $then -and [Math]::Abs($then.X - $mark.X) -le 1.5) ("Season {0} at x {1:N0} browsed, {2:N0} once the episodes came" -f $(if ($mark) { $mark.N } else { 0 }), $(if ($mark) { $mark.X } else { -1 }), $(if ($then) { $then.X } else { -1 }))
            Of-EndOfTubes 'a browsed strip tidied, dragged back to its start' $true
            Of-EndOfTubes 'a browsed strip tidied, dragged on to its end' $false
        }
        finally { try { Of-Late $false } catch { } }
        Start-Sleep -Milliseconds 4500
        Of-MouseAway
        $back = Of-SeasonEl $ofSeason
        if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
    }
    finally { [void](Set-GateSize $script:ofSize); Start-Sleep -Milliseconds 1500 }
}
function Of-BrowseLateTubes {
    Of-OpenSeries
    if (-not (Of-SeasonScroller)) {
        if ($ofWide -lt 1400) { Of-Check 'late episodes: the 14 seasons scroll at this width (the part needs them to)' $false 'no scroller holds a season' }
        else { Say "overlap1236 ($ofTag, $($script:ofSize)): the 14 seasons fit here (nothing to browse)" }
        return
    }
    $last = @(Of-Seasons | ForEach-Object { $_.N } | Sort-Object)[-1]
    $el = Of-SeasonEl $last
    if ($el) { [void](Invoke-Element $el); Start-Sleep -Milliseconds 3500 }
    Of-ScrollerTo (Of-SeasonScroller) 0
    # a season of the show's start, whole, with seasons either side that nothing in this run has shown (their episodes are not kept)
    $pick = @(Of-Seasons | Where-Object { $_.N -ge 3 -and $_.N -le 7 -and (Of-ShowsWhole $_ $false) } | Sort-Object N)[0]
    if (-not $pick) { Of-Check 'late episodes: a whole season from 3 to 7 shows at the strip''s start to click (a part not run is no pass)' $false 'none'; return }
    $n = $pick.N; $x = $pick.X + $pick.W / 2; $y = $pick.Y + $pick.H / 2
    try {
        Of-Late $true
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 400
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 700
        $now = Of-CurrentSeason   # (read before the browse: a season out of view may not say it is the current one)
        Of-DragTubes $false 260   # (a drag, as in Of-BrowseTubes: the keyboard stays on the clicked season)
        $s = Of-SeasonScroller; $w1 = if ($s) { $s.W } else { -1 }; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
        # a season that shows whole now, to see whether the strip moves: the one nearest the strip's middle
        $mark = @(Of-Seasons | Where-Object { Of-ShowsWhole $_ $false } | Sort-Object { [Math]::Abs(($_.X + $_.W / 2) - ($s.X + $s.W / 2)) })[0]
        Of-Check "late episodes: a click on Season $n, then a drag at once: the strip is browsed to its middle before the episodes come" ($now -eq $n -and $s -and $mark -and $at1 -gt 20 -and $at1 -lt 80 -and -not (Of-InStrip $n)) ("the season shown: $now; the strip at {0:N1}%, {1:N0} px wide" -f $at1, $w1)
        Start-Sleep -Milliseconds 6500
        $s = Of-SeasonScroller; $w2 = if ($s) { $s.W } else { -1 }
        $then = if ($mark) { @(Of-Seasons | Where-Object { $_.N -eq $mark.N })[0] } else { $null }
        Of-Check 'late episodes: the answer came after the browse and gave the strip another width (the case this part is for; a part not run is no pass)' ($w1 -gt 0 -and $w2 -gt 0 -and [Math]::Abs($w2 - $w1) -gt 2) ("the strip {0:N0} px wide browsed, {1:N0} px once the episodes came" -f $w1, $w2)
        Of-Check "late episodes: the seasons browsed before the episodes came stay where they were browsed to (the mouse still over them)" ($mark -and $then -and [Math]::Abs($then.X - $mark.X) -le 1.5 -and -not (Of-InStrip $n)) ("Season {0} at x {1:N0} browsed, {2:N0} once the episodes came; the clicked Season $n {3}" -f $(if ($mark) { $mark.N } else { 0 }), $(if ($mark) { $mark.X } else { -1 }), $(if ($then) { $then.X } else { -1 }), $(if (Of-InStrip $n) { 'is in view' } else { 'is out of view' }))
        Of-MouseAway
        $then = if ($mark) { @(Of-Seasons | Where-Object { $_.N -eq $mark.N })[0] } else { $null }
        Of-Check 'late episodes: and they stay there when the mouse has left' ($mark -and $then -and [Math]::Abs($then.X - $mark.X) -le 1.5) ("Season {0} at x {1:N0} browsed, {2:N0} once the mouse has left" -f $(if ($mark) { $mark.N } else { 0 }), $(if ($mark) { $mark.X } else { -1 }), $(if ($then) { $then.X } else { -1 }))
    }
    finally { try { Of-Late $false } catch { } }
    Start-Sleep -Milliseconds 4500   # (anything still asked for under the rule has answered)
    $first = Of-SeasonEl $ofSeason
    if ($first) { [void](Invoke-Element $first); Start-Sleep -Milliseconds 2500 }
}
# Editorial: the same with the list. Its lines do not change size when the episodes come, and the list goes to the season shown
# only at another season, another cap or when it opens, so this is a guard (it passed before the fix too).
function Of-BrowseLateLines {
    Of-OpenSeries
    $s = Of-SeasonScroller
    if (-not $s) { throw 'the Seasons list of a 14-season show does not scroll' }
    Of-ScrollerTo $s 0
    $shown = Of-CurrentSeason
    $line = @(Of-Seasons | Where-Object { -not $_.Off -and $_.N -ne $shown -and $_.N -ge 3 -and $_.H -ge 58 } | Sort-Object Y)[0]
    if (-not $line) { Of-Check 'late episodes: a whole season line from 3 on to click at the list''s start (a part not run is no pass)' $false 'none'; return }
    $n = $line.N; $x = $line.X + $line.W / 2; $y = $line.Y + $line.H / 2
    try {
        Of-Late $true
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 400
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 700
        $now = Of-CurrentSeason   # (read before the browse: a season out of view may not say it is the current one)
        Of-ScrollerTo (Of-SeasonScroller) 100
        $s = Of-SeasonScroller; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
        Of-Check "late episodes: a click on Season $n, then $ofOwnScroll at once: the list is browsed to its end before the episodes come" ($now -eq $n -and $s -and $at1 -gt 50) ("the season shown: $now; the list at {0:N1}%" -f $at1)
        Start-Sleep -Milliseconds 6500
        $s = Of-SeasonScroller; $at2 = if ($s) { Of-ScrollerAt $s } else { -1 }
        Of-Check 'late episodes: the list browsed before the episodes came stays where it was browsed to (the mouse still over it)' ($s -and [Math]::Abs($at2 - $at1) -le 0.5) ("the list at {0:N1}% browsed, {1:N1}% once the episodes came" -f $at1, $at2)
        Of-MouseAway
        $s = Of-SeasonScroller; $at3 = if ($s) { Of-ScrollerAt $s } else { -1 }
        Of-Check 'late episodes: and it stays there when the mouse has left' ($s -and [Math]::Abs($at3 - $at1) -le 0.5) ("the list at {0:N1}% browsed, {1:N1}% once the mouse has left" -f $at1, $at3)
    }
    finally { try { Of-Late $false } catch { } }
    Start-Sleep -Milliseconds 4500
    $first = Of-SeasonEl $ofSeason
    if ($first) { [void](Invoke-Element $first); Start-Sleep -Milliseconds 2500 }
}

# ---- Nixie 1.23.9: a pick made while the seasons glide, a scroll that joins the glide, a browse with no pick waiting ------------
# The dev build's pointer hook, kind 20: the wheel over a point. What it drives, plainly: in Drive-in the row's own wheel step
# (the code a wheel notch over the strip runs once it has decided the notch is the row's); in Editorial an animated ChangeView
# on the list's scroll viewer (the list's wheel is the scroll viewer's own: no wheel event can be posted off-screen) and the
# seasons' own wheel entry point. Each wheel logs whether the view was still gliding, and each change that ends a move is
# logged, so a step proves from the app's log that its click or its second wheel came while the first glide still ran.
function Of-Wheel([double]$X, [double]$Y, [int]$Pixels) { [void][G4Win]::Pointer($script:hwnd, 20, [int]$X, [int]$Y, $Pixels) }
# the hook's lines in the app's log, in order: 'Click at ...', 'wheel N: the view at X, gliding|at rest', 'the view came to rest at X (...)'
function Of-HookLines {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue } |
            Where-Object { $_ -match '\[harness\] ("?Click"? at|wheel -?\d+:|the view came to rest)' } |
            ForEach-Object { ($_ -replace ' \{[\w.-]+ t\d+\}$', '') -replace '^.*?\[harness\] ', '' })
}
# the hook's lines written since there were $Before of them, once $Want of them match $Like (6 s at most)
function Of-HookSince([int]$Before, [string]$Like, [int]$Want = 1) {
    $script:ofHook = @(); $script:ofHookN = -1
    # (read until two reads in a row give the same lines: the log is written a little after the fact)
    [void](Wait-Until {
            $now = @(Of-HookLines | Select-Object -Skip $Before)
            $steady = $now.Count -eq $script:ofHookN
            $script:ofHookN = $now.Count; $script:ofHook = $now
            $steady -and @($now | Where-Object { $_ -match $Like }).Count -ge $Want
        } -Seconds 8 -PollMs 500)
    $script:ofHook
}
# whether, in the hook's lines, the click came before the view first came to rest after a glide (the pick was made mid-glide)
function Of-ClickMidGlide($Lines) {
    $click = -1; $rest = -1
    for ($i = 0; $i -lt $Lines.Count; $i++) {
        if ($click -lt 0 -and $Lines[$i] -match '^"?Click"? at') { $click = $i }
        if ($rest -lt 0 -and $Lines[$i] -match '^the view came to rest') { $rest = $i }
    }
    $click -ge 0 -and ($rest -lt 0 -or $click -lt $rest)
}
# One turn: the seasons at their start, the mouse over a season there, the wheel (a glide begins), a click 50 ms later (a season
# is picked mid-glide), and for $Again the wheel twice more, 150 ms and 400 ms after the click (the user scrolls on without a
# pause: the second of them comes once the pick has been taken in, whatever the machine's load).
# Returns what was seen: the season picked, the hook's lines, where the seasons were once everything had stopped.
function Of-GlidePick([int]$First, [int]$Again) {
    $vertical = $ofTheme -eq 'Editorial'
    $s = Of-SeasonScroller
    Of-ScrollerTo $s 0
    $was = Of-ShownSeason
    # the second season showing whole, not the current one: the glide brings a later one under the mouse
    $at = @(Of-Seasons | Where-Object { -not $_.Off -and $_.N -ne $was -and (Of-ShowsWhole $_ $vertical) } | Sort-Object N)[1]
    if (-not $at) { return $null }
    $x = $at.X + $at.W / 2; $y = $at.Y + $at.H / 2
    $before = @(Of-HookLines).Count
    Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
    Of-Wheel $x $y $First
    Start-Sleep -Milliseconds 50
    Of-Mouse 1 $x $y
    if ($Again) { Start-Sleep -Milliseconds 150; Of-Wheel $x $y $Again; Start-Sleep -Milliseconds 250; Of-Wheel $x $y $Again }
    Start-Sleep -Milliseconds 3200
    $lines = @(Of-HookSince $before 'the view came to rest' 1)
    $s = Of-SeasonScroller
    [pscustomobject]@{ Was = $was; Picked = (Of-ShownSeason); Lines = $lines; S = $s; At = $(if ($s) { Of-ScrollerAt $s } else { -1 }); X = $x; Y = $y
        Mid = (Of-ClickMidGlide $lines) }
}
function Of-GlideSeasons {
    Of-OpenSeries
    $vertical = $ofTheme -eq 'Editorial'
    $what = if ($vertical) { 'the list' } else { 'the strip' }
    if (-not (Of-SeasonScroller)) {
        if ($vertical) { throw 'the Seasons list of a 14-season show does not scroll' }
        if ($ofWide -lt 1400) { Of-Check 'a pick mid-glide: the 14 seasons scroll at this width (the part needs them to)' $false 'no scroller holds a season' }
        else { Say "overlap1236 ($ofTag, $($script:ofSize)): the 14 seasons fit here (nothing glides)" }
        return
    }
    # item 1: a season clicked while the seasons still glide from the wheel: once the mouse has left, it is whole among them
    $g = Of-GlidePick 400 0
    if (-not $g) { Of-Check 'a pick mid-glide: two seasons show whole at the seasons'' start to put the mouse on (a part not run is no pass)' $false 'none'; return }
    Say "overlap1236 ($ofTag, $($script:ofSize)): a pick mid-glide: $($g.Lines -join ' | ')"
    Of-Check 'a pick mid-glide: the click came while the seasons still glided, and picked a season (the case this part is for; a part not run is no pass)' ($g.Mid -and $g.Picked -gt 0 -and $g.Picked -ne $g.Was) ("the season shown: $($g.Picked) (it was $($g.Was)); $what at {0:N1}%" -f $g.At)
    Of-MouseAway
    $why = Of-WholeInList $g.Picked
    Of-Check "a pick mid-glide, the mouse gone: Season $($g.Picked), picked with it, is whole among the seasons" ($why -eq '') $why
    if (-not $vertical) { Of-TubesCut 'series, a season picked mid-glide, the mouse gone' }
    # item 2: the same, and the wheel again right after the click, before the first glide has stopped: that is the user's own
    # scroll, and the seasons stay where it took them when the mouse leaves
    $back = Of-SeasonEl $ofSeason
    if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
    $g = Of-GlidePick 250 700
    if (-not $g) { Of-Check 'a scroll that joins a glide: two seasons show whole at the seasons'' start to put the mouse on (a part not run is no pass)' $false 'none'; return }
    Say "overlap1236 ($ofTag, $($script:ofSize)): a scroll that joins a glide: $($g.Lines -join ' | ')"
    # (Drive-in's strip is put back where it was at the press when the pick is taken in, which stops the glide there: its later
    # wheels find the strip at rest by design; Editorial's list glides on, and a wheel must find it gliding)
    $wheels = @($g.Lines | Where-Object { $_ -match '^wheel' })
    $joined = [bool](@($wheels | Select-Object -Skip 1 | Where-Object { $_ -match 'gliding' }).Count)
    Of-Check 'a scroll that joins a glide: the click came mid-glide and picked a season, and the wheel went on after it (the case this part is for; a part not run is no pass)' ($g.Mid -and $g.Picked -gt 0 -and $g.Picked -ne $g.Was -and $wheels.Count -ge 3 -and ($joined -or -not $vertical)) ("the season shown: $($g.Picked) (it was $($g.Was)); a wheel after the click found the view {0}" -f $(if ($joined) { 'gliding' } else { 'at rest' }))
    $out = if ($vertical) { (Of-WholeInList $g.Picked) -ne '' } else { -not (Of-InStrip $g.Picked) }
    Of-Check "a scroll that joins a glide: $what went on with the wheel, and the clicked Season $($g.Picked) is out of view there" ($g.At -gt 50 -and $out) ("$what at {0:N1}%" -f $g.At)
    Of-MouseAway
    Start-Sleep -Milliseconds 1200
    $s = Of-SeasonScroller; $at2 = if ($s) { Of-ScrollerAt $s } else { -1 }
    Of-Check "a scroll that joins a glide, the mouse gone: the seasons stay where the wheel took them" ($s -and [Math]::Abs($at2 - $g.At) -le 0.5) ("$what at {0:N1}% scrolled, {1:N1}% once the mouse has left" -f $g.At, $at2)
    $back = Of-SeasonEl $ofSeason
    if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
}
# Nixie 1.23.9 (item 4, 1.23.8's known issue): a season is picked, the mouse leaves the seasons (the strip settles: no pick
# waits any more), comes back and drags them, all while the season's episodes still load. When they come the strip has
# another width; 1.23.8 took it back to the picked season. The drag is the row's own drag code (the hook's kind 3).
function Of-BackLateTubes {
    Of-OpenSeries
    if (-not (Of-SeasonScroller)) {
        if ($ofWide -lt 1400) { Of-Check 'back and browse: the 14 seasons scroll at this width (the part needs them to)' $false 'no scroller holds a season' }
        else { Say "overlap1236 ($ofTag, $($script:ofSize)): the 14 seasons fit here (nothing to browse)" }
        return
    }
    $last = @(Of-Seasons | ForEach-Object { $_.N } | Sort-Object)[-1]
    $el = Of-SeasonEl $last
    if ($el) { [void](Invoke-Element $el); Start-Sleep -Milliseconds 3500 }
    Of-ScrollerTo (Of-SeasonScroller) 0
    # a season nothing in this run has shown or asked ahead (the late part above took Season 3 and its neighbors)
    $pick = @(Of-Seasons | Where-Object { $_.N -ge 5 -and $_.N -le 7 -and (Of-ShowsWhole $_ $false) } | Sort-Object N)[0]
    if (-not $pick) { Of-Check 'back and browse: a whole season from 5 to 7 shows at the strip''s start to click (a part not run is no pass)' $false 'none'; return }
    $n = $pick.N; $x = $pick.X + $pick.W / 2; $y = $pick.Y + $pick.H / 2
    try {
        Of-Late $true 9000
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 400
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 700
        $now = Of-CurrentSeason
        # the mouse leaves the seasons: the pick settles, nothing waits
        $play = Find-Ui -Id 'PlayButton' -OffscreenToo
        if (-not $play) { throw 'no Play button to move the mouse to' }
        $r = $play.Current.BoundingRectangle
        Of-Mouse 4 ($r.X + $r.Width / 2) ($r.Y + $r.Height / 2); Start-Sleep -Milliseconds 900
        $why = Of-WholeInList $n
        # and comes back, and drags them on
        $s = Of-SeasonScroller
        Of-Mouse 4 ($s.X + $s.W / 2) ($s.Y + $s.H / 2); Start-Sleep -Milliseconds 300
        Of-DragTubes $false 336
        $s = Of-SeasonScroller; $w1 = if ($s) { $s.W } else { -1 }; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
        $mark = @(Of-Seasons | Where-Object { Of-ShowsWhole $_ $false } | Sort-Object { [Math]::Abs(($_.X + $_.W / 2) - ($s.X + $s.W / 2)) })[0]
        Of-Check "back and browse: a click on Season $n, the mouse away (the strip settled on it) and back, then a drag: the strip is browsed on before the episodes come" ($now -eq $n -and $why -eq '' -and $s -and $mark -and $at1 -gt 20 -and -not (Of-InStrip $n)) ("the season shown: $now; settled: $(if ($why) { $why } else { 'whole' }); the strip at {0:N1}%, {1:N0} px wide; the clicked Season $n {2}" -f $at1, $w1, $(if (Of-InStrip $n) { 'is in view' } else { 'is out of view' }))
        Start-Sleep -Milliseconds 9500
        $s = Of-SeasonScroller; $w2 = if ($s) { $s.W } else { -1 }
        $then = if ($mark) { @(Of-Seasons | Where-Object { $_.N -eq $mark.N })[0] } else { $null }
        Of-Check 'back and browse: the answer came after the browse and gave the strip another width (the case this part is for; a part not run is no pass)' ($w1 -gt 0 -and $w2 -gt 0 -and [Math]::Abs($w2 - $w1) -gt 2) ("the strip {0:N0} px wide browsed, {1:N0} px once the episodes came" -f $w1, $w2)
        Of-Check 'back and browse: the seasons browsed with no pick waiting stay where they were browsed to when the episodes come' ($mark -and $then -and [Math]::Abs($then.X - $mark.X) -le 1.5 -and -not (Of-InStrip $n)) ("Season {0} at x {1:N0} browsed, {2:N0} once the episodes came; the clicked Season $n {3}" -f $(if ($mark) { $mark.N } else { 0 }), $(if ($mark) { $mark.X } else { -1 }), $(if ($then) { $then.X } else { -1 }), $(if (Of-InStrip $n) { 'is in view' } else { 'is out of view' }))
        Of-MouseAway
        $then = if ($mark) { @(Of-Seasons | Where-Object { $_.N -eq $mark.N })[0] } else { $null }
        Of-Check 'back and browse: and they stay there when the mouse has left' ($mark -and $then -and [Math]::Abs($then.X - $mark.X) -le 1.5) ("Season {0} at x {1:N0} browsed, {2:N0} once the mouse has left" -f $(if ($mark) { $mark.N } else { 0 }), $(if ($mark) { $mark.X } else { -1 }), $(if ($then) { $then.X } else { -1 }))
        # the way out of a kept browse: another season picked with the mouse; once the mouse has left, the strip is settled on it
        try { Of-Late $false } catch { }
        $other = @(Of-Seasons | Where-Object { $_.N -ne $n -and (Of-ShowsWhole $_ $false) } | Sort-Object N)[-1]
        if ($other) {
            $ox = $other.X + $other.W / 2; $oy = $other.Y + $other.H / 2
            Of-Mouse 4 $ox $oy; Start-Sleep -Milliseconds 400
            Of-Mouse 1 $ox $oy; Start-Sleep -Milliseconds 2500
            $now = Of-CurrentSeason
            Of-MouseAway
            $why = Of-WholeInList $other.N
            Of-Check "back and browse: another season picked after that (Season $($other.N)) is whole among the seasons once the mouse has left (the browse is over)" ($now -eq $other.N -and $why -eq '') "the season shown: $now; $why"
            Of-TubesCut 'series, another season picked after a kept browse, the mouse gone'
        }
        else { Of-Check 'back and browse: another whole season to pick after the browse (a part not run is no pass)' $false 'none' }
    }
    finally { try { Of-Late $false } catch { } }
    Start-Sleep -Milliseconds 4500
    $first = Of-SeasonEl $ofSeason
    if ($first) { [void](Invoke-Element $first); Start-Sleep -Milliseconds 2500 }
}
# Nixie 1.23.9 (the review's M1): a wheel notch against the seasons' end moves nothing and is no scroll of the user's. The
# seasons at one of their ends, unsettled (Drive-in: a number cut to another at the strip's edge; Editorial: a line half shown
# at the list's other edge), a season is clicked, the wheel is rolled toward the end the seasons are at (the hook's kind 20:
# in Drive-in the row's own wheel step), and the mouse leaves: the seasons settle on the picked one, as after any pick. The
# first cut read Drive-in's notch as a browse: the wait ended with no settle, and the number stayed cut. (In Drive-in the
# season clicked is a whole one: the strip's arrow lies over a season cut at the edge the strip goes on at.)
function Of-WheelAtEndTubes {
    Of-OpenSeries
    $vertical = $ofTheme -eq 'Editorial'
    $what = if ($vertical) { 'the list' } else { 'the strip' }
    if (-not (Of-SeasonScroller)) {
        if ($vertical) { throw 'the Seasons list of a 14-season show does not scroll' }
        if ($ofWide -lt 1400) { Of-Check 'a wheel at the seasons'' end: the 14 seasons scroll at this width (the part needs them to)' $false 'no scroller holds a season' }
        else { Say "overlap1236 ($ofTag, $($script:ofSize)): the 14 seasons fit here (no wheel to roll)" }
        return
    }
    $ran = 0
    foreach ($end in 'start', 'end') {
        $back = Of-SeasonEl $ofSeason
        if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
        Of-MouseAway
        $s = Of-SeasonScroller
        Of-ScrollerTo $s $(if ($end -eq 'start') { 0 } else { 100 })
        $s = Of-SeasonScroller; $was = Of-ShownSeason
        if ($vertical) {
            # the line the list's other edge cuts, with enough of it showing to click
            $pick = @(Of-Seasons | Where-Object { -not $_.Off -and $_.N -ne $was -and $_.H -ge 12 -and $_.H -lt (Of-FullSize $_.N $true) - 3 } |
                    Sort-Object { if ($end -eq 'start') { -$_.Y } else { $_.Y } })[0]
            $unsettled = { param($n) Of-WholeInList $n }
        }
        else {
            # a number cut to another at the strip's edge there, and the whole season nearest the end the strip is at
            $pick = if (@(Of-TubesBad $s).Count) { @(Of-Seasons | Where-Object { $_.N -ne $was -and (Of-ShowsWhole $_ $false) } | Sort-Object N)[$(if ($end -eq 'start') { 0 } else { -1 })] } else { $null }
            $unsettled = { param($n) @(Of-TubesBad (Of-SeasonScroller)) -join '; ' }
        }
        if (-not $pick) { Say "overlap1236 ($ofTag, $($script:ofSize)): a wheel at the seasons' ${end}: nothing is cut there (or no season to click)"; continue }
        $ran++
        $n = $pick.N; $x = $pick.X + $pick.W / 2; $y = $pick.Y + $pick.H / 2
        $at0 = Of-ScrollerAt $s
        $before = @(Of-HookLines).Count
        Of-Mouse 4 $x $y; Start-Sleep -Milliseconds 500
        Of-Mouse 1 $x $y; Start-Sleep -Milliseconds 2500
        $now = Of-ShownSeason
        $why = & $unsettled $n
        Of-Check "a wheel at the seasons' ${end}: a click on Season $n picks it, and nothing has settled under the mouse (a season is still cut)" ($now -eq $n -and "$why" -ne '') "the season shown: $now; cut: $(if ("$why") { $why } else { 'nothing' })"
        Of-Wheel $x $y $(if ($end -eq 'start') { -120 } else { 120 })
        Start-Sleep -Milliseconds 1500
        $lines = @(Of-HookSince $before '^wheel' 1)
        $s = Of-SeasonScroller; $at1 = if ($s) { Of-ScrollerAt $s } else { -1 }
        $why = & $unsettled $n
        Of-Check "a wheel at the seasons' ${end}: the notch toward that end moved nothing (the case this part is for; a part not run is no pass)" (@($lines | Where-Object { $_ -match '^wheel' }).Count -eq 1 -and [Math]::Abs($at1 - $at0) -le 0.5 -and "$why" -ne '') ("$what at {0:N1}% before the notch, {1:N1}% after; $($lines -join ' | ')" -f $at0, $at1)
        Of-MouseAway
        $why = Of-WholeInList $n
        $bad = if ($vertical) { '' } else { & $unsettled $n }
        Of-Check "a wheel at the seasons' ${end}, the mouse gone: the seasons settled on Season $n, picked before the notch (it is whole, and nothing is cut to another number)" ($why -eq '' -and "$bad" -eq '') "Season ${n}: $(if ($why) { $why } else { 'whole' }); cut: $(if ("$bad") { $bad } else { 'nothing' })"
    }
    Of-Check 'a wheel at the seasons'' end: the seasons are unsettled at one of their ends (a part not run is no pass)' ($ran -gt 0) "$ran of 2 ends"
    $back = Of-SeasonEl $ofSeason
    if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
}

foreach ($ofS in $ofSizes) {
    $script:ofSize = $ofS
    [void](Set-GateSize $ofS)
    Start-Sleep -Milliseconds 1200
    $ofWide = [int]($ofS -split 'x')[0]

    Of-Part 'words' {
        if ($ofMode -ne 'Dark') { Say "overlap1236: the words are measured in Dark (light words on art); this run is $ofMode"; return }
        if ($ofArt -ne 'white') { throw 'the words are measured over a white picture: run with FAKESERVER_ART=white' }
        Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 3
        # Home's hero, on the long film (its first feature; the rotation comes back to it): Classic has none
        $hero = Wait-Until { Find-Ui -Name $ofFx.film.name -Type 'Text' } -Seconds $(if ($ofTheme -eq 'Classic') { 4 } else { 50 }) -PollMs 200
        if ($hero) {
            $pause = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'Pause', '')
            if ($pause) { try { [void](Invoke-Element $pause) } catch { } }
            Start-Sleep -Milliseconds 1500
            if (Find-Ui -Name $ofFx.film.name -Type 'Text') {
                Of-Words 'home' $ofFx.film.name
                if ($ofTheme -eq 'Editorial') { Of-EditorialPastWords $ofFx.film.name }
                if ($ofTheme -eq 'DriveIn') {
                    Of-PastWords $ofFx.film.name
                    # the same again after film then Back (the screen loads again), and once under another palette
                    $shade = Of-ShadeAtWordsEnd $ofFx.film.name 'shade-home'
                    Of-HeroAfterBack 'home-back' $shade
                    if ($script:ofSize -eq @($ofSizes)[0]) {
                        $picked = Of-Palette 1
                        Of-Check 'home-palette: another palette is picked in Settings' ([bool]$picked) "$picked"
                        Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25)
                        if ($picked -and (Wait-Until { Find-Ui -Name $ofFx.film.name -Type 'Text' } -Seconds 50 -PollMs 200)) {
                            Start-Sleep -Milliseconds 2500
                            $tinted = Of-ShadeAtWordsEnd $ofFx.film.name 'shade-home-palette'
                            $moved = if ($shade -and $tinted) { [Math]::Max([Math]::Max([Math]::Abs($tinted[1] - $shade[1]), [Math]::Abs($tinted[2] - $shade[2])), [Math]::Abs($tinted[3] - $shade[3])) } else { -1 }
                            Of-Check "home-palette: the shade takes the palette's tint ('$picked')" ($moved -ge 2) ("the theme's own: $(Of-ShadeText $shade); '$picked': $(Of-ShadeText $tinted)")
                            Of-HeroAfterBack 'home-palette-back' $tinted
                            # the window narrowed and widened again under the palette: the scrim is shaped anew each time, and keeps
                            # the palette's tint (stops rebuilt in code came back in the theme's own color until the next load)
                            if (@($ofSizes).Count -gt 1) {
                                [void](Set-GateSize @($ofSizes)[1]); Start-Sleep -Milliseconds 2500
                                [void](Set-GateSize $script:ofSize); Start-Sleep -Milliseconds 2500
                                $again = Of-ShadeAtWordsEnd $ofFx.film.name 'shade-home-palette-resized'
                                $kept = $tinted -and $again -and [Math]::Abs($again[0] - $tinted[0]) -le 0.02 -and [Math]::Abs($again[1] - $tinted[1]) -le 2 -and [Math]::Abs($again[2] - $tinted[2]) -le 2 -and [Math]::Abs($again[3] - $tinted[3]) -le 2
                                Of-Check "home-palette: the shade keeps the palette's tint when the window is narrowed and widened again" ([bool]$kept) ("before: $(Of-ShadeText $tinted); after: $(Of-ShadeText $again)")
                            }
                        }
                        elseif ($picked) { Of-Check 'home-palette: Home shows the long film under the palette' $false 'no hero with it' }
                        [void](Of-Palette 0)
                        Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 2
                    }
                }
            }
            else { Of-Check 'home: the hero stays on the long film to measure' $false 'it moved on' }
        }
        elseif ($ofTheme -ne 'Classic') {
            # a hero of the theme's own picks (Cinematic's slides): its first one, whatever it is
            $slide = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'Slide 1 of ', '')
            $name = if ($slide) { "$($slide.Current.Name)" -replace '^Slide 1 of \d+:\s*', '' } else { '' }
            if ($name) {
                try { [void](Invoke-Element $slide) } catch { }
                Start-Sleep -Milliseconds 2200
                Of-Words 'home' $name
            }
            else { Of-Check 'home: the hero shows the long film, or its first slide' $false "no '$($ofFx.film.name)' and no slide on Home" }
        }
        Of-OpenFilm
        Of-Words 'film' $ofFx.film.name
    }

    Of-Part 'bar' {
        Of-OpenSeries
        Of-Bar 'series'
        Of-OpenFilm
        Of-Bar 'film'
    }

    Of-Part 'season' {
        Of-OpenSeries
        $tab = Of-SeasonShown 'series'
        $f = Of-Focus
        Of-Check 'series: the keyboard is still on Play (bringing the season into view took no focus)' ($f -and $f.automationId -eq 'PlayButton') (Of-FocusText $f)
        Shot "$ofTag-$ofS-series"
        if ($ofTheme -eq 'DriveIn') { Of-TubesCut 'series' }
        if ($ofTheme -eq 'Editorial' -and $ofS -eq '1920x1080') {
            # ED-2: the first episode of the season shown is on the first screen
            $row = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
                    Where-Object { $_.Cached.Name -match "^S$ofSeason E1\b" })[0]
            $why = if ($row) { Of-InView $row } else { 'no row' }
            Of-Check "series: the first episode of Season $ofSeason is on the first screen (the Seasons panel leaves it room)" ($why -eq '') $why
        }
        if ($tab) {
            # another width and back, on the same page
            $other = if ($ofWide -ge 1500) { '1100x900' } else { '1920x1080' }
            [void](Set-GateSize $other); Start-Sleep -Milliseconds 1500
            $why = Of-InView (Of-SeasonEl $ofSeason)
            Of-Check "series: still on screen after the window went to $other" ($why -eq '') $why
            [void](Set-GateSize $ofS); Start-Sleep -Milliseconds 1500
            $why = Of-InView (Of-SeasonEl $ofSeason)
            Of-Check "series: and after it came back to $ofS" ($why -eq '') $why
            # the keyboard along the seasons: three to the left (up, in Editorial's list); the strip follows the keyboard, and is
            # not pulled back to the current season. (Classic's seasons wrap onto rows: nothing scrolls there.)
            if ($ofTheme -ne 'Classic') {
                $tab = Of-SeasonEl $ofSeason
                [void][OffscreenUi]::SetFocus($tab); Start-Sleep -Milliseconds 500
                $key = if ($ofTheme -eq 'Editorial') { 0x26 } else { 0x25 }
                foreach ($k in 1..3) { Key $key; Start-Sleep -Milliseconds 350 }
                Start-Sleep -Milliseconds 900
                $f = Of-Focus
                $want = $ofSeason - 3
                $on = $f -and "$($f.name)" -match "^Season $want(,|$)"
                Of-Check "series: three keys along the seasons put the keyboard on Season $want" ([bool]$on) (Of-FocusText $f)
                if ($on) {
                    $why = Of-InView (Of-SeasonEl $want)
                    Of-Check "series: Season $want, where the keyboard is, is on screen (the strip is not pulled back)" ($why -eq '') $why
                }
            }
        }
        # the season's own page
        $link = Wait-Until { Find-Ui -Name "Season $ofSeason details" -Type 'Hyperlink' -OffscreenToo } -Seconds 6 -PollMs 250
        if (-not $link) {
            $t = Of-SeasonEl $ofSeason
            if ($t) { [void](Invoke-Element $t); Start-Sleep -Milliseconds 1500 }
            $link = Wait-Until { Find-Ui -Name "Season $ofSeason details" -Type 'Hyperlink' -OffscreenToo } -Seconds 8 -PollMs 250
        }
        if ($link) {
            [void](Invoke-Element $link)
            if (Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ofSeason of ", '') } -Seconds 25 -PollMs 250) {
                Start-Sleep -Milliseconds 3500
                [void](Of-SeasonShown 'season')
                if ($ofTheme -eq 'DriveIn') { Of-TubesCut 'season' }
                $f = Of-Focus
                Of-Check 'season: the keyboard is still on Play' ($f -and $f.automationId -eq 'PlayButton') (Of-FocusText $f)
                Shot "$ofTag-$ofS-season"
            }
            else { Of-Check "season: Season $ofSeason's page opens" $false 'no Mark Season button' }
        }
        else { Say "overlap1236: no 'Season $ofSeason details' link in $ofTheme (its season page is not checked)" }
    }

    # the release review's M1 (and m4): Editorial's Seasons list scrolls inside its panel, and the keyboard still walks all of it
    Of-Part 'seasonkeys' {
        if ($ofTheme -ne 'Editorial') { return }
        Of-OpenSeries
        $s = Of-SeasonScroller
        if (-not $s) { throw 'the Seasons list of a 14-season show does not scroll' }
        $all = @(Of-Seasons | Sort-Object N)
        Say ("overlap1236 ($ofTag, $ofS): the Seasons list {0:N0},{1:N0} {2:N0}x{3:N0} at {4:N1}%; lines {5}" -f $s.X, $s.Y, $s.W, $s.H, (Of-ScrollerAt $s),
            (($all | ForEach-Object { "{0}:{1:N0}+{2:N0}{3}" -f $_.N, ($_.Y - $s.Y), $_.H, $(if ($_.Off) { 'o' } else { '' }) }) -join ' '))
        # m4: as it opens, the list starts on a line's top: the first line showing is whole (the list's end is cut mid-line by design)
        # (a line the list's edge cuts has the box of the part that shows: a whole line is 62 px tall)
        $top = @($all | Where-Object { -not $_.Off } | Sort-Object Y)[0]
        Of-Check 'the Seasons list opens on a line''s top (no line is sliced under the SEASONS heading)' ($top -and $top.H -ge 61) $(if ($top) { "the first line showing, Season $($top.N), shows {0:N0} of its 62 px" -f $top.H } else { 'no line showing' })
        $why = Of-WholeInList $ofSeason
        Of-Check "the Seasons list opens with Season $ofSeason whole in it" ($why -eq '') $why
        Shot "$ofTag-$ofS-seasons-open"

        # M1: Down, End, Up, Home, Down, Up: one line a key, and the list's two ends
        [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
        Of-KeyTo 'Down' 0x28 ($ofSeason + 1)
        Of-KeyTo 'End' 0x23 14
        Of-KeyTo 'Up' 0x26 13
        Of-KeyTo 'Home' 0x24 1
        Of-KeyTo 'Down (from the first)' 0x28 2
        Of-KeyTo 'Up (back to the first)' 0x26 1
        # Page Down and Page Up: a screen of lines at a time, the keyboard with them (never a list scrolled away from its keyboard)
        $s = Of-SeasonScroller
        $page = [Math]::Max(1, [Math]::Floor(($s.H - 3) / 64))
        Of-KeyTo 'Page Down' 0x22 (1 + $page)
        Of-KeyTo 'Page Up' 0x21 1
        Of-KeyTo 'End (again)' 0x23 14
        Of-KeyTo 'Page Up (from the last)' 0x21 (14 - $page)
        Of-KeyTo 'Page Down (to the last)' 0x22 14
        Shot "$ofTag-$ofS-seasons-end"
        # the D-pad walks the lines as the arrows do
        Of-KeyTo 'D-pad Up' 0xCB 13
        Of-KeyTo 'D-pad Down' 0xCC 14
        # and none of it is a trap: Tab leaves the list for what comes after it and Shift+Tab for what comes before it, in one
        # step each (the keys as a keyboard sends them, chord-keys.ps1: a posted Tab carries no Shift, and the first cut of
        # this check pressed Tab twice)
        CK-Key 'Tab'; Start-Sleep -Milliseconds 650
        $after = Of-Focus
        Of-Check 'the seasons: Tab leaves the list' ($after -and -not (Of-OnSeason $after)) (Of-FocusText $after)
        [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
        CK-Key 'Shift+Tab'; Start-Sleep -Milliseconds 650
        $before = Of-Focus
        Of-Check 'the seasons: Shift+Tab leaves the list' ($before -and -not (Of-OnSeason $before)) (Of-FocusText $before)
        Of-Check 'the seasons: Shift+Tab goes to what is before the list, not to where Tab goes' ($before -and $after -and -not (Of-OnSeason $before) -and (Of-FocusText $before) -ne (Of-FocusText $after)) ("Shift+Tab: $(Of-FocusText $before); Tab: $(Of-FocusText $after)")
        # the control before the list is one Tab from it, and the control after it one Shift+Tab: both come back into the list
        CK-Key 'Tab'; Start-Sleep -Milliseconds 650
        $f = Of-Focus
        Of-Check 'the seasons: Tab from the control before the list comes into the list' ($f -and (Of-OnSeason $f)) (Of-FocusText $f)
        CK-Key 'Tab'; Start-Sleep -Milliseconds 650
        CK-Key 'Shift+Tab'; Start-Sleep -Milliseconds 650
        $f = Of-Focus
        Of-Check 'the seasons: Shift+Tab from the control after the list comes into the list' ($f -and (Of-OnSeason $f)) (Of-FocusText $f)
    }

    # 1.23.7: Up from the first line and Down from the last leave Editorial's season list for the page, by the D-pad and by the
    # arrow keys, at both widths (posted keys). On 1.23.6 and 1.23.5 neither left it; at 1100 px, where nothing is beside the
    # panel, no direction did. Sideways is written down and not judged (nothing is beside the panel under 1400 px).
    Of-Part 'seasonpad' {
        if ($ofTheme -ne 'Editorial') { return }
        Of-OpenSeries
        $win = Of-Win
        foreach ($pad in @(
                @{ N = "the D-pad's Up from the first line"; K = 0xCB; First = 0x24; Way = 'above' }, @{ N = "the D-pad's Down from the last line"; K = 0xCC; First = 0x23; Way = 'below' },
                @{ N = 'the Up key from the first line'; K = 0x26; First = 0x24; Way = 'above' }, @{ N = 'the Down key from the last line'; K = 0x28; First = 0x23; Way = 'below' })) {
            [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
            Key $pad.First; Start-Sleep -Milliseconds 650
            $from = Of-Focus
            Key $pad.K; Start-Sleep -Milliseconds 650
            $f = Of-Focus
            $out = $f -and -not (Of-OnSeason $f)
            # 1.23.8: beside the words (1400 px and wider) the panel is at the page's top and nothing of the page is above it: Up
            # goes on to the top bar, the one thing above (1.23.7 stayed on the first line there)
            Of-Check "the seasons: $($pad.N) leaves the list" ([bool]$out) "from $(Of-FocusText $from) to $(Of-FocusText $f)"
            if ($out -and $f.rect) {
                # against the list where it is now (the page may have moved with the keyboard): its scroller's box
                $sc = Of-SeasonScroller
                $ok = $sc -and $(if ($pad.Way -eq 'above') { ($f.rect[1] + $f.rect[3]) -le ($win.Top + $sc.Y + 2) } else { $f.rect[1] -ge ($win.Top + $sc.Y + $sc.H - 2) })
                Of-Check "the seasons: $($pad.N) goes to what is $($pad.Way) the list" ([bool]$ok) ("{0} at y {1}; the list from y {2} to {3}" -f (Of-FocusText $f), ($f.rect[1] - $win.Top), $(if ($sc) { [int]$sc.Y }), $(if ($sc) { [int]($sc.Y + $sc.H) }))
                # read until it holds (3 s): the page may still be moving with the keyboard
                $script:ofWhy = 'no element has the keyboard'
                [void](Wait-Until {
                        $el = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true))) |
                                Where-Object { try { $_.Current.ControlType -ne [System.Windows.Automation.ControlType]::Window } catch { $false } })[0]
                        if ($el) { $script:ofWhy = "$(Of-InView $el -BarToo:($pad.Way -eq 'above'))" }
                        $script:ofWhy -eq ''
                    } -Seconds 3 -PollMs 300)
                Of-Check "the seasons: where $($pad.N) put the keyboard is on screen" ($script:ofWhy -eq '') $script:ofWhy
            }
            # where the D-pad goes on from the page's top control (written down: is the top bar a D-pad away?)
            if ($out -and $pad.K -eq 0xCB) {
                $path = @(); foreach ($n in 1..3) { Key 0xCB; Start-Sleep -Milliseconds 500; $path += (Of-FocusText (Of-Focus)) }
                Say "overlap1236 ($ofTag, $ofS): three more of the D-pad's Up from there: $($path -join ' > ')"
                foreach ($n in 1..3) { Key 0xCC; Start-Sleep -Milliseconds 400 }
                # 1.23.8: no one-way door: the D-pad's Down comes back from the top bar to the page
                $f = Of-Focus
                Of-Check 'the seasons: after the D-pad''s Up left the list, its Down comes back to the page (not left on the top bar)' ($f -and $f.rect -and ($f.rect[1] - $win.Top) -ge 47) ("{0} at y {1}" -f (Of-FocusText $f), $(if ($f -and $f.rect) { [int]($f.rect[1] - $win.Top) } else { -1 }))
                continue
            }
            # and the same key the other way comes back into the list (no one-way door)
            if ($out) {
                $back = switch ($pad.K) { 0xCB { 0xCC } 0xCC { 0xCB } 0x26 { 0x28 } default { 0x26 } }
                $in = $false; $keys = 0
                foreach ($n in 1..4) { Key $back; $keys++; Start-Sleep -Milliseconds 500; if (Of-OnSeason (Of-Focus)) { $in = $true; break } }
                Say "overlap1236 ($ofTag, $ofS): $($pad.N), then the other way: $(if ($in) { "back in the list in $keys" } else { 'not back in the list in 4 keys' }) ($(Of-FocusText (Of-Focus)))"
                # Nixie 1.23.9 (1.23.8's known issue): the Up key that went on to the top bar (the panel beside the words, 1400 px
                # and wider): one Down key comes back to the line Up left from. 1.23.8 left the keyboard on the bar: its controls
                # but the tabs do nothing on the Down key.
                if ($pad.K -eq 0x26 -and $f.rect -and ($f.rect[1] - $win.Top) -lt 47) {
                    $now = Of-Focus
                    Of-Check 'the seasons: after the Up key left the list for the top bar, one Down key comes back to the line Up left from' ($in -and $keys -eq 1 -and "$($now.name)" -eq "$($from.name)") "from $(Of-FocusText $from) up to $(Of-FocusText $f); $keys Down: $(Of-FocusText $now)"
                    # and again (the way back is not used up), with the keys held: Up Up, Down
                    Key 0x26; Start-Sleep -Milliseconds 350; Key 0x26; Start-Sleep -Milliseconds 500
                    $up = Of-Focus
                    Key 0x28; Start-Sleep -Milliseconds 500
                    $now = Of-Focus
                    Of-Check 'the seasons: Up twice from the first line and Down once: the top bar, then the first line again' ($up -and -not (Of-OnSeason $up) -and "$($now.name)" -eq "$($from.name)") "up: $(Of-FocusText $up); down: $(Of-FocusText $now)"
                    # no other case changes: once the keyboard has moved along the bar, Down there does what it did (it is not
                    # sent to the season list), and Tab still comes into the page
                    # (Shift+Tab moves along the bar from any of its controls; the arrow keys do so only between its tabs)
                    Key 0x26; Start-Sleep -Milliseconds 500
                    $up = Of-Focus
                    CK-Key 'Shift+Tab'; Start-Sleep -Milliseconds 650
                    $along = Of-Focus
                    Key 0x28; Start-Sleep -Milliseconds 500
                    $now = Of-Focus
                    $moved = $along -and $up -and "$($along.name)#$($along.automationId)" -ne "$($up.name)#$($up.automationId)"
                    Of-Check 'the seasons: Up, then Shift+Tab along the top bar, then Down: the keyboard is not sent to the season list (Down there is as it was)' ($moved -and -not (Of-OnSeason $up) -and -not (Of-OnSeason $along) -and -not (Of-OnSeason $now)) "up: $(Of-FocusText $up); along to $(Of-FocusText $along); down: $(Of-FocusText $now)"
                    try { G2-CloseFlyouts } catch { }
                    [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
                }
            }
        }
        # the episodes from the list's last line, by the D-pad alone
        [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
        Key 0x23; Start-Sleep -Milliseconds 650
        $reached = $false; $path = @()
        foreach ($n in 1..8) {
            Key 0xCC; Start-Sleep -Milliseconds 550
            $f = Of-Focus; $path += (Of-FocusText $f)
            if ($f -and "$($f.name)" -match "^S\d+ E\d+\b") { $reached = $true; break }
        }
        Of-Check 'the seasons: the D-pad''s Down from the last line reaches an episode (8 presses at most)' $reached ($path -join ' > ')
        foreach ($side in @(@{ N = 'Left'; K = 0xCD }, @{ N = 'Right'; K = 0xCE })) {
            [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
            Key $side.K; Start-Sleep -Milliseconds 650
            Say "overlap1236 ($ofTag, $ofS): the D-pad's $($side.N) from the seasons goes to $(Of-FocusText (Of-Focus))"
        }
    }

    # 1.23.7 (the final review's hypothesis, true): a season picked while the keyboard is on ANOTHER season line (Narrator's
    # Select, UI Automation's Invoke: neither moves the keyboard) was not brought on screen: the list stayed with the keyboard.
    # The list goes to the picked season and the keyboard with it.
    Of-Part 'seasonpick' {
        if ($ofTheme -ne 'Editorial') { return }
        Of-OpenSeries
        if (-not (Of-SeasonScroller)) { throw 'the Seasons list of a 14-season show does not scroll' }
        [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
        Key 0x24; Start-Sleep -Milliseconds 800
        $f = Of-Focus
        Of-Check 'the pick: the keyboard is on Season 1 (Home), the last season off screen' (($f -and "$($f.name)" -match '^Season 1(,|$)') -and ((Of-WholeInList 14) -ne '')) "$(Of-FocusText $f); Season 14: $(Of-WholeInList 14)"
        $last = Of-SeasonEl 14
        if (-not $last) { throw 'no Season 14 in the list' }
        [void](Invoke-Element $last); Start-Sleep -Milliseconds 3500
        $script:ofWhy = ''
        [void](Wait-Until { $script:ofWhy = Of-WholeInList 14; $script:ofWhy -eq '' } -Seconds 8 -PollMs 500)
        $sc = Of-SeasonScroller
        Of-Check 'the pick: a season picked off screen with the keyboard on another line is brought on screen' ($script:ofWhy -eq '') ("{0}; the list at {1}" -f $script:ofWhy, $(if ($sc) { '{0:N1}%' -f (Of-ScrollerAt $sc) } else { 'no scroller' }))
        $f = Of-Focus
        Of-Check 'the pick: the keyboard went with it (on Season 14, not on a line out of view)' ($f -and "$($f.name)" -match '^Season 14(,|$)') (Of-FocusText $f)
        Shot "$ofTag-$ofS-seasons-picked"
        # the fixture as it was
        $back = Of-SeasonEl $ofSeason
        if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
    }

    # 1.23.7 (the overlap hunt's ED-3): the keyboard's ring on the first poster of an Editorial row is whole. Its outer line is
    # 2 px of near-white, 2 to 4 px outside the art, over the dark ground: it was cut at the art's top and left (the row's clip).
    Of-Part 'ring' {
        if ($ofTheme -ne 'Editorial') { return }
        Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 3
        $win = Of-Win
        # the first poster of the first shelf: the leftmost of the highest line of tall list items under the hero
        $cards = @(Of-Elements | Where-Object { $_.Type -eq 'ListItem' -and $_.H -ge 150 -and $_.W -ge 100 -and $_.W -le 180 -and $_.Y -ge 200 })
        $card = @($cards | Sort-Object { [int]($_.Y / 8) }, X)[0]
        if (-not $card) { throw 'no poster on Home' }
        [void][OffscreenUi]::SetFocus($card.E); Start-Sleep -Milliseconds 600
        Key 0x27; Start-Sleep -Milliseconds 500; Key 0x25; Start-Sleep -Milliseconds 900   # by the keyboard: Right, and Left back to it
        $f = Of-Focus
        if (-not ($f -and $f.rect -and $f.type -eq 'ListItem')) { throw "the keyboard is not on a poster: $(Of-FocusText $f)" }
        # measured from the poster as it lay before the keyboard came (the keyboard's poster may be drawn lifted, 4 % larger)
        $x = [int]$card.X; $y = [int]$card.Y; $w = [int]$card.W; $artH = [int]($w * 1.5)
        Of-Check 'the ring: the keyboard is on the first poster of its row' ("$($f.name)" -eq "$($card.Name)") ("{0}; the first: '{1}'" -f (Of-FocusText $f), $card.Name)
        Of-Drawn 'ring' {
            param($bmp, $dx, $dy)
            # each side's outer line (near-white, 2 px, over the dark ground): the brightest 2 px line among those 3 to 8 px
            # outside the art, away from the corners. A side cut at the art's edge has only the ground there.
            $sides = [ordered]@{ left = 0.0; top = 0.0; right = 0.0; bottom = 0.0 }
            foreach ($o in 3..7) {
                $sides.left = [Math]::Max($sides.left, [OfPx]::Mean($bmp, $x - $o - 1 + $dx, $y + 24 + $dy, 2, $artH - 48))
                $sides.top = [Math]::Max($sides.top, [OfPx]::Mean($bmp, $x + 24 + $dx, $y - $o - 1 + $dy, $w - 48, 2))
                $sides.right = [Math]::Max($sides.right, [OfPx]::Mean($bmp, $x + $w + $o - 1 + $dx, $y + 24 + $dy, 2, $artH - 48))
                $sides.bottom = [Math]::Max($sides.bottom, [OfPx]::Mean($bmp, $x + 24 + $dx, $y + $artH + $o - 1 + $dy, $w - 48, 2))
            }
            $said = ($sides.Keys | ForEach-Object { "{0} {1:N2}" -f $_, $sides[$_] }) -join ', '
            Of-Check 'the ring: its right and bottom sides are drawn (the measure finds the ring)' ($sides.right -ge 0.5 -and $sides.bottom -ge 0.5) $said
            Of-Check 'the ring: its left side is drawn, not cut at the art''s edge' ($sides.left -ge 0.5) $said
            Of-Check 'the ring: its top side is drawn, not cut at the art''s edge' ($sides.top -ge 0.5) $said
            [OfPx]::Crop($bmp, $x - 14 + $dx, $y - 14 + $dy, $w + 28, $artH + 28, (Join-Path $ofDir ("{0}-{1}-ring-crop.png" -f $ofTag, $script:ofSize)))
        }
    }

    # the release review's m5: the seasons come back to the current one only when it, or the width, changes. A browse along
    # them with the mouse stays where it is when an episode is marked watched (the seasons are made again then).
    Of-Part 'seasonstay' {
        if ($ofTheme -eq 'Classic') { return }
        Of-OpenSeries
        $s = Of-SeasonScroller
        if (-not $s) { Say "overlap1236 ($ofTag, $ofS): the 14 seasons fit here (nothing to browse away from)"; return }
        # a browse away from the current season: part of the way (new seasons would start at the strip's beginning, which a
        # browse to the beginning could not tell from staying), else to the beginning
        $at = -1
        foreach ($to in 35, 0) {
            Of-ScrollerTo $s $to
            if ((Of-WholeInList $ofSeason) -ne '') { $at = Of-ScrollerAt $s; break }
        }
        if ($at -lt 0) { Say "overlap1236 ($ofTag, $ofS): Season $ofSeason shows wherever the seasons are browsed to here; nothing to browse away from"; return }
        # an episode marked by its own menu (the menu key on its row; the mouse's right click opens the same menu)
        foreach ($turn in @(@{ Item = 'Mark as unwatched'; Say = 'an episode marked unwatched' }, @{ Item = 'Mark as watched'; Say = 'and marked watched again (the fixture as it was)' })) {
            $from = Get-Epoch
            Of-EpisodeMenu "^S$ofSeason E1\b" $turn.Item
            $took = Wait-Until { @(Get-Requests $from | Where-Object { $_.route -in 'played', 'native-watched' }).Count -ge 1 } -Seconds 12 -PollMs 300
            Start-Sleep -Milliseconds 3000
            $s = Of-SeasonScroller
            $now = if ($s) { Of-ScrollerAt $s } else { -1 }
            Of-Check "$($turn.Say): the server was told" ([bool]$took) ''
            Of-Check "$($turn.Say): seasons browsed with the mouse stay where they are (not pulled back to Season $ofSeason)" ([Math]::Abs($now - $at) -le 1.5) ("browsed to {0:N1}%, {1:N1}% after the mark" -f $at, $now)
            if ($turn.Item -eq 'Mark as unwatched') { Shot "$ofTag-$ofS-seasons-stay" }
        }
        # another season picked (Narrator's Select on one that is off screen): the seasons do go to the new current one
        $last = Of-SeasonEl 14
        if ($last) {
            [void](Invoke-Element $last); Start-Sleep -Milliseconds 3500
            # read until it holds (10 s): one read right as the new season's page settles has missed the season's line (2 runs in 3)
            $script:ofWhy = ''; $script:ofReads = 0
            [void](Wait-Until {
                    $script:ofReads++
                    $script:ofWhy = Of-WholeInList 14
                    $sc = Of-SeasonScroller
                    Say ("overlap1236 ($ofTag, $($script:ofSize)): the picked season, read {0}: {1}; the list at {2}; the keyboard on {3}" -f $script:ofReads, $(if ($script:ofWhy) { $script:ofWhy } else { 'whole in the list' }), $(if ($sc) { '{0:N1}%' -f (Of-ScrollerAt $sc) } else { 'no scroller' }), (Of-FocusText (Of-Focus)))
                    $script:ofWhy -eq ''
                } -Seconds 10 -PollMs 500)
            $why = if ($script:ofWhy) { "$($script:ofWhy) after $($script:ofReads) reads" } else { '' }
            Of-Check 'a season picked while it is off screen is brought on screen (the current season changed)' ($why -eq '') $why
        }
    }

    # Nixie 1.23.7 (Drive-in): the first and the last season picked, at window widths from 1100 to 2560. The strip is at its end
    # then and cannot move on, so 1.23.6 left a season of two tubes cut to another number at the other edge (Season 14 picked at
    # 1100: Season 10 showed 34 of its 82 px). Once, at the run's first size (the part sets its own widths).
    Of-Part 'seasonends' {
        if ($ofTheme -ne 'DriveIn' -or $script:ofSize -ne @($ofSizes)[0]) { return }
        Of-OpenSeries
        $widths = @($(if ($env:OF_END_WIDTHS) { $env:OF_END_WIDTHS } else { '1100,1180,1280,1366,1440,1536,1600,1760,1920,2200,2560' }) -split '[,+]' | ForEach-Object { [int]$_.Trim() })
        $scrolled = 0
        foreach ($n in 14, 1) {
            [void](Set-GateSize '1100x900'); Start-Sleep -Milliseconds 1200
            $tube = Of-SeasonEl $n
            if (-not $tube) { throw "no Season $n among the seasons" }
            [void](Invoke-Element $tube); Start-Sleep -Milliseconds 3500
            foreach ($w in $widths) {
                $got = Set-GateSize "${w}x900"; Start-Sleep -Milliseconds 1500
                if ([Math]::Abs([int]$got.W - $w) -gt 40) { Say "overlap1236 ($ofTag): the window would not go to $w px wide (it is $($got.W)): Season $n picked is not checked there"; continue }
                if (-not (Of-SeasonScroller)) { Say "overlap1236 ($ofTag): at $w px the 14 seasons fit (Season $n picked): no edge cuts one"; continue }
                $scrolled++
                $why = Of-WholeInList $n
                Of-Check "series at $w px, Season $n picked: it is whole among the seasons" ($why -eq '') $why
                Of-TubesCut "series at $w px, Season $n picked"
            }
        }
        Of-Check 'the first and the last season were checked at widths where the seasons scroll' ($scrolled -ge 2) "$scrolled widths"
        [void](Set-GateSize $ofS); Start-Sleep -Milliseconds 1200
    }

    # Nixie 1.23.7 (Drive-in): a refresh that adds a season while the current one stays. The show's page is left for the season's
    # own, the server gains a season before the others (Specials; clients hear LibraryChanged), and Back shows the kept page and
    # asks its seasons again: the current season is the same one, a tube further along. 1.23.6 left the strip where it was.
    Of-Part 'seasonadded' {
        if ($ofTheme -ne 'DriveIn') { return }
        Of-OpenSeries
        if (-not (Of-SeasonScroller)) { Say "overlap1236 ($ofTag, $ofS): the 14 seasons fit here (a season more moves nothing out of view)"; return }
        $why = Of-WholeInList $ofSeason
        Of-Check "before the refresh: Season $ofSeason is whole among the seasons" ($why -eq '') $why
        $link = Wait-Until { Find-Ui -Name "Season $ofSeason details" -Type 'Hyperlink' -OffscreenToo } -Seconds 8 -PollMs 250
        if (-not $link) { throw "no 'Season $ofSeason details' link" }
        [void](Invoke-Element $link)
        if (-not (Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ofSeason of ", '') } -Seconds 25 -PollMs 250)) { throw "Season $ofSeason's page did not open" }
        Start-Sleep -Milliseconds 2500
        $ofSpecials = { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | Where-Object { $_.Cached.Name -match '^Specials(,|$)' })[0] }
        try {
            $told = Invoke-Server '/__harness/seasons' 'POST' @{ series = $ofFx.series.id; add = @(0) }
            Of-Check 'the server gained a season, and the app was told' (@($told.added).Count -eq 1 -and [int]$told.told -ge 1) "added $(@($told.added).Count), told $($told.told)"
            Start-Sleep -Milliseconds 1500
            G3-Back
            if (-not (Wait-Until { Of-OnSeries } -Seconds 20 -PollMs 250)) { throw 'Back did not show the show''s page' }
            $extra = Wait-Until { & $ofSpecials } -Seconds 20 -PollMs 300
            Of-Check 'back on the show: the added season is among the seasons (the page asked them again)' ([bool]$extra) ''
            Start-Sleep -Milliseconds 2500
            $why = Of-WholeInList $ofSeason
            Of-Check "a season added before the others: Season $ofSeason, still the current one, is whole among the seasons" ($why -eq '') $why
            Of-TubesCut 'series, a season added'
            Say "overlap1236 ($ofTag, $ofS): after the refresh the keyboard is on $(Of-FocusText (Of-Focus))"
            Shot "$ofTag-$ofS-season-added"
            # and taken away again (the fixture as it was): the same way, the strip follows once more
            $link = Wait-Until { Find-Ui -Name "Season $ofSeason details" -Type 'Hyperlink' -OffscreenToo } -Seconds 8 -PollMs 250
            if ($link) {
                [void](Invoke-Element $link)
                if (-not (Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ofSeason of ", '') } -Seconds 25 -PollMs 250)) { throw "Season $ofSeason's page did not open again" }
                Start-Sleep -Milliseconds 2500
                [void](Invoke-Server '/__harness/seasons' 'POST' @{ series = $ofFx.series.id; remove = @(0) })
                Start-Sleep -Milliseconds 1500
                G3-Back
                if (-not (Wait-Until { Of-OnSeries } -Seconds 20 -PollMs 250)) { throw 'Back did not show the show''s page again' }
                $gone = Wait-Until { -not (& $ofSpecials) } -Seconds 20 -PollMs 300
                Of-Check 'the season taken away again: it is gone from the seasons' ([bool]$gone) ''
                Start-Sleep -Milliseconds 2500
                $why = Of-WholeInList $ofSeason
                Of-Check "the season taken away again: Season $ofSeason is whole among the seasons" ($why -eq '') $why
                Of-TubesCut 'series, the season taken away'
            }
            # The page shown all along (no Back, no new page): the server gains the season again, and the show is marked from its own
            # button, which asks the seasons again. The current season is the same one, so 1.23.6 left the strip where it was and
            # the current season a tube further along, cut by the strip's edge. Only at the run's last size: the mark changes
            # what is watched on the whole show, and nothing after this part reads it.
            if ($script:ofSize -eq @($ofSizes)[-1]) {
                $why = Of-WholeInList $ofSeason
                Of-Check "before the mark: Season $ofSeason is whole among the seasons" ($why -eq '') $why
                [void](Invoke-Server '/__harness/seasons' 'POST' @{ series = $ofFx.series.id; add = @(0) })
                $mark = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $($ofFx.series.name) as ", '')
                if (-not $mark) { throw 'no Mark button on the show''s page' }
                [void](Invoke-Element $mark)
                $extra = Wait-Until { & $ofSpecials } -Seconds 20 -PollMs 300
                Of-Check 'the show marked on its page: the added season is among the seasons (the page asked them again)' ([bool]$extra) ''
                Start-Sleep -Milliseconds 3000
                $why = Of-WholeInList $ofSeason
                Of-Check "a season added while the page is shown: Season $ofSeason, still the current one, is whole among the seasons" ($why -eq '') $why
                Of-TubesCut 'series, a season added while the page is shown'
                Say "overlap1236 ($ofTag, $ofS): after the mark the keyboard is on $(Of-FocusText (Of-Focus))"
                Shot "$ofTag-$ofS-season-added-shown"
            }
        }
        finally { try { [void](Invoke-Server '/__harness/seasons' 'POST' @{ series = $ofFx.series.id; remove = @(0) }) } catch { } }
    }

    # Nixie 1.23.8 (the 1.23.7 review's item 4): Enter on a season line and the keyboard walked on at once. The list went to the
    # picked season a moment later and took the keyboard back with it (it does that for a season picked from another line: a
    # screen reader's Select). A season picked on the keyboard's own line leaves a walk that follows alone.
    Of-Part 'seasonwalk' {
        if ($ofTheme -ne 'Editorial') { return }
        Of-OpenSeries
        if (-not (Of-SeasonScroller)) { throw 'the Seasons list of a 14-season show does not scroll' }
        foreach ($gap in 0, 40) {
            [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
            Key 0x24; Start-Sleep -Milliseconds 900
            $f = Of-Focus
            if (-not ($f -and "$($f.name)" -match '^Season 1(,|$)')) { throw "Home did not put the keyboard on Season 1: $(Of-FocusText $f)" }
            # Enter, and three Downs behind it with nothing between them (then 40 ms apart)
            Key 0x0D
            foreach ($k in 1..3) { if ($gap) { Start-Sleep -Milliseconds $gap }; Key 0x28 }
            Start-Sleep -Milliseconds 3500
            $f = Of-Focus
            Of-Check "the walk (keys $gap ms apart): Enter on Season 1 and three Downs leave the keyboard on Season 4 (not pulled back)" ($f -and "$($f.name)" -match '^Season 4(,|$)') (Of-FocusText $f)
            $now = Of-CurrentSeason
            Of-Check "the walk (keys $gap ms apart): Season 1 is the season shown" ($now -eq 1) "the season shown: $now"
            $why = Of-WholeInList 4
            Of-Check "the walk (keys $gap ms apart): Season 4, where the keyboard is, is whole in the list" ($why -eq '') $why
            $back = Of-SeasonEl $ofSeason
            if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
        }
    }

    # Nixie 1.23.8 (Drive-in): a season in the middle of a long show, at window widths from 1000 to 2000. Where both of the strip's
    # edges are among seasons of two tubes (88 px apart), three widths in ten have no place that leaves both edges clean, and
    # 1.23.7 left a number cut there; the strip now shows a little less of itself at its far end. The fixture's 14 seasons have
    # no such width (to the left of its two-tube seasons are one-tube ones, which no cut turns into another number), so the show
    # also gets seasons 15 to 24 on the server (LibraryChanged, as a scan) and Season 20 is picked. Once, at the run's first size.
    Of-Part 'seasonmiddle' {
        if ($ofTheme -ne 'DriveIn' -or $script:ofSize -ne @($ofSizes)[0]) { return }
        Of-OpenSeries
        $widths = @($(if ($env:OF_MID_WIDTHS) { $env:OF_MID_WIDTHS } else { '1000,1040,1080,1120,1160,1200,1240,1280,1320,1360,1400,1440,1480,1520,1560,1600,1640,1680,1720,1760,1800,1840,1880,1920,1960,2000' }) -split '[,+]' | ForEach-Object { [int]$_.Trim() })
        # Season $n current at every width: how many widths the seasons scroll at, and those with a season cut
        $sweep = {
            param([int]$n, [string]$show)
            $scrolled = 0; $cut = @()
            foreach ($w in $widths) {
                $got = Set-GateSize "${w}x900"; Start-Sleep -Milliseconds 1200
                if ([Math]::Abs([int]$got.W - $w) -gt 12) { Say "overlap1236 ($ofTag): the window would not go to $w px wide (it is $($got.W)): $show, Season $n current is not checked there"; continue }
                $s = Of-SeasonScroller
                if (-not $s) { Say "overlap1236 ($ofTag): at $w px the seasons fit ($show, Season $n current): no edge cuts one"; continue }
                $scrolled++
                $why = Of-WholeInList $n
                $bad = @(Of-TubesBad $s "series at $w px, $show, Season $n current")
                if ($why) { $cut += "$w px: Season $n $why" } elseif ($bad.Count) { $cut += "$w px: $($bad -join '; ')" }
            }
            [pscustomobject]@{ Scrolled = $scrolled; Cut = $cut }
        }
        [void](Set-GateSize '1100x900'); Start-Sleep -Milliseconds 1200
        $r = & $sweep $ofSeason '14 seasons'
        Of-Check "14 seasons, Season $ofSeason current, at every width where the seasons scroll: it is whole among them and no number is cut to another at the strip's edges" ($r.Cut.Count -eq 0) ("$($r.Cut.Count) of $($r.Scrolled) widths: $($r.Cut -join ' | ')")
        Of-Check '14 seasons: checked at widths where the seasons scroll' ($r.Scrolled -ge 4) "$($r.Scrolled) widths"
        # the longer show: from the season's own page (the server gains the seasons there), Back to the show, which asks its seasons again
        [void](Set-GateSize '1100x900'); Start-Sleep -Milliseconds 1200
        $link = Wait-Until { Find-Ui -Name "Season $ofSeason details" -Type 'Hyperlink' -OffscreenToo } -Seconds 8 -PollMs 250
        if (-not $link) { throw "no 'Season $ofSeason details' link" }
        [void](Invoke-Element $link)
        if (-not (Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ofSeason of ", '') } -Seconds 25 -PollMs 250)) { throw "Season $ofSeason's page did not open" }
        Start-Sleep -Milliseconds 2500
        try {
            $told = Invoke-Server '/__harness/seasons' 'POST' @{ series = $ofFx.series.id; add = @(15..24) }
            Start-Sleep -Milliseconds 1500
            G3-Back
            if (-not (Wait-Until { Of-OnSeries } -Seconds 20 -PollMs 250)) { throw 'Back did not show the show''s page' }
            $far = Wait-Until { Of-SeasonEl 24 } -Seconds 20 -PollMs 300
            Of-Check 'the show has 24 seasons now (10 added on the server; the page asked its seasons again)' (@($told.added).Count -eq 10 -and [bool]$far) "added $(@($told.added).Count)"
            if ($far) {
                Start-Sleep -Milliseconds 2000
                [void](Invoke-Element (Of-SeasonEl 20)); Start-Sleep -Milliseconds 3500
                $now = Of-CurrentSeason
                Of-Check '24 seasons: Season 20 is picked' ($now -eq 20) "the season shown: $now"
                $r = & $sweep 20 '24 seasons'
                Of-Check '24 seasons, Season 20 current, at every width: it is whole among the seasons and no number is cut to another at the strip''s edges' ($r.Cut.Count -eq 0) ("$($r.Cut.Count) of $($r.Scrolled) widths: $($r.Cut -join ' | ')")
                Of-Check '24 seasons: checked at widths where the seasons scroll' ($r.Scrolled -ge 8) "$($r.Scrolled) widths"
                Shot "$ofTag-$ofS-season-middle"
                # the review's m2: what an earlier pass took off the strip's far end is not left behind. At 1040 px the strip rests
                # on Season 20 by showing less of itself at its far end; then the keyboard goes to another tube and the window to
                # 1140 px: the strip is left alone there (the keyboard's season is the one being read), and all of it shows.
                $short = { $s = Of-SeasonScroller; if (-not $s) { return -1 }
                    $ends = @(Of-Seasons | Where-Object { -not $_.Off -and $_.W -gt 0 -and $_.X -ge ($s.X - 1) -and $_.X -lt ($s.X + $s.W) } | ForEach-Object { $_.X + $_.W } | Sort-Object)
                    if ($ends.Count) { [Math]::Round(($s.X + $s.W) - $ends[-1], 0) } else { -1 } }
                [void](Set-GateSize '1040x900'); Start-Sleep -Milliseconds 1500
                $t0 = & $short
                Of-Check '24 seasons at 1040 px, Season 20 current: the strip shows less of itself at its far end (the case the next check needs)' ($t0 -gt 8) "its last season ends $t0 px before the strip's end"
                $other = Of-SeasonEl 19
                if ($other) { try { $other.SetFocus() } catch { }; Start-Sleep -Milliseconds 700 }
                $f = Of-Focus
                Of-Check '24 seasons: the keyboard goes to Season 19''s tube' ($f -and "$($f.name)" -match '^Season 19(,|$)') (Of-FocusText $f)
                [void](Set-GateSize '1140x900'); Start-Sleep -Milliseconds 1500
                $t1 = & $short
                Of-Check '24 seasons at 1140 px with the keyboard on another season: all of the strip shows (nothing of the earlier trim is left)' ($t1 -ge 0 -and $t1 -le 7) "its last season ends $t1 px before the strip's end"
                Key 0x09; Start-Sleep -Milliseconds 400
                [void](Set-GateSize '1100x900'); Start-Sleep -Milliseconds 1200
                $back = Of-SeasonEl $ofSeason
                if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
            }
        }
        finally { try { [void](Invoke-Server '/__harness/seasons' 'POST' @{ series = $ofFx.series.id; remove = @(15..24) }) } catch { } }
        [void](Set-GateSize $ofS); Start-Sleep -Milliseconds 1200
    }

    # Nixie 1.23.8 (the 1.23.7 review's item 6): a season picked with the keyboard has the keyboard on its own tube, and the strip
    # still settles around it, at later window widths too (1.23.7's rule, until now held only by a line of the source's text).
    Of-Part 'seasonkeypick' {
        if ($ofTheme -ne 'DriveIn' -or $script:ofSize -ne @($ofSizes)[0]) { return }
        [void](Set-GateSize '1100x900'); Start-Sleep -Milliseconds 1200
        Of-OpenSeries
        if (-not (Of-SeasonScroller)) { throw 'the 14 seasons fit at 1100 px' }
        [void][OffscreenUi]::SetFocus((Of-SeasonEl $ofSeason)); Start-Sleep -Milliseconds 500
        foreach ($k in 1..2) { Key 0x27; Start-Sleep -Milliseconds 400 }
        $n = $ofSeason + 2
        $f = Of-Focus
        Of-Check "the keyboard pick: two Rights from Season $ofSeason put the keyboard on Season $n" ($f -and "$($f.name)" -match "^Season $n(,|$)") (Of-FocusText $f)
        Key 0x0D; Start-Sleep -Milliseconds 3500
        $now = Of-CurrentSeason
        Of-Check "the keyboard pick: Enter picks Season $n" ($now -eq $n) "the season shown: $now"
        foreach ($w in 1100, 1180, 1280, 1366, 1440) {
            $got = Set-GateSize "${w}x900"; Start-Sleep -Milliseconds 1500
            if ([Math]::Abs([int]$got.W - $w) -gt 40 -or -not (Of-SeasonScroller)) { Say "overlap1236 ($ofTag): the keyboard pick at $w px: not checked (the window is $($got.W) px wide, or the seasons fit)"; continue }
            $f = Of-Focus
            Of-Check "the keyboard pick at $w px: the keyboard is on Season $n's own tube" ($f -and "$($f.name)" -match "^Season $n, current season") (Of-FocusText $f)
            $why = Of-WholeInList $n
            Of-Check "the keyboard pick at $w px: Season $n is whole among the seasons" ($why -eq '') $why
            Of-TubesCut "the keyboard pick at $w px"
        }
        $back = Of-SeasonEl $ofSeason
        if ($back) { [void](Invoke-Element $back); Start-Sleep -Milliseconds 2500 }
        [void](Set-GateSize $ofS); Start-Sleep -Milliseconds 1200
    }

    # Nixie 1.23.9 (item 3): Drive-in's strip left where it was browsed is tidied for its new width (the pointer hook; before
    # the other mouse parts, which click the last seasons: this one needs the last season's episodes not asked for yet)
    Of-Part 'seasonkept' {
        if ($env:OF_POINTER -ne '1' -or $ofTheme -ne 'DriveIn' -or $ofWide -ge 1400) { return }
        Of-KeptRoomTubes
    }

    # Nixie 1.23.8: a season picked with the mouse (Drive-in's tubes, Editorial's lines). The dev build's pointer hook does the
    # click, so this part runs only where it is asked for (OF_POINTER=1: the gate's overlap1238 entry, on a dev build).
    Of-Part 'seasonmouse' {
        if ($env:OF_POINTER -ne '1') { return }
        if ($ofTheme -eq 'DriveIn') { Of-MouseTubes }
        elseif ($ofTheme -eq 'Editorial') { Of-MouseLines }
    }

    # Nixie 1.23.8 (the review's M1): seasons browsed after a mouse pick stay where they were browsed to (the pointer hook again)
    Of-Part 'seasonbrowse' {
        if ($env:OF_POINTER -ne '1') { return }
        if ($ofTheme -eq 'DriveIn') { Of-BrowseTubes; Of-BrowseLateTubes }
        elseif ($ofTheme -eq 'Editorial') { Of-BrowseLines; Of-BrowseLateLines }
    }

    # Nixie 1.23.9: a season picked while the seasons still glide, the wheel going on after the click (the hook's wheel), and in
    # Drive-in a browse made with no pick waiting while the picked season's episodes still load
    Of-Part 'seasonglide' {
        if ($env:OF_POINTER -ne '1') { return }
        # (the late part first: the season it clicks must be one whose episodes nothing has asked for yet)
        if ($ofTheme -eq 'DriveIn') { Of-BackLateTubes; Of-GlideSeasons; Of-WheelAtEndTubes }
        elseif ($ofTheme -eq 'Editorial') { Of-GlideSeasons; Of-WheelAtEndTubes }
    }

    Of-Part 'letters' {
        if ($ofWide -gt 1200) { return }
        Open-Nav 'Home'; Start-Sleep -Milliseconds 700
        Open-Library $fixture.movie.library
        if (-not (Wait-Until { Find-MediaCard $ofFx.film.name } -Seconds 25 -PollMs 300)) { throw 'the Movies library did not load' }
        Start-Sleep -Milliseconds 2500
        $win = Of-Win
        $tree = [OfPx]::Raw($script:hwnd) | ConvertFrom-Json
        # a letter is a text of one character (# or A to Z) inside the A to Z row: a row of at least 20 of them on one line
        $texts = @($tree | Where-Object { $_.t -eq 'Text' -and $_.n -cmatch '^[#A-Z]$' })
        $line = @($texts | Where-Object { $_.r } | Group-Object { [int]($_.r[1] / 4) } | Sort-Object Count -Descending)[0]
        $y = if ($line) { [double]$line.Group[0].r[1] } else { -1 }
        $on = @($texts | Where-Object { $_.r -and -not $_.o -and [Math]::Abs($_.r[1] - $y) -le 6 -and $_.r[0] -ge $win.Left -and ($_.r[0] + $_.r[2]) -le ($win.Left + $win.Width) } | ForEach-Object { $_.n } | Sort-Object -Unique)
        $all = @('#') + @(65..90 | ForEach-Object { [string][char]$_ })
        $missing = @($all | Where-Object { $on -cnotcontains $_ })
        Of-Check 'the library: # and A to Z are all on screen' ($missing.Count -eq 0) $(if ($missing.Count) { "not on screen: $($missing -join ' ')" } else { "$($on.Count) letters" })
        Shot "$ofTag-$ofS-library"
    }

    Of-Part 'seeall' {
        if ($ofTheme -eq 'Editorial') { Say 'overlap1236: Editorial''s first See all opens a collection, not the grid (not checked here)'; return }
        foreach ($how in 'Invoke', 'Enter') {
            Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 2
            $link = Find-Ui -Id 'SeeAllButton' -OffscreenToo
            if (-not $link) { throw 'no See all on Home' }
            if ($how -eq 'Enter') { [void][OffscreenUi]::SetFocus($link); Start-Sleep -Milliseconds 500; Key 0x0D }
            else { [void](Invoke-Element $link) }
            if (-not (Wait-Until { -not (Find-Ui -Id 'SeeAllButton' -OffscreenToo) } -Seconds 20 -PollMs 250)) { throw "See all did not open ($how)" }
            Start-Sleep -Milliseconds 2500
            $f = Of-Focus
            Of-Check "See all (opened by $how): the keyboard is on a card, not on the top bar's Back" ($f -and $f.type -eq 'ListItem') (Of-FocusText $f)
            if ($how -eq 'Invoke') { Shot "$ofTag-$ofS-seeall" }
            G3-Back
            Of-Check "See all (opened by $how): Back goes Home" (G3-Wait { (G3-OnHome) -and (Find-Ui -Id 'SeeAllButton' -OffscreenToo) } 15) ''
        }
    }
}

$ofRows | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $ofDir 'measures.json') -Encoding utf8
$ofLow = @($ofRows | Where-Object { $null -ne $_.ratio -and $_.ratio -lt $_.min })
Say ("overlap1236 ($ofTag): {0} measures, {1} under their floor; the lowest: {2}" -f $ofRows.Count, $ofLow.Count,
    (($ofRows | Where-Object { $null -ne $_.ratio } | Sort-Object ratio | Select-Object -First 4 | ForEach-Object { "$($_.size) $($_.page) $($_.label) $($_.ratio)" }) -join '; '))
