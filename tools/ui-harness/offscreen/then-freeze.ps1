# devlogs (2026-12-06, the freeze watch; the owner: "Its also kinda been freezing randomly lately"): the UI thread kept busy on
# purpose through the dev build's pointer hook (HarnessPointer's Block, kind 11; run-offscreen sets NIXIE_HARNESS_POINTER=1), posted
# with the harness's own OffscreenUi and the hook's message number from the app log (this file compiles no type: Defender's machine
# learning quarantined the one it had as a trojan, 2026-12-06), and
# the watch's [freeze] lines in the app log (FreezeWatch, on in every run):
#   1. the watch says it is on;
#   2. a 1.5 s block: one Warning when it ends, with every field (the GC's pause and collections, the heap, the working set, the
#      CPU, the page, the last input (a Tab pressed first), the video and the UI thread's named work, the harness's block);
#   3. a 6 s block: the still-waiting line once at 5 s, then its end;
#   4. no title in any [freeze] line.
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-freeze.ps1   (a dev build; any NIXIE_LAYOUT)
# Dot-sourced by drive.ps1: every name here starts with fz / Fz. ASCII only.

$fzTag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'classic' }
$fzId = if ($env:GATE_ID) { $env:GATE_ID } else { 'freeze' }
$fzLogs = Join-Path $DataDir 'Logs'
function Fz-Lines([string]$Pattern) {
    @(Get-ChildItem $fzLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}
function Fz-At([string]$Line) {
    try { [DateTimeOffset]::ParseExact($Line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture) } catch { [DateTimeOffset]::MinValue }
}
function Fz-Since([string]$Pattern, [DateTimeOffset]$Since) { @(Fz-Lines $Pattern | Where-Object { (Fz-At $_) -ge $Since }) }
# the dev build's pointer hook: kind 11 (Block) in the low word, the milliseconds in the high word (at most 32767); the message's
# number is the one the hook's start line names
$fzMessage = 0
$fzHook = @(Fz-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($fzHook -and $fzHook -match 'message 0x([0-9A-F]+)\)') { $fzMessage = [Convert]::ToUInt32($Matches[1], 16) }
function Fz-Block([int]$Ms) {
    if (-not $fzMessage) { return $false }
    [OffscreenUi]::PostMessage($script:hwnd, [uint32]$fzMessage, [IntPtr][long](11 -bor (($Ms -band 0x7FFF) -shl 16)), [IntPtr]::Zero)
}
# the line's fields, by name (null when the line isn't the watch's shape)
$fzShape = '\[freeze\] the window (?:didn''t answer|hasn''t answered) for (?<ms>\d+) ms(?:, and still waits)? \(GC pause (?<gc>\d+) ms, gen0 \+(?<g0>\d+), gen1 \+(?<g1>\d+), gen2 \+(?<g2>\d+); heap (?<heap>\d+) MB, working set (?<ws>\d+) MB; CPU (?<cpu>\d+)% of one core; page (?<page>[^;]+); last input (?<input>[^;]+); video (?<video>[^;]+); UI work (?<work>[^)]+)\)$'

# 1. on in every run
$fzOn = Fz-Lines '\[freeze\] watching the window'
Check "$fzId [$fzTag]: the freeze watch is on" ($fzOn.Count -ge 1) ($fzOn | Select-Object -First 1)

# 2. a 1.5 s block, a key pressed first (the line's last input)
Key 0x09
Start-Sleep -Milliseconds 600
$fzStart = [DateTimeOffset]::Now.AddMilliseconds(-50)
$fzPosted = Fz-Block 1500
$fzEnd = Wait-Until { $l = Fz-Since '\[freeze\] the window didn''t answer for' $fzStart; if ($l.Count) { $l } } -Seconds 15 -PollMs 250
$fzLine = @($fzEnd) | Select-Object -First 1
$fzMatch = if ($fzLine) { [regex]::Match($fzLine, $fzShape) } else { $null }
$fzHarness = @(Fz-Since '\[harness\] the UI thread kept busy for 1500 ms' $fzStart)
Check "$fzId [$fzTag]: the dev build's hook kept the UI thread busy 1.5 s" ($fzPosted -and $fzHarness.Count -eq 1) "message $('0x{0:X4}' -f $fzMessage); posted $fzPosted; $($fzHarness.Count) harness line(s)"
Check "$fzId [$fzTag]: a 1.5 s block is one Warning when it ends: [freeze] the window didn't answer for 1 to 4 s" `
    ($fzLine -and $fzLine -match '\[WRN\]|\[Warning\]|WARN' -and $fzMatch.Success -and [int]$fzMatch.Groups['ms'].Value -ge 1000 -and [int]$fzMatch.Groups['ms'].Value -le 4000 -and @($fzEnd).Count -eq 1) `
    $(if ($fzLine) { $fzLine.Substring([Math]::Min(31, $fzLine.Length)) } else { 'no [freeze] line in 15 s' })
if ($fzMatch -and $fzMatch.Success) {
    $g = $fzMatch.Groups
    Check "$fzId [$fzTag]: with the GC's pause and collections, the heap, the working set and the CPU" ([int]$g['heap'].Value -gt 0 -and [int]$g['ws'].Value -ge [int]$g['heap'].Value) `
        "GC pause $($g['gc'].Value) ms, gen0 +$($g['g0'].Value), gen1 +$($g['g1'].Value), gen2 +$($g['g2'].Value); heap $($g['heap'].Value) MB, working set $($g['ws'].Value) MB; CPU $($g['cpu'].Value)%"
    Check "$fzId [$fzTag]: with the page, the last input (the Tab), the video (none) and the UI thread's named work (the harness's block)" `
        ($g['page'].Value -match '^\w+$' -and $g['input'].Value -match '^pressed Tab \d+\.\d s ago$' -and $g['video'].Value -eq 'none' -and $g['work'].Value -eq "running the harness's block") `
        "page $($g['page'].Value); last input $($g['input'].Value); video $($g['video'].Value); UI work $($g['work'].Value)"
}

# 3. a 6 s block: said once at 5 s while it lasts, then its end
Start-Sleep -Seconds 1
$fzStart2 = [DateTimeOffset]::Now.AddMilliseconds(-50)
[void](Fz-Block 6000)
$fzEnd2 = Wait-Until { $l = Fz-Since '\[freeze\] the window didn''t answer for' $fzStart2; if ($l.Count) { $l } } -Seconds 20 -PollMs 250
$fzStill = @(Fz-Since '\[freeze\] the window hasn''t answered for' $fzStart2)   # @(): one line comes back a string
$fzMs2 = if ($fzEnd2 -and ((@($fzEnd2)[0]) -match 'for (\d+) ms')) { [int]$Matches[1] } else { 0 }
$fzStillMs = if ($fzStill.Count -and ($fzStill[0] -match 'for (\d+) ms')) { [int]$Matches[1] } else { 0 }
Check "$fzId [$fzTag]: a 6 s block is said once at 5 s while it lasts, then at its end" `
    ($fzStill.Count -eq 1 -and $fzStillMs -ge 5000 -and $fzStillMs -lt 6000 -and [regex]::IsMatch($fzStill[0], $fzShape) -and $fzMs2 -ge 5500 -and $fzMs2 -le 9000 -and (Fz-At $fzStill[0]) -le (Fz-At (@($fzEnd2)[0]))) `
    "still: $($fzStill.Count) line(s) at $fzStillMs ms; end: $fzMs2 ms"

# 4. no title in a [freeze] line (the showcase's, the fixture's)
$fzAll = Fz-Lines '\[freeze\]'
$fzTitles = @(@($fixture.movie.name, $fixture.series.name) | Where-Object { $_ })
$fzLeak = @($fzAll | Where-Object { $l = $_; @($fzTitles | Where-Object { $l.Contains($_) }).Count })
Check "$fzId [$fzTag]: no title in any [freeze] line" ($fzTitles.Count -ge 1 -and $fzLeak.Count -eq 0) "$($fzAll.Count) [freeze] line(s); titles looked for: $($fzTitles.Count)"
