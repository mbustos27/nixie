# Nixie 1.21: the player's Subtitle tools, in the layout theme NIXIE_LAYOUT names. Against the fake server only.
#   $env:NIXIE_LAYOUT='<Classic|DriveIn|Cinematic|Editorial>'; $env:FAKESERVER_SUBTITLE_SEARCH='1'
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Then offscreen\then-121-subsync.ps1
# On Silo: NIXIE_FAKE_PROFILE=silo-native, -Script wait:1 -Before tools\gate\checks\2-silo111-add.ps1 (it opens and plays the episode).
# The menu's button opens the panel with the keyboard on "I hear it"; the track's own lines are listed; a picked line sets the
# delay; Reset takes it back; the search lists the best match first (on Silo: the words that say it isn't available); Esc closes.
# The video is paused, so the position a press takes stands still. Names start with ST / st. ASCII only.

$stTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$stSilo = "$env:NIXIE_FAKE_PROFILE" -like 'silo*'
$stTag = if ($stSilo) { "$stTheme-silo" } else { $stTheme }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function ST-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "121 $stTag | $What" $Ok $Detail }
function ST-Focus { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { $f = $f | ConvertFrom-Json; "$($f.type) '$($f.name)' $($f.automationId)" } else { 'nothing' } }
function ST-Items([string]$List) {
    $l = Find-Ui -Id $List
    if (-not $l) { return @() }
    @($l.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))))
}
function ST-Text([string]$Id) { $t = Find-Ui -Id $Id; if ($t) { $t.Current.Name } else { '' } }

if ($stSilo) {
    . (Join-Path $PSScriptRoot '..\..\gate\checks\silo111-common.ps1')
    $stBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
    [void][OffscreenUi]::SetFocus($stBox)
    try { ($stBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($fixture.series.name) } catch { }
    Start-Sleep -Milliseconds 600
    Key 0x0D
    Open-Card $fixture.series.name
    ST-Check 'the show''s page opened' ([bool](Wait-ItemPage $fixture.series.name)) $fixture.series.name
    $script:page = 'series'
    Start-Sleep -Seconds 2
    Step-Season $false
    $stPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
    if (-not $stPlay) { $stPlay = Find-EpisodeRow }
    [void](Invoke-Element $stPlay)
    $script:page = 'player'
    $stPause = Wait-Ui -Id 'PlayPauseButton' -Seconds 60 -PollMs 50
    Start-Sleep -Seconds 3
    [void](Invoke-Element $stPause)
    [void][OffscreenUi]::SetFocus($stPause)
}
Start-Sleep -Seconds 1
Key 0x43   # C: subtitles on
Start-Sleep -Seconds 2

$stTracks = Wait-Ui -Id 'TracksButton' -Seconds 10
ST-Check 'the Audio and subtitles button is there' ([bool]$stTracks)
[void](Invoke-Element $stTracks)
$stButton = Wait-Ui -Id 'SubtitleToolsButton' -Seconds 8
ST-Check 'its menu has Subtitle tools' ([bool]$stButton)
Start-Sleep -Milliseconds 700
$stDelayReset = Find-Ui -Id 'SubtitleDelayReset' -OffscreenToo
if ($stDelayReset) { ST-Check 'the menu shows its delay Reset whole' (-not $stDelayReset.Current.IsOffscreen -and $stDelayReset.Current.BoundingRectangle.Width -ge 32) "$($stDelayReset.Current.BoundingRectangle)" }
Shot "121-menu-$stTag"
if (-not $stButton) { return }
[void](Invoke-Element $stButton)
$stHeard = Wait-Ui -Id 'HeardButton' -Seconds 8
ST-Check 'the panel opens' ([bool]$stHeard)
if (-not $stHeard) { Shot "121-no-panel-$stTag"; return }
Start-Sleep -Milliseconds 900
$stAt = ST-Focus
ST-Check 'the keyboard starts on I hear it' ($stAt -match 'HeardButton') $stAt
Shot "121-open-$stTag"

# heard, by keyboard; then the lines of the track
Key 0x20
$stLines = Wait-Until { $l = @(ST-Items 'LinesList'); if ($l.Count) { , $l } } -Seconds 15 -PollMs 200
$stLines = @($stLines | Where-Object { $_ })
ST-Check 'Space on I hear it lists the lines around it, from the track''s own text' ($stLines.Count -ge 3 -and $stLines[0].Current.Name -match '^\d+:\d\d, \[') "$($stLines.Count): $(if ($stLines.Count) { $stLines[0].Current.Name })"
$stPanel = Find-Ui -Id 'SubtitleTools'
$stPlayPause = Find-Ui -Id 'PlayPauseButton'
if ($stPanel -and $stPlayPause) {
    $stA = $stPanel.Current.BoundingRectangle; $stB = $stPlayPause.Current.BoundingRectangle
    ST-Check 'the panel stays clear of Play/Pause' (-not $stA.IntersectsWith($stB)) "$stA / $stB"
}
Shot "121-lines-$stTag"
if ($stLines.Count -ge 3) {
    # the list opens around the press, so what is on screen is near it; an item scrolled away can't be asked where it is
    $stPick = @($stLines | Where-Object { -not $_.Current.IsOffscreen })[1]
    ST-Check 'the lines are the track''s that is showing (English)' ($stPick.Current.Name -match '\[English\]') $stPick.Current.Name
    [void](Invoke-Element $stPick)
    $stSaid = Wait-Until { $t = ST-Text 'SyncText'; if ($t -match '^In sync here') { $t } } -Seconds 6 -PollMs 150
    ST-Check 'a picked line sets the delay and says so' ([bool]$stSaid) (ST-Text 'SyncText')
    ST-Check 'the timing shows it' ((ST-Text 'TimingText') -match '[1-9]') (ST-Text 'TimingText')
    Start-Sleep -Milliseconds 800
    Shot "121-synced-$stTag"
    [void](Invoke-Element (Find-Ui -Id 'ResetTimingButton'))
    $stReset = Wait-Until { $t = ST-Text 'TimingText'; if ($t -notmatch '[1-9]') { $true } } -Seconds 4 -PollMs 150
    ST-Check 'Reset timing takes it back' ([bool]$stReset) (ST-Text 'TimingText')
}

if ($stSilo) {
    ST-Check 'on Silo the search says it is not available' ((ST-Text 'FindUnavailableText') -match 'Not available on Silo') (ST-Text 'FindUnavailableText')
    ST-Check 'and has no Search button' (-not (Find-Ui -Id 'FindButton'))
    Test-SiloZeroCompat "121 $stTag"
}
else {
    [void](Invoke-Element (Find-Ui -Id 'FindButton'))
    $stFound = @(Wait-Until { $l = @(ST-Items 'FoundList'); if ($l.Count) { , $l } } -Seconds 15 -PollMs 200 | Where-Object { $_ })
    $stNames = @($stFound | ForEach-Object { $_.Current.Name })
    ST-Check 'the search lists the best match first, the machine''s last' ($stNames.Count -eq 3 -and $stNames[0] -match 'Made for this file' -and $stNames[2] -match 'Machine') ($stNames -join ' | ')
    if ($stFound.Count) {
        try { ($stFound[$stFound.Count - 1].GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)).ScrollIntoView() } catch { }
    }
    Start-Sleep -Milliseconds 800
    Shot "121-found-$stTag"
}

[void][OffscreenUi]::SetFocus((Find-Ui -Id 'HeardButton'))
Start-Sleep -Milliseconds 300
Key 0x1B
$stGone = Wait-Until { if (-not (Find-Ui -Id 'HeardButton')) { $true } } -Seconds 6 -PollMs 150
ST-Check 'Esc closes the panel' ([bool]$stGone)
Start-Sleep -Milliseconds 400
$stAt = ST-Focus
ST-Check 'the keyboard is back in the player' ($stAt -notmatch 'nothing|TitleBar|Minimize|Close Nixie') $stAt
