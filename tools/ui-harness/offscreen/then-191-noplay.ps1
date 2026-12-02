# Nixie 1.9.1 (leftovers): a Play that nothing can answer (silo profile, FAKESERVER_SILO='{"playback":"nocompat"}' or "unavailable"):
# the player page must say so in words, with a way back, and never sit black. Run after `-Script login,home,library,movie`; dot-sourced
# by drive.ps1; every name starts with np. NIXIE_LAYOUT names the theme for the check names.
$npTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$npAt = Get-Epoch
$npPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
if (-not $npPlay) { Check "191 $npTheme | noplay: the movie page has a Play button" $false; return }
[void](Invoke-Element $npPlay)
Start-Sleep -Seconds 8
Capture-Page 'noplay'
$npText = Find-Ui -Name 'no version' -Contains
$npText2 = Find-Ui -Name 'stream limit' -Contains
$npWords = if ($npText) { $npText.Current.Name } elseif ($npText2) { $npText2.Current.Name } else { '' }
Check "191 $npTheme | noplay: the page says why nothing plays" ([bool]$npWords) $npWords
$npBack = Find-Ui -Name 'Go back' -Type 'Button'
Check "191 $npTheme | noplay: a Go back button is there" ([bool]$npBack)
$npStarting = Find-Ui -Name 'Starting playback' -Contains
Check "191 $npTheme | noplay: not left on Starting playback" (-not $npStarting) $(if ($npStarting) { $npStarting.Current.Name })
$npLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
Say "noplay: middle lit $npLit %"
if ($npBack) { [void](Invoke-Element $npBack); Start-Sleep -Seconds 2 }
$npMovie = Find-Ui -Name 'Play' -Type 'Button' -Contains
Check "191 $npTheme | noplay: Go back returns to the movie page" ([bool]$npMovie)
