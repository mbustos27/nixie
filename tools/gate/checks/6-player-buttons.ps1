# Nixie 1.12.3 (the buttons stream), the basics gate, class 6: the player's round buttons are alike. The owner (2026-12-06, with a
# shot of the bar): "make these consistent make it the first one": Back 10 and Forward 10 had heavier, bigger icons and digits than
# Previous. What the user sees, measured in the job's theme on a shot of the bar (paused, the bars up, the pointer on the video):
#   - every round button of the bars is the same circle as Previous (Play, the 60 px hero in the accent, aside);
#   - every icon's ink is Previous's size: its larger side within 1.5 DIP of Previous's (the Speed button's words aside: they are the
#     speed itself, not an icon);
#   - every icon's line is Previous's weight: its width (the median of the narrowest coverage crossings, PB-Measure), at most 25 %
#     over Previous's;
#   - Back 10 and Forward 10 are one icon turned (the same ink box and line);
#   - on the second episode, so Previous is on (the first episode's is off, drawn dim); a button that is off is in the strip only;
#   - a strip of the buttons side by side, enlarged 4 times, for the eye (shots\NN-player-buttons-strip-<theme>.png), with each
#     button's numbers in drive.log.
#   run-gate.ps1 ... -Checks player-buttons      (manifest\buttons1123.psd1)
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then tools\gate\checks\6-player-buttons.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up). Names start with pb / PB-.

$script:g4DefaultId = 'player-buttons'
. (Join-Path $PSScriptRoot 'g4-common.ps1')
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-ConnectPipe
Add-Type -AssemblyName System.Drawing
$pbTheme = Get-GateTheme
$pbScale = [math]::Max(1.0, (G4-Dpi) / 96.0)
Say "$(G4-Id): theme $pbTheme, client $((G4-Client) -join ','), dpi $(G4-Dpi)"

# the bars' round buttons, left to right as they show; Previous is the yardstick
$pbIds = @('BackButton', 'VolumeButton', 'StatsButton', 'PreviousButton', 'SkipBackButton', 'PlayPauseButton', 'SkipForwardButton', 'NextButton',
    'SkipPartsButton', 'ChaptersButton', 'SpeedButton', 'QualityButton', 'TracksButton', 'FullScreenButton')
$pbWords = @('SpeedButton')       # the speed itself ("1x"): its weight is measured, not its size
$pbHero = @('PlayPauseButton')    # the 60 px accent circle: in the strip only

# One button's pixels from the shot: the luminance inside its circle, and the glass under the icon (the median of a ring clear of
# the icon and of the rim; the glass is see-through, so it differs with the video behind each button)
function PB-Sample([System.Drawing.Bitmap]$Bmp, [double]$X, [double]$Y, [double]$W, [double]$H) {
    $cx = $X + $W / 2; $cy = $Y + $H / 2; $r = [math]::Min($W, $H) / 2
    $inner = $r * 0.6; $ringIn = $r * 0.64; $ringOut = $r * 0.84
    $x0 = [int][math]::Floor($cx - $r); $y0 = [int][math]::Floor($cy - $r); $n = [int][math]::Ceiling(2 * $r) + 1
    $lum = New-Object 'double[,]' $n, $n
    $in = New-Object 'bool[,]' $n, $n
    $ring = New-Object System.Collections.Generic.List[double]
    $lo = 255.0; $hi = 0.0
    for ($j = 0; $j -lt $n; $j++) {
        for ($i = 0; $i -lt $n; $i++) {
            $px = $x0 + $i; $py = $y0 + $j
            if ($px -lt 0 -or $py -lt 0 -or $px -ge $Bmp.Width -or $py -ge $Bmp.Height) { continue }
            $c = $Bmp.GetPixel($px, $py)
            $l = 0.2126 * $c.R + 0.7152 * $c.G + 0.0722 * $c.B
            $lum[$i, $j] = $l
            $d = [math]::Sqrt([math]::Pow($px + 0.5 - $cx, 2) + [math]::Pow($py + 0.5 - $cy, 2))
            if ($d -le $inner) { $in[$i, $j] = $true; if ($l -lt $lo) { $lo = $l }; if ($l -gt $hi) { $hi = $l } }
            elseif ($d -ge $ringIn -and $d -le $ringOut) { $ring.Add($l) }
        }
    }
    $sorted = @($ring | Sort-Object)
    $bg = if ($sorted.Count) { $sorted[[int]($sorted.Count / 2)] } else { 0 }
    [pscustomobject]@{ N = $n; Lum = $lum; In = $in; Glass = $bg; Lo = $lo; Hi = $hi; W = $W; H = $H }
}

# One button's numbers, in DIP: its circle; its icon's ink as coverage (0 the glass, 1 the ink's own colour, $Ink: the brightest, or
# darkest, ink of all the buttons; the ink is opaque, so a fully covered pixel is that colour whatever the glass); the ink box
# (pixels at least 40 % covered); and the line's width: at each pixel at least 45 % covered, the narrowest of four crossings
# (across, down and the two diagonals: the coverage summed along each, a diagonal's times its step of 1.41), whose median is the
# line's width. Coverage sums keep a line's width whatever its antialiasing; the narrowest of the four is within 8 % of the
# perpendicular for a line at any angle.
function PB-Measure($S, [double]$Ink, [int]$Sign) {
    $n = $S.N
    $v = New-Object 'double[,]' $n, $n
    # (doubles only: PowerShell's [math]::Min(1, 0.85) picks the integer overload and gives 1)
    $range = [math]::Max(8.0, $Sign * ($Ink - $S.Glass))
    $minX = $n; $minY = $n; $maxX = -1; $maxY = -1
    for ($j = 0; $j -lt $n; $j++) {
        for ($i = 0; $i -lt $n; $i++) {
            if (-not $S.In[$i, $j]) { continue }
            $c = [math]::Max(0.0, [math]::Min(1.0, $Sign * ($S.Lum[$i, $j] - $S.Glass) / $range))
            $v[$i, $j] = $c
            if ($c -ge 0.4) { if ($i -lt $minX) { $minX = $i }; if ($i -gt $maxX) { $maxX = $i }; if ($j -lt $minY) { $minY = $j }; if ($j -gt $maxY) { $maxY = $j } }
        }
    }
    $dirs = @(@(1, 0, 1.0), @(0, 1, 1.0), @(1, 1, [math]::Sqrt(2)), @(1, -1, [math]::Sqrt(2)))
    $widths = New-Object System.Collections.Generic.List[double]
    for ($j = 0; $j -lt $n; $j++) {
        for ($i = 0; $i -lt $n; $i++) {
            if ($v[$i, $j] -lt 0.45) { continue }
            $best = [double]::MaxValue
            foreach ($d in $dirs) {
                $sum = $v[$i, $j]
                foreach ($way in 1, -1) {
                    $a = $i; $b = $j
                    for ($k = 0; $k -lt 10; $k++) {
                        $a += $way * $d[0]; $b += $way * $d[1]
                        if ($a -lt 0 -or $b -lt 0 -or $a -ge $n -or $b -ge $n -or $v[$a, $b] -lt 0.06) { break }
                        $sum += $v[$a, $b]
                    }
                }
                $best = [math]::Min($best, $sum * $d[2])
            }
            $widths.Add($best)
        }
    }
    $ws = @($widths | Sort-Object)
    [pscustomobject]@{
        W = [math]::Round($S.W / $pbScale, 1); H = [math]::Round($S.H / $pbScale, 1)
        InkW = if ($maxX -ge 0) { [math]::Round(($maxX - $minX + 1) / $pbScale, 1) } else { 0 }
        InkH = if ($maxY -ge 0) { [math]::Round(($maxY - $minY + 1) / $pbScale, 1) } else { 0 }
        Weight = if ($ws.Count) { [math]::Round($ws[[int](($ws.Count - 1) / 2)] / $pbScale, 2) } else { 0 }
        Glass = [int]$S.Glass; Cores = $ws.Count
    }
}

# the second episode, so Previous is on (the first one's is off, and drawn dim): the media key's Next
$pbBefore = Find-Ui -Id 'SubtitleText' -OffscreenToo
$pbBefore = if ($pbBefore) { $pbBefore.Current.Name } else { '' }
$pbTarget = [KeysMatrix]::FocusWindow($script:hwnd)
if ($pbTarget -ne [IntPtr]::Zero -and [KeysMatrix]::ProcessOf($pbTarget) -eq [uint32]$script:ui.Id) { [void][KeysMatrix]::Key($pbTarget, 0xB0, $false, $false, $false, $false) }
$pbNext = Wait-Until { $e = Find-Ui -Id 'SubtitleText' -OffscreenToo; if ($e -and $e.Current.Name -and $e.Current.Name -ne $pbBefore) { $e.Current.Name } } -Seconds 25 -PollMs 250
Start-Sleep -Milliseconds 1500

# paused with the bars up, the pointer resting on the video (no button under it: no hover), the keyboard on the player
KM-SetWindowed
KM-SetPaused $true
KM-HomeKeyboard
$pbVideo = KM-VideoPoint
[void][KeysMatrix]::Pointer($script:hwnd, 4, $pbVideo[0], $pbVideo[1], 0)
Start-Sleep -Milliseconds 400
KM-ShowBars
Start-Sleep -Milliseconds 900   # the bars' fade in, and the hover's 0.12 s transition out

$pbRects = [ordered]@{}
$pbOff = @()
foreach ($id in $pbIds) {
    $e = Find-Ui -Id $id
    if ($e) { $pbRects[$id] = [OffscreenUi]::RectOf($e); if (-not $e.Current.IsEnabled) { $pbOff += $id } }
}
G4-Check '' 'the bars show Previous, Back 10, Play, Forward 10 and Next' ([bool]($pbRects['PreviousButton'] -and $pbRects['SkipBackButton'] -and $pbRects['PlayPauseButton'] -and $pbRects['SkipForwardButton'] -and $pbRects['NextButton'])) "found: $(@($pbRects.Keys) -join ', ')"
G4-Check '' 'Previous is on (the second episode), the yardstick drawn at full strength' ('PreviousButton' -notin $pbOff -and $pbNext) "episode '$pbNext' after '$pbBefore'; off: $(if ($pbOff.Count) { $pbOff -join ', ' } else { 'none' })"

Shot "player-buttons-$pbTheme"
$pbFile = $shots["player-buttons-$pbTheme"]
$pbWin = New-Object G4Win+RECT; [void][G4Win]::GetWindowRect($script:hwnd, [ref]$pbWin)
$pbM = [ordered]@{}
if ($pbFile -and (Test-Path -LiteralPath $pbFile)) {
    $pbBmp = [System.Drawing.Bitmap]::FromFile($pbFile)
    try {
        $pbS = [ordered]@{}
        foreach ($id in $pbRects.Keys) { $r = $pbRects[$id]; $pbS[$id] = PB-Sample $pbBmp ($r.X - $pbWin.L) ($r.Y - $pbWin.T) $r.Width $r.Height }
        # the ink's own colour: light ink on the glass (the bars' themes) or dark ink (a high-contrast theme's light glass), from the
        # buttons that are on (the hero's ink sits on the accent: aside)
        $pbOn = @($pbS.Keys | Where-Object { $_ -notin $pbHero -and $_ -notin $pbOff })
        $pbLight = ($pbOn | ForEach-Object { $pbS[$_].Hi - $pbS[$_].Glass } | Measure-Object -Maximum).Maximum
        $pbDark = ($pbOn | ForEach-Object { $pbS[$_].Glass - $pbS[$_].Lo } | Measure-Object -Maximum).Maximum
        $pbSign = if ($pbLight -ge $pbDark) { 1 } else { -1 }
        $pbInk = if ($pbSign -gt 0) { ($pbOn | ForEach-Object { $pbS[$_].Hi } | Measure-Object -Maximum).Maximum } else { ($pbOn | ForEach-Object { $pbS[$_].Lo } | Measure-Object -Minimum).Minimum }
        Say ("{0}: the ink is {1} (luminance {2:0})" -f (G4-Id), $(if ($pbSign -gt 0) { 'light' } else { 'dark' }), $pbInk)
        foreach ($id in $pbRects.Keys) {
            $pbM[$id] = PB-Measure $pbS[$id] $pbInk $pbSign
            $m = $pbM[$id]
            Say ("{0}: {1}: circle {2}x{3}, ink {4}x{5}, line {6}, glass {7}, {8} cores{9}" -f (G4-Id), $id, $m.W, $m.H, $m.InkW, $m.InkH, $m.Weight, $m.Glass, $m.Cores, $(if ($id -in $pbOff) { ' (off)' } else { '' }))
        }

        # the strip: each button cut out with a margin, side by side, 4 times as large (nearest neighbour), on the shot's own pixels
        $pad = [int](6 * $pbScale); $z = 4
        $cells = @($pbRects.Keys | ForEach-Object { $r = $pbRects[$_]; [System.Drawing.Rectangle]::new([int]($r.X - $pbWin.L) - $pad, [int]($r.Y - $pbWin.T) - $pad, [int]$r.Width + 2 * $pad, [int]$r.Height + 2 * $pad) })
        $sw = ($cells | Measure-Object -Property Width -Sum).Sum * $z + 8 * ($cells.Count + 1)
        $sh = ($cells | Measure-Object -Property Height -Maximum).Maximum * $z + 16
        if ($cells.Count) {
            $strip = New-Object System.Drawing.Bitmap ([int]$sw), ([int]$sh)
            $g = [System.Drawing.Graphics]::FromImage($strip)
            $g.Clear([System.Drawing.Color]::FromArgb(255, 24, 24, 24))
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
            $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
            $x = 8
            foreach ($c in $cells) {
                $g.DrawImage($pbBmp, [System.Drawing.Rectangle]::new($x, 8, $c.Width * $z, $c.Height * $z), $c, [System.Drawing.GraphicsUnit]::Pixel)
                $x += $c.Width * $z + 8
            }
            $g.Dispose()
            $script:shotN++
            $stripFile = Join-Path $Out ("shots\{0:00}-player-buttons-strip-{1}.png" -f $script:shotN, $pbTheme)
            $strip.Save($stripFile)
            $strip.Dispose()
            $shots["player-buttons-strip-$pbTheme"] = $stripFile
            Say "$(G4-Id): the strip -> $stripFile"
        }
    }
    finally { $pbBmp.Dispose() }
}

$pbPrev = $pbM['PreviousButton']
if ($pbPrev) {
    $pbSize = [math]::Max($pbPrev.InkW, $pbPrev.InkH)
    $circles = @($pbM.Keys | Where-Object { $_ -notin $pbHero } | ForEach-Object { $m = $pbM[$_]; if ([math]::Abs($m.W - $pbPrev.W) -gt 1 -or [math]::Abs($m.H - $pbPrev.H) -gt 1) { "$_ $($m.W)x$($m.H)" } })
    G4-Check '' "every round button of the bars is Previous's circle ($($pbPrev.W) x $($pbPrev.H) DIP; Play the hero aside)" ($circles.Count -eq 0) $(if ($circles.Count) { "not: $($circles -join '; ')" } else { "$($pbM.Count - 1) buttons" })
    $sizes = @($pbM.Keys | Where-Object { $_ -notin $pbHero -and $_ -notin $pbWords -and $_ -notin $pbOff } | ForEach-Object { $m = $pbM[$_]; $s = [math]::Max($m.InkW, $m.InkH); [pscustomobject]@{ Id = $_; Size = $s; Ok = [math]::Abs($s - $pbSize) -le 1.5; Text = "$_ $($m.InkW)x$($m.InkH)" } })
    $bad = @($sizes | Where-Object { -not $_.Ok })
    G4-Check '' "every icon's ink is Previous's size ($($pbPrev.InkW) x $($pbPrev.InkH) DIP, its larger side within 1.5)" ($bad.Count -eq 0 -and $sizes.Count -ge 4) $(if ($bad.Count) { "not: $(($bad | ForEach-Object Text) -join '; ')" } else { ($sizes | ForEach-Object Text) -join '; ' })
    $weights = @($pbM.Keys | Where-Object { $_ -notin $pbHero -and $_ -notin $pbOff } | ForEach-Object { $m = $pbM[$_]; [pscustomobject]@{ Id = $_; Ok = $m.Weight -le $pbPrev.Weight * 1.25 + 0.05; Text = "$_ $($m.Weight)" } })
    $heavy = @($weights | Where-Object { -not $_.Ok })
    G4-Check '' "every icon's line is Previous's weight ($($pbPrev.Weight) DIP, at most 25 % over)" ($heavy.Count -eq 0 -and $weights.Count -ge 4) $(if ($heavy.Count) { "heavier: $(($heavy | ForEach-Object Text) -join '; ')" } else { ($weights | ForEach-Object Text) -join '; ' })
    # the two the owner named: one icon turned (b51e5944's were two: the font's ED3C, a half arrow over big digits, 18 x 18, and E72C,
    # a whole circle with small SemiBold digits, 20 x 20)
    $pbB = $pbM['SkipBackButton']; $pbF = $pbM['SkipForwardButton']
    if ($pbB -and $pbF) {
        $pair = [math]::Abs($pbB.InkW - $pbF.InkW) -le 1 -and [math]::Abs($pbB.InkH - $pbF.InkH) -le 1 -and [math]::Abs($pbB.Weight - $pbF.Weight) -le 0.15 * [math]::Max($pbB.Weight, $pbF.Weight)
        G4-Check '' 'Back 10 and Forward 10 are one icon turned: the same ink box (within 1 DIP) and line (within 15 %)' $pair ("Back {0}x{1} line {2}; Forward {3}x{4} line {5}" -f $pbB.InkW, $pbB.InkH, $pbB.Weight, $pbF.InkW, $pbF.InkH, $pbF.Weight)
    }
    # each beside Previous
    foreach ($id in 'SkipBackButton', 'SkipForwardButton') {
        $m = $pbM[$id]
        if (-not $m) { G4-Check $id 'shown' $false 'not found'; continue }
        $ok = [math]::Abs([math]::Max($m.InkW, $m.InkH) - $pbSize) -le 1.5 -and $m.Weight -le $pbPrev.Weight * 1.25 + 0.05
        G4-Check $id "drawn as Previous is: its size and its line" $ok ("ink {0}x{1} (Previous {2}x{3}), weight {4} (Previous {5})" -f $m.InkW, $m.InkH, $pbPrev.InkW, $pbPrev.InkH, $m.Weight, $pbPrev.Weight)
    }
}
else { G4-Check '' 'Previous was measured' $false 'no Previous in the shot' }
