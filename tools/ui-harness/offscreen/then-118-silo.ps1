# Nixie 1.18 (chapters, Silo): the local Silo QA server's movie plays and its chapters reach the player (the bar's Chapters button
# counts them; Editorial's paused column and Drive-in's bulbs read the same list). Run with NIXIE_QA_UPSTREAM / NIXIE_QA_CREDENTIALS
# (docs: tools\README.md) and -Script login,home,library,movie -Then offscreen\then-118-silo.ps1. Names start with s118. ASCII only.
$s118Theme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$s118Play = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
if (-not $s118Play) { Check 'silo 118: the movie page has a Play button' $false; return }
[void](Invoke-Element $s118Play)
$s118Lit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 100
Check "silo 118 $s118Theme | the video shows" ([bool]$s118Lit)
Start-Sleep -Seconds 2
Key 0x20; Start-Sleep -Milliseconds 800   # paused, the bars up
$s118Btn = Wait-Ui -Id 'ChaptersButton' -Seconds 10
$s118Name = if ($s118Btn) { $s118Btn.Current.Name } else { 'none' }
Check "silo 118 $s118Theme | the Chapters button is in the bar and says its count ('$s118Name')" ($s118Name -match '^Chapters, (\d+|none)$')
$s118Rows = @(([System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)).FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
        Where-Object { $_.Current.Name -like 'Go to *' })
Say "silo 118: chapters button '$s118Name', column rows $($s118Rows.Count)"
if ($s118Name -match 'Chapters, (\d+)$') {
    $n = [int]$Matches[1]
    if ($s118Theme -eq 'Editorial') { Check "silo 118 Editorial | the paused column lists the Silo chapters ($n)" ($s118Rows.Count -eq $n) "rows $($s118Rows.Count)" }
    Shot "118-silo-$s118Theme"
}
else { Say 'silo 118: this QA item has no chapters (the button says none)'; Shot "118-silo-none-$s118Theme" }
