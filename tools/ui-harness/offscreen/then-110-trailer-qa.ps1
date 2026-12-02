# Nixie 1.10 (B11) against a real server that lists trailers (the Jellyfin QA server, or the local Silo QA server): the
# server's own list wins, and TMDb is never asked. On the showcase movie's page (Big Buck Bunny on the QA servers), Enter on
# Trailer opens the theatre at once with the server's first YouTube trailer (no "Looking"), and no request goes to the
# outside layer's TMDb (a harness run sends it to the tap, which logs it: there must be none).
#   run-offscreen.ps1 -QaServer 10.11 -Script movie -NoA11y -Then offscreen\then-110-trailer-qa.ps1
#   NIXIE_QA_UPSTREAM=http://127.0.0.1:8296 NIXIE_QA_CREDENTIALS=F:\Dev\silo-qa\qa-credentials.json run-offscreen.ps1 ... (Silo)
# NIXIE_QA_TRAILER_FIRST: the YouTube id the server lists first for it (yUQM7H4Swgw for Big Buck Bunny on both, 2026-12-01).
# The theatre's embed goes to the tap (NIXIE_TRAILER_EMBED_BASE), never to YouTube. Dot-sourced by drive.ps1: names start tq.

if (-not $QaUpstream) { Check 'trailer qa: runs against a QA server only (run-offscreen.ps1 -QaServer, or NIXIE_QA_UPSTREAM)' $false; return }
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'chord-keys.ps1') }
$tqFirst = if ($env:NIXIE_QA_TRAILER_FIRST) { $env:NIXIE_QA_TRAILER_FIRST } else { 'yUQM7H4Swgw' }
function TQ-Log([double]$Since) { @(CK-Log $Since '^\[trailer\] ' | ForEach-Object { $_ -replace '^\[trailer\] ', '' }) }

$tqB = Wait-Ui -Name 'Watch trailer' -Type 'Button' -Seconds 20
Check "trailer qa ($QaUpstream): the movie page has its Trailer button (the server lists trailers)" ([bool]$tqB)
if ($tqB) {
    [void][OffscreenUi]::SetFocus($tqB)
    Start-Sleep -Milliseconds 300
    $tqAt = Get-Epoch
    Key 0x0D
    $tqOpened = Wait-Until { @(TQ-Log $tqAt | Where-Object { $_ -like 'theatre opened*' }) | Select-Object -First 1 } -Seconds 10 -PollMs 150
    Check 'trailer qa: Enter on Trailer opens the theatre at once with the server''s trailer (no Looking)' ([bool]($tqOpened -like 'theatre opened (embed*')) "$tqOpened"
    $tqEmbed = Wait-Until { @(Get-Requests $tqAt | Where-Object { $_.path -like '/__harness/trailer/*' }) | Select-Object -First 1 } -Seconds 15 -PollMs 200
    Check "trailer qa: it is the server's first YouTube trailer ($tqFirst)" ([bool]($tqEmbed -and $tqEmbed.path -eq "/__harness/trailer/$tqFirst")) "$($tqEmbed.path)"
    Start-Sleep -Seconds 2
    $tqTmdb = @(Get-Requests 0 | Where-Object { $_.path -like '/__harness/outside/api.themoviedb.org/*' })
    $tqAsked = @(TQ-Log 0 | Where-Object { $_ -like 'TMDb asked*' -or $_ -like '*looking on TMDb*' })
    Check 'trailer qa: TMDb was never asked (no outside request, no lookup in the log)' ($tqTmdb.Count -eq 0 -and $tqAsked.Count -eq 0) "$($tqTmdb.Count) requests; $($tqAsked -join ' | ')"
    Shot 'qa-110-trailer-server'
    $tqAt2 = Get-Epoch
    Key 0x1B
    $tqGone = Wait-Until { @(TQ-Log $tqAt2 | Where-Object { $_ -eq 'theatre closed' }) | Select-Object -First 1 } -Seconds 6 -PollMs 150
    Check 'trailer qa: Esc closes the theatre' ([bool]$tqGone)
    $tqBack = Wait-Until { $f = CK-Focus; if ($f -match "'Watch trailer'") { $f } } -Seconds 5 -PollMs 150
    Check 'trailer qa: the keyboard is back on Trailer' ([bool]$tqBack) "$(CK-Focus)"
}
