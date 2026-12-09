# Nixie 1.12.5, the basics gate, class 7 (updates): "Restart to update" while a film plays keeps the film's place. Restart to
# update closed the window with Window.Close(), which never raises AppWindow.Closing (a programmatic close is no "system
# affordance"), so none of the window's own clean close ran (App.AppWindow_Closing, CloseSequence): the backend was ended with
# the app's job before its Stopped report, and the server never heard where the film stopped; the teardown, never marked as
# closing (App.IsClosing), crashed on the way out (0xC000027B).
# The way it happens: the installer went (a cleanup, an antivirus), so Restart to update downloads it again first and the
# restart goes on when that download is done (review m5); meanwhile the user plays a film, and the window closes under it.
#   run-gate.ps1 ... -Checks update-restart-playing      (manifest\s1125.psd1)
#   $env:NIXIE_UPDATE_INSTALLED = '1'; $env:FAKESERVER_RELEASE = '9.0.0'; $env:FAKESERVER_RELEASE_KBPS = '40000'
#   run-offscreen.ps1 ... -Script home -Setting CheckForUpdates=true -NoA11y -Then tools\gate\checks\7-update-restart-playing.ps1
# UR_KBPS (default 400): the speed of the second download, slow enough for the film to start before it is done (24 MB: 61 s).
# Dot-sourced by drive.ps1: names start with ur / UR- (g4-common.ps1's: g4 / G4-).

$script:g4DefaultId = 'update-restart-playing'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

$urVersion = if ($env:FAKESERVER_RELEASE) { $env:FAKESERVER_RELEASE } else { '9.0.0' }
$urKbps = if ($env:UR_KBPS) { [int]$env:UR_KBPS } else { 400 }
$urUpdates = Join-Path $DataDir 'Updates'
$urPlan = Join-Path $urUpdates 'harness-handoff.txt'

# a button by its name, scrolled into view first (then-update.ps1's UP-Click)
function UR-Click([string]$Name, [double]$Seconds = 10) {
    $b = Wait-Until { $x = Find-Ui -Name $Name -Type 'Button'; if (-not $x) { $x = Find-Ui -Name $Name -Type 'Button' -OffscreenToo }; $x } -Seconds $Seconds -PollMs 150
    if ($b) {
        $p = $null
        try { if ($b.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$p)) { $p.ScrollIntoView(); Start-Sleep -Milliseconds 300 } } catch {}
        [void](Invoke-Element $b)
    }
    [bool]$b
}
# the movie page's Play or Resume button ("Play", "Resume at 0:12")
function UR-PlayButton { @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Cached.Name -match '^(Play|Resume)' -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1 }
function UR-Secs([string]$Name) {
    if ($Name -notmatch '^Resume at ([\d:]+)') { return $null }
    $s = 0; foreach ($p in ($Matches[1] -split ':')) { $s = $s * 60 + [int]$p }; $s
}

G4-Part 'restart-playing' {
    if ($env:NIXIE_UPDATE_INSTALLED -ne '1') { throw 'run with NIXIE_UPDATE_INSTALLED=1 (the dev build acts as an installed copy)' }

    # 1. the start check finds the release and the installed copy downloads it: ready, with Restart to update
    Open-Nav 'Home'
    $ready = Wait-Until { Find-Ui -Name "Nixie $urVersion is ready to install" -Type 'Text' } -Seconds 120 -PollMs 500
    G4-Check 'ready' "Nixie $urVersion found at start and downloaded: ready, with Restart to update" ($ready -and (Find-Ui -Name 'Restart to update' -Type 'Button'))
    if (-not $ready) { throw "the update never became ready to install" }

    # 2. its installer gone: Restart to update downloads it again first, slowly
    $msi = Join-Path $urUpdates "Nixie-$urVersion-win-x64.msi"
    if (-not (Test-Path -LiteralPath $msi)) { throw "no downloaded installer at $msi" }
    Remove-Item -LiteralPath $msi
    [void](Invoke-Server '/__harness/release' 'POST' @{ kbps = $urKbps })
    $clickAt = Get-Epoch
    if (-not (UR-Click 'Restart to update')) { throw 'no Restart to update to press' }
    $again = Wait-Until { Find-Ui -Name "Downloading Nixie $urVersion" -Type 'Text' } -Seconds 15 -PollMs 200
    G4-Check 'restart' 'with its installer gone, Restart to update downloads it again first (the notice shows the download)' ([bool]$again)

    # 3. meanwhile, the film plays
    Open-Library $fixture.movie.library; Open-Card $fixture.movie.name
    if (-not (Wait-ItemPage $fixture.movie.name)) { throw 'no movie page' }
    $play = Wait-Until { UR-PlayButton } -Seconds 10 -PollMs 200
    if (-not $play) { throw 'no Play on the movie page' }
    $script:exitExpected = $true   # Nixie ends here on purpose (drive.ps1's end of run counts no other ending)
    [void](Invoke-Element $play)
    $playing = Wait-Until { @(Get-Requests $clickAt | Where-Object { $_.route -eq 'report-playing' }) | Select-Object -First 1 } -Seconds 60 -PollMs 250
    $tree = @(Get-Descendants $script:ui.Id)   # the backend and mpv, to see that none outlives the close
    $early = Test-Path -LiteralPath $urPlan
    G4-Check 'restart' 'the film plays (the backend''s Playing report) before that download is done' ($playing -and -not $early) "Playing $(if ($playing) { "$([math]::Round($playing.t - $clickAt, 1)) s after the click" } else { 'never' }); the handoff already written: $early"
    if (-not $playing) { throw 'the film never played (no Playing report)' }

    # 4. the download done, the restart goes on: the handoff written (a harness run never installs) and Nixie closes
    $gone = Wait-Until { $script:ui.Refresh(); if ($script:ui.HasExited) { $true } } -Seconds 150 -PollMs 250
    $handedAt = if (Test-Path -LiteralPath $urPlan) { [DateTimeOffset]::new((Get-Item -LiteralPath $urPlan).LastWriteTimeUtc).ToUnixTimeMilliseconds() / 1000.0 } else { $null }
    G4-Check 'restart' 'once that download is done, the restart goes on during the film: the handoff is written and Nixie closes' ([bool]$gone -and $handedAt -gt $playing.t) "closed $([bool]$gone); the handoff $(if ($handedAt) { "written $([math]::Round($handedAt - $playing.t, 1)) s into the film" } else { 'not written' })"
    $code = try { if ($script:ui.HasExited) { $script:ui.ExitCode } else { $null } } catch { $null }
    Start-Sleep -Seconds 1
    $alive = @($tree | Where-Object { [int]$_.ProcessId -ne $script:ui.Id -and (Get-TrackedProcess ([int]$_.ProcessId)) })
    G4-Check 'restart' 'Nixie exited cleanly (exit code 0), leaving nothing running' ($code -eq 0 -and $alive.Count -eq 0) "exit $(if ($null -ne $code) { '0x{0:X8}' -f $code } else { 'none' }); left running: $(if ($alive) { ($alive | ForEach-Object { "$($_.Name)#$($_.ProcessId)" }) -join ', ' } else { 'nothing' })"

    # 5. the server heard where the film stopped: the backend's Stopped report (one reporter), taken
    $stops = @(Get-Requests $playing.t | Where-Object { $_.route -eq 'report-stopped' })
    $left = if ($stops.Count -ge 1 -and $null -ne $stops[0].report.position) { [double]$stops[0].report.position / 1e7 } else { -100 }
    G4-Check 'restart' 'the server gets the backend''s Stopped report where the film was (its place kept)' ($stops.Count -eq 1 -and (Get-Origin $stops[0]) -eq 'backend' -and $stops[0].status -ge 200 -and $stops[0].status -lt 300 -and $left -gt 5) "$($stops.Count) Stopped: $(($stops | ForEach-Object { "$(Get-Origin $_) $($_.status) at $(if ($null -ne $_.report.position) { [math]::Round([double]$_.report.position / 1e7, 1) } else { '?' }) s" }) -join ', ')"
    $clean = @(G4-Log $clickAt '\[close\] the reports and the backend: done')
    G4-Check 'restart' 'the window''s own clean close ran (the app''s log: the reports and the backend done)' ($clean.Count -ge 1) "$($clean.Count) line(s)"

    # 6. what the user sees: Nixie opened again (the helper would reopen it once installed; the harness installs nothing, so the
    #    handoff's files go first), and the film's page offers Resume where it was left
    foreach ($f in 'pending.json', 'harness-handoff.txt') { Remove-Item -LiteralPath (Join-Path $urUpdates $f) -ErrorAction SilentlyContinue }
    $script:navPane = $null; $script:hwnd = [IntPtr]::Zero
    Start-App 'ur_reopen_window_ms'
    $script:exitExpected = $false
    # (the run's Quick Connect sign-in saved the server only: the server page or the sign-in page, signed in again)
    $page = G4-WaitPage
    if ($page -eq 'server') { Step-SignIn $false }
    elseif ($page -eq 'signin') { Step-SignIn $false -OnSignInPage }
    $shell = Wait-Until { G4-Shell } -Seconds 30 -PollMs 150
    if (-not $shell) { throw "opened again: not on Home (first page: $page)" }
    $script:navPane = $shell; $script:page = 'home'
    Open-Library $fixture.movie.library; Open-Card $fixture.movie.name
    $onPage = Wait-ItemPage $fixture.movie.name
    $resume = Wait-Until { @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Cached.Name -match '^Resume at ' -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1 } -Seconds 10 -PollMs 250
    $name = if ($resume) { $resume.Cached.Name } else { $b = UR-PlayButton; if ($b) { $b.Cached.Name } else { 'no Play button' } }
    $at = UR-Secs $name
    G4-Check 'opened again' 'the film''s page offers Resume where it was left' ([bool]$onPage -and $null -ne $at -and [math]::Abs($at - $left) -le 3) "'$name'; the Stopped report said $(if ($left -ge 0) { [math]::Round($left, 1) } else { 'nothing' }) s"
}
