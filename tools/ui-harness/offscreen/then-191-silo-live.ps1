# Nixie 1.9.1 (silo): playback against the local Silo QA server (run-offscreen with NIXIE_QA_UPSTREAM, after `-Script login,home,library,movie`):
# Play on the movie page, the video shows, a seek (the Right key), progress reports by the backend only, the Back key leaves with one
# Stopped, and Home then lists the film under Continue Watching (Silo kept its place: /UserItems/Resume). Dot-sourced by drive.ps1:
# every name here starts with sl.
$slAt = Get-Epoch
$slPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
if (-not $slPlay) { Check 'silo: the movie page has a Play button' $false; return }
[void](Invoke-Element $slPlay)
$slLit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 100
Check 'silo: the video shows' ([bool]$slLit) "$slLit% not black"
$slPlaying = Wait-Until { @(Get-Requests $slAt | Where-Object { $_.route -eq 'report-playing' }) | Select-Object -First 1 } -Seconds 20 -PollMs 200
Check 'silo: Playing reported by the backend only' ($slPlaying -and (Get-Origin $slPlaying) -eq 'backend') "origin: $(if ($slPlaying) { Get-Origin $slPlaying } else { 'nobody' })"
Start-Sleep -Seconds 3
Send-PlayerKey 0x27 ([char]0)   # Right: a seek
Start-Sleep -Seconds 4
$slReports = @(Get-Requests $slAt | Where-Object { $_.route -like 'report-*' })
$slProgress = @($slReports | Where-Object { $_.route -eq 'report-progress' })
Check 'silo: progress reports sent (by the backend only)' ($slProgress.Count -ge 1 -and @($slProgress | ForEach-Object { Get-Origin $_ } | Sort-Object -Unique) -join ',' -eq 'backend') "$($slProgress.Count) progress, statuses: $((@($slReports | ForEach-Object { $_.status }) | Sort-Object -Unique) -join ',')"
Check 'silo: no report was refused (4xx/5xx)' (-not @($slReports | Where-Object { $_.status -ge 400 })) (($slReports | Where-Object { $_.status -ge 400 } | ForEach-Object { "$($_.route) $($_.status)" }) -join '; ')
$slLeave = Get-Epoch
Key 0xA6
$slStopped = Wait-Until { @(Get-Requests $slLeave | Where-Object { $_.route -eq 'report-stopped' }) | Select-Object -First 1 } -Seconds 20 -PollMs 200
Check 'silo: Stopped reported once by the backend' ($slStopped -and (Get-Origin $slStopped) -eq 'backend' -and $slStopped.status -lt 300) "status $(if ($slStopped) { $slStopped.status } else { 'none' })"
Start-Sleep -Seconds 2
Open-Nav 'Home'
$slName = $fixture.movie.name
$slRow = Wait-Until { $c = Find-Ui -Name $slName -Contains; if ($c) { $c } } -Seconds 20 -PollMs 300
Capture-Page 'silo-home-after'
Check "silo: Home lists '$slName' after the stop (Continue Watching from Silo's resume)" ([bool]$slRow)
$slRes = @(Get-Requests $slLeave | Where-Object { $_.route -eq 'resume' } | Select-Object -First 1)
Check 'silo: Resume answered' ($slRes.Count -eq 1 -and $slRes[0].status -eq 200) "status $(if ($slRes) { $slRes[0].status })"
