# devlogs (2026-12-06): Settings > About > Detailed logs, and the detailed log itself. A harness run has a data folder
# (--data-dir), so it is a detailed run in any build; NIXIE_LOG_LEVEL, when set, decides instead (README, "Detailed logs").
# What the user sees: the switch's Narrator name, its words, its state, whether it can be changed, and the way out (on, then
# off again, each saved). The log: the run's first line (the level and why; no folder, server or user name), Debug lines
# ending " {Class tN}", the server's requests by path only, the pages shown, and the backend at DEBUG when it ran.
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-devlogs.ps1   (any NIXIE_LAYOUT)
# Dot-sourced by drive.ps1: every name here starts with dl. ASCII only.

$dlTag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'classic' }
$dlId = if ($env:GATE_ID) { $env:GATE_ID } else { 'devlogs' }
# what the app reads: NIXIE_LOG_LEVEL, else the former SEAGLASS_LOG_LEVEL (AppIdentity.ReadEnvironment)
$dlAsked = "$(if ($env:NIXIE_LOG_LEVEL) { $env:NIXIE_LOG_LEVEL } else { $env:SEAGLASS_LOG_LEVEL })".Trim().ToLowerInvariant()
$dlByEnv = $dlAsked -in @('debug', 'verbose', 'trace', 'info', 'information')
$dlDetailed = -not ($dlAsked -in @('info', 'information'))
$dlWords = 'Keeps a fuller log on this PC to help track down problems. Nothing is sent anywhere.'
$dlLogs = Join-Path $DataDir 'Logs'
Say "devlogs ($dlTag): NIXIE_LOG_LEVEL $(if ($dlAsked) { "'$dlAsked'" } else { 'not set' }): a $(if ($dlDetailed) { 'detailed' } else { 'usual' }) log expected"

function Dl-Toggle($Element) {
    $p = $null
    if ($Element -and $Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return [string]$p.Current.ToggleState }
    'none'
}
function Dl-Saved {
    try { $s = Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw -Encoding utf8 | ConvertFrom-Json; [bool]$s.DetailedLogs } catch { $false }
}
function Dl-AppLines { @(Get-ChildItem $dlLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | ForEach-Object { Get-Content -LiteralPath $_.FullName -Encoding utf8 }) }

# --- Settings > About > Detailed logs ----------------------------------------------------------------------------------
Open-Nav 'Settings'
$dlSwitch = Wait-Until { Find-Ui -Id 'DetailedLogsSwitch' -OffscreenToo } -Seconds 15 -PollMs 250
Check "$dlId [$dlTag]: Settings has the Detailed logs switch" ([bool]$dlSwitch) ''
if ($dlSwitch) {
    $p = $null
    try { if ($dlSwitch.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$p)) { $p.ScrollIntoView() } } catch {}
    Start-Sleep -Milliseconds 700
    $dlRect = $dlSwitch.Current.BoundingRectangle
    Check "$dlId [$dlTag]: the switch is on screen, named for Narrator" (-not $dlSwitch.Current.IsOffscreen -and $dlRect.Width -gt 0 -and $dlSwitch.Current.Name -eq 'Detailed logs') "'$($dlSwitch.Current.Name)' at $([int]$dlRect.X),$([int]$dlRect.Y) $([int]$dlRect.Width)x$([int]$dlRect.Height)"
    $dlText = Find-Ui -Name $dlWords -Contains -Type 'Text'
    Check "$dlId [$dlTag]: the card says what it does, on screen" ($dlText -and -not $dlText.Current.IsOffscreen) $(if ($dlText) { $dlText.Current.Name } else { 'not found' })
    $dlNote = if (-not $dlText) { '' } elseif ($dlByEnv) { 'Set on this PC by NIXIE_LOG_LEVEL.' } else { 'This copy of Nixie keeps the fuller log either way.' }
    Check "$dlId [$dlTag]: and why it can't make this copy's log less detailed" ($dlText -and $dlText.Current.Name.Contains($dlNote)) $(if ($dlText) { $dlText.Current.Name } else { '' })
    Shot "$dlTag-devlogs-settings"
    if ($dlByEnv) {
        $dlWant = if ($dlDetailed) { 'On' } else { 'Off' }
        Check "$dlId [$dlTag]: NIXIE_LOG_LEVEL set: the switch shows its choice ($dlWant) and can't be changed" ((Dl-Toggle $dlSwitch) -eq $dlWant -and -not $dlSwitch.Current.IsEnabled) "$(Dl-Toggle $dlSwitch), enabled $($dlSwitch.Current.IsEnabled)"
    }
    else {
        Check "$dlId [$dlTag]: off by default, and can be changed" ((Dl-Toggle $dlSwitch) -eq 'Off' -and $dlSwitch.Current.IsEnabled -and -not (Dl-Saved)) "$(Dl-Toggle $dlSwitch), enabled $($dlSwitch.Current.IsEnabled), saved $(Dl-Saved)"
        [void](Invoke-Element $dlSwitch)
        Start-Sleep -Milliseconds 800
        Check "$dlId [$dlTag]: turned on, it reads on and is saved" ((Dl-Toggle $dlSwitch) -eq 'On' -and (Dl-Saved)) "$(Dl-Toggle $dlSwitch), saved $(Dl-Saved)"
        [void](Invoke-Element $dlSwitch)
        Start-Sleep -Milliseconds 800
        Check "$dlId [$dlTag]: the way out: turned off again, it reads off and is saved off" ((Dl-Toggle $dlSwitch) -eq 'Off' -and -not (Dl-Saved)) "$(Dl-Toggle $dlSwitch), saved $(Dl-Saved)"
        Check "$dlId [$dlTag]: the switch kept the page (still Settings, nothing else opened)" ([bool](Find-Ui -Id 'DetailedLogsSwitch' -OffscreenToo)) ''
    }
}

# an input that acts: Tab, posted as a keyboard's arrives (said once at Debug: "[input] pressed Tab")
$dlTabRx = '\[DBG\] \[input\] pressed Tab \{'
$dlTabsBefore = @(Dl-AppLines | Where-Object { $_ -match $dlTabRx }).Count
Key 0x09
# --- the log -----------------------------------------------------------------------------------------------------------
Start-Sleep -Milliseconds 1500
$dlLines = Dl-AppLines
$dlHeader = @($dlLines | Where-Object { $_ -match '\[INF\] \[run\] ' }) | Select-Object -First 1
$dlLevel = if ($dlAsked -in @('verbose', 'trace')) { 'Verbose' } elseif ($dlDetailed) { 'Debug' } else { 'Information' }
Check "$dlId [$dlTag]: the run's [run] line gives the version, the level ($dlLevel) and why, the display and the themes" (
    $dlHeader -and $dlHeader -match "\[run\] Nixie \S+, (Debug|Release) build.*; log level $dlLevel \([^)]+\); data dir: set; Windows \d+\.\d+\.\d+; display .+; layout theme .+; app theme .+") "$dlHeader"
$dlHost = if ($script:serverUrl) { ([Uri]$script:serverUrl).Authority } else { '127.0.0.1:' }
Check "$dlId [$dlTag]: that line names no folder, server or user" ($dlHeader -and -not $dlHeader.Contains($DataDir) -and -not $dlHeader.Contains($dlHost) -and -not ($fixture.username -and $dlHeader.Contains($fixture.username))) ''
$dlDebug = @($dlLines | Where-Object { $_ -match '^\S+ \S+ [+-]\d\d:\d\d \[DBG\] .* \{[\w.-]+ t\d+\}$' })
$dlHttp = @($dlLines | Where-Object { $_ -match '\[DBG\] \[http\] ' })
$dlNav = @($dlLines | Where-Object { $_ -match '\[DBG\] \[nav\] SettingsPage ' })
if ($dlDetailed) {
    Check "$dlId [$dlTag]: Debug lines, each ending with its class and thread" ($dlDebug.Count -gt 0) "$($dlDebug.Count) line(s); the last: $(if ($dlDebug) { $dlDebug[-1] })"
    Check "$dlId [$dlTag]: the server's requests by method, path, status, time and size" (@($dlHttp | Where-Object { $_ -match '\[http\] (GET|POST|DELETE|PUT|HEAD) /\S* (\d{3} in \d+ ms, (\d+|unknown) bytes|(failed|cancelled) in \d+ ms: \S+)' }).Count -gt 0) "$($dlHttp.Count) line(s); the first: $(if ($dlHttp) { $dlHttp[0] })"
    $dlLeaks = @($dlHttp | Where-Object { ($_ -replace ' \{[\w.-]+ t\d+\}$', '') -match '\?|api_key|access_token|Authorization|X-Emby|MediaBrowser' -or $_.Contains($dlHost) })
    Check "$dlId [$dlTag]: no request line holds a query, a token, a header or the server's address" ($dlLeaks.Count -eq 0) $(if ($dlLeaks) { $dlLeaks[0] } else { "$($dlHttp.Count) line(s)" })
    Check "$dlId [$dlTag]: the page shown (Settings) by its type" ($dlNav.Count -gt 0) $(if ($dlNav) { $dlNav[-1] } else { 'none' })
    if (@($dlLines | Where-Object { $_ -match 'Started the in-process mpv core' }).Count) {
        $dlMpv = @($dlLines | Where-Object { $_ -match '\[DBG\] mpv \[[^\]]+\] (v|debug): ' })
        Check "$dlId [$dlTag]: the in-process mpv's v messages, at Debug" ($dlMpv.Count -gt 0) "$($dlMpv.Count) line(s)"
    }
    $dlInput = @($dlLines | Where-Object { $_ -match $dlTabRx }).Count - $dlTabsBefore
    Check "$dlId [$dlTag]: a key that acts (Tab) by its name, once" ($dlInput -eq 1) "$dlInput new line(s)"
}
else {
    Check "$dlId [$dlTag]: NIXIE_LOG_LEVEL=info: no Debug line, and lines as before (no class and thread)" ($dlDebug.Count -eq 0 -and -not @($dlLines | Where-Object { $_ -match ' \{[\w.-]+ t\d+\}$' })) "$($dlDebug.Count) Debug line(s)"
}
$dlBackend = Join-Path $dlLogs 'mpv-backend.log'
if (Test-Path $dlBackend) {
    $dlStart = @(Get-Content -LiteralPath $dlBackend -Encoding utf8 | Where-Object { $_ -match 'Bridge .* starting' }) | Select-Object -Last 1
    $dlBackendDebug = @(Get-Content -LiteralPath $dlBackend -Encoding utf8 | Where-Object { $_ -match '\[\s*DEBUG\]' }).Count
    if ($dlDetailed) {
        Check "$dlId [$dlTag]: the backend was asked for its detailed log, and wrote DEBUG lines" ($dlStart -match '\[log level (debug|verbose)\]' -and $dlBackendDebug -gt 0) "$dlBackendDebug DEBUG line(s); $dlStart"
    }
    else {
        Check "$dlId [$dlTag]: NIXIE_LOG_LEVEL=info: the backend as before (no --log-level, no DEBUG line)" ($dlStart -notmatch '\[log level' -and $dlBackendDebug -eq 0) "$dlBackendDebug DEBUG line(s)"
    }
}
else { Say "devlogs ($dlTag): the backend didn't run (no mpv-backend.log): its level not checked" }
