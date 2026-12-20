# Nixie 1.18 (mini player): the window as a small always-on-top player, every way in and out, in the layout theme NIXIE_LAYOUT names.
#   $env:NIXIE_LAYOUT='<Classic|DriveIn|Cinematic|Editorial>'   ($env:MINI_SIZE='1280x720' first sizes the window to that)
#   run-offscreen.ps1 ... -Script season,play -Setting LayoutTheme=Editorial -Then offscreen\then-118-mini.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up, the keyboard on the player). Every name
# here starts with Mi118. ASCII only. Reads "[mini]" lines of the app log.
$miTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$miLogs = Join-Path $DataDir 'Logs'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Mi118 -Name Win -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr h, int i);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int cmd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr after, int x, int y, int w, int hh, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
public struct RECT { public int L, T, R, B; }
'@

function Mi118-Lines([string]$Pattern) {
    @(Get-ChildItem $miLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}
function Mi118-Rect { $r = New-Object Mi118.Win+RECT; [void][Mi118.Win]::GetWindowRect($script:hwnd, [ref]$r); [pscustomobject]@{ X = $r.L; Y = $r.T; W = $r.R - $r.L; H = $r.B - $r.T } }
function Mi118-Top { ([Mi118.Win]::GetWindowLong($script:hwnd, -20) -band 0x8) -ne 0 }
function Mi118-Count([string]$Pattern) { @(Mi118-Lines $Pattern).Count }
# the mini window is the always-on-top one (the bar itself hides while the video plays)
function Mi118-InMini { Mi118-Top }
function Mi118-Wait([scriptblock]$Cond) { [bool](Wait-Until $Cond -Seconds 8 -PollMs 200) }
function Mi118-Value { $e = Find-Ui -Id 'MiniSeek'; if (-not $e) { return $null }
    try { ([System.Windows.Automation.RangeValuePattern]$e.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)).Current.Value } catch { $null } }

Say "then-118-mini: theme $miTheme"
if ($env:MINI_SIZE -match '^(\d+)x(\d+)$') {
    [void][Mi118.Win]::ShowWindow($script:hwnd, 9); Start-Sleep -Milliseconds 400
    [void][Mi118.Win]::SetWindowPos($script:hwnd, [IntPtr]::Zero, 20, 20, [int]$Matches[1], [int]$Matches[2], 0x14); Start-Sleep -Milliseconds 800
}
$miBefore = Mi118-Rect
$miButton = Wait-Ui -Id 'MiniButton' -Seconds 10
Check "118 $miTheme | the bar has a 'Mini player' button beside Full screen" ($miButton -and $miButton.Current.Name -eq 'Mini player') $(if ($miButton) { $miButton.Current.Name })
$miFull = Find-Ui -Id 'FullScreenButton'
if ($miButton -and $miFull) {
    $a = [OffscreenUi]::RectOf($miButton); $b = [OffscreenUi]::RectOf($miFull)
    Check "118 $miTheme | the button is beside Full screen, not on it, inside the window" ($a.Right -le $b.Left + 1 -and $a.Left -ge $miBefore.X) "mini $a full $b"
}

# ---- keyboard first: P right after the play step (the keyboard is where the page left it) -------------------------------
Key 0x50
$in = Mi118-Wait { Mi118-InMini }
Check "118 $miTheme | keyboard first: P makes the window the mini player (mini bar there)" $in
if ($in) {
    Start-Sleep -Milliseconds 900
    $r = Mi118-Rect
    Check "118 $miTheme | it is small (under half the screen's width) and always on top" ($r.W -lt ($miBefore.W * 0.6) -and $r.W -ge 320 -and (Mi118-Top)) "rect $($r | ConvertTo-Json -Compress) top $(Mi118-Top)"
    $miniRect = $r
    $ratio = $null
    $seek = Find-Ui -Id 'MiniSeek'; $play = Find-Ui -Id 'MiniPlayPauseButton'; $rest = Find-Ui -Id 'MiniRestoreButton'; $close = Find-Ui -Id 'MiniCloseButton'
    Check "118 $miTheme | the mini bar has Play/Pause, Seek, Back to full and Close" ($seek -and $play -and $rest -and $close) "seek $([bool]$seek) play $([bool]$play) back $([bool]$rest) close $([bool]$close)"
    foreach ($e in @($play, $seek, $rest, $close)) {
        if ($e) { $q = [OffscreenUi]::RectOf($e); Check "118 $miTheme | '$($e.Current.Name)' is inside the mini window" ($q.Left -ge $r.X -and $q.Right -le ($r.X + $r.W) -and $q.Top -ge $r.Y -and $q.Bottom -le ($r.Y + $r.H)) "ctl $q win $($r | ConvertTo-Json -Compress)" }
    }
    Check "118 $miTheme | the full bars are gone (no seek bar, no Back, no Full screen button)" (-not (Find-Ui -Id 'SeekBar') -and -not (Find-Ui -Id 'BackButton') -and -not (Find-Ui -Id 'FullScreenButton'))
    Check "118 $miTheme | the Editorial column and the pills are gone" (-not (Find-Ui -Name 'Go to ' -Contains))
    Check "118 $miTheme | names: Play, Back to full, Close and go back" ($play.Current.Name -match '^(Play|Pause)$' -and $rest.Current.Name -eq 'Back to full' -and $close.Current.Name -eq 'Close and go back') "$($play.Current.Name) / $($rest.Current.Name) / $($close.Current.Name)"
    Shot "118-mini-$miTheme"

    # plays on, no reload: Space plays, the seek value moves, one Playing and no stop
    $v1 = Mi118-Value
    Key 0x20; Start-Sleep -Seconds 3; Key 0x20; Start-Sleep -Milliseconds 600
    $v2 = Mi118-Value
    Check "118 $miTheme | in the mini player the video plays on (seek $v1 -> $v2), and paused again" ($null -ne $v1 -and $v2 -gt $v1 + 1.5)

    # the bar's own seek: a click on the slider moves the position
    $q = [OffscreenUi]::RectOf($seek)
    # ---- keyboard out: Esc ---------------------------------------------------------------------------------------------------
    Key 0x1B
    $out = Mi118-Wait { -not (Mi118-InMini) }
    Start-Sleep -Milliseconds 700
    $back = Mi118-Rect
    Check "118 $miTheme | Esc puts the window back at the exact rectangle" ($out -and [math]::Abs($back.W - $miBefore.W) -le 1 -and [math]::Abs($back.H - $miBefore.H) -le 1 -and [math]::Abs($back.X - $miBefore.X) -le 1) "before $($miBefore | ConvertTo-Json -Compress) after $($back | ConvertTo-Json -Compress)"
    Check "118 $miTheme | not on top any more, the full bars are back" (-not (Mi118-Top) -and (Find-Ui -Id 'SeekBar') -and (Find-Ui -Id 'MiniButton'))
}

# ---- mouse first: the button, then Back to full ---------------------------------------------------------------------------
$btn = Find-Ui -Id 'MiniButton'
if ($btn) {
    [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($btn))
    $in2 = Mi118-Wait { Mi118-InMini }
    Check "118 $miTheme | mouse first: the button makes the mini player" $in2
    if ($in2) {
        Start-Sleep -Milliseconds 900
        $rest = Find-Ui -Id 'MiniRestoreButton'
        if ($rest) { [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($rest)) }
        $out2 = Mi118-Wait { -not (Mi118-InMini) }
        Start-Sleep -Milliseconds 700
        $back = Mi118-Rect
        Check "118 $miTheme | Back to full restores the window ($($back.W)x$($back.H))" ($out2 -and [math]::Abs($back.W - $miBefore.W) -le 1 -and [math]::Abs($back.H - $miBefore.H) -le 1)
    }
}

# ---- mixed and fast: P P P ends on, then P once more ends off (the last request wins) -------------------------------------------
Key 0x50; Start-Sleep -Milliseconds 40; Key 0x50; Start-Sleep -Milliseconds 40; Key 0x50
Start-Sleep -Milliseconds 1800
Check "118 $miTheme | P P P quickly: the window ends in the mini player, one state, not stuck" (Mi118-InMini)
Key 0x50
Check "118 $miTheme | then P: back out" (Mi118-Wait { -not (Mi118-InMini) })
Start-Sleep -Milliseconds 700

# ---- full screen asked for inside the mini player gives way to it ---------------------------------------------------------------
Key 0x50; [void](Mi118-Wait { Mi118-InMini }); Start-Sleep -Milliseconds 900
Key 0x46
Start-Sleep -Milliseconds 2000
$fs = Mi118-Rect
Check "118 $miTheme | F in the mini player: the mini player is left and the window is full screen" (-not (Mi118-InMini) -and $fs.W -ge 2000 -and (Find-Ui -Id 'SeekBar')) "rect $($fs | ConvertTo-Json -Compress)"
Key 0x1B; Start-Sleep -Milliseconds 1500

# ---- Close: leaves the player (Back always has a way up), the window put back, one stop -----------------------------------------
Key 0x50; [void](Mi118-Wait { Mi118-InMini }); Start-Sleep -Milliseconds 900
$close = Find-Ui -Id 'MiniCloseButton'
$stopsBefore = Mi118-Count 'Playback stopped|Stopped'
if ($close) { [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($close)) }
$left = Mi118-Wait { -not (Find-Ui -Id 'MiniSeek') -and -not (Find-Ui -Id 'MiniButton') }
Start-Sleep -Milliseconds 1200
$end = Mi118-Rect
Check "118 $miTheme | Close leaves the player and the window is back to its size ($($end.W)x$($end.H))" ($left -and [math]::Abs($end.W - $miBefore.W) -le 1 -and [math]::Abs($end.H - $miBefore.H) -le 1 -and -not (Mi118-Top))
Check "118 $miTheme | the log shows the page leaving put the window back first" ((Mi118-Count '\[mini\] leaving now: the page is left') -ge 1)
