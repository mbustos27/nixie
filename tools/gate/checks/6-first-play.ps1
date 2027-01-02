# The basics gate (Nixie 1.26.1): a run's FIRST play. Its page is up, the loading screen's Cancel with the keyboard, a moment before
# the player's controls exist (the window answers in between). Three launches, each with one Play from Home, on the fake Jellyfin:
#   enter   Enter held down from Play: the start isn't called off, one play; and Nixie's own seek-bar frame shows on that play
#   space   Play clicked, then Space pressed again and again: the start isn't called off, one play (after a click the window's own
#           guard, PressEcho, holds nothing back: only the player's key rule does)
#   cancel  the server holds its answer; a fresh Enter on Cancel, right after the press: back on Home
#   run-offscreen.ps1 ... -Script wait:1 -Then tools\gate\checks\6-first-play.ps1   (a dev build with libmpv beside it)
# Dot-sourced by drive.ps1: every name here starts with fp / Fp-. ASCII only.
$fpLogs = Join-Path $DataDir 'Logs'
function Fp-Hold([string]$Path) {   # the fake never answers this path ('' = as it was)
    $fpRules = @(if ($Path) { , @($Path, 'hang') })
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = $fpRules })
}
function Fp-Lines([string]$Pattern) {
    @(Get-ChildItem $fpLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern } })
}
$fpCancel = 'Player page \(generation \d+\): "?Cancel"? pressed'
# Home's Play; -Card: a Continue watching card, which plays on the key's way down (a button waits for its release)
function Fp-HomePlay([switch]$Card) {
    Wait-Until {
        if (-not $Card) { foreach ($fpId in 'PlayButton', 'HeroPlayButton') { $fpE = Find-Ui -Id $fpId; if ($fpE) { return $fpE } } }
        foreach ($fpRow in 'Continue watching', 'Continue Watching', 'Up next') {
            $fpList = Find-Ui -Name $fpRow -Type 'List'
            if (-not $fpList) { continue }
            $fpCard = $fpList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
            if ($fpCard) { try { if (-not $fpCard.Current.IsOffscreen) { return $fpCard } } catch { } }
        }
    } -Seconds 40 -PollMs 300
}
function Fp-Key([int]$Vk, [switch]$Repeat, [switch]$Up) {
    $fpBits = [long](1 -bor ([OffscreenUi]::ScanCode($Vk) -shl 16))
    if ($Repeat -or $Up) { $fpBits = $fpBits -bor 0x40000000L }
    if ($Up) { $fpBits = $fpBits -bor 0x80000000L }
    [void][OffscreenUi]::PostMessage($script:fpTarget, [uint32]$(if ($Up) { 0x0101 } else { 0x0100 }), [IntPtr]$Vk, [IntPtr]$fpBits)
}
$fpMessage = 0
$fpHook = @(Fp-Lines '\[harness\] the pointer hook listens .*; message 0x[0-9A-F]+\)') | Select-Object -Last 1
if ($fpHook -match 'message 0x([0-9A-F]+)\)') { $fpMessage = [Convert]::ToUInt32($Matches[1], 16) }
function Fp-Hover([int]$High, [double]$Fraction) {
    Key 0x26; Start-Sleep -Milliseconds 400   # the bars, which fade by themselves
    $fpBar = Wait-Until { Find-Ui -Id 'SeekBar' } -Seconds 5 -PollMs 100
    if (-not $fpBar) { return 'no seek bar' }
    $fpR = [OffscreenUi]::RectOf($fpBar)
    $fpX = [int]($fpR.X + $fpR.Width * $Fraction); $fpY = [int]($fpR.Y + $fpR.Height / 2)
    $fpBefore = @(Fp-Lines '\[harness\] preview: ').Count
    [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$fpMessage, [IntPtr][long](15 -bor ($High -shl 16)), [IntPtr][long](($fpX -band 0xFFFF) -bor (($fpY -band 0xFFFF) -shl 16)))
    [void](Wait-Until { @(Fp-Lines '\[harness\] preview: ').Count -gt $fpBefore } -Seconds 5 -PollMs 100)
    [string](@(Fp-Lines '\[harness\] preview: ') | Select-Object -Last 1)
}

$fpFirst = $true
foreach ($fpPart in 'enter', 'space', 'cancel') {
    if (-not $fpFirst) { Step-Relaunch }
    $fpFirst = $false
    $fpPlay = Fp-HomePlay -Card:($fpPart -eq 'enter')
    Check "first play [$fpPart]: Home shows its Play" ([bool]$fpPlay)
    if (-not $fpPlay) { continue }
    Start-Sleep -Seconds 3   # libmpv is probed by then: this is the wait for the controls, not that one
    $fpPlay = Fp-HomePlay -Card:($fpPart -eq 'enter')
    [void][OffscreenUi]::SetFocus($fpPlay); Start-Sleep -Milliseconds 600
    $script:fpTarget = [OffscreenUi]::KeyWindow($script:hwnd, $script:ui.Id)
    if ($fpPart -eq 'cancel') { Fp-Hold '/PlaybackInfo' }
    $fpCancels = @(Fp-Lines $fpCancel).Count
    $fpAt = Get-Epoch
    $fpSw = [Diagnostics.Stopwatch]::StartNew()
    if ($fpPart -eq 'space') {
        $fpR = [OffscreenUi]::RectOf($fpPlay)
        [void][OffscreenUi]::PostMessage($script:hwnd, [uint32]$fpMessage, [IntPtr]1, [IntPtr][long]((([int]($fpR.X + $fpR.Width / 2)) -band 0xFFFF) -bor ((([int]($fpR.Y + $fpR.Height / 2)) -band 0xFFFF) -shl 16)))
    }
    else { Fp-Key 0x0D }
    if ($fpPart -eq 'enter') {
        # let go while the loading screen is still up: a button acts on the release of a key it saw go down
        while ($fpSw.ElapsedMilliseconds -lt 420) { Start-Sleep -Milliseconds 20; Fp-Key 0x0D -Repeat }
        Fp-Key 0x0D -Up
    }
    elseif ($fpPart -eq 'space') {
        # once the page is up (a Space before that counts as the press that opened it, and the guard holds the rest), and only while
        # the loading screen is: over the film Space pauses, which is right
        Start-Sleep -Milliseconds 300
        while ($fpSw.ElapsedMilliseconds -lt 500) { Start-Sleep -Milliseconds 15; Fp-Key 0x20; Fp-Key 0x20 -Up }
    }
    else {
        Start-Sleep -Milliseconds 30; Fp-Key 0x0D -Up
        $fpGone = $null
        for ($fpI = 0; $fpI -lt 5 -and -not $fpGone; $fpI++) {
            Start-Sleep -Milliseconds 220
            Fp-Key 0x0D; Start-Sleep -Milliseconds 30; Fp-Key 0x0D -Up
            $fpGone = Wait-Until { @(Fp-Lines $fpCancel).Count -gt $fpCancels } -Seconds 1 -PollMs 50
        }
        $fpHome = Fp-HomePlay
        Check 'first play [cancel]: a fresh Enter on Cancel calls the start off, Home again' ([bool]$fpGone -and [bool]$fpHome) "called off $([bool]$fpGone), by press $fpI, $($fpSw.ElapsedMilliseconds) ms; Home $([bool]$fpHome)"
        Fp-Hold ''
        continue
    }
    $fpStart = Wait-Until { @(Get-Requests $fpAt | Where-Object { $_.method -eq 'POST' -and $_.path -match '/Sessions/Playing$' }) | Select-Object -First 1 } -Seconds 25 -PollMs 250
    Start-Sleep -Seconds 2
    $fpStarts = @(Get-Requests $fpAt | Where-Object { $_.method -eq 'POST' -and $_.path -match '/Sessions/Playing$' }).Count
    $fpOff = @(Fp-Lines $fpCancel).Count - $fpCancels
    Check "first play [$fpPart]: the key $(if ($fpPart -eq 'enter') { 'held from Play' } else { 'pressed on the loading screen' }) doesn't call the start off: the film plays, once" ([bool]$fpStart -and $fpStarts -eq 1 -and $fpOff -eq 0) "starts $fpStarts; Cancel pressed $fpOff time(s)"
    Shot "first-play-$fpPart"
    if ($fpPart -eq 'enter') {
        Key 0x26; Start-Sleep -Milliseconds 500   # the bars
        $fpBar = Wait-Until { Find-Ui -Id 'SeekBar' } -Seconds 8 -PollMs 200
        Check 'first play [enter]: the seek bar and the pointer hook are there' ([bool]$fpBar -and $fpMessage -ne 0) "message $fpMessage"
        if ($fpBar -and $fpMessage) {
            [void](Fp-Hover 6 0.5)   # the fake server's own tiles away: Nixie's frames are what can show
            [void](Fp-Hover 1 0.55); Start-Sleep -Milliseconds 3000
            $fpSaid = Fp-Hover 1 0.55
            Check "first play [enter]: Nixie's own seek-bar frame shows on a run's first play" ($fpSaid -match 'picture=True') ($fpSaid -replace '^.*\[harness\] ', '')
            Shot 'first-play-frame'
        }
    }
    Key 0xA6; [void](Fp-HomePlay)
}
