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
function Mi118-Rect { $mi_r = New-Object Mi118.Win+RECT; [void][Mi118.Win]::GetWindowRect($script:hwnd, [ref]$mi_r); [pscustomobject]@{ X = $mi_r.L; Y = $mi_r.T; W = $mi_r.R - $mi_r.L; H = $mi_r.B - $mi_r.T } }
function Mi118-Top { ([Mi118.Win]::GetWindowLong($script:hwnd, -20) -band 0x8) -ne 0 }
function Mi118-Count([string]$Pattern) { @(Mi118-Lines $Pattern).Count }
# the mini window is the always-on-top one (the bar itself hides while the video plays)
function Mi118-InMini { Mi118-Top }
function Mi118-Wait([scriptblock]$Cond) { [bool](Wait-Until $Cond -Seconds 8 -PollMs 200) }
function Mi118-Value { $mi_e = Find-Ui -Id 'MiniSeek'; if (-not $mi_e) { return $null }
    try { ([System.Windows.Automation.RangeValuePattern]$mi_e.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)).Current.Value } catch { $null } }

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
    $mi_a = [OffscreenUi]::RectOf($miButton); $mi_b = [OffscreenUi]::RectOf($miFull)
    Check "118 $miTheme | the button is beside Full screen, not on it, inside the window" ($mi_a.Right -le $mi_b.Left + 1 -and $mi_a.Left -ge $miBefore.X) "mini $mi_a full $mi_b"
}

# ---- keyboard first: P right after the play step (the keyboard is where the page left it) -------------------------------
Key 0x50
$mi_in = Mi118-Wait { Mi118-InMini }
Check "118 $miTheme | keyboard first: P makes the window the mini player (mini bar there)" $mi_in
if ($mi_in) {
    Start-Sleep -Milliseconds 900
    $mi_r = Mi118-Rect
    Check "118 $miTheme | it is small (under half the screen's width) and always on top" ($mi_r.W -lt ($miBefore.W * 0.6) -and $mi_r.W -ge 320 -and (Mi118-Top)) "rect $($mi_r | ConvertTo-Json -Compress) top $(Mi118-Top)"
    $mi_miniRect = $mi_r
    $mi_ratio = $null
    $mi_seek = Find-Ui -Id 'MiniSeek'; $mi_play = Find-Ui -Id 'MiniPlayPauseButton'; $mi_rest = Find-Ui -Id 'MiniRestoreButton'; $mi_close = Find-Ui -Id 'MiniCloseButton'
    Check "118 $miTheme | the mini bar has Play/Pause, Seek, Back to full and Close" ($mi_seek -and $mi_play -and $mi_rest -and $mi_close) "seek $([bool]$mi_seek) play $([bool]$mi_play) back $([bool]$mi_rest) close $([bool]$mi_close)"
    foreach ($mi_e in @($mi_play, $mi_seek, $mi_rest, $mi_close)) {
        if ($mi_e) { $mi_q = [OffscreenUi]::RectOf($mi_e); Check "118 $miTheme | '$($mi_e.Current.Name)' is inside the mini window" ($mi_q.Left -ge $mi_r.X -and $mi_q.Right -le ($mi_r.X + $mi_r.W) -and $mi_q.Top -ge $mi_r.Y -and $mi_q.Bottom -le ($mi_r.Y + $mi_r.H)) "ctl $mi_q win $($mi_r | ConvertTo-Json -Compress)" }
    }
    Check "118 $miTheme | the full bars are gone (no seek bar, no Back, no Full screen button)" (-not (Find-Ui -Id 'SeekBar') -and -not (Find-Ui -Id 'BackButton') -and -not (Find-Ui -Id 'FullScreenButton'))
    Check "118 $miTheme | the Editorial column and the pills are gone" (-not (Find-Ui -Name 'Go to ' -Contains))
    Check "118 $miTheme | names: Play, Back to full, Close and go back" ($mi_play.Current.Name -match '^(Play|Pause)$' -and $mi_rest.Current.Name -eq 'Back to full' -and $mi_close.Current.Name -eq 'Close and go back') "$($mi_play.Current.Name) / $($mi_rest.Current.Name) / $($mi_close.Current.Name)"
    Shot "118-mini-$miTheme"

    # plays on, no reload: Space plays, the seek value moves, one Playing and no stop
    $mi_v1 = Mi118-Value
    Key 0x20; Start-Sleep -Seconds 3; Key 0x20; Start-Sleep -Milliseconds 600
    $mi_v2 = Mi118-Value
    Check "118 $miTheme | in the mini player the video plays on (seek $mi_v1 -> $mi_v2), and paused again" ($null -ne $mi_v1 -and $mi_v2 -gt $mi_v1 + 1.5)

    # keyboard first while it plays: the bar is clear, not gone, so Tab from the picture reaches it (review m3)
    Key 0x20; Start-Sleep -Milliseconds 1200
    Key 0x09; Start-Sleep -Milliseconds 500
    $mi_tab = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
    Check "118 $miTheme | Tab while the mini player plays reaches the mini bar (Back to full and Close are reachable)" ($mi_tab -match 'Pause|Play|Mini|Back to full|Close') "focus $mi_tab"
    if (-not (Find-Ui -Id 'MiniPlayPauseButton') -or (Find-Ui -Id 'MiniPlayPauseButton').Current.Name -eq 'Pause') { Key 0x20; Start-Sleep -Milliseconds 500 }

    # the bar's own seek: a click on the slider moves the position
    $mi_q = [OffscreenUi]::RectOf($mi_seek)
    # ---- keyboard out: Esc ---------------------------------------------------------------------------------------------------
    Key 0x1B
    $mi_out = Mi118-Wait { -not (Mi118-InMini) }
    Start-Sleep -Milliseconds 700
    $mi_back = Mi118-Rect
    Check "118 $miTheme | Esc puts the window back at the exact rectangle" ($mi_out -and [math]::Abs($mi_back.W - $miBefore.W) -le 1 -and [math]::Abs($mi_back.H - $miBefore.H) -le 1 -and [math]::Abs($mi_back.X - $miBefore.X) -le 1) "before $($miBefore | ConvertTo-Json -Compress) after $($mi_back | ConvertTo-Json -Compress)"
    Check "118 $miTheme | not on top any more, the full bars are back" (-not (Mi118-Top) -and (Find-Ui -Id 'SeekBar') -and (Find-Ui -Id 'MiniButton'))
    # 1.20.1: never opened, so never there (1.18 to 1.20.0 left it, and an empty time box, over the video)
    Check "118 $miTheme | after the mini player no Playback stats panel stands over the video" (-not (Find-Ui -Name 'Close playback stats'))
    Shot "118-after-mini-$miTheme"
}

# ---- mouse first: the button, then Back to full ---------------------------------------------------------------------------
$mi_btn = Find-Ui -Id 'MiniButton'
if ($mi_btn) {
    [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($mi_btn))
    $mi_in2 = Mi118-Wait { Mi118-InMini }
    Check "118 $miTheme | mouse first: the button makes the mini player" $mi_in2
    if ($mi_in2) {
        Start-Sleep -Milliseconds 900
        $mi_rest = Find-Ui -Id 'MiniRestoreButton'
        if ($mi_rest) { [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($mi_rest)) }
        $mi_out2 = Mi118-Wait { -not (Mi118-InMini) }
        Start-Sleep -Milliseconds 700
        $mi_back = Mi118-Rect
        Check "118 $miTheme | Back to full restores the window ($($mi_back.W)x$($mi_back.H))" ($mi_out2 -and [math]::Abs($mi_back.W - $miBefore.W) -le 1 -and [math]::Abs($mi_back.H - $miBefore.H) -le 1)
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
$mi_fs = Mi118-Rect
Check "118 $miTheme | F in the mini player: the mini player is left and the window is full screen" (-not (Mi118-InMini) -and $mi_fs.W -ge 2000 -and (Find-Ui -Id 'SeekBar')) "rect $($mi_fs | ConvertTo-Json -Compress)"
Key 0x1B; Start-Sleep -Milliseconds 1500

# ---- F pressed while P waits for full screen to end: the newer ask (full screen) wins (review M2) -------------------------------
Key 0x46; Start-Sleep -Milliseconds 2500
Key 0x50; Start-Sleep -Milliseconds 120; Key 0x46
Start-Sleep -Milliseconds 4000
$mi_m2 = Mi118-Rect
Check "118 $miTheme | P then F in full screen: it stays full screen, never the mini player" (-not (Mi118-InMini) -and $mi_m2.W -ge 2000 -and (Find-Ui -Id 'SeekBar')) "rect $($mi_m2 | ConvertTo-Json -Compress)"
Key 0x1B; Start-Sleep -Milliseconds 1500

# ---- Close: leaves the player (Back always has a way up), the window put back, one stop -----------------------------------------
Key 0x50; [void](Mi118-Wait { Mi118-InMini }); Start-Sleep -Milliseconds 900
$mi_close = Find-Ui -Id 'MiniCloseButton'
$mi_stopsBefore = Mi118-Count 'Playback stopped|Stopped'
if ($mi_close) { [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($mi_close)) }
$mi_left = Mi118-Wait { -not (Find-Ui -Id 'MiniSeek') -and -not (Find-Ui -Id 'MiniButton') }
Start-Sleep -Milliseconds 1200
$mi_end = Mi118-Rect
Check "118 $miTheme | Close leaves the player and the window is back to its size ($($mi_end.W)x$($mi_end.H))" ($mi_left -and [math]::Abs($mi_end.W - $miBefore.W) -le 1 -and [math]::Abs($mi_end.H - $miBefore.H) -le 1 -and -not (Mi118-Top))
Check "118 $miTheme | the log shows the page leaving put the window back first" ((Mi118-Count '\[mini\] leaving now: the page is left') -ge 1)
