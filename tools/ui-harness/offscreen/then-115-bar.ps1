# Nixie 1.15 (the bar stream): the seek bar's preview on hover and on drag, in the layout theme NIXIE_LAYOUT names.
#   $env:NIXIE_LAYOUT='<Classic|DriveIn|Cinematic|Editorial>'
#   run-offscreen.ps1 ... -Script season,play -Then offscreen\then-115-bar.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls). Every name starts with Br. ASCII only.
# The dev build's pointer hook (HarnessPointer, Preview = 15) hovers or drags at a point on the bar and logs
# "[harness] preview: shown=.. time='..' picture=.. opacity=.. radius=.. box=x,y,w,h player=WxH pressed=.."; its high word:
# 1 hover, 2 drag (thumb held), 3 leave, 4 the fake frame reader in and the switch on, 5 off.
$brTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$brLogs = Join-Path $DataDir 'Logs'
function Br-Lines([string]$Pattern) {
    @(Get-ChildItem $brLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}
$brMessage = 0
$brHook = @(Br-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($brHook -and $brHook -match 'message 0x([0-9A-F]+)\)') { $brMessage = [Convert]::ToUInt32($Matches[1], 16) }
Check "115 $brTheme | the dev build's pointer hook is listening" ($brMessage -ne 0) "message $brMessage"

# one hook call; the "[harness] preview:" line it logged, as fields (null when none came)
function Br-Do([int]$High, [double]$Fraction) {
    $seek = Find-Ui -Id 'SeekBar'
    if (-not $seek -or -not $brMessage) { return $null }
    $r = [OffscreenUi]::RectOf($seek)
    $x = [int]($r.X + $r.Width * $Fraction); $y = [int]($r.Y + $r.Height / 2)
    $before = @(Br-Lines '\[harness\] preview: ').Count
    [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$brMessage, [IntPtr][long](15 -bor (($High -band 0x7FFF) -shl 16)), [IntPtr][long](($x -band 0xFFFF) -bor (($y -band 0xFFFF) -shl 16)))
    $lines = $null
    [void](Wait-Until { $l = @(Br-Lines '\[harness\] preview: '); if ($l.Count -gt $before) { $script:brLines = $l; $true } } -Seconds 5 -PollMs 100)
    if (-not $script:brLines -or $script:brLines.Count -le $before) { return $null }
    $line = $script:brLines[-1]
    if ($line -notmatch "preview: shown=(?<shown>\w+) time='(?<time>[^']*)' picture=(?<pic>\w+) opacity=(?<op>[\d.]+) radius=(?<rad>[\d.]+) box=(?<bx>-?\d+),(?<by>-?\d+),(?<bw>\d+),(?<bh>\d+) player=(?<pw>\d+)x(?<ph>\d+) pressed=(?<pr>\w+)") { return $null }
    $m = $Matches
    [pscustomobject]@{ Shown = $m.shown -eq 'True'; Time = $m.time; Picture = $m.pic -eq 'True'; Opacity = [double]$m.op; Radius = [double]$m.rad
        X = [int]$m.bx; Y = [int]$m.by; W = [int]$m.bw; H = [int]$m.bh; PW = [int]$m.pw; PH = [int]$m.ph; Pressed = $m.pr -eq 'True' }
}
function Br-Inside($s) { $s -and $s.X -ge 0 -and $s.Y -ge 0 -and ($s.X + $s.W) -le $s.PW -and ($s.Y + $s.H) -le $s.PH }

# the bars up: a move over the video shows them, then the bar is there to point at
# paused (the bars stay up), then Down and Up (the arrows only show them)
Key 0x20; Start-Sleep -Milliseconds 600; Key 0x28; Start-Sleep -Milliseconds 250; Key 0x26; Start-Sleep -Milliseconds 500
$brSeek = Wait-Until { Find-Ui -Id 'SeekBar' } -Seconds 10 -PollMs 200
Check "115 $brTheme | the seek bar is in the player" ([bool]$brSeek)
if ($brSeek) {
    # 1. the time alone or the server's tile, with no Nixie frame (the switch is off): shown at once, radius 8, inside the player
    $brHover = Br-Do 1 0.40
    Check "115 $brTheme | hover: the time shows at once ('m:ss'), in the bar's glass" ($brHover -and $brHover.Shown -and $brHover.Time -match '^\d+:\d\d') ($brHover | ConvertTo-Json -Compress)
    Check "115 $brTheme | hover: the frame's corners are radius 8 (no pill)" ($brHover -and $brHover.Radius -eq 8) "radius $($brHover.Radius)"
    Check "115 $brTheme | hover: the preview sits inside the player" (Br-Inside $brHover) ($brHover | ConvertTo-Json -Compress)
    Shot "115-bar-hover-time-$brTheme"

    # 2. the ends of the bar: still inside the player at both
    $brLeft = Br-Do 1 0.01; $brRight = Br-Do 1 0.99
    Check "115 $brTheme | hover at the bar's start and end: the preview stays inside the player" ((Br-Inside $brLeft) -and (Br-Inside $brRight)) "left $($brLeft | ConvertTo-Json -Compress) right $($brRight | ConvertTo-Json -Compress)"

    # 3. Nixie's frame (the fake reader, the switch on): the time first, the picture after, fading to opacity 1
    if ($true) { # the fake server's item has tiles; Preview 4 takes them away and puts the fake reader in
        [void](Br-Do 4 0.5)
        $brFrame = Br-Do 1 0.55
        Check "115 $brTheme | hover with the frame reader on: the picture arrives and is fully shown" ($brFrame -and $brFrame.Picture -and $brFrame.Opacity -eq 1 -and $brFrame.Time -match '^\d+:\d\d') ($brFrame | ConvertTo-Json -Compress)
        Check "115 $brTheme | hover with the frame: the whole preview is inside the player" (Br-Inside $brFrame) ($brFrame | ConvertTo-Json -Compress)
        Shot "115-bar-hover-frame-$brTheme"
        $brFrameEnd = Br-Do 1 0.99
        Check "115 $brTheme | the frame at the bar's end stays inside the player" (Br-Inside $brFrameEnd) ($brFrameEnd | ConvertTo-Json -Compress)

        # 4. a drag: the thumb held, the preview follows, the picture too
        $brDrag = Br-Do 2 0.30
        Check "115 $brTheme | drag: the thumb is held and the preview shows the time and the picture" ($brDrag -and $brDrag.Pressed -and $brDrag.Shown -and $brDrag.Picture) ($brDrag | ConvertTo-Json -Compress)
        Shot "115-bar-drag-frame-$brTheme"
        $brLeave = Br-Do 3 0.30
        Check "115 $brTheme | the pointer leaves: the preview is gone and the thumb let go" ($brLeave -and -not $brLeave.Shown -and -not $brLeave.Pressed) ($brLeave | ConvertTo-Json -Compress)

        # 5. the switch off: the time alone again, and nothing asked
        [void](Br-Do 5 0.5)
        $brOff = Br-Do 1 0.60
        Check "115 $brTheme | switch off: the time alone, no picture" ($brOff -and $brOff.Shown -and -not $brOff.Picture) ($brOff | ConvertTo-Json -Compress)
        [void](Br-Do 3 0.60)
    }
}
