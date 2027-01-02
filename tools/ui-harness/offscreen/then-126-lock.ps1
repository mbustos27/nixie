# Nixie 1.26 (Watch together lock): a film two friends watch only together, as a person meets it, against a relay on this PC and a friend, Sam, played by the
# opt-in Core test WatchHarnessPeer. Started by tools\ui-harness\watchflow\run.ps1 -Then then-126-lock.ps1, which starts both:
#   1. Sam asks: the Friends page has the question and the tab counts it; nothing is locked;
#   2. Yes by keyboard: both say so, and the film's page says with whom;
#   3. Play outside a party: the panel, the keyboard on Invite, and nothing asked of the server for a play; Esc goes back to the film's page;
#   then Sam invites while the panel is up: Invite becomes Join, with the keyboard on it; Enter joins and the film plays; Sam leaves, Esc;
#   4. Invite by keyboard; Sam joins; the film plays; Sam leaves: it stops, the panel says so, and Space starts nothing; Not now leaves the player;
#   5. Sam asks to end it: End it, and the film plays alone again.
# Every state has a picture at 1920, 2560 and 760. Dot-sourced by drive.ps1: every name here starts with lk / Lk. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
. (Join-Path $PSScriptRoot 'search-common.ps1')
$lkPeer = $env:NIXIE_WATCH_PEER
if (-not $lkPeer) { throw 'NIXIE_WATCH_PEER is not set: run tools\ui-harness\watchflow\run.ps1 -Then then-126-lock.ps1' }
$lkTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
$lkFilm = 'Electric Ravenmoor'
$script:lkN = 0
function Lk-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "lock126 [$lkTag]: $What" $Ok $Detail }
function Lk-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
function Lk-Button([string]$Name, [double]$Seconds = 8) { Wait-Ui -Name $Name -Type 'Button' -OffscreenToo -Seconds $Seconds }
function Lk-Press([string]$Name, [double]$Seconds = 8) { $b = Lk-Button $Name $Seconds; if (-not $b) { return $false }; [void](Invoke-Element $b); $true }
function Lk-On { $f = Focused-Element; if ($f) { [string]$f.name } else { 'nothing' } }
function Lk-Lands([string]$Want, [double]$Seconds = 8) { [bool](Wait-Until { if ((Lk-On) -eq $Want) { $true } } -Seconds $Seconds -PollMs 150) }
function Lk-Sam([string]$Verb, [double]$Seconds = 60) {
    $script:lkN++
    [IO.File]::WriteAllText((Join-Path $lkPeer "cmd-$($script:lkN).txt"), $Verb)
    $done = Join-Path $lkPeer "done-$($script:lkN).txt"
    "$(Wait-Until { if (Test-Path -LiteralPath $done) { try { $t = [IO.File]::ReadAllText($done); if ($t) { $t } } catch { } } } -Seconds $Seconds -PollMs 200)"
}
function Lk-Shots([string]$Name) {
    foreach ($size in @(@('1920', 1920, 1080), @('2560', 2560, 1392), @('760', 760, 1000))) {
        [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, $size[1], $size[2]); Start-Sleep -Milliseconds 1000
        Shot "lock-$Name-$($size[0])"
    }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 700
}
function Lk-Plays($Since) { @(Get-Requests $Since | Where-Object { $_.route -in 'playbackinfo', 'stream', 'report-playing' }).Count }
function Lk-PressPlay { # the film page's own Play or Resume
    $b = Wait-Until { Find-Ui -Id 'PlayButton' -OffscreenToo } -Seconds 10 -PollMs 200
    if (-not $b) { return $false }
    [void](Invoke-Element $b); $true
}

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080)
# ---- friends
Open-Nav 'Friends'
$lkOn = Wait-Ui -Name 'Friends' -Id 'InboxSwitch' -OffscreenToo -Seconds 15
if ($lkOn) { [void][OffscreenUi]::SetFocus($lkOn); Start-Sleep -Milliseconds 400; Key 0x20 }
[void](Wait-Until { -not (Lk-Has 'Turn on Friends to see') } -Seconds 20 -PollMs 300)
[void](Lk-Press 'Add a friend' 15)
$lkLink = Wait-Until { $b = Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo; if ($b) { $v = $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; if ($v) { $v } } } -Seconds 20 -PollMs 200
[IO.File]::WriteAllText((Join-Path $lkPeer 'app-link.txt'), "$lkLink")
[void](Lk-Press 'Close Add a friend' 5)
[void](Lk-Press 'Add Sam' 40)
$lkYes = Wait-Ui -Name 'Add' -Type 'Button' -Seconds 10
if ($lkYes) { Start-Sleep -Milliseconds 600; [void](Invoke-Element $lkYes) }
Lk-Check 'Sam and this PC are friends' (Lk-Has 'Watch together with Sam' 30)
[void](Lk-Press "Sam sees: Nothing. They don't see whether you are online." 1)

# ---- 1. the question
$lkSaid = Lk-Sam 'lock-ask'
Lk-Check 'Sam asks' ($lkSaid -like 'Asked*') $lkSaid
Lk-Check 'the page has a part for it, with the question' ((Lk-Has 'Only together with Sam' 30) -and (Lk-Has 'Sam wants to watch this only together.'))
Lk-Check 'both answers say which film' ([bool](Lk-Button "Yes, only together: $lkFilm") -and [bool](Lk-Button "No: $lkFilm" 1))
Start-Sleep -Milliseconds 800
Lk-Shots 'question'

# ---- 2. yes
$b = Lk-Button "Yes, only together: $lkFilm"
if ($b) { [void][OffscreenUi]::SetFocus($b); Start-Sleep -Milliseconds 400; Key 0x0D }
Lk-Check 'Yes by keyboard: it says you watch it together' (Lk-Has 'You and Sam watch this only together.' 10)
Lk-Check 'the keyboard is on what can be done next' (Lk-Lands "Ask to end it: $lkFilm") "the keyboard is on: $(Lk-On)"
Lk-Check 'Sam has it too' ([bool](Wait-Until { (Lk-Sam 'lock-state') -eq 'Locked' } -Seconds 30 -PollMs 700))
Lk-Shots 'friends'
SrSearch $lkFilm # the library is long, and its cards are made as they scroll in
Open-Card $lkFilm
[void](Wait-ItemPage $lkFilm)
Lk-Check "the film's page says with whom" (Lk-Has 'You and Sam watch this only together.' 15)
Start-Sleep -Milliseconds 1200
$lkA = Find-Ui -Id 'PlayButton'; $lkB = Find-Ui -Name "More options for $lkFilm" -Type 'Button'
$lkOff = if ($lkA -and $lkB) { $a = $lkA.Current.BoundingRectangle; $b = $lkB.Current.BoundingRectangle; [Math]::Abs(($a.Top + $a.Bottom) - ($b.Top + $b.Bottom)) / 2 } else { 999 }
Lk-Check 'the line moves no button out of its row' ($lkOff -lt 3) "$lkOff px"
Lk-Shots 'film'

# ---- 3. outside a party
$lkMark = Get-Mark
[void](Lk-PressPlay)
Lk-Check 'Play shows the panel, with the keyboard on Invite' ((Lk-Has 'You and Sam watch this only together.' 15) -and (Lk-Lands 'Invite Sam')) "the keyboard is on: $(Lk-On)"
Start-Sleep -Seconds 3
Lk-Check 'nothing was asked of the server for a play' ((Lk-Plays $lkMark) -eq 0) "$(Lk-Plays $lkMark) requests"
Lk-Shots 'panel'
Key 0x09; Start-Sleep -Milliseconds 400
Lk-Check 'Tab goes to Not now' ((Lk-On) -eq 'Not now') "the keyboard is on: $(Lk-On)"
Key 0x1B
Lk-Check "Esc is Not now: back on the film's page" ([bool](Wait-Until { (Find-Ui -Id 'PlayButton') -and -not (Find-Ui -Name 'Invite Sam' -Type 'Button') } -Seconds 10 -PollMs 200))

# ---- 3b. Sam invites while the panel is up: no card has a place there, so the panel has the Join
[void](Lk-PressPlay)
[void](Lk-Lands 'Invite Sam' 15)
Key 0x09; Start-Sleep -Milliseconds 400 # the keyboard elsewhere on the panel
$lkMark = Get-Mark
$lkSaid = Lk-Sam 'invite'
Lk-Check 'an invite that waits: Join is there instead of Invite' ($lkSaid -eq 'ok' -and [bool](Lk-Button 'Join Sam' 30) -and -not (Find-Ui -Name 'Invite Sam' -Type 'Button') -and (Lk-Has 'Sam invites you to watch together.')) $lkSaid
Lk-Check 'and it has the keyboard' (Lk-Lands 'Join Sam') "the keyboard is on: $(Lk-On)"
Lk-Shots 'join'
Key 0x0D
Lk-Check 'Enter joins, and the play that waited starts' ([bool](Wait-Until { if (@(Get-Requests $lkMark | Where-Object { $_.route -eq 'report-playing' }).Count) { $true } } -Seconds 60 -PollMs 300))
Lk-Check 'the panel is gone, and no card of the invite is left' (-not (Find-Ui -Name 'Join Sam' -Type 'Button') -and -not (Find-Ui -Name "Join Sam's watch party"))
Start-Sleep -Seconds 2
[void](Lk-Sam 'leave')
Lk-Check 'Sam leaves: Invite is back' ((Lk-Has 'Sam left the watch party.' 20) -and (Lk-Lands 'Invite Sam')) "the keyboard is on: $(Lk-On)"
Key 0x1B
[void](Wait-Until { if (-not (Find-Ui -Name 'Invite Sam' -Type 'Button') -and (Find-Ui -Id 'PlayButton')) { $true } } -Seconds 15 -PollMs 200)
Start-Sleep -Milliseconds 800

# ---- 4. in one
[void](Lk-PressPlay)
[void](Lk-Lands 'Invite Sam' 15)
$lkMark = Get-Mark
Key 0x0D
Lk-Check 'Invite by keyboard: it says it waits, and the keyboard stays on the panel' ((Lk-Has 'Waiting for Sam' 15) -and (Lk-Lands 'Not now' 4)) "the keyboard is on: $(Lk-On)"
Start-Sleep -Milliseconds 600
Shot 'lock-waiting'
$lkSaid = Lk-Sam 'join' 60
Lk-Check 'Sam joins' ($lkSaid -eq 'ok') $lkSaid
Lk-Check 'the play that waited starts by itself' ([bool](Wait-Until { if (@(Get-Requests $lkMark | Where-Object { $_.route -eq 'report-playing' }).Count) { $true } } -Seconds 60 -PollMs 300))
Lk-Check 'the panel is gone' (-not (Find-Ui -Name 'Invite Sam' -Type 'Button'))
Start-Sleep -Seconds 3
Shot 'lock-playing'
[void](Lk-Sam 'leave')
Lk-Check 'Sam leaves: the panel is back and says so' (Lk-Has 'Sam left the watch party.' 20)
Lk-Check 'the keyboard is on Invite' (Lk-Lands 'Invite Sam') "the keyboard is on: $(Lk-On)"
$lkPaused = Wait-Until { $p = @(Get-Requests $lkMark | Where-Object { $_.route -eq 'report-progress' }) | Select-Object -Last 1; if ($p -and "$($p | ConvertTo-Json -Depth 6 -Compress)" -match '"paused":\s*true') { $true } } -Seconds 20 -PollMs 400
Say "the last progress says paused: $([bool]$lkPaused)"
Lk-Shots 'left'
Key 0x4B; Start-Sleep -Milliseconds 1500 # K, the player's play and pause
Lk-Check 'the player''s own key starts nothing under the panel' ([bool](Find-Ui -Name 'Invite Sam' -Type 'Button'))
Key 0x1B
Lk-Check "Esc leaves the player" ([bool](Wait-Until { if (-not (Find-Ui -Name 'Invite Sam' -Type 'Button') -and (Find-Ui -Id 'PlayButton')) { $true } } -Seconds 15 -PollMs 200))

# ---- 5. the end
$lkSaid = Lk-Sam 'lock-end'
Lk-Check "Sam asks to end it, and the film's page asks" (Lk-Has 'Sam asks to end this.' 30) $lkSaid
Start-Sleep -Milliseconds 800
Shot 'lock-end-question'
Lk-Check 'End it' (Lk-Press 'End it')
Lk-Check 'the line goes' ([bool](Wait-Until { -not (Find-Ui -Name 'Sam asks to end this.' -Contains -OffscreenToo) } -Seconds 10 -PollMs 200))
$lkMark = Get-Mark
[void](Lk-PressPlay)
Lk-Check 'it plays alone again' ([bool](Wait-Until { if (@(Get-Requests $lkMark | Where-Object { $_.route -eq 'report-playing' }).Count) { $true } } -Seconds 60 -PollMs 300))
Key 0xA6
[void](Wait-Until { Find-Ui -Id 'PlayButton' } -Seconds 15 -PollMs 200)
