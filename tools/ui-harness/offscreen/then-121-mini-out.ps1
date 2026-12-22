# Nixie 1.21: what the mini player hides never takes a key, and the window comes back where it was, in the layout theme NIXIE_LAYOUT names.
#   run-offscreen.ps1 ... -Script season,play -Setting LayoutTheme=Editorial -Then offscreen\then-121-mini-out.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls, paused, the keyboard on the player). Names here start with Mo121.
#   stats: I in the mini player opens nothing; stats open in full are closed on the way in; one Esc leaves; back in full I and Esc work
#   snap: a window Windows arranged (its WINDOWPLACEMENT still has the size from before) comes back at the arranged rectangle
#   countdown: at the episode's credits, one press of a gamepad's B, then of Esc, leaves the mini player; the prompt still counts in
#     the full window; Esc there stops it
# ASCII only.
$moTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
Add-Type -Namespace Mo121 -Name Win -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr h, int i);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsWindowArranged(System.IntPtr h);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int cmd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr h, System.IntPtr after, int x, int y, int w, int hh, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowPlacement(System.IntPtr h, ref PLACEMENT p);
public struct RECT { public int L, T, R, B; }
public struct PLACEMENT { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public RECT Normal; }
'@
function Mo121-Rect { $r = New-Object Mo121.Win+RECT; [void][Mo121.Win]::GetWindowRect($script:hwnd, [ref]$r); "$($r.L),$($r.T) $($r.R - $r.L)x$($r.B - $r.T)" }
function Mo121-Normal { $p = New-Object Mo121.Win+PLACEMENT; $p.Length = 44; [void][Mo121.Win]::GetWindowPlacement($script:hwnd, [ref]$p); "$($p.Normal.L),$($p.Normal.T) $($p.Normal.R - $p.Normal.L)x$($p.Normal.B - $p.Normal.T)" }
function Mo121-Top { ([Mo121.Win]::GetWindowLong($script:hwnd, -20) -band 0x8) -ne 0 }
function Mo121-Enter { Key 0x50; $ok = [bool](Wait-Until { Mo121-Top } -Seconds 8 -PollMs 150); Start-Sleep -Milliseconds 1000; $ok }
function Mo121-Out { $ok = [bool](Wait-Until { -not (Mo121-Top) } -Seconds 5 -PollMs 150); Start-Sleep -Milliseconds 900; $ok }
function Mo121-Stats { [bool](Find-Ui -Name 'Close playback stats') }
function Mo121-Pill { $p = Find-Ui -Id 'NextPill'; if ($p -and -not $p.Current.IsOffscreen) { $p.Current.Name } else { '' } }
Say "then-121-mini-out: theme $moTheme"

# ---- stats ----------------------------------------------------------------------------------------------------------------------
Check "121 $moTheme | P makes the mini player" (Mo121-Enter)
Key 0x49; Start-Sleep -Milliseconds 700
Check "121 $moTheme | I in the mini player opens no stats" (-not (Mo121-Stats))
Key 0x1B
Check "121 $moTheme | one Esc then leaves it" (Mo121-Out)
Check "121 $moTheme | and no stats panel stands over the video" (-not (Mo121-Stats))
Key 0x49; Start-Sleep -Milliseconds 700
Check "121 $moTheme | in full, I opens the stats" (Mo121-Stats)
[void](Mo121-Enter)
Check "121 $moTheme | P with the stats open: the mini player has none" ((Mo121-Top) -and -not (Mo121-Stats))
Key 0x1B
Check "121 $moTheme | one Esc leaves it" (Mo121-Out)
Check "121 $moTheme | the stats stay closed in full" (-not (Mo121-Stats))
Key 0x49; Start-Sleep -Milliseconds 700; $moOpen = Mo121-Stats
Key 0x1B; Start-Sleep -Milliseconds 700
Check "121 $moTheme | I and Esc open and close them again" ($moOpen -and -not (Mo121-Stats))

# ---- a window Windows arranged (snap): a double click on the top edge makes it as tall as the screen, which is a snap like Win+arrow ----
$moWas = Mo121-Rect
[void][Mo121.Win]::ShowWindow($script:hwnd, 9); Start-Sleep -Milliseconds 500
[void][Mo121.Win]::SetWindowPos($script:hwnd, [IntPtr]::Zero, 120, 90, 1100, 700, 0x14); Start-Sleep -Milliseconds 900
$moPoint = [IntPtr][long]((92 -shl 16) -bor 600)
[void][Mo121.Win]::PostMessage($script:hwnd, 0x00A3, [IntPtr]12, $moPoint)   # WM_NCLBUTTONDBLCLK, HTTOP
[void](Wait-Until { [Mo121.Win]::IsWindowArranged($script:hwnd) } -Seconds 4 -PollMs 150); Start-Sleep -Milliseconds 700
$moSnapped = Mo121-Rect; $moNormal = Mo121-Normal
$moArranged = [Mo121.Win]::IsWindowArranged($script:hwnd)
Check "121 $moTheme | (set-up) Windows arranged the window: $moSnapped, its own normal place still $moNormal" ($moArranged -and $moSnapped -ne $moNormal)
[void](Mo121-Enter)
Key 0x1B; [void](Mo121-Out)
Check "121 $moTheme | a snapped window comes back where it was snapped" ((Mo121-Rect) -eq $moSnapped) "snapped $moSnapped, back $(Mo121-Rect), before the snap $moNormal"
[void][Mo121.Win]::ShowWindow($script:hwnd, 3); Start-Sleep -Milliseconds 1200
$moMax = Mo121-Rect
[void](Mo121-Enter); Key 0x1B; [void](Mo121-Out)
Check "121 $moTheme | a maximized window comes back maximized" ((Mo121-Rect) -eq $moMax) "was $moMax, back $(Mo121-Rect); at the start $moWas"

# ---- the countdown (the fake server marks the last 40 s as credits; paused inside them it shows and holds) -----------------------------
Key 0x39; Start-Sleep -Milliseconds 900
$moPill = ''
for ($i = 0; $i -lt 30 -and $moPill -notmatch 'in \d+'; $i++) { Key 0x27; Start-Sleep -Milliseconds 350; $moPill = Mo121-Pill }
Check "121 $moTheme | (set-up) paused in the credits, the prompt counts: '$moPill'" ($moPill -match '^Next episode in \d+')
foreach ($moKey in @(@{ Name = "a gamepad's B"; Vk = 0xC4 }, @{ Name = 'Esc'; Vk = 0x1B })) {
    [void](Mo121-Enter)
    Check "121 $moTheme | the mini player shows no countdown" ((Mo121-Top) -and -not (Mo121-Pill))
    Key $moKey.Vk
    Check "121 $moTheme | one press of $($moKey.Name) leaves the mini player during the countdown" (Mo121-Out)
    if (Mo121-Top) { Key 0x50; [void](Mo121-Out) }
    $moPill = Mo121-Pill
    Check "121 $moTheme | and the countdown was not stopped unseen: '$moPill'" ($moPill -match '^Next episode in \d+')
}
Shot "121-mini-out-countdown-$moTheme"
Key 0x1B; Start-Sleep -Milliseconds 900
$moPill = Mo121-Pill
Check "121 $moTheme | in full, Esc stops the countdown that shows: '$moPill'" ($moPill -match '^Next episode' -and $moPill -notmatch 'in \d+')
