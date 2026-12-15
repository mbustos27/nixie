# Nixie 1.15 (report, R2): Settings > About > "Save a log for this report". Run after `-Script login,home`, in Classic once:
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-115-report.ps1
# The card is a button; one invoke writes <data>\Reports\nixie-log-for-report-*.txt (the harness opens no Explorer window); the file holds the
# run's lines, nothing of the fake server's address or the run's access token, and the card says where it is. "Report a problem" is not
# invoked: it would open the run's browser. Dot-sourced by drive.ps1: every name starts with rp. ASCII only.
Start-Sleep -Seconds 3
Open-Nav 'Settings'
$rpCard = Wait-Ui -Name 'Save a log for this report' -Type 'Button' -OffscreenToo -Seconds 30
Check 'report: Settings has the Save a log for this report button' ([bool]$rpCard)
if (-not $rpCard) { Shot 'rp-no-card'; throw 'no Save a log card' }
Check 'report: Report a problem is still a button beside it' ([bool](Wait-Ui -Name 'Report a problem' -Type 'Button' -OffscreenToo -Seconds 5))
$rpDir = Join-Path $DataDir 'Reports'
# a keyboard user's way: focus the card, press Enter (UIA's Invoke on a Toolkit SettingsCard throws a cast error in the client, before any handler)
[void][OffscreenUi]::SetFocus($rpCard)
Start-Sleep -Milliseconds 300
Key 0x0D
$rpFile = Wait-Until { Get-ChildItem $rpDir -Filter 'nixie-log-for-report-*.txt' -ErrorAction SilentlyContinue | Select-Object -First 1 } -Seconds 15 -PollMs 300
Check 'report: one click saved a file in the Reports folder' ([bool]$rpFile)
if ($rpFile) {
    $rpText = Get-Content -LiteralPath $rpFile.FullName -Raw -Encoding utf8
    $rpHost = ([uri]$script:serverUrl).Authority
    Check 'report: the file has the run''s lines' ($rpText -match '\[(INF|DBG|WRN)\]') "$($rpFile.Length) bytes"
    Check 'report: no server address in it' (-not ($rpText -match [regex]::Escape($rpHost)) -and -not ($rpText -match '127\.0\.0\.1:\d+')) 
    Check 'report: no token or key in it' (-not ($rpText -match '(?i)api_key=[^*\s]|Token="[^*]')) 
    Check 'report: it says nothing was sent' ($rpText -match 'Nothing was sent anywhere')
}
$rpSaid = Wait-Ui -Name 'Saved as nixie-log-for-report' -Contains -OffscreenToo -Seconds 8
Check 'report: the card says where the file is' ([bool]$rpSaid)
Shot 'rp-saved'
