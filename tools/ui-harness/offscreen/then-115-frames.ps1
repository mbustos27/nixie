# Nixie 1.15 (the frames stream): the REAL frame reader (a second hidden libmpv core) against the harness's fake server.
#   run-offscreen.ps1 ... -Script season,play -Then offscreen\then-115-frames.ps1
# Dot-sourced by drive.ps1 after the play step. Every name starts with Fr. ASCII only.
# Counts the fake server's GET /Videos/<id>/stream lines (<Out>\server\requests.jsonl) around a hover burst: the manners say a
# burst of many moves makes few reads (150 ms rest, one at a time, 10 s buckets), none when the switch is off.
# The dev build's pointer hook (Preview = 15): high word 6 = the real reader on (switch on, server tiles taken away), 7 = off.
$frLogs = Join-Path $DataDir 'Logs'
function Fr-Lines([string]$Pattern) {
    @(Get-ChildItem $frLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}
$frMessage = 0
$frHook = @(Fr-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($frHook -and $frHook -match 'message 0x([0-9A-F]+)\)') { $frMessage = [Convert]::ToUInt32($Matches[1], 16) }
Check "115 frames | the dev build's pointer hook is listening" ($frMessage -ne 0) "message $frMessage"
function Fr-Streams {
    $f = Join-Path $Out 'server\requests.jsonl'
    if (-not (Test-Path $f)) { return @() }
    @(Get-Content -LiteralPath $f -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match '"method": "GET", "path": "/Videos/[0-9a-f]+/stream"' })
}
# a fast burst: moves posted 25 ms apart, none waited for (the hook's log line is not needed)
function Fr-Burst([int]$Moves) {
    $seek = Find-Ui -Id 'SeekBar'
    $r = [OffscreenUi]::RectOf($seek)
    for ($i = 1; $i -le $Moves; $i++) {
        $x = [int]($r.X + $r.Width * (0.05 + 0.9 * $i / $Moves)); $y = [int]($r.Y + $r.Height / 2)
        [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$frMessage, [IntPtr][long](15 -bor (1 -shl 16)), [IntPtr][long](($x -band 0xFFFF) -bor (($y -band 0xFFFF) -shl 16)))
        Start-Sleep -Milliseconds 25
    }
}
function Fr-Do([int]$High, [double]$Fraction) {
    $seek = Find-Ui -Id 'SeekBar'
    if (-not $seek -or -not $frMessage) { return $null }
    $r = [OffscreenUi]::RectOf($seek)
    $x = [int]($r.X + $r.Width * $Fraction); $y = [int]($r.Y + $r.Height / 2)
    $before = @(Fr-Lines '\[harness\] preview: ').Count
    [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$frMessage, [IntPtr][long](15 -bor (($High -band 0x7FFF) -shl 16)), [IntPtr][long](($x -band 0xFFFF) -bor (($y -band 0xFFFF) -shl 16)))
    [void](Wait-Until { @(Fr-Lines '\[harness\] preview: ').Count -gt $before } -Seconds 5 -PollMs 100)
    $line = @(Fr-Lines '\[harness\] preview: ') | Select-Object -Last 1
    if ($line -match "preview: shown=(?<shown>\w+) time='(?<time>[^']*)' picture=(?<pic>\w+)") { [pscustomobject]@{ Shown = $Matches.shown -eq 'True'; Time = $Matches.time; Picture = $Matches.pic -eq 'True' } }
}

# 1.23.1 (the redirect fix's review, m3): the real reader is a libmpv core, so a build with no libmpv beside it would pass the
# "switch off" rows and never reach the reader's own: said as a failure, not skipped (the gate's frames-reader job: -LibmpvDir)
Check "115 frames | the build has libmpv beside it (the reader is a libmpv core)" (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $Exe) 'libmpv\libmpv-2.dll')) 'libmpv\libmpv-2.dll beside the exe'
Key 0x20; Start-Sleep -Milliseconds 600; Key 0x28; Start-Sleep -Milliseconds 250; Key 0x26; Start-Sleep -Milliseconds 500
$frSeek = Wait-Until { Find-Ui -Id 'SeekBar' } -Seconds 10 -PollMs 200
Check "115 frames | the seek bar is in the player" ([bool]$frSeek)
if ($frSeek -and $frMessage) {
    # 1. the switch off (the default): a burst of moves reads nothing
    [void](Fr-Do 7 0.5)
    $frBase = (Fr-Streams).Count
    foreach ($f in 0.10, 0.20, 0.30, 0.40, 0.50, 0.60, 0.70, 0.80) { [void](Fr-Do 1 $f) }
    Start-Sleep -Milliseconds 1500
    $frOff = (Fr-Streams).Count - $frBase
    Check "115 frames | the switch off: a burst of 8 moves makes no stream read" ($frOff -eq 0) "$frOff reads"

    # 2. the switch on: a burst of 20 moves over ~3 s; the reads are few (the rest, one at a time, buckets), the picture arrives
    [void](Fr-Do 6 0.5)
    $frBase = (Fr-Streams).Count
    $frLast = $null
    Fr-Burst 20   # about half a second
    Start-Sleep -Milliseconds 4000
    $frOn = (Fr-Streams).Count - $frBase
    Check "115 frames | the switch on: a burst of 20 moves in half a second makes at most 6 stream reads (not one per move)" ($frOn -le 6) "$frOn reads"
    Say "115 frames | burst: $frOn stream reads for 20 moves (the switch off: $frOff for 8)"
    $frPic = Fr-Do 1 0.55
    Start-Sleep -Milliseconds 2500
    $frPic = Fr-Do 1 0.55
    Check "115 frames | the real frame arrives on a rested hover (the picture shows, the time too)" ($frPic -and $frPic.Picture -and $frPic.Time -match '^\d+:\d\d') ($frPic | ConvertTo-Json -Compress)
    Shot "115-frames-real"
    # 1.23.1 (the mpv redirect/token fix): mpv's `path` is the file's name, without the token, and mpv is handed no header. The
    # reader must open the address mpv opens, or it asks as nobody. The fake answers a static stream either way (as Jellyfin
    # 10.11 and 12 do), so the picture alone would not show it: the fake's own "auth" for each read does.
    $frReads = @(Fr-Streams | Select-Object -Skip $frBase)
    $frAnon = @($frReads | Where-Object { $_ -match '"auth": false' }).Count
    Check "115 frames | every read of the stream is signed in, the reader's too (none anonymous)" ($frReads.Count -gt 0 -and $frAnon -eq 0) "$frAnon of $($frReads.Count) anonymous"

    # 3. the same place again: from the cache, no new read
    $frBase = (Fr-Streams).Count
    [void](Fr-Do 3 0.55); [void](Fr-Do 1 0.55); Start-Sleep -Milliseconds 1200
    Check "115 frames | the same place again reads nothing (the frame is kept)" (((Fr-Streams).Count - $frBase) -eq 0) "$((Fr-Streams).Count - $frBase) reads"
    [void](Fr-Do 7 0.5); [void](Fr-Do 3 0.5)
}
