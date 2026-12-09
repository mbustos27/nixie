# Nixie 1.12.3 (the play stream), the basics gate, class 6: subtitles on or off kept between restarts, per profile, and a show's
# own choice (docs\BRIDGE.md section 4, "Kept track choices"; the owner: "save subtitles on/off between program restarts").
# What the user sees: the subtitle track mpv shows (read over the in-process core's IPC pipe) and the one the Audio and
# subtitles menu marks; the backend's log says the kept choice was used. Against the fake server only.
#   1. an episode starts with subtitles off (the fake profile's Subtitles mode, no default track); C turns them on (English)
#   2. Nixie closed and started again: the film plays with English subtitles (the profile's "on", in the language turned on);
#      C turns them off
#   3. closed and started again: the film plays with subtitles off and they stay off; the episode plays with English subtitles
#      (its show's own choice goes over the profile's)
#   run-gate.ps1 ... -Checks kept-subtitles      (manifest\play1123.psd1)
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\6-kept-subtitles.ps1
# Dot-sourced by drive.ps1 after the sign-in (FluentFin's controls, the default; the dev build's pointer hook brings the bars up).
# Every name here starts with g4k or G4K- (g4-common.ps1: g4 / G4-). ASCII only.

$script:g4DefaultId = 'kept-subtitles'
. (Join-Path $PSScriptRoot 'g4-common.ps1')

# ---- what the player shows -------------------------------------------------------------------------------------------------
function G4K-Sid { [KeysMatrix]::Get('sid') }
function G4K-IsOn($Sid) { [bool]$Sid -and $Sid -notin @('no', 'false') }
# the backend's log lines since an epoch (its lines are local time with milliseconds after a comma)
function G4K-At([string]$Line) {
    try { ([DateTimeOffset][datetime]::ParseExact($Line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss,fff', [Globalization.CultureInfo]::InvariantCulture)).ToUnixTimeMilliseconds() / 1000.0 } catch { 0 }
}
function G4K-Log([double]$Since, [string]$Pattern) {
    $f = Join-Path $DataDir 'Logs\mpv-backend.log'
    @(if (Test-Path -LiteralPath $f) { Get-Content -LiteralPath $f -Encoding utf8 | Where-Object { $_ -match $Pattern -and (G4K-At $_) -ge $Since - 1 } })
}
function G4K-Bar([string]$Id) {
    $e = Find-Ui -Id $Id
    if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }
    $e
}
# Cinematic's own audio and subtitles panel (the bar's button opens it there instead of the shared menu:
# MpvPlayerControls.UseThemeTracksPanel): its subtitle options are buttons named "Subtitles: <track>", the one in use
# "Subtitles: <track>, in use" (CinematicPlayerPanel.Option). The track's name, 'nothing marked', or $null with no such option
function G4K-PanelMark {
    $button = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $names = @(foreach ($e in [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).FindAll([System.Windows.Automation.TreeScope]::Descendants, $button)) {
            $n = [string]$e.Current.Name
            if ($n.StartsWith('Subtitles: ')) { $n }
        })
    if (-not $names.Count) { return $null }
    foreach ($n in $names) { if ($n -match '^Subtitles: (.+), in use$') { return $Matches[1] } }
    'nothing marked'
}
# the subtitle the Audio and subtitles menu marks ('Off', 'English - SUBRIP', ...), the menu closed again by Esc
function G4K-MenuMark {
    $b = G4K-Bar 'TracksButton'
    if (-not $b) { return 'no Audio and subtitles button' }
    [void](Invoke-Element $b)
    $g = Wait-Until { Find-Ui -Id 'SubtitleTracks' } -Seconds 4 -PollMs 150
    $mark = 'nothing marked'
    if ($g) {
        $radio = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton)
        foreach ($r in $g.FindAll([System.Windows.Automation.TreeScope]::Descendants, $radio)) {
            $p = $null
            if ($r.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p) -and $p.Current.IsSelected) { $mark = [string]$r.Current.Name; break }
        }
    }
    # 1.12.5 (the release gate ran this in all four themes): in Cinematic the button opens the theme's panel, not the menu
    elseif ($panel = G4K-PanelMark) { $mark = $panel }
    else { $mark = 'no Subtitles list in the menu' }
    [void](KM-Press 'Esc')
    [void](Wait-Until { if (-not (Find-Ui -Id 'SubtitleTracks')) { $true } } -Seconds 3 -PollMs 150)
    $mark
}
# mpv's subtitle once the start has settled, and whether it stayed the same for a few seconds after (a late sidecar or a
# second pick must not change it): @{ Sid; Steady; Seen }
function G4K-Settled {
    [void](Wait-Until { if ($null -ne (KM-Num 'time-pos')) { $true } } -Seconds 20 -PollMs 300)
    Start-Sleep -Seconds 3
    $seen = @(foreach ($i in 1..4) { G4K-Sid; Start-Sleep -Milliseconds 1000 })
    @{ Sid = $seen[-1]; Steady = @($seen | Sort-Object -Unique).Count -eq 1; Seen = ($seen -join ',') }
}

# ---- plays -------------------------------------------------------------------------------------------------------------------
function G4K-Ready {
    $script:page = 'player'
    [void](Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 40 -PollMs 200)
    KM-ConnectPipe
    KM-SetWindowed
    KM-HomeKeyboard
}
function G4K-PlayEpisode {
    $at = Get-Epoch
    Step-Season $false
    Step-Play
    G4K-Ready
    $at
}
function G4K-PlayFilm {
    $at = Get-Epoch
    if ($script:page -ne "library:$($fixture.movie.library)") { Open-Library $fixture.movie.library }
    Open-Card $fixture.movie.name
    if (-not (Wait-ItemPage $fixture.movie.name 20)) { throw "the film's page did not open ($($fixture.movie.name))" }
    $script:page = 'movie'
    # Play, or Resume once a play was left mid-way (never "Play trailer")
    $play = Wait-Until {
        @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object {
                try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $_.Cached.Name -match '^(Play|Resume)\b' -and $_.Cached.Name -notmatch 'trailer' -and -not $_.Cached.IsOffscreen } catch { $false }
            }) | Select-Object -First 1
    } -Seconds 12 -PollMs 300
    if (-not $play) { throw "the film's page offers no Play or Resume" }
    [void](Invoke-Element $play)
    G4K-Ready
    $at
}
function G4K-Leave {
    Key 0xA6   # the Back key
    [void](Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton')) { $true } } -Seconds 15 -PollMs 200)
    [KeysMatrix]::Close()
    Start-Sleep -Seconds 2
    $script:page = 'left the player'
}
# C on the player: the subtitles shown after it, and the backend's word that it kept the choice
function G4K-PressC([string]$Case, [bool]$WantOn) {
    $at = Get-Epoch
    KM-HomeKeyboard
    [void](KM-Press 'C')
    $now = Wait-Until { $v = G4K-Sid; if ((G4K-IsOn $v) -eq $WantOn) { if ($v) { $v } else { 'no' } } } -Seconds 6 -PollMs 200
    $kept = Wait-Until { G4K-Log $at "\] bridge: Track choice kept: .*subtitles $(if ($WantOn) { 'on' } else { 'off' })" | Select-Object -First 1 } -Seconds 6 -PollMs 300
    G4-Check $Case "C turns the subtitles $(if ($WantOn) { 'on' } else { 'off' }), and the backend keeps the choice" ([bool]$now -and [bool]$kept) `
        "mpv sid $(G4K-Sid); $(if ($kept) { $kept.Substring(24) } else { 'no "Track choice kept" line' })"
}
function G4K-Restart([string]$Label) {
    [KeysMatrix]::Close()
    $r = G4-Restart $Label
    G4-Check $Label 'Nixie closed and started again: Home, still signed in' ($r.Page -eq 'home') "page: $($r.Page); exit $(if ($null -ne $r.Code) { '0x{0:X8}' -f $r.Code } else { 'still running' })"
    $r.Page -eq 'home'
}

# ---- the start: the series not watched yet, a remembered sign-in (the restarts open Home signed in) -------------------------
[void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
G4-SignInRemembered
# the first play, then the key matrix's helpers (dot-sourced with the player open: its browsing section runs otherwise, and
# it connects to the player's pipe), as playback-basics (6-playback.ps1) does
Step-Season $false
Step-Play
$env:NIXIE_MATRIX_ONLY = 'helpers'
. (Join-Path $g4Repo 'tools\ui-harness\offscreen\then-keys-matrix.ps1')
$env:NIXIE_MATRIX_ONLY = $null
KM-SetWindowed
KM-HomeKeyboard

G4-Part 'kept' {
    # 1. an episode, subtitles off as the profile has them; C: on (English, the first track)
    $s = G4K-Settled
    G4-Check 'episode' 'starts with subtitles off (the profile''s mode, no default track)' (-not (G4K-IsOn $s.Sid) -and $s.Steady) "mpv sid $($s.Seen)"
    G4K-PressC 'episode' $true
    $mark = G4K-MenuMark
    G4-Check 'episode' 'the menu marks English' ($mark -like 'English*') "marked '$mark'"
    if (-not (G4K-Restart 'restart after C on')) { throw 'no Home after the restart' }

    # 2. the film: the profile's "on", in English; C: off
    $at = G4K-PlayFilm
    $s = G4K-Settled
    $applied = G4K-Log $at '\] bridge: Kept track choices applied: subtitles on' | Select-Object -First 1
    $mark = G4K-MenuMark
    G4-Check 'film after the restart' 'plays with English subtitles: the choice kept, in the language turned on' ((G4K-IsOn $s.Sid) -and $s.Steady -and $mark -like 'English*' -and [bool]$applied) `
        "mpv sid $($s.Seen); marked '$mark'; $(if ($applied) { $applied.Substring(24) } else { 'no "Kept track choices applied" line' })"
    G4K-PressC 'film' $false
    if (-not (G4K-Restart 'restart after C off')) { throw 'no Home after the second restart' }

    # 3. the film: off, and it stays off; then the episode: its show's English
    $at = G4K-PlayFilm
    $s = G4K-Settled
    $applied = G4K-Log $at '\] bridge: Kept track choices applied: subtitles off' | Select-Object -First 1
    $mark = G4K-MenuMark
    G4-Check 'film after the second restart' 'plays with subtitles off, and they stay off' (-not (G4K-IsOn $s.Sid) -and $s.Steady -and $mark -like 'Off*' -and [bool]$applied) `
        "mpv sid $($s.Seen); marked '$mark'; $(if ($applied) { $applied.Substring(24) } else { 'no "Kept track choices applied" line' })"
    G4K-Leave
    $at = G4K-PlayEpisode
    $s = G4K-Settled
    $applied = G4K-Log $at '\] bridge: Kept track choices applied: .*show subtitles' | Select-Object -First 1
    $mark = G4K-MenuMark
    G4-Check 'episode after the second restart' 'plays with English subtitles: its show''s own choice goes over the profile''s off' ((G4K-IsOn $s.Sid) -and $s.Steady -and $mark -like 'English*' -and [bool]$applied) `
        "mpv sid $($s.Seen); marked '$mark'; $(if ($applied) { $applied.Substring(24) } else { 'no "Kept track choices applied" line' })"
    G4K-Leave
}

[KeysMatrix]::Close()
