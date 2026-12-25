# The 1.23.6 overlap hunt: what is drawn over what, on every page, in the theme the run is in. For each page (and scroll place) it
# saves the window as drawn (PrintWindow), the whole UI Automation raw tree with every rectangle (the pictures a theme hides from
# Narrator included) and the element that has the keyboard; tools\ui-harness\overlap_analyze.py reads them and flags text over a
# framed picture, text that straddles a picture's edge, cut text, overlapping siblings, low contrast over a backdrop and an arrival
# on a button that changes something. Fake server only:
#   $env:NIXIE_LAYOUT='DriveIn'; $env:FAKESERVER_ART='detail'; $env:FAKESERVER_OVERLAP='1'; $env:FAKESERVER_COLLECTIONS='1'
#   $env:FAKESERVER_REAL_SHAPE='1'; $env:FAKESERVER_LONG_EPISODE='1'; [$env:OV_SIZES='1920x1080,1100x900'] [$env:OV_PARTS='home,film']
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-overlap.ps1
# Output: <Out>\overlap\<nn>-<size>-<page>.png and .json. Dot-sourced by drive.ps1: every name here starts with ov / Ov-. ASCII only.
$script:g4DefaultId = 'overlap'
. (Join-Path $PSScriptRoot '..\..\gate\checks\g2-common.ps1')
. (Join-Path $PSScriptRoot '..\..\gate\checks\g3-common.ps1')
. (Join-Path $PSScriptRoot '..\..\gate\checks\g4-common.ps1')

$ovDir = Join-Path $Out 'overlap'
New-Item -ItemType Directory -Force $ovDir | Out-Null
$ovTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$ovSizes = @($(if ($env:OV_SIZES) { $env:OV_SIZES } else { '1920x1080,1100x900' }) -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$ovFx = $fixture.overlap
if (-not $ovFx) { throw 'overlap: run with FAKESERVER_OVERLAP=1' }
$script:ovN = 0
$script:ovSize = ''

if (-not ('OvTree' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing, UIAutomationClient, UIAutomationTypes, WindowsBase, System.Core @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
public static class OvTree {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  static string Q(string s) {
    var b = new StringBuilder("\"");
    foreach (var ch in s ?? "") { if (ch == '"' || ch == '\\') b.Append('\\').Append(ch); else if (ch < 32 || ch > 126) b.AppendFormat("\\u{0:x4}", (int)ch); else b.Append(ch); }
    return b.Append('"').ToString();
  }
  // the window as drawn into a PNG; its top left corner on the screen
  public static int[] Grab(IntPtr h, string file) {
    RECT r; GetWindowRect(h, out r); int w = r.R - r.L, k = r.B - r.T;
    using (var bmp = new Bitmap(w, k, PixelFormat.Format24bppRgb)) {
      using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); try { PrintWindow(h, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
      bmp.Save(file, ImageFormat.Png);
    }
    return new[] { r.L, r.T, w, k };
  }
  // the raw tree (elements a theme keeps from Narrator too), one JSON object an element: i, p (its parent's i), t(ype), n(ame), id, c(lass),
  // r(ect in window pixels), f(ocused), k(eyboard focusable), e(nabled), o(ffscreen), raw (not in the control view)
  public static string Walk(IntPtr h, int left, int top) {
    Exception last = null;
    for (int attempt = 0; attempt < 4; attempt++) {
      try {
        var c = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.RawViewCondition, AutomationElementMode = AutomationElementMode.None };
        foreach (var p in new AutomationProperty[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.AutomationIdProperty, AutomationElement.ClassNameProperty,
            AutomationElement.IsKeyboardFocusableProperty, AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsEnabledProperty, AutomationElement.IsOffscreenProperty,
            AutomationElement.BoundingRectangleProperty, AutomationElement.IsControlElementProperty }) c.Add(p);
        AutomationElement root; using (c.Activate()) root = AutomationElement.FromHandle(h);
        var rows = new List<string>(); Add(root, -1, left, top, rows);
        return "[" + string.Join(",\n", rows) + "]";
      } catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(200 + 200 * attempt); }
    }
    throw new InvalidOperationException("the raw tree could not be read: " + last.Message, last);
  }
  static void Add(AutomationElement e, int parent, int left, int top, List<string> rows) {
    var c = e.Cached; var r = c.BoundingRectangle; int me = rows.Count;
    rows.Add(string.Format("{{\"i\":{0},\"p\":{1},\"t\":{2},\"n\":{3},\"id\":{4},\"c\":{5},\"r\":{6},\"f\":{7},\"k\":{8},\"e\":{9},\"o\":{10},\"raw\":{11}}}", me, parent,
      Q(c.ControlType == null ? "" : c.ControlType.ProgrammaticName.Replace("ControlType.", "")), Q(c.Name), Q(c.AutomationId), Q(c.ClassName),
      r.IsEmpty || double.IsInfinity(r.X) ? "null" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "[{0:0.#},{1:0.#},{2:0.#},{3:0.#}]", r.X - left, r.Y - top, r.Width, r.Height),
      c.HasKeyboardFocus ? 1 : 0, c.IsKeyboardFocusable ? 1 : 0, c.IsEnabled ? 1 : 0, c.IsOffscreen ? 1 : 0, c.IsControlElement ? 0 : 1));
    foreach (AutomationElement k in e.CachedChildren) Add(k, me, left, top, rows);
  }
}
"@
}

# one state: the main window, and each open menu or flyout with a window of its own
function Ov-Cap([string]$Page, [switch]$Popups) {
    [void](Resolve-WindowsMinimize "overlap $Page")
    $focus = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
    $targets = @([pscustomobject]@{ H = $script:hwnd; Tag = '' })
    if ($Popups) { $k = 0; foreach ($w in @(Get-OtherWindows)) { $k++; $targets += [pscustomobject]@{ H = [IntPtr]$w.Current.NativeWindowHandle; Tag = "-popup$k" } } }
    foreach ($t in $targets) {
        $script:ovN++
        $base = Join-Path $ovDir ("{0:000}-{1}-{2}{3}" -f $script:ovN, $script:ovSize, (Safe-Name $Page), $t.Tag)
        try {
            $at = [OvTree]::Grab($t.H, "$base.png")
            $tree = [OvTree]::Walk($t.H, $at[0], $at[1])
            $head = '{"theme":' + (ConvertTo-Json $ovTheme) + ',"mode":' + (ConvertTo-Json "$env:NIXIE_THEME") + ',"size":' + (ConvertTo-Json $script:ovSize) + ',"page":' + (ConvertTo-Json "$Page$($t.Tag)") +
                ',"window":[' + ($at -join ',') + '],"focus":' + $(if ($focus) { $focus } else { 'null' }) + ',"tree":'
            [IO.File]::WriteAllText("$base.json", $head + $tree + '}', [Text.UTF8Encoding]::new($false))
            $f = if ($focus) { $focus | ConvertFrom-Json } else { $null }
            Say ("overlap: {0} ({1}); the keyboard on {2}" -f (Split-Path $base -Leaf), ($at -join ','), $(if ($f) { "$($f.type) '$($f.name)' #$($f.automationId)" } else { 'nothing' }))
        } catch { Check "overlap: captured $Page$($t.Tag) at $($script:ovSize)" $false $_.Exception.Message }
    }
}
# a page from its top down, a screenful at a time (at most $Max)
function Ov-Scroll([string]$Page, [int]$Max = 5) {
    Ov-Cap $Page
    $last = 0.0
    for ($k = 1; $k -lt $Max; $k++) {
        $pct = [Math]::Min(100, 100.0 * $k / ($Max - 1))
        $now = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $pct)
        if ($now -lt 0 -or $now -le $last + 0.5) { break }
        $last = $now
        Start-Sleep -Milliseconds 1600
        Ov-Cap "$Page-s$k"
    }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0); Start-Sleep -Milliseconds 500
}
function Ov-Part([string]$Name, [scriptblock]$Body) {
    if ($env:OV_PARTS -and @($env:OV_PARTS -split ',' | ForEach-Object { $_.Trim() }) -notcontains $Name) { return }
    try { & $Body; Check "overlap: part $Name at $($script:ovSize) ran to its end" $true }
    catch {
        Check "overlap: part $Name at $($script:ovSize) ran to its end" $false "$($_.Exception.Message) @ $($_.InvocationInfo.ScriptLineNumber)"
        try { Ov-Cap "failed-$Name" -Popups } catch { }
    }
    try { G2-CloseFlyouts } catch { }
}
# what has the keyboard once the page has settled: recorded with the page's first capture ("arrive-..."). The page is waited for first.
function Ov-Arrive([string]$Page, [scriptblock]$Shown, [int]$Max = 1) {
    $in = Wait-Until { & $Shown } -Seconds 25 -PollMs 250
    if (-not $in) { throw "$Page did not open" }
    Start-Sleep -Milliseconds 3200
    Ov-Scroll "arrive-$Page" $Max
}
function Ov-OnFilm([string]$Name) { [bool](Wait-ItemPage $Name 0.3) -and [bool][OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $Name as ", '') }
function Ov-Film($Item) {
    Open-Nav 'Home'; Start-Sleep -Milliseconds 700
    Open-Library $fixture.movie.library
    Start-Sleep -Milliseconds 1500
    Open-Card $Item.name
}
function Ov-Series {
    Open-Nav 'Home'; Start-Sleep -Milliseconds 700
    Open-Library $fixture.series.library
    Start-Sleep -Milliseconds 1500
    Open-Card $ovFx.series.name
}
$ovSeason = $ovFx.episode.season
function Ov-SeasonLink { Find-Ui -Name "Season $ovSeason details" -Type 'Hyperlink' -OffscreenToo }
function Ov-OpenSeason {
    $tab = Wait-Until { G3-SeasonTab $ovSeason } -Seconds 10 -PollMs 250
    if (-not (Ov-SeasonLink) -and $tab) { [void](Invoke-Element $tab); Start-Sleep -Milliseconds 1500 }
    $link = Wait-Until { Ov-SeasonLink } -Seconds 10 -PollMs 250
    if (-not $link) { throw "no 'Season $ovSeason details'" }
    [void](Invoke-Element $link)
}

foreach ($ovS in $ovSizes) {
    $script:ovSize = $ovS
    [void](Set-GateSize $ovS)
    Start-Sleep -Milliseconds 1200

    Ov-Part 'home' {
        Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 4
        Ov-Scroll 'home' 6
        # each feature of the hero, as its dots show them
        $k = 0
        foreach ($d in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                    Where-Object { $_.Cached.Name -match '^(Feature|Slide|Show) \d+ of \d+' } | Select-Object -First 5)) {
            $k++; try { [void](Invoke-Element $d); Start-Sleep -Milliseconds 1800; Ov-Cap "home-hero$k" } catch { }
        }
    }
    Ov-Part 'cardmenu' {
        Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 2
        $card = Wait-Until {
            foreach ($cls in 'BaseItemDtoCard', 'CinematicStill', 'Showtime', 'EditorialPoster', 'EditorialStill') {
                $c = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, $cls))) | Where-Object { -not $_.Cached.IsOffscreen -and $_.Cached.BoundingRectangle.Width -gt 40 })[0]
                if ($c) { return $c }
            }
        } -Seconds 10 -PollMs 300
        if (-not $card) { throw 'no card in view on Home' }
        [void][OffscreenUi]::SetFocus($card); Start-Sleep -Milliseconds 900
        Ov-Cap 'home-card-focused'
        Key 0x5D; Start-Sleep -Milliseconds 1200
        Ov-Cap 'home-card-menu' -Popups
        G2-Key 0x28; Start-Sleep -Milliseconds 400; G2-Key 0x28; Start-Sleep -Milliseconds 500
        Ov-Cap 'home-card-menu-down' -Popups
        G2-CloseFlyouts
        [void](G2-OpenAccount); Start-Sleep -Milliseconds 900
        Ov-Cap 'account-menu' -Popups
        G2-CloseFlyouts
    }
    Ov-Part 'film' {
        Ov-Film $ovFx.film
        Ov-Arrive 'film' { Ov-OnFilm $ovFx.film.name } 4
        $more = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'More options for ', '')
        if ($more) {
            [void][OffscreenUi]::SetFocus($more); Key 0x0D; Start-Sleep -Milliseconds 1200
            Ov-Cap 'film-more' -Popups
            $del = G2-PopupItem ("Delete movie" + [char]0x2026)
            if ($del) { [void](Invoke-Element $del); Start-Sleep -Milliseconds 1800; Ov-Cap 'film-delete-dialog' -Popups; Key 0x1B; Start-Sleep -Milliseconds 800 }
            $more = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'More options for ', '')
            if ($more) { [void][OffscreenUi]::SetFocus($more); Key 0x0D; Start-Sleep -Milliseconds 1200 }
            $info = G2-PopupItem 'Media info'
            if ($info) { [void](Invoke-Element $info); Start-Sleep -Milliseconds 1800; Ov-Cap 'film-info-dialog' -Popups; Key 0x1B; Start-Sleep -Milliseconds 800 }
        }
    }
    Ov-Part 'films' {
        foreach ($n in 'bare', 'none', 'logo_light', 'logo_dark') {
            $item = $ovFx.$n
            Ov-Film $item
            Ov-Arrive "film-$n" { Ov-OnFilm $item.name } 1
        }
    }
    Ov-Part 'series' {
        Ov-Series
        Ov-Arrive 'series' { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $($ovFx.series.name) as ", '') } 5
        Ov-OpenSeason
        Ov-Arrive 'season' { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ovSeason of ", '') } 3
    }
    Ov-Part 'episode' {
        $how = G3-OpenInProgress $ovFx.series.name
        if (-not $how) { throw 'the episode in progress is nowhere on Home' }
        Say "overlap: the episode opened from '$how'"
        Ov-Arrive 'episode' { Find-Ui -Id 'TrailSeason' } 4
        # the way up: Go to Season, then Go to series
        [void](Invoke-Element (Find-Ui -Id 'TrailSeason'))
        Ov-Arrive 'goto-season' { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ovSeason of ", '') } 1
        $up = Wait-Until { Find-Ui -Id 'TrailSeries' } -Seconds 5 -PollMs 200
        if (-not $up) { $up = [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'Go to series ', '') }
        if (-not $up) { throw 'the season page has no Go to series' }
        [void](Invoke-Element $up)
        Ov-Arrive 'goto-series' { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark $($ovFx.series.name) as ", '') } 1
        G3-Back
        Ov-Arrive 'back-to-season' { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, "Mark Season $ovSeason of ", '') } 1
    }
    Ov-Part 'search' {
        Open-Nav 'Home'; Start-Sleep -Milliseconds 900
        Key 0xBF; Start-Sleep -Milliseconds 500
        G3-Type 'Remarkably'; Start-Sleep -Milliseconds 2500
        Ov-Cap 'search-suggest' -Popups
        Key 0x0D
        Ov-Arrive 'search' { G3-OnResults } 2
        Open-Card $ovFx.film.name
        Ov-Arrive 'search-to-film' { Ov-OnFilm $ovFx.film.name } 1
        Open-Nav 'Home'; Start-Sleep -Milliseconds 900
        Key 0xBF; Start-Sleep -Milliseconds 500
        G3-Type 'Harbor'; Start-Sleep -Milliseconds 1500; Key 0x0D
        Ov-Arrive 'search-many' { G3-OnResults } 4
    }
    Ov-Part 'seeall' {
        foreach ($id in 'SeeAllButton', 'AllLink') {   # Continue watching's, and Drive-in's Up next sign's
            Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 2
            $link = Find-Ui -Id $id -OffscreenToo
            if (-not $link) { if ($id -eq 'SeeAllButton') { throw 'no See all on Home' }; continue }
            Say "overlap: $($link.Cached.Name)"
            [void](Invoke-Element $link)
            Ov-Arrive "seeall-$id" { -not (Find-Ui -Id 'SeeAllButton') } 2
        }
    }
    Ov-Part 'library' {
        Open-Nav 'Home'; Start-Sleep -Milliseconds 700
        Open-Library $fixture.movie.library
        Ov-Arrive 'library' { Find-MediaCard $ovFx.film.name } 2
        Open-Nav 'Libraries'
        Ov-Arrive 'libraries' { Find-Ui -Name 'Movies' -Type 'ListItem' -Contains } 2
    }
    Ov-Part 'collections' {
        Open-Nav 'Home'; Start-Sleep -Milliseconds 700
        Open-Library 'Collections'
        Ov-Arrive 'collections' { Find-Ui -Id 'TitleText' -Name 'Collections' } 3
        $col = $fixture.real_shape.collection.name
        $card = Wait-Until { Find-MediaCard $col } -Seconds 6 -PollMs 300
        if (-not $card) { $col = @($fixture.collections)[0].name }
        Open-Card $col
        Ov-Arrive 'collection' { (Find-Ui -Id 'PlayButton') -and (Find-Ui -Name $col -Type 'Text') } 3
    }
    Ov-Part 'person' {
        Ov-Film $fixture.real_shape.film
        [void](Wait-ItemPage $fixture.real_shape.film.name 20); Start-Sleep -Seconds 3
        Ov-Scroll 'realfilm' 5
        # a cast card opens nothing (CastCard.cs): a person's page comes from a search (FAKESERVER_SEARCH=sunny has one)
        if ($env:FAKESERVER_SEARCH -eq 'sunny') {
            Open-Nav 'Home'; Start-Sleep -Milliseconds 900
            Key 0xBF; Start-Sleep -Milliseconds 500
            G3-Type 'Holm'; Start-Sleep -Milliseconds 1500; Key 0x0D
            [void](Wait-Until { G3-OnResults } -Seconds 15 -PollMs 300); Start-Sleep -Milliseconds 1500
            $p = Wait-Until { Find-Ui -Name 'Sunny Holm' -Type 'ListItem' -Contains -OffscreenToo } -Seconds 12 -PollMs 400
            if (-not $p) { throw 'no Sunny Holm in the results' }
            [void][OffscreenUi]::SetFocus($p); Start-Sleep -Milliseconds 400; Key 0x0D
            Ov-Arrive 'person' { Find-Ui -Name 'With Sunny Holm' -Type 'Text' } 2
        }
    }
    Ov-Part 'settings' {
        Open-Nav 'Settings'; Start-Sleep -Seconds 3
        Ov-Cap 'settings'; foreach ($k in 1..6) { foreach ($t in 1..9) { Key 0x09; Start-Sleep -Milliseconds 90 }; Start-Sleep -Milliseconds 500; Ov-Cap "settings-s$k" }
        Open-Nav 'Home'; Start-Sleep -Milliseconds 700
        Key 0x70; Start-Sleep -Milliseconds 1500
        Ov-Cap 'shortcuts-dialog' -Popups
        Key 0x1B; Start-Sleep -Milliseconds 600
    }
}

# the player, last (it changes what is watched): the title over the bars, a chapter, its menus, the Up next prompt with a long name, back
$ovPlayer = {
    [void](Set-GateSize $ovSizes[0])
    $script:ovSize = $ovSizes[0]
    Step-Season $false
    $row = Wait-Until { Find-Ui -Name $ovPrev.name -Type 'ListItem' -Contains -OffscreenToo } -Seconds 15 -PollMs 250
    if (-not $row) { throw "no row for '$($ovPrev.name)'" }
    [void](Invoke-Element $row)
    $script:page = 'player'
    if (-not (Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 40 -PollMs 300)) { throw 'the player showed no controls' }
    Start-Sleep -Seconds 4
    $env:NIXIE_MATRIX_ONLY = 'helpers'
    . (Join-Path $PSScriptRoot 'then-keys-matrix.ps1')
    $env:NIXIE_MATRIX_ONLY = $null
    foreach ($s in $ovSizes) {
        $script:ovSize = $s
        [void](Set-GateSize $s)
        KM-SetPaused $true; KM-OvMove; Start-Sleep -Milliseconds 900
        Ov-Cap 'player-paused' -Popups
        foreach ($id in 'ChaptersButton', 'TracksButton', 'SubtitleToolsButton', 'QualityButton', 'SpeedButton', 'SkipPartsButton', 'VolumeButton', 'MoreButton') {
            $b = Find-Ui -Id $id
            if (-not $b) { KM-OvMove; Start-Sleep -Milliseconds 300; $b = Find-Ui -Id $id }
            if (-not $b) { continue }
            try { [void](Invoke-Element $b); Start-Sleep -Milliseconds 1100; Ov-Cap "player-$id" -Popups } catch { }
            [void](KM-Press 'Esc'); Start-Sleep -Milliseconds 500
        }
        [void](KM-Press 'I'); Start-Sleep -Milliseconds 900; Ov-Cap 'player-stats' -Popups; [void](KM-Press 'I'); Start-Sleep -Milliseconds 400
    }
    $script:ovSize = $ovSizes[0]; [void](Set-GateSize $ovSizes[0])
    KM-SetPaused $true
    [void](KM-Press '9'); Start-Sleep -Milliseconds 700
    $end = KM-Num 'duration'
    for ($k = 0; $k -lt 14 -and (KM-Num 'time-pos') -lt $end - 40 - 8; $k++) { [void](KM-Press 'Right'); Start-Sleep -Milliseconds 300 }
    KM-SetPaused $false
    $pill = Wait-Until { $x = Find-Ui -Id 'NextPill'; if ($x -and $x.Current.Name -match '^Next episode in \d+') { $x } } -Seconds 30 -PollMs 150
    KM-SetPaused $true; Start-Sleep -Milliseconds 700
    Check 'overlap: the Up next prompt counts down with a long episode name' ([bool]$pill) $(if ($pill) { $pill.Current.Name })
    foreach ($s in $ovSizes) { $script:ovSize = $s; [void](Set-GateSize $s); Start-Sleep -Milliseconds 700; Ov-Cap 'player-upnext' -Popups }
    $script:ovSize = $ovSizes[0]
    Key 0xA6
    Ov-Arrive 'player-back' { Find-EpisodeRow } 1
}
if (-not $env:OV_PARTS -or $env:OV_PARTS -match '\bplayer\b') {
    $ovShow = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
    $ovPrev = @($ovShow.episodes | Where-Object { $_.season -eq 1 -and $_.index -eq 5 })[0]
    try { . $ovPlayer; Check 'overlap: part player ran to its end' $true }
    catch { Check 'overlap: part player ran to its end' $false "$($_.Exception.Message) @ $($_.InvocationInfo.ScriptLineNumber)"; try { Ov-Cap 'failed-player' -Popups } catch { } }
}
# the player's top row with a long title: the long film, then the long show's long episode, at every size
if (-not $env:OV_PARTS -or $env:OV_PARTS -match '\bplayerlong\b') {
    try {
        foreach ($what in 'film', 'episode') {
            $script:ovSize = $ovSizes[0]; [void](Set-GateSize $ovSizes[0])
            if ($what -eq 'film') { Ov-Film $ovFx.film }
            else {
                Open-Nav 'Home'; [void](G3-Wait { G3-OnHome } 25); Start-Sleep -Seconds 2
                Ov-Series; Start-Sleep -Seconds 4
            }
            $play = Wait-Until { Find-Ui -Id 'PlayButton' } -Seconds 25 -PollMs 300
            if (-not $play) { throw "no Play for the long $what" }
            Start-Sleep -Seconds 2
            [void](Invoke-Element (Find-Ui -Id 'PlayButton'))
            $script:page = 'player'
            if (-not (Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 40 -PollMs 300)) { throw 'the player showed no controls' }
            Start-Sleep -Seconds 4
            # its helpers, once the player is open (over a page the file runs its browsing rows)
            if (-not (Get-Command KM-SetPaused -ErrorAction SilentlyContinue)) {
                $env:NIXIE_MATRIX_ONLY = 'helpers'
                . (Join-Path $PSScriptRoot 'then-keys-matrix.ps1')
                $env:NIXIE_MATRIX_ONLY = $null
            }
            foreach ($s in $ovSizes) {
                $script:ovSize = $s; [void](Set-GateSize $s)
                KM-SetPaused $true; KM-OvMove; Start-Sleep -Milliseconds 900
                Ov-Cap "playerlong-$what"
            }
            Key 0xA6; Start-Sleep -Seconds 3
        }
        Check 'overlap: part playerlong ran to its end' $true
    } catch { Check 'overlap: part playerlong ran to its end' $false "$($_.Exception.Message) @ $($_.InvocationInfo.ScriptLineNumber)"; try { Ov-Cap 'failed-playerlong' -Popups } catch { } }
}
Say "overlap: $($script:ovN) captures in $ovDir"
