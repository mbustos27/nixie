# Nixie 1.23.11: play, leave the player, back on the season page, many times. 1.23.10's package check lost one run in its Mpv
# scenario (mpv's own controls): Nixie.exe ended 0xC0000005 about half a second after mpv's q stopped playback and the app
# went back to the season page, and the same files passed before and after. This repeats that path and, when Nixie is gone,
# fails with what Windows and .NET wrote about the crash (crash.txt, crash-evidence.ps1).
#   run-offscreen.ps1 -Script season -NoA11y -Then <this> -Setting MpvPlayerControls=Mpv   (or Nixie's own controls, the default)
#   MPV_LEAVE_ROUNDS  how many rounds (default 5; 100 to look for a rare crash: about a quarter of an hour)
#   MPV_LEAVE_QUIET=1 no UI Automation search for 2 s after leaving (the usual run asks every 150 ms, as the leave step does):
#                     tells a fault the searches cause from one the page's return causes
# Each round: the episode's row is invoked, the video shows, a dwell of 0.5 to 3 s, then mpv's q in mpv's window (mpv's
# controls) or the Back key (Nixie's), the season page's episode row is there again, and a wait of 0.3 to 2.5 s.
$lsRounds = if ($env:MPV_LEAVE_ROUNDS) { [int]$env:MPV_LEAVE_ROUNDS } else { 5 }
$lsQuiet = $env:MPV_LEAVE_QUIET -eq '1'
$lsDwell = @(500, 1500, 3000, 800)
$lsAfter = @(300, 1000, 2500, 600, 1500)
# a mark in the fake server's request log, not the PC's clock: Windows may step the clock back in the middle of a run
$lsBegan = Get-Mark
$lsDone = 0
$lsWhere = 'before the first round'
if ($script:page -ne 'season') { Step-Season $false }
Say "leavestress: $lsRounds rounds, player controls $PlayerControls$(if ($lsQuiet) { ', no UI Automation search for 2 s after leaving' })"
for ($lsI = 0; $lsI -lt $lsRounds; $lsI++) {
    try {
        $lsWhere = 'finding the episode''s row'
        $lsRow = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 150
        if (-not $lsRow) { throw 'the season page shows no row for the episode' }
        $lsWhere = 'starting playback'
        [void](Invoke-Element $lsRow)
        $lsLit = if ($PlayerControls -eq 'Mpv') { Wait-Until { $v = [OffscreenUi]::VideoLit($script:hwnd, $script:ui.Id); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 50 }
        else { Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 50 }
        if (-not $lsLit) { throw 'no video within 60 s' }
        Start-Sleep -Milliseconds $lsDwell[$lsI % $lsDwell.Count]
        $lsWhere = 'leaving the player'
        if ($PlayerControls -eq 'Mpv') { Send-PlayerKey 0x51 'q' } else { Key 0xA6 }
        if ($lsQuiet) { Start-Sleep -Seconds 2 }
        $lsWhere = 'back on the season page'
        $lsBack = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 150
        if (-not $lsBack -and $PlayerControls -eq 'FluentFin') {
            # the Back key went nowhere (the controls had hidden and taken the keyboard with them): their Back button
            $lsButton = Find-Ui -Id 'BackButton'
            if ($lsButton) { [void](Invoke-Element $lsButton); $lsBack = Wait-Until { Find-EpisodeRow } -Seconds 15 -PollMs 150 }
        }
        if (-not $lsBack) { throw 'the season page did not come back within 20 s' }
        Start-Sleep -Milliseconds $lsAfter[$lsI % $lsAfter.Count]
        $lsWhere = 'after the wait on the season page'
        $script:ui.Refresh()
        if ($script:ui.HasExited) { throw 'Nixie is gone' }
        $lsDone++
        if ($lsDone % 10 -eq 0) { Say "leavestress: $lsDone of $lsRounds rounds" }
    }
    catch {
        # Windows Error Reporting holds a crashed process for a few seconds before it ends: wait for the end, then read what was kept
        $lsWhy = $_.Exception.Message
        $lsGone = try { $script:ui.WaitForExit(15000) } catch { $false }
        if (-not $lsGone) { throw "leavestress: round $($lsI + 1), ${lsWhere}: $lsWhy (Nixie is still running)" }
        $lsCode = try { $script:ui.ExitCode } catch { $null }
        Check "leavestress: Nixie is still running after round $($lsI + 1) of $lsRounds" $false "it ended $lsWhere ($lsWhy): exit code $(Get-ExitDetail $script:ui $lsCode)"
        throw "leavestress: Nixie ended in round $($lsI + 1) of $lsRounds, $lsWhere"
    }
}
$script:page = 'season'
Check "leavestress: $lsRounds rounds of play, leave and back on the season page, Nixie still running" ($lsDone -eq $lsRounds) "$lsDone rounds, player controls $PlayerControls$(if ($lsQuiet) { ', quiet after leaving' })"
# one Stopped for every Playing, from the backend alone (with the mpv player nothing else reports playback). With mpv's
# controls every round plays (mpv's own window showed the video); with Nixie's the sign that the video shows is approximate,
# so a round with a short dwell can leave before playback began: no Playing then, and no Stopped
$lsReports = {
    $r = @(Get-Requests $lsBegan | Where-Object { $_.route -in 'report-playing', 'report-stopped' })
    [pscustomobject]@{ Playing = @($r | Where-Object { $_.route -eq 'report-playing' }); Stopped = @($r | Where-Object { $_.route -eq 'report-stopped' }) }
}
$lsWanted = if ($PlayerControls -eq 'Mpv') { $lsRounds } else { 1 }
# the last round's reports can still be on their way (a slow runner): wait for the state the check wants, every wanted Playing
# in and a Stopped for each, for up to 90 s; only a report that never comes fails it
$lsSeen = Wait-Until { $r = & $lsReports; if ($r.Playing.Count -ge $lsWanted -and $r.Stopped.Count -eq $r.Playing.Count) { $r } } -Seconds 90 -PollMs 500
if (-not $lsSeen) { $lsSeen = & $lsReports }
$lsFrom = @($lsSeen.Playing + $lsSeen.Stopped | ForEach-Object { Get-Origin $_ } | Sort-Object -Unique)
Check 'leavestress: one Stopped for every Playing, by the backend' ($lsSeen.Stopped.Count -eq $lsSeen.Playing.Count -and $lsSeen.Playing.Count -ge $lsWanted -and ($lsFrom -join ',') -eq 'backend') `
    "$($lsSeen.Playing.Count) Playing and $($lsSeen.Stopped.Count) Stopped in $lsRounds rounds, from: $(if ($lsFrom) { $lsFrom -join ', ' } else { 'nobody' })"
