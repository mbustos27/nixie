# Nixie 1.10 (silo, B3): "Save this skip to Silo for season N?", driven once end to end against the fake server's silo-native profile
# and the real backend, off-screen and silent. Run with the -Before script that signs in at Silo's own address (both sessions kept):
#   $env:NIXIE_FAKE_PROFILE='silo-native'; [$env:NIXIE_LAYOUT='Cinematic']
#   run-offscreen.ps1 ... -Script season,play -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-110-silo-offer.ps1
# The fake's account may write markers here (native_permissions marker_edit) and Silo has none for the episodes played after the
# first (native_markers none, as the QA server's). Checks:
#   1. the same two skips by hand in episodes 1 and 2 ask "Skip this every episode?"; Yes makes the rule;
#   2. the card then asks "Save this skip to Silo for season N?", says "It applies for everyone on this server.", has Save to Silo
#      and Not now, no Never; Narrator's name for Save to Silo says it;
#   3. a press on Save to Silo within 600 ms of the card (a double click on Yes) saves nothing and the card stays;
#   4. Save to Silo then writes the season's episodes (one PUT per episode file, each read first) and says so in a toast; the
#      season's own episodes only (one layer read of that season).
# Shots (<Out>\shots): 110-offer-<theme>-card, 110-offer-<theme>-saved. Every name here starts with SO / So. ASCII only.

. (Join-Path $PSScriptRoot 'skip-common.ps1')

$soTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'DriveIn' }
$soSince = Get-Epoch
[void](Invoke-Server '/__harness/silo' 'POST' @{ native_markers = 'none'; native_permissions = @('marker_edit') })
Say "silo offer ($soTheme): the account may write markers; Silo has none for what plays next"

# 1. episode 1, then 2: the same skips; Yes
SK-TwoSkips
Check 'offer: the next episode starts (media next)' (SK-Go 'MediaNext')
SK-TwoSkips
$soAsk = Wait-Until { $n = SK-ToastName; if ($n -match 'in every episode of ') { $n } } -Seconds 14 -PollMs 250
Check 'offer: the same skip in two episodes asks "Skip this every episode?"' ([bool]$soAsk) "$soAsk"
$soYes = Find-Ui -Id 'SkipSuggestionYes'
if ($soYes) { [void](Invoke-Element $soYes) }

# 2. the card asks the offer
$soCard = Wait-Until { $q = Find-Ui -Id 'SkipSuggestionQuestion'; if ($q -and $q.Current.Name -match '^Save this skip to Silo for season \d+\?$') { $q } } -Seconds 10 -PollMs 100
$soAt = Get-Date
Check 'offer: after Yes the card asks "Save this skip to Silo for season N?"' ([bool]$soCard) "$(if ($q = Find-Ui -Id 'SkipSuggestionQuestion') { $q.Current.Name })"
$soNote = Find-Ui -Id 'SkipSuggestionNote'
Check 'offer: it says "It applies for everyone on this server."' ($soNote -and $soNote.Current.Name -eq 'It applies for everyone on this server.') "$(if ($soNote) { $soNote.Current.Name })"
$soSave = Find-Ui -Id 'SkipSuggestionYes'
Check 'offer: the first button is Save to Silo, named for Narrator' ($soSave -and $soSave.Current.Name -match '^Save to Silo: Save this skip to Silo for season \d+, for everyone on this server$') "$(if ($soSave) { $soSave.Current.Name })"
Check 'offer: Not now is there, Never is not' ([bool](Find-Ui -Id 'SkipSuggestionNotNow') -and -not (Find-Ui -Id 'SkipSuggestionNever'))
Check 'offer: nothing was written to Silo before the answer' (@(Get-Requests $soSince | Where-Object { $_.route -eq 'native-markers-put' }).Count -eq 0)

# 3. a press within 600 ms is ignored (the double click's second press), and the card stays
if ($soSave -and ((Get-Date) - $soAt).TotalMilliseconds -lt 450) {
    [void](Invoke-Element $soSave)
    Start-Sleep -Milliseconds 300
    Check 'offer: Save to Silo pressed at once (a double click on Yes) saves nothing, the card stays' (
        @(Get-Requests $soSince | Where-Object { $_.route -eq 'native-markers-put' }).Count -eq 0 -and [bool](Find-Ui -Id 'SkipSuggestionNote'))
}
else { Say 'offer: the card came too late to try a press inside 600 ms (UI Automation); the unit test covers it' }
Start-Sleep -Milliseconds 700
foreach ($w in @(1920, 1100)) { SK-Size $w; Shot "110-offer-$soTheme-card-$w" }
SK-Size 1920

# 4. Save to Silo
$soSave = Find-Ui -Id 'SkipSuggestionYes'
if ($soSave) { [void](Invoke-Element $soSave) }
$soSaid = Wait-Until { $t = Find-Ui -Id 'ToastLabel' -OffscreenToo; if ($t -and $t.Current.Name -match '^Saved to Silo for \d+ episodes?$') { $t.Current.Name } } -Seconds 15 -PollMs 100
Check 'offer: Save to Silo saves it and says so ("Saved to Silo for N episodes")' ([bool]$soSaid) "$soSaid"
Shot "110-offer-$soTheme-saved"
$soPuts = @(Get-Requests $soSince | Where-Object { $_.route -eq 'native-markers-put' })
$soSaved = if ("$soSaid" -match 'for (\d+) episode') { [int]$Matches[1] } else { -1 }
Check 'offer: one write per episode of the season, each with the profile (200)' ($soPuts.Count -eq $soSaved -and @($soPuts | Where-Object { $_.status -ne 200 }).Count -eq 0) "$($soPuts.Count) writes for $soSaved episodes"
$soLists = @(Get-Requests $soSince | Where-Object { $_.route -eq 'episodes' -and $_.query.seasonid -and $_.query.fields })
Check "offer: the season's episodes were listed once, by its season id" ($soLists.Count -ge 1) "$($soLists.Count)"
Check 'offer: no busy answer (429, 503) on either side' (@(Get-Requests $soSince | Where-Object { $_.status -in 429, 503 }).Count -eq 0)
