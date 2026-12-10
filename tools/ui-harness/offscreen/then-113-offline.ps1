# Nixie 1.13, the clear stream (pass 2: "an offline banner over cached content"): Home in the current NIXIE_LAYOUT theme when its reads of
# Continue watching and Up next get no answer from the server (the fake server's rules answer 511, a captive portal's sign-in: the
# connection, not the server). R loads Home again: the page saved on this PC shows, and the banner over it says the server can't be
# reached and what was kept, with Try again, drawn whole and read by Narrator. The rules off and Try again: the banner goes and the rows
# are the server's again. Shots <tag>-home-offline-1920.png. Dot-sourced by drive.ps1: every name here starts with o113.

$o113Tag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { 'offline-' + $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'offline-classic' }
$o113Said = "Home shows what was saved on this PC. Check this PC's connection, then select Try again."

# the fake server's rules, replaced as a whole (states-common.ps1's Set-Rules): none = every answer as before
function O113-Rules([object[]]$Rules = @()) {
    $list = @($Rules | ForEach-Object { , @([string]$_[0], [string]$_[1]) })
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = $list })
}

function O113-Banner { Find-Ui -Name "Can't reach " -Contains -OffscreenToo }

Start-Sleep -Seconds 2   # Home's own load is over (the step waited for its rows); the page is saved on this PC
Check "offline ($o113Tag): with every answer, no banner" (-not (O113-Banner)) ''

try {
    O113-Rules @(@('/UserItems/Resume', 'status:511'), @('/Shows/NextUp', 'status:511'))
    Key 0x52   # R: Home loaded again from the server, the saved page first
    $o113Banner = Wait-Until { O113-Banner } -Seconds 20 -PollMs 200
    Check "offline ($o113Tag): no answer for Continue watching and Up next: the banner says the server can't be reached" ([bool]$o113Banner) $(if ($o113Banner) { $o113Banner.Current.Name })
    $o113Message = Find-Ui -Name $o113Said -OffscreenToo
    Check "offline ($o113Tag): ... and that Home shows what was saved on this PC, and what to do here" ([bool]$o113Message) ''
    $o113Retry = Find-Ui -Name 'Try again' -Type 'Button'
    $o113Win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
    $o113R = if ($o113Retry) { [OffscreenUi]::RectOf($o113Retry) }
    Check "offline ($o113Tag): ... with Try again, drawn inside the window" ($o113R -and $o113R.Width -ge 40 -and $o113R.Height -ge 20 -and $o113R.Left -ge $o113Win.Left -and $o113R.Right -le $o113Win.Right -and $o113R.Top -ge $o113Win.Top) "Try again $o113R, window $o113Win"
    Check "offline ($o113Tag): ... over the saved page: Home still shows its titles, and no other failure" ((Find-Ui -Type 'ListItem' -OffscreenToo) -and -not (Find-Ui -Name "Couldn't load Home" -Contains) -and -not (Find-Ui -Name "Some of Home couldn't be loaded" -Contains)) ''
    Shot "$o113Tag-home-offline-1920"
}
finally {
    O113-Rules @()
}

# the way out: Try again with the server answering
$o113Retry = Find-Ui -Name 'Try again' -Type 'Button'
if ($o113Retry) { [void](Invoke-Element $o113Retry) }
$o113Gone = Wait-Until { if (-not (O113-Banner)) { $true } } -Seconds 20 -PollMs 200
Check "offline ($o113Tag): the server answering again, Try again: the banner goes" ([bool]$o113Gone) ''
