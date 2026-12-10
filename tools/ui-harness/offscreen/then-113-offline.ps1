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

# Nixie 1.14.1 (BH-1141-M1): Back to a kept Home refreshes it behind, and the bar follows that refresh as it follows R. A resume
# point moved as from another device while a film is open (the fake's /__harness/position: the app hears UserDataChanged) makes the
# kept Home stale, so Back refreshes it. Offline, Back says the server can't be reached in a first load's words (1.7.4 to 1.14.0:
# no banner). Recovered (the banner R put up, the server answering again), Back takes the bar away (it stayed, empty, with only
# Try again).
$o113Film = $fixture.movie
$o113Seconds = 600
function O113-ToFilm {
    $script:o113Seconds += 60
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $o113Film.id; seconds = $script:o113Seconds })
    Start-Sleep -Seconds 2
    Open-Card $o113Film.name
    [bool](Wait-ItemPage $o113Film.name 15)
}
function O113-StaleBack {
    $script:o113Seconds += 60
    [void](Invoke-Server '/__harness/position' 'POST' @{ id = $o113Film.id; seconds = $script:o113Seconds })   # Home kept stale
    Start-Sleep -Seconds 1
    $script:o113Mark = Get-Mark
    Key 0xA6   # the Back key
    [bool](Wait-Until { Find-Ui -Name 'See all New films' -OffscreenToo } -Seconds 15 -PollMs 200)
}
function O113-Asked { @(Get-Requests $script:o113Mark | Where-Object { (Get-Origin $_) -eq 'ui' -and $_.path -match '/UserItems/Resume$|/Shows/NextUp$' }).Count }

try {
    $o113Film1 = O113-ToFilm
    O113-Rules @(@('/UserItems/Resume', 'status:511'), @('/Shows/NextUp', 'status:511'))
    $o113Home1 = O113-StaleBack
    $o113BackBanner = Wait-Until { O113-Banner } -Seconds 20 -PollMs 200
    $o113BackSaid = Find-Ui -Name $o113Said -OffscreenToo
    Check "offline ($o113Tag): Back to Home with no answer (refreshed behind): the banner says the server can't be reached, in a first load's words" ($o113Film1 -and $o113Home1 -and [bool]$o113BackBanner -and [bool]$o113BackSaid) `
        "film page $o113Film1; Home again $o113Home1; banner $(if ($o113BackBanner) { $o113BackBanner.Current.Name } else { 'none' }); words $([bool]$o113BackSaid); Continue watching and Up next asked behind $(O113-Asked)"
    Shot "$o113Tag-home-offline-back-1920"

    # the way back: the banner R puts up, the server answering again, a film and Back
    Key 0x52
    [void](Wait-Until { O113-Banner } -Seconds 20 -PollMs 200)
    O113-Rules @()
    $o113Film2 = O113-ToFilm
    $o113Home2 = O113-StaleBack
    $o113Closed = Wait-Until { if (-not (O113-Banner) -and -not (Find-Ui -Name 'Try again' -Type 'Button')) { $true } } -Seconds 20 -PollMs 200
    Check "offline ($o113Tag): the server answering again, Back to Home takes the bar away (no empty bar with only Try again)" ($o113Film2 -and $o113Home2 -and [bool]$o113Closed -and (Find-Ui -Type 'ListItem' -OffscreenToo)) `
        "film page $o113Film2; Home again $o113Home2; Try again $([bool](Find-Ui -Name 'Try again' -Type 'Button')); banner $([bool](O113-Banner)); asked behind $(O113-Asked)"
    Shot "$o113Tag-home-recovered-back-1920"
}
finally {
    O113-Rules @()
}
