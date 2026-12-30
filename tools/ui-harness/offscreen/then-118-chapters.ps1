# Nixie 1.18 (chapters): Editorial's paused chapter column and Drive-in's chapter bulbs, in the layout theme NIXIE_LAYOUT names.
#   $env:NIXIE_LAYOUT='<Classic|DriveIn|Cinematic|Editorial>'
#   run-offscreen.ps1 ... -Script season,play -Setting LayoutTheme=Editorial -Then offscreen\then-118-chapters.ps1
# Dot-sourced by drive.ps1 after the play step (FluentFin's controls; paused, the bars up). Every name here starts with Ch118.
# The fake server's item has 6 chapters (fakeserver\library.py). ASCII only.
$chTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$chN = if ($env:FAKE_CHAPTERS -match '^\d+$' -and [int]$env:FAKE_CHAPTERS -gt 6) { [int]$env:FAKE_CHAPTERS } else { 6 }
function Ch118-Rows([switch]$All) {
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    if (-not $win) { return @() }
    @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
        Where-Object { $_.Current.Name -like 'Go to *' -and ($All -or -not $_.Current.IsOffscreen) })
}
function Ch118-Elapsed { $e = Find-Ui -Id 'ElapsedText'; if ($e) { $e.Current.Name } else { '' } }

Say "then-118-chapters: theme $chTheme"
$chButton = Wait-Ui -Id 'ChaptersButton' -Seconds 10
Check "118 $chTheme | the bar's Chapters button counts the chapters (Chapters, $chN)" ($chButton -and $chButton.Current.Name -eq "Chapters, $chN") $(if ($chButton) { $chButton.Current.Name })

if ($chTheme -eq 'Editorial') {
    # paused with the bars up (the play step leaves it so): the column is there
    $rows = @(); [void](Wait-Until { $script:chRows = @(Ch118-Rows); if ($script:chRows.Count -gt 0) { $true } } -Seconds 8 -PollMs 200); $rows = $script:chRows
    $allRows = @(Ch118-Rows -All)
    Check "118 $chTheme | paused: the column lists every chapter ($chN buttons named 'Go to ...', in the tree)" ($allRows.Count -eq $chN) "all $($allRows.Count) shown $($rows.Count)"
    if ($chN -gt 6) {
        # a real-shape item: the column scrolls, stays clear of the bars, and the last chapter is reachable by keyboard
        $win = [OffscreenUi]::RectOf([System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd))
        $seekTop = ([OffscreenUi]::RectOf((Find-Ui -Id 'SeekBar'))).Top
        Check "118 $chTheme | $chN chapters: the column shows some, not all (it scrolls)" ($rows.Count -ge 5 -and $rows.Count -lt $chN) "shown $($rows.Count)"
        Check "118 $chTheme | every shown row is clear of the seek bar and inside the window" (@($rows | Where-Object { $q = [OffscreenUi]::RectOf($_); $q.Bottom -gt $seekTop -or $q.Right -gt $win.Right }).Count -eq 0)
        $lastRow = $allRows[-1]
        # by keyboard, as a user: Tab through the column from its first chapter to its last (focus scrolls each into view)
        [void][OffscreenUi]::SetFocus($allRows[0]); Start-Sleep -Milliseconds 300
        for ($i = 1; $i -lt $chN; $i++) { Key 0x09; Start-Sleep -Milliseconds 80 }
        Start-Sleep -Milliseconds 500
        $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
        Check "118 $chTheme | Tab from the first chapter reaches the last, scrolled into view" ((-not $lastRow.Current.IsOffscreen) -and $f -match 'Go to ') "offscreen $($lastRow.Current.IsOffscreen) focus $f"
        Shot "118-column24-$chTheme"
        $chBefore = Ch118-Elapsed
        [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($lastRow))
        $moved = Wait-Until { if ((Ch118-Elapsed) -ne $chBefore) { $true } } -Seconds 6 -PollMs 200
        Check "118 $chTheme | choosing the last chapter seeks there (was $chBefore, now $(Ch118-Elapsed))" ([bool]$moved)
    }
    elseif ($rows.Count -eq 6) {
        Check "118 $chTheme | the chapter playing is named so for Narrator ('..., playing now')" (@($rows | Where-Object { $_.Current.Name -like '*playing now' }).Count -eq 1) (($rows | ForEach-Object { $_.Current.Name }) -join ' | ')
        $player = [OffscreenUi]::RectOf((Find-Ui -Id 'SeekBar'))
        $last = [OffscreenUi]::RectOf($rows[5]); $first = [OffscreenUi]::RectOf($rows[0])
        $win = [OffscreenUi]::RectOf([System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd))
        Check "118 $chTheme | the first chapter is inside the window and clear of the seek bar" ($first.Left -ge $win.Left -and $first.Right -le $win.Right -and $first.Bottom -le $player.Top) "first $first seek $player win $win"
        Check "118 $chTheme | the rows do not overlap each other" ((0..4 | Where-Object { [OffscreenUi]::RectOf($rows[$_]).Bottom -gt [OffscreenUi]::RectOf($rows[$_ + 1]).Top + 1 }).Count -eq 0)
        Shot "118-column-$chTheme"

        # mouse first: a click goes to that chapter, the video stays paused, the column stays
        $chBefore = Ch118-Elapsed
        [OffscreenUi]::InvokeAsync([OffscreenUi]::InvokePatternOf($rows[3]))
        $moved = Wait-Until { if ((Ch118-Elapsed) -ne $chBefore) { $true } } -Seconds 6 -PollMs 200
        Check "118 $chTheme | a click on a chapter seeks there (was $chBefore, now $(Ch118-Elapsed))" ([bool]$moved)
        Check "118 $chTheme | still paused after the seek: the column stays" (@(Ch118-Rows).Count -eq 6)

        # keyboard: Tab-reached button, Enter chooses; Space then plays at once and takes the column away with the keyboard on the player
        [void][OffscreenUi]::SetFocus($rows[1])
        Start-Sleep -Milliseconds 300
        Key 0x20; Start-Sleep -Milliseconds 700
        Check "118 $chTheme | Space on a chapter button plays (the column goes)" (@(Ch118-Rows).Count -eq 0) "rows $(@(Ch118-Rows).Count)"
        $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
        Check "118 $chTheme | the keyboard is not left in the hidden column" ($f -notmatch 'Go to ') "$f"
        Key 0x20; Start-Sleep -Milliseconds 700
        Check "118 $chTheme | Space again pauses: the column is back" (@(Ch118-Rows).Count -eq 6) "rows $(@(Ch118-Rows).Count)"
    }
}
else {
    Check "118 $chTheme | no chapter column outside Editorial" (@(Ch118-Rows).Count -eq 0) "rows $(@(Ch118-Rows).Count)"
    Shot "118-bar-$chTheme"
}
