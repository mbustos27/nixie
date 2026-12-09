# Nixie 1.12.2 (the play stream's review, Major 1): the next episode can't play, after the first one did. After `-Script login,home,series`
# on the silo fake: Season 1's Play, the first episode plays; then the fake refuses every PlaybackInfo (POST /__harness/silo
# {"playback": "nocompat"}) and the Next media key starts the second episode. With the backend's state samples slow while a start
# opens (NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS, run_backend.py) the second episode fails before any "opening" of it goes out: the
# backend sends ended, error, then state "error" naming it. The page counted the first episode as played and showed the error only
# as an 8-second notice over a black page. Now: the words with Go back within 8 s, never a black page, still there after the notice
# would have gone (10 s), the keyboard on Go back, and Go back returns to the show's page. Dot-sourced by drive.ps1; names start with nx.
$nxTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }
$nxLimit = 8

function Nx-Words {
    $e = Find-Ui -Name 'no version' -Contains
    if ($e) { $e.Current.Name } else { '' }
}
# what the page shows now: 'words' (with its Go back: a start failure), 'notice' (the words, no Go back: the old 8-second notice),
# 'controls' (the player's bar), 'black' (none of them)
function Nx-Look {
    $words = Nx-Words
    $back = [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back')
    if ($words -and $back) { return 'words' }
    if ($words) { return 'notice' }
    if (Find-Ui -Id 'PlayPauseButton' -Type 'Button') { return 'controls' }
    'black'
}

$nxS1 = Wait-Until { $b = Find-Ui -Name 'Season 1' -Type 'Button'; if (-not $b) { $b = Find-Ui -Name 'Season 1, ' -Type 'Button' -Contains }; $b } -Seconds 10 -PollMs 150
if ($nxS1) { [void](Invoke-Element $nxS1); Start-Sleep -Seconds 3 }
Check "1122 $nxTheme | noplay next: Season 1 picked" ([bool]$nxS1)
$nxAt = Get-Epoch
$nxPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
if (-not $nxPlay) { Check "1122 $nxTheme | noplay next: the show's page has a Play button" $false; return }
[void](Invoke-Element $nxPlay)
$nxFirst = Wait-Until { @(Get-Requests $nxAt | Where-Object { $_.route -eq 'report-playing' }) | Select-Object -First 1 } -Seconds 40 -PollMs 300
$nxBar = Wait-Ui -Id 'PlayPauseButton' -Type 'Button' -Seconds 15
Check "1122 $nxTheme | noplay next: the first episode plays (Playing reported, the player's bar shown)" ([bool]$nxFirst -and [bool]$nxBar)
if (-not ($nxFirst -and $nxBar)) { return }
Start-Sleep -Seconds 3

[void](Invoke-Server '/__harness/silo' 'POST' @{ playback = 'nocompat' })
$nxFrom = Get-Epoch
Key 0xB0   # Next (the media key, to the window the keyboard is in)
$nxSeen = New-Object System.Collections.ArrayList
$nxLast = ''; $nxBlackRun = 0; $nxBlack = $false; $nxWordsAt = $null
while (((Get-Epoch) - $nxFrom) -lt $nxLimit) {
    $l = Nx-Look
    if ($l -ne $nxLast) { [void]$nxSeen.Add(('{0}@{1:0.0}s' -f $l, ((Get-Epoch) - $nxFrom))); $nxLast = $l }
    if ($l -eq 'black') { $nxBlackRun++; if ($nxBlackRun -ge 2) { $nxBlack = $true } } else { $nxBlackRun = 0 }
    if ($l -eq 'words') { $nxWordsAt = (Get-Epoch) - $nxFrom; break }
    Start-Sleep -Milliseconds 120
}
$nxSeenText = $nxSeen -join ' > '
Say "noplay next: what the page showed from the Next key: $nxSeenText"
$nxInfo = @(Get-Requests $nxFrom | Where-Object { $_.route -eq 'playbackinfo' -or $_.path -like '*PlaybackInfo*' })
Say ("noplay next: {0} PlaybackInfo request(s) after the Next key, statuses {1}" -f $nxInfo.Count, ((($nxInfo | ForEach-Object { $_.status }) | Sort-Object -Unique) -join ','))
Check "1122 $nxTheme | noplay next: the page says why the next episode can't play, with Go back, within $nxLimit s" ($null -ne $nxWordsAt) $(if ($null -ne $nxWordsAt) { '{0} ({1:0.0} s)' -f (Nx-Words), $nxWordsAt } else { "not after $nxLimit s: $nxSeenText" })
Check "1122 $nxTheme | noplay next: never a black page with neither" (-not $nxBlack) $nxSeenText
$nxFocus = Wait-Until { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { $n = ($f | ConvertFrom-Json).name; if ($n -eq 'Go back') { $n } } } -Seconds 2 -PollMs 150
Check "1122 $nxTheme | noplay next: the keyboard is on Go back" ([bool]$nxFocus) "focus: $([OffscreenUi]::Focused($script:hwnd, $script:ui.Id))"
# past the old notice's 8 seconds: the words and Go back stay, the player's bar is gone
Start-Sleep -Seconds 10
Capture-Page 'noplay-next'
$nxStay = Nx-Look
Check "1122 $nxTheme | noplay next: the words and Go back stay (10 s later)" ($nxStay -eq 'words') "now: $nxStay"
$nxBack = Find-Ui -Name 'Go back' -Type 'Button'
if ($nxBack) { [void](Invoke-Element $nxBack) }
$nxShow = Wait-Ui -Id 'PlayButton' -Seconds 10
Check "1122 $nxTheme | noplay next: Go back returns to the show's page" ([bool]$nxShow)
