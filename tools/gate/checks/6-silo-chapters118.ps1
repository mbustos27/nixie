# The basics gate (Nixie 1.18, Silo first): a native Silo sign-in on the fake server's silo-native profile (never a real server nor the
# local Silo QA server), signed in by 2-silo111-add.ps1 (-Before). The show's episode plays and Silo's chapters (a version's "chapters":
# title, start_seconds) reach the player: the bar's Chapters button counts them (the fake lists 6), Editorial's paused column lists
# them, a click on one seeks and the video stays paused. Dot-sourced by drive.ps1; names start with sc. ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')
$scTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
function SC-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "silo-chapters118 $scTheme | $What" $Ok $Detail }

$scBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
if (-not $scBox) { throw 'no search box' }
[void][OffscreenUi]::SetFocus($scBox)
try { ($scBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($fixture.series.name) } catch { }
Start-Sleep -Milliseconds 600
Key 0x0D
Open-Card $fixture.series.name
SC-Check 'the show''s page opened' ([bool](Wait-ItemPage $fixture.series.name)) $fixture.series.name
$script:page = 'series'
Start-Sleep -Seconds 2
Step-Season $false
$scPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
if (-not $scPlay) { $scPlay = Find-EpisodeRow }
SC-Check 'the season page has Play' ([bool]$scPlay)
[void](Invoke-Element $scPlay)
$script:page = 'player'
$scLit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 40 -PollMs 100
SC-Check 'the video shows' ([bool]$scLit) "$scLit% not black"
Start-Sleep -Seconds 2
Key 0x20; Start-Sleep -Milliseconds 800   # paused, the bars up

$scBtn = Wait-Ui -Id 'ChaptersButton' -Seconds 10
SC-Check 'the Chapters button counts Silo''s chapters (Chapters, 6)' ($scBtn -and $scBtn.Current.Name -eq 'Chapters, 6') $(if ($scBtn) { $scBtn.Current.Name })
$scWin = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
function SC-Rows { @($scWin.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | Where-Object { $_.Current.Name -like 'Go to *' -and -not $_.Current.IsOffscreen }) }
if ($scTheme -eq 'Editorial') {
    $scRows = @(); [void](Wait-Until { $script:scRows2 = @(SC-Rows); if ($script:scRows2.Count -gt 0) { $true } } -Seconds 8 -PollMs 200); $scRows = $script:scRows2
    SC-Check 'Editorial''s paused column lists the 6 chapters' ($scRows.Count -eq 6) "rows $($scRows.Count)"
    if ($scRows.Count -ge 4) {
        $scBefore = (Find-Ui -Id 'ElapsedText').Current.Name
        [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($scRows[3]))
        $scMoved = Wait-Until { if ((Find-Ui -Id 'ElapsedText').Current.Name -ne $scBefore) { $true } } -Seconds 6 -PollMs 200
        SC-Check "a click on a chapter seeks (was $scBefore)" ([bool]$scMoved)
    }
}
Shot "silo-chapters118-$scTheme"
Key 0x1B; Start-Sleep -Seconds 2
Test-SiloZeroCompat "silo-chapters118-$scTheme"
