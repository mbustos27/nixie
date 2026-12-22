# 1.20.1's small fixes on screen: a refusal under its switch in Settings (MDBList without a key: nothing outside is asked), "Suggest to a
# friend" in a Jellyfin library card's menu (never chosen here: it writes the clipboard, which the private desktop shares with the PC), and
# at 900 x 600 the Journal's sync line, whole.
#   run-offscreen.ps1 ... -Script wait:1 -Then offscreen\then-1202-small.ps1
# Dot-sourced by drive.ps1: every name here starts with f2.
. (Join-Path $PSScriptRoot 'search-common.ps1')
function f2Cards { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
    Where-Object { -not $_.Current.IsOffscreen -and $_.Current.ClassName -match 'BaseItemDtoCard|EditorialPoster' } | Sort-Object { [OffscreenUi]::RectOf($_).Top }, { [OffscreenUi]::RectOf($_).Left }) }

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); SrSettle 1500

# ---- Suggest to a friend on a library's card
Open-Library 'Movies'
$f2Card = Wait-Until { f2Cards | Select-Object -First 1 } -Seconds 20 -PollMs 200
if ($f2Card) { [void][OffscreenUi]::SetFocus($f2Card); SrSettle 500; Key 0x5D }
$f2Suggest = Wait-Ui -Name 'Suggest to a friend' -Type 'MenuItem' -Seconds 8
Check '1202: a Jellyfin library card''s menu has Suggest to a friend' ([bool]$f2Suggest) $(if ($f2Card) { $f2Card.Current.Name } else { 'no card' })
SrShot "$srTag-1202-card-menu"
Key 0x1B; SrSettle 800

# ---- a refusal under its switch
Open-Nav 'Settings'
$f2Words = 'Add your list and your key here first.'
$f2Switch = Wait-Ui -Name 'Your list from MDBList' -OffscreenToo -Seconds 15
Check '1202: nothing is said while the switch is off' ($f2Switch -and -not (Find-Ui -Name $f2Words -Contains -OffscreenToo)) ''
if ($f2Switch) {
    # the page down until the whole card is in view
    $f2Bottom = 0
    foreach ($f2Pct in 14, 18, 22, 26, 30, 34, 40, 50, 60) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $f2Pct); SrSettle 700
        $f2Bottom = [OffscreenUi]::RectOf($f2Switch).Bottom
        if (-not $f2Switch.Current.IsOffscreen -and $f2Bottom -gt 0 -and $f2Bottom -lt 950) { break }
    }
    $f2Switch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $f2Said = Wait-Ui -Name $f2Words -Contains -Seconds 10
    $f2W = if ($f2Said) { [OffscreenUi]::RectOf($f2Said) }
    Check '1202: turning MDBList on with no key says what to do, on its card, in view' ($f2W -and $f2W.Bottom -lt 1060 -and $f2W.Height -ge 28) "$(if ($f2W) { "$([int]$f2W.Top)..$([int]$f2W.Bottom)" })"
    Check '1202: Narrator has the same words on the switch' ($f2Switch.Current.HelpText -eq $f2Words) "help: '$($f2Switch.Current.HelpText)'"
    Shot "$srTag-1202-mdblist-refused"
    $f2Switch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); SrSettle 1200
    Check '1202: turned off, the words go' (-not (Find-Ui -Name $f2Words -Contains -OffscreenToo)) ''
}

# ---- 900 x 600: the Journal's sync line
[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 900, 600); SrSettle 1200
Open-Nav 'Journal'
$f2Sync = Wait-Until { Find-Ui -Name 'Sync' -Type 'Button' -Contains } -Seconds 15 -PollMs 200
if ($f2Sync) { [void](Invoke-Element $f2Sync) }
$f2Line = Wait-Until { Find-Ui -Name 'dates of plays in other apps are approximate' -Contains -OffscreenToo } -Seconds 20 -PollMs 300
SrSettle 800
$f2Show = Find-Ui -Name 'Show' -Type 'ComboBox'
if ($f2Line) {
    # its rect is what shows of it, so a cut line passes any test of its left edge: whole here, it takes more than one line
    $f2R = [OffscreenUi]::RectOf($f2Line); $f2S = if ($f2Show) { [OffscreenUi]::RectOf($f2Show) }
    Check '1202: at 900 x 600 the Journal''s sync line wraps beside the filters, not cut at its left' ($f2S -and $f2R.Left -ge $f2S.Right -and $f2R.Height -ge 28) "line $([int]$f2R.Left)..$([int]$f2R.Right), $([int]$f2R.Height) px high; Show ends $([int]$f2S.Right)"
} else { Check '1202: at 900 x 600 the Journal''s sync line wraps beside the filters, not cut at its left' $false 'no sync line' }
Shot "$srTag-1202-journal-900"
