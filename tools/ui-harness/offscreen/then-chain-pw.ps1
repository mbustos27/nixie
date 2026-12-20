# Nixie 1.19 merge check (1.18 mini player + 1.19 Watch together, both on the player page): P, W and Esc together, in the layout theme NIXIE_LAYOUT names.
#   run-offscreen.ps1 ... -Script season,play -Setting LayoutTheme=<theme> -Then offscreen\then-chain-pw.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up, the keyboard on the player). Every name here starts with Cw.
# ASCII only. What is asserted is what the user sees: the window's size and always-on-top flag, the screen's controls inside the window, which
# thing Esc closes first, and that the video page is still there after every Esc (Esc must not leave the player while a screen is open).
$cwTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Cw -Name Win -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr h, int i);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
public struct RECT { public int L, T, R, B; }
'@
function Cw-Rect { $cw_r = New-Object Cw.Win+RECT; [void][Cw.Win]::GetWindowRect($script:hwnd, [ref]$cw_r); [pscustomobject]@{ X = $cw_r.L; Y = $cw_r.T; W = $cw_r.R - $cw_r.L; H = $cw_r.B - $cw_r.T } }
function Cw-Top { ([Cw.Win]::GetWindowLong($script:hwnd, -20) -band 0x8) -ne 0 }
function Cw-Wait([scriptblock]$Cond) { [bool](Wait-Until $Cond -Seconds 8 -PollMs 200) }
function Cw-Dialog { [bool](Find-Ui -Name 'Make an invite' -OffscreenToo) -or [bool](Find-Ui -Name 'Leave the watch party' -OffscreenToo) }
function Cw-OnPlayer { [bool](Find-Ui -Id 'SeekBar') -or [bool](Find-Ui -Id 'MiniSeek') }

Say "then-chain-pw: theme $cwTheme"
$cwFull = Cw-Rect

# ---- full window: W opens the screen over the player, Esc closes only the screen ------------------------------------------------
Key 0x57
$cw_open = Cw-Wait { Cw-Dialog }
Check "chain $cwTheme | W in the full window opens the Watch together screen" $cw_open
if ($cw_open) {
    $cw_make = Find-Ui -Name 'Make an invite' -OffscreenToo
    if ($cw_make) { $cw_q = [OffscreenUi]::RectOf($cw_make); Check "chain $cwTheme | its 'Make an invite' button is inside the window" ($cw_q.Left -ge $cwFull.X -and $cw_q.Right -le ($cwFull.X + $cwFull.W) -and $cw_q.Top -ge $cwFull.Y -and $cw_q.Bottom -le ($cwFull.Y + $cwFull.H)) "button $cw_q window $($cwFull | ConvertTo-Json -Compress)" }
    # P typed into the open screen must not turn the window into the mini player behind it
    Key 0x50; Start-Sleep -Milliseconds 1200
    Check "chain $cwTheme | P while the screen is open does not make the mini player" (-not (Cw-Top) -and (Cw-Dialog)) "top $(Cw-Top) dialog $(Cw-Dialog)"
    Key 0x1B
    Check "chain $cwTheme | Esc closes the screen" (Cw-Wait { -not (Cw-Dialog) })
    Start-Sleep -Milliseconds 800
    Check "chain $cwTheme | and the player is still there (Esc did not leave the page)" (Cw-OnPlayer -and -not (Cw-Top)) "player $(Cw-OnPlayer)"
}
Shot "chain-full-$cwTheme"

# ---- mini player: P, W inside it, Esc twice (screen first, then the mini player) --------------------------------------------------
Key 0x50
$cw_mini = Cw-Wait { Cw-Top }
Check "chain $cwTheme | P makes the mini player" $cw_mini
if ($cw_mini) {
    Start-Sleep -Milliseconds 900
    $cwMiniRect = Cw-Rect
    Key 0x57
    $cw_open2 = Cw-Wait { Cw-Dialog }
    Check "chain $cwTheme | W in the mini player opens the screen" $cw_open2
    Start-Sleep -Milliseconds 700
    $cwNow = Cw-Rect
    Check "chain $cwTheme | the window is still the small always-on-top one (the screen did not grow or drop it)" ((Cw-Top) -and [math]::Abs($cwNow.W - $cwMiniRect.W) -le 2 -and [math]::Abs($cwNow.H - $cwMiniRect.H) -le 2) "before $($cwMiniRect | ConvertTo-Json -Compress) now $($cwNow | ConvertTo-Json -Compress)"
    if ($cw_open2) {
        $cw_make = Find-Ui -Name 'Make an invite' -OffscreenToo
        if ($cw_make) {
            $cw_q = [OffscreenUi]::RectOf($cw_make)
            Check "chain $cwTheme | the screen's 'Make an invite' is inside the small window (reachable)" ($cw_q.Left -ge $cwNow.X -and $cw_q.Right -le ($cwNow.X + $cwNow.W) -and $cw_q.Top -ge $cwNow.Y -and $cw_q.Bottom -le ($cwNow.Y + $cwNow.H)) "button $cw_q window $($cwNow | ConvertTo-Json -Compress)"
        }
        Shot "chain-mini-watch-$cwTheme"
        Key 0x1B
        Check "chain $cwTheme | first Esc closes the screen" (Cw-Wait { -not (Cw-Dialog) })
        Start-Sleep -Milliseconds 700
        Check "chain $cwTheme | and the window is still the mini player" ((Cw-Top) -and (Cw-OnPlayer)) "top $(Cw-Top)"
    }
    Key 0x1B
    Check "chain $cwTheme | the next Esc leaves the mini player" (Cw-Wait { -not (Cw-Top) })
    Start-Sleep -Milliseconds 900
    $cwBack = Cw-Rect
    Check "chain $cwTheme | at the exact rectangle it had, on the player page" ([math]::Abs($cwBack.W - $cwFull.W) -le 1 -and [math]::Abs($cwBack.H - $cwFull.H) -le 1 -and (Cw-OnPlayer)) "back $($cwBack | ConvertTo-Json -Compress) was $($cwFull | ConvertTo-Json -Compress)"
}

# ---- W first, then the mini player from the button's key after the screen is gone ------------------------------------------------
Key 0x57; [void](Cw-Wait { Cw-Dialog }); Key 0x1B; [void](Cw-Wait { -not (Cw-Dialog) }); Start-Sleep -Milliseconds 600
Key 0x50
Check "chain $cwTheme | W, Esc, then P: the mini player opens as it does without the screen" (Cw-Wait { Cw-Top })
Key 0x1B; [void](Cw-Wait { -not (Cw-Top) }); Start-Sleep -Milliseconds 800
Check "chain $cwTheme | ends on the full window, player page, no screen left" (-not (Cw-Top) -and -not (Cw-Dialog) -and (Cw-OnPlayer))
