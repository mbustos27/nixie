# Nixie 1.16 (memory limiter): Settings' "Memory limit" card. Run after the step nav:Settings. Scrolls the card into view, checks
# that it is there with its Narrator name and says what the limit is on this PC, and takes a screenshot.
#   run-offscreen.ps1 ... -Script home,nav:Settings -Then offscreen\then-mem-settings.ps1
# Dot-sourced by drive.ps1: every name here starts with ms.

$msBox = Find-Ui -Name 'Memory limit' -OffscreenToo
Check 'memory limit: the card is on Settings with its name' ([bool]$msBox) 'Memory limit'
if ($msBox) {
    # the Memory group sits above Updates and About: the page to its end, then back up until the card is whole in view
    foreach ($msPct in 100, 90, 80) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $msPct)
        Start-Sleep -Milliseconds 900
        Shot "memory-limit-at-$msPct"
    }
}
$msDetail = Find-Ui -Name 'The limit on this PC' -Contains -OffscreenToo
Check 'memory limit: its line says what the limit is on this PC and what Nixie holds' ([bool]$msDetail) $(if ($msDetail) { $msDetail.Current.Name } else { 'no line found' })

# Nixie 1.17: the Video buffer card beside it, its Narrator name, and that its line says when it applies.
$msBuf = Find-Ui -Name 'Video buffer' -OffscreenToo
Check 'video buffer: the card is on Settings with its name' ([bool]$msBuf) 'Video buffer'
$msBufLine = Find-Ui -Name 'Applies to the next video' -Contains -OffscreenToo
Check 'video buffer: its line says it applies to the next video' ([bool]$msBufLine) $(if ($msBufLine) { $msBufLine.Current.Name } else { 'no line found' })
