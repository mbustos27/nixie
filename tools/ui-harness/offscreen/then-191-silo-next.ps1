# Nixie 1.9.1 (leftovers): next episode and the subtitle choice against the local Silo QA server (NIXIE_QA_UPSTREAM; after
# `-Script login,home,series`: this picks Season 1 and presses Play): the Next media key starts the second episode, each start reports Playing by the backend only,
# PlaybackInfo is answered 200 for both, and the subtitle/audio indexes each PlaybackInfo asked for are logged (Say). Names start with sn.
# (1.10, the gate's Silo profile: the season picked already is named "Season 1, current season", as Drive-in's is on the fake)
$snS1 = Wait-Until { $b = Find-Ui -Name 'Season 1' -Type 'Button'; if (-not $b) { $b = Find-Ui -Name 'Season 1, ' -Type 'Button' -Contains }; $b } -Seconds 10 -PollMs 150
if ($snS1) { [void](Invoke-Element $snS1); Start-Sleep -Seconds 3 }
Check 'silo next: Season 1 picked' ([bool]$snS1)
$snAt = Get-Epoch
$snPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
if ($snPlay) { [void](Invoke-Element $snPlay) }
$snFirst = Wait-Until { @(Get-Requests $snAt | Where-Object { $_.route -eq 'report-playing' }) | Select-Object -First 1 } -Seconds 40 -PollMs 300
Check 'silo next: the first episode reports Playing' ([bool]$snFirst)
Start-Sleep -Seconds 4
Key 0xB0   # Next (the media key, to the window the keyboard is in)
$snTwo = Wait-Until { $p = @(Get-Requests $snAt | Where-Object { $_.route -eq 'report-playing' }); if ($p.Count -ge 2) { $p } } -Seconds 40 -PollMs 300
Check 'silo next: the Next key starts the second episode (a second Playing)' ([bool]$snTwo)
Start-Sleep -Seconds 3
$snAll = @(Get-Requests $snAt)
$snInfo = @($snAll | Where-Object { $_.route -eq 'playbackinfo' -or $_.path -like '*PlaybackInfo*' })
Say ("silo next: {0} PlaybackInfo request(s), statuses {1}" -f $snInfo.Count, ((($snInfo | ForEach-Object { $_.status }) | Sort-Object -Unique) -join ','))
foreach ($i in $snInfo) { Say ("silo next: PlaybackInfo audio={0} subtitle={1}" -f $i.query.audiostreamindex, $i.query.subtitlestreamindex) }
Check 'silo next: no PlaybackInfo or report was refused' (-not @($snAll | Where-Object { ($_.route -like 'report-*' -or $_.path -like '*PlaybackInfo*') -and $_.status -ge 400 }))
Check 'silo next: playing reports came from the backend only' (@($snTwo | ForEach-Object { Get-Origin $_ } | Sort-Object -Unique) -join ',' -eq 'backend')
Capture-Page 'silo-next'
