# Nixie 1.23 (one-click invites): Watch together as a person meets it, against a relay on this PC (tools\friend-inbox, its room too) and a friend, Sam,
# played by the opt-in Core test WatchHarnessPeer. tools\ui-harness\watchflow\run.ps1 starts both and this:
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Setting FriendInboxRelay=<it> -Then offscreen\then-123-watchflow.ps1   (NIXIE_WATCH_PEER=<folder>)
#   1. the inbox off: the screen says what one-click needs and has the switch; the older ways are folded under "Connect another way", whole;
#   2. Sam and this PC add each other (this PC's link is in the "Add a friend" panel, Sam asks as a card with Add); Sam's card has "Watch together"
#      in front of its "..." menu, and says nothing of a status (Turn on Friends turned it on, and nobody chose to share one);
#   3. host: Enter on the card's button opens the screen with Sam picked, and Esc gives the keyboard back to that button; Invite; Sam joins; "Watching with Sam." with nothing pasted; Sam leaves: the window says why;
#   4. guest: Sam's invite is a card with Join and Not now, and nothing is joined; Not now tells Sam;
#      then with the Friends page open and the keyboard on Sam's card: the invite's card takes no keyboard as it comes, and gives it back as it goes;
#   5. guest: Join opens the title Sam picked and joins through the relay's room; the screen has Leave;
#   6. the player: the chip says who, and Leave ends the party while the film goes on;
#   6b. (not the direct pass) a Join that joins nothing leaves the card with the keyboard on Join, and its going later moves no keyboard;
#   8. the friend inbox turned off in Settings with an invite out: the window says it was taken back, and Sam's card goes at once.
# Dot-sourced by drive.ps1: every name here starts with wf / Wf. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
$wfPeer = $env:NIXIE_WATCH_PEER
if (-not $wfPeer) { throw 'NIXIE_WATCH_PEER is not set: run tools\ui-harness\watchflow\run.ps1' }
$wfTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
$script:wfN = 0
function Wf-File([string]$Name) { Join-Path $wfPeer $Name }
function Wf-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
function Wf-Button([string]$Name, [double]$Seconds = 0.5) { Wait-Ui -Name $Name -Type 'Button' -OffscreenToo -Seconds $Seconds }
function Wf-Press([string]$Name, [double]$Seconds = 8) {
    $b = Wf-Button $Name $Seconds
    if (-not $b) { return $false }
    [void](Invoke-Element $b); $true
}
function Wf-Gone([string]$Name, [double]$Seconds = 8) { [bool](Wait-Until { -not (Find-Ui -Name $Name -Type 'Button' -OffscreenToo) } -Seconds $Seconds -PollMs 200) }
# tells Sam what to do next, and gives what came of it
function Wf-Sam([string]$Verb, [double]$Seconds = 60) {
    $script:wfN++
    [IO.File]::WriteAllText((Wf-File "cmd-$($script:wfN).txt"), $Verb)
    $done = Wf-File "done-$($script:wfN).txt"
    $got = Wait-Until { if (Test-Path -LiteralPath $done) { try { $t = [IO.File]::ReadAllText($done); if ($t) { $t } } catch { } } } -Seconds $Seconds -PollMs 200
    "$got"
}
# what Sam's party said, so far
function Wf-SamSaid([string]$Like, [double]$Seconds = 20) {
    [bool](Wait-Until { try { @(Get-Content -LiteralPath (Wf-File 'lines.txt') -ErrorAction Stop | Where-Object { $_ -like $Like }).Count -gt 0 } catch { $false } } -Seconds $Seconds -PollMs 300)
}
function Wf-SamCount([string]$Like) { try { @(Get-Content -LiteralPath (Wf-File 'lines.txt') -ErrorAction Stop | Where-Object { $_ -like $Like }).Count } catch { 0 } }
# Sam's state: active|connected|relayed|an invite waits
function Wf-SamState { try { "$([IO.File]::ReadAllText((Wf-File 'state.txt')))" } catch { '' } }
function Wf-Chosen($Box) {
    try { return $Box.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()[0].Current.Name } catch { }
    try { return $Box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { 'not read' }
}
function Wf-Value([string]$Name) { $b = Find-Ui -Name $Name -Type 'Edit' -OffscreenToo; if ($b) { $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '' } }
function Wf-Screen([switch]$Party) {
    Open-Nav 'Friends'
    # during a party the page's "Watch party" and nothing else; without one the page's own button while there is no friend, else the friend's card's
    $ways = if ($Party) { @('Watch party') } else { @('Watch together with Sam', 'Watch together (Beta)') }
    $way = Wait-Until { foreach ($n in $ways) { $b = Find-Ui -Name $n -Type 'Button' -OffscreenToo; if ($b -and $b.Current.IsEnabled) { return $n } } } -Seconds 15 -PollMs 300
    if ($way) { [void](Wf-Press $way 15) }
    [void](Wait-Until { (Find-Ui -Name 'Connect another way' -Type 'Button') -or (Find-Ui -Name 'Leave the watch party' -Type 'Button') } -Seconds 10 -PollMs 200)
    Start-Sleep -Milliseconds 600
}
# opens or folds 'Connect another way' (an Expander: its own pattern)
function Wf-Fold($Expander, [bool]$Open) {
    if (-not $Expander) { return }
    $p = $Expander.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($Open) { $p.Expand() } else { $p.Collapse() }
    Start-Sleep -Milliseconds 500
}
function Wf-Close { Key 0x1B; Start-Sleep -Milliseconds 800 }
# the keyboard on the button named $Name; true when it got there
function Wf-Focus([string]$Name) {
    $b = Wf-Button $Name 8
    if (-not $b) { return $false }
    [void][OffscreenUi]::SetFocus($b); Start-Sleep -Milliseconds 500
    $f = Focused-Element
    [bool]($f -and $f.name -eq $Name)
}
# the focused element's name once it is $Want (up to $Seconds), else what has the keyboard at the end
function Wf-Lands([string]$Want, [double]$Seconds = 6) {
    $got = Wait-Until { $f = Focused-Element; if ($f -and $f.name -eq $Want) { $f.name } } -Seconds $Seconds -PollMs 150
    if ($got) { return $got }
    $f = Focused-Element
    if ($f) { "$($f.name) ($($f.type))" } else { 'nothing' }
}
$wfOld = @('Your address for the friend', "Paste your friend's invite", "Paste your friend's answer")
function Wf-OldShown { @($wfOld | Where-Object { Find-Ui -Name $_ -Type 'Edit' }).Count }

# ---- 1. the inbox off
Wf-Screen
Check "watch123 [$wfTag]: inbox off: the screen says what one-click invites need, with the switch" ((Wf-Has 'Inviting a friend with one click needs Friends, which is off.' 8) -and [bool](Wf-Button 'Turn on Friends')) ''
Check "watch123 [$wfTag]: and what the Friends page says by its switch, before it is pressed" ((Wf-Has 'your IP address') -and (Wf-Has 'never names or titles')) ''
Check "watch123 [$wfTag]: nothing to paste or type is on the screen: the older ways are folded away" ([bool](Wf-Button 'Connect another way') -and (Wf-OldShown) -eq 0) "boxes shown: $(Wf-OldShown)"
Check "watch123 [$wfTag]: opening the screen made no key and asked the relay nothing" (-not (Test-Path -LiteralPath (Join-Path $DataDir 'inbox.json'))) ''
Shot 'watch-inbox-off'
$wfMore = Wf-Button 'Connect another way'
Wf-Fold $wfMore $true
Check "watch123 [$wfTag]: 'Connect another way' opens what the screen had: an address and a port, and an invite to paste" ([bool](Wait-Ui -Name 'Your address for the friend' -Type 'Edit' -Seconds 5) -and [bool](Find-Ui -Name 'Port' -Type 'Edit' -OffscreenToo) -and [bool](Find-Ui -Name "Paste your friend's invite" -Type 'Edit' -OffscreenToo) -and [bool](Wf-Button 'Make an invite')) ''
Start-Sleep -Milliseconds 500
Shot 'watch-another-way'
Wf-Fold $wfMore $false
Check "watch123 [$wfTag]: and folds again" ((Wf-OldShown) -eq 0) ''
Check "watch123 [$wfTag]: 'Turn on Friends' turns it on, and says nobody can be invited yet" ((Wf-Press 'Turn on Friends') -and (Wf-Has 'Nobody to invite yet.' 20) -and (Test-Path -LiteralPath (Join-Path $DataDir 'inbox.json'))) ''
Start-Sleep -Milliseconds 500
Shot 'watch-nobody-yet'
Wf-Close

# ---- 2. friends
Open-Nav 'Friends'
# 1.23 (friends, modern): this PC's link is in the "Add a friend" panel; somebody asking is a card with "Add <name>"
Check "watch123 [$wfTag]: Add a friend opens the panel with this PC's link" ((Wf-Press 'Add a friend' 15) -and [bool](Wait-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo -Seconds 15)) ''
$wfLink = Wait-Until { $v = Wf-Value 'Your friend link'; if ($v) { $v } } -Seconds 15 -PollMs 200
[IO.File]::WriteAllText((Wf-File 'app-link.txt'), "$wfLink")
[void](Wf-Press 'Close Add a friend' 5)
Check "watch123 [$wfTag]: Sam opened this PC's link and asks" ([bool](Wf-Button 'Add Sam' 40)) ''
Check "watch123 [$wfTag]: Add makes them friends" ((Wf-Press 'Add Sam') -and (Wf-Has 'Their key' 8) -and (Wf-Press 'Add') -and (Wf-Has 'You and Sam are friends now.' 10)) ''
$wfRow = Wf-Button 'Watch together with Sam' 10
$wfMenu = Wf-Button 'More for Sam' 10
if ($wfRow) { try { $wfRow.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch { } }
Start-Sleep -Milliseconds 600
$wfDrawn = 'not found'
$wfRowOk = $false
if ($wfRow -and $wfMenu) {
    $wfA = $wfRow.Current.BoundingRectangle; $wfB = $wfMenu.Current.BoundingRectangle
    $wfDrawn = "Watch together $([int]$wfA.Left)-$([int]$wfA.Right) x $([int]$wfA.Top)-$([int]$wfA.Bottom), menu $([int]$wfB.Left)-$([int]$wfB.Right) x $([int]$wfB.Top)-$([int]$wfB.Bottom)"
    # drawn whole, in one line with the menu, in front of it and not under it
    $wfRowOk = $wfA.Width -gt 80 -and $wfA.Height -ge 30 -and $wfB.Width -ge 30 -and $wfA.Right -le $wfB.Left -and [Math]::Abs(($wfA.Top + $wfA.Bottom) - ($wfB.Top + $wfB.Bottom)) -lt 12
}
Check "watch123 [$wfTag]: Sam's card has Watch together, named for Sam, drawn whole in front of its '...' menu" $wfRowOk $wfDrawn
Check "watch123 [$wfTag]: the card says they are friends, and nothing of a status: nobody shares one until they choose it" ((Wf-Has "You're friends" 5) -and -not (Find-Ui -Name 'Online' -Type 'Text' -OffscreenToo) -and -not (Find-Ui -Name "can see when you" -Contains -OffscreenToo)) ''
if ($wfRow) { try { $wfRow.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch { } }
Start-Sleep -Milliseconds 900
Shot 'watch-friends-row'

# ---- 3. host: one press, by keyboard (Enter on the card's button), so the way back can be read too
$wfKeyboard = Wf-Focus 'Watch together with Sam'
if ($wfKeyboard) { Key 0x0D } elseif ($wfRow) { [void](Invoke-Element $wfRow) }
$wfInvite = Wf-Button 'Invite Sam to watch together' 10
$wfWho = Find-Ui -Name 'Friend to watch with' -Type 'ComboBox'
Check "watch123 [$wfTag]: the row's button opens the screen with Sam picked and Invite ready" ([bool]$wfInvite -and $wfWho -and (Wf-Chosen $wfWho) -eq 'Sam' -and $wfInvite.Current.IsEnabled) $(if ($wfWho) { "picked: '$(Wf-Chosen $wfWho)'" })
Check "watch123 [$wfTag]: it says what the relay sees" (Wf-Has 'The position, pause state, speed, title id and both names are encrypted') ''
# Esc before anything is invited: the keyboard is back on the card's button, not at the top of the page; then the screen again, as before
Wf-Close
$wfBack = Wf-Lands 'Watch together with Sam'
Check "watch123 [$wfTag]: Esc closes the screen and the keyboard is back on Sam's Watch together" ($wfKeyboard -and $wfBack -eq 'Watch together with Sam') "the keyboard is on: $wfBack"
if ($wfBack -eq 'Watch together with Sam') { Key 0x0D } else { [void](Wf-Press 'Watch together with Sam' 10) }
$wfInvite = Wf-Button 'Invite Sam to watch together' 10
Start-Sleep -Milliseconds 500
Shot 'watch-invite'
if ($wfInvite) { [void](Invoke-Element $wfInvite) }
Check "watch123 [$wfTag]: Invite: 'Waiting for Sam to join', with Leave and nothing to copy or open" ((Wf-Has 'Waiting for Sam to join' 15) -and [bool](Wf-Button 'Leave the watch party') -and (Wf-OldShown) -eq 0 -and -not (Find-Ui -Name 'Invite for your friend' -Type 'Edit') -and -not (Find-Ui -Name 'Connect another way' -Type 'Button')) ''
Start-Sleep -Milliseconds 400
Shot 'watch-waiting'
$wfDid = Wf-Sam 'join'
# 1.23.12: the screen closed itself once the invite went out, and the party's bar has the rest; the screen opened again says how it travels
$wfIn = Wf-Has 'Waiting for Sam to start something.' 40
Shot 'watch-bar'
Check "watch123 [$wfTag]: the bar on the page says Sam is in" $wfIn ''
# the screen closed onto Sam's Watch together, which is off during a party: the keyboard goes to the one button that opens the party
$wfAt = Wf-Lands 'Watch party' 3
Check "watch123 [$wfTag]: with a party on, the keyboard is on Watch party, not nowhere" ($wfAt -eq 'Watch party') "the keyboard is on: $wfAt"
Wf-Screen -Party
Check "watch123 [$wfTag]: Sam pressed Join: 'Watching with Sam.' with nothing pasted or pressed here" ($wfDid -eq 'ok' -and (Wf-Has 'Watching with Sam.' 40)) "Sam's join: $wfDid; Sam's state: $(Wf-SamState)"
Check "watch123 [$wfTag]: one line says how it travels, with no address or port" (Wf-Has "Connected through Nixie's relay. It can't read or change what is sent." 5) ''
Start-Sleep -Milliseconds 400
Shot 'watch-watching'
Wf-Close
$wfOnParty = Wf-Focus 'Watch party'
$null = Wf-Sam 'leave'
Check "watch123 [$wfTag]: Sam left: the window says why, with the screen closed" (Wf-Has 'The watch party ended: Sam left.' 30) ''
Start-Sleep -Milliseconds 400
Shot 'watch-ended'
$wfAt = Wf-Lands 'Watch together with Sam' 3
Check "watch123 [$wfTag]: and the keyboard, on Watch party until it went, is on Sam's Watch together" ($wfOnParty -and $wfAt -eq 'Watch together with Sam') "on Watch party: $wfOnParty; the keyboard is on: $wfAt"

# ---- 4. guest: the card, and Not now
Open-Nav 'Home'
Start-Sleep -Milliseconds 2500
$wfDid = Wf-Sam 'invite-plain'
$wfJoin = Wf-Button "Join Sam's watch party" 30
Check "watch123 [$wfTag]: Sam's invite is a card: 'Sam invites you to watch together.' with Join and Not now, named" ($wfDid -eq 'ok' -and [bool]$wfJoin -and (Wf-Has 'Sam invites you to watch together.') -and [bool](Wf-Button "Not now: turn down Sam's invite")) "Sam's invite: $wfDid"
Start-Sleep -Milliseconds 2500
Check "watch123 [$wfTag]: and nothing is joined by itself" ((Wf-SamState) -like 'True|False|*' -and [bool](Wf-Button "Join Sam's watch party")) "Sam's state: $(Wf-SamState)"
Shot 'watch-card'
$wfBefore = Wf-SamCount "*can't join right now*"
Check "watch123 [$wfTag]: Not now takes the card away" ((Wf-Press "Not now: turn down Sam's invite") -and (Wf-Gone "Join Sam's watch party")) ''
Check "watch123 [$wfTag]: and Sam is told, and stops waiting" ((Wf-SamSaid "*can't join right now*" 30) -and (Wf-SamCount "*can't join right now*") -gt $wfBefore -and [bool](Wait-Until { (Wf-SamState) -like 'False|*' } -Seconds 10 -PollMs 200)) "Sam's state: $(Wf-SamState)"

# ---- 4b. the invite's card and the Friends page: neither takes the keyboard from the other
Open-Nav 'Friends'
$wfOnCard = Wf-Focus 'More for Sam'
$wfDid = Wf-Sam 'invite-plain'
$wfJoin = Wf-Button "Join Sam's watch party" 30
Start-Sleep -Milliseconds 1200
$wfAt = Wf-Lands 'More for Sam' 1
Check "watch123 [$wfTag]: an invite's card comes with the Friends page open, and the keyboard stays on Sam's card" ($wfOnCard -and $wfDid -eq 'ok' -and [bool]$wfJoin -and $wfAt -eq 'More for Sam') "the keyboard is on: $wfAt"
Shot 'watch-card-on-friends'
# Not now by keyboard: the card goes, and the keyboard is on the page again, where it was
$wfOnNotNow = Wf-Focus "Not now: turn down Sam's invite"
Key 0x0D
$wfGone = Wf-Gone "Join Sam's watch party"
$wfAt = Wf-Lands 'More for Sam'
Check "watch123 [$wfTag]: Not now by keyboard takes the card away and gives the keyboard back to Sam's card" ($wfOnNotNow -and $wfGone -and $wfAt -eq 'More for Sam') "on Not now: $wfOnNotNow; the card gone: $wfGone; the keyboard is on: $wfAt"
[void](Wait-Until { (Wf-SamState) -like 'False|*' } -Seconds 15 -PollMs 200)

# ---- 5. guest: Join
$wfDid = Wf-Sam 'invite'
Check "watch123 [$wfTag]: a second invite has its card again" ($wfDid -eq 'ok' -and [bool](Wf-Button "Join Sam's watch party" 30)) "Sam's invite: $wfDid"
Start-Sleep -Milliseconds 1500 # the title is looked up meanwhile
Check "watch123 [$wfTag]: Join opens the title Sam picked" ((Wf-Press "Join Sam's watch party") -and [bool](Wait-ItemPage 'Electric Ravenmoor' 40)) ''
Check "watch123 [$wfTag]: and the party is on, through the relay's room" ([bool](Wait-Until { (Wf-SamState) -like 'True|True|True|*' } -Seconds 40 -PollMs 200) -and (Wf-Gone "Join Sam's watch party" 5)) "Sam's state: $(Wf-SamState)"
Start-Sleep -Milliseconds 1200
Shot 'watch-joined'
Wf-Screen -Party
Check "watch123 [$wfTag]: the screen says whose party it is and how it travels, and has Leave" ((Wf-Has "Sam" 5) -and (Wf-Has "Connected through Nixie's relay" 10) -and [bool](Wf-Button 'Leave the watch party') -and (Wf-OldShown) -eq 0) ''
Shot 'watch-guest-screen'
$wfBefore = Wf-SamCount '*ended: * left.'
Check "watch123 [$wfTag]: Leave: 'You left the watch party.', and Sam is told why" ((Wf-Press 'Leave the watch party') -and (Wf-Has 'You left the watch party.' 10) -and [bool](Wait-Until { (Wf-SamCount '*ended: * left.') -gt $wfBefore } -Seconds 30 -PollMs 300)) ''
Wf-Close

# ---- 6. the player's chip
Open-Nav 'Friends'
[void](Wf-Press 'Watch together with Sam' 15)
[void](Wf-Press 'Invite Sam to watch together' 10)
[void](Wf-Has 'Waiting for Sam to join' 15)
$wfDid = Wf-Sam 'join'
[void](Wf-Has 'Waiting for Sam to start something.' 40); Wf-Screen -Party
Check "watch123 [$wfTag]: a second party with Sam" ($wfDid -eq 'ok' -and (Wf-Has 'Watching with Sam.' 40)) "Sam's join: $wfDid"
Wf-Close
$script:page = 'friends'
Step-Play
$wfLeave = Wait-Ui -Name 'Leave the watch party' -Type 'Button' -Seconds 10
$wfChip = Find-Ui -Name 'Watching with Sam' -Type 'Text'
Check "watch123 [$wfTag]: the player's top bar has the chip 'Watching with Sam' and Leave" ([bool]$wfLeave -and [bool]$wfChip) ''
if ($wfLeave -and $wfChip) {
    $wfA = $wfChip.Current.BoundingRectangle; $wfB = $wfLeave.Current.BoundingRectangle; $wfT = (Find-Ui -Id 'TitleText')
    $wfTitle = if ($wfT) { $wfT.Current.BoundingRectangle } else { $null }
    Check "watch123 [$wfTag]: the chip is drawn whole, beside Leave, and the title doesn't run under it" ($wfA.Width -gt 60 -and $wfB.Width -gt 30 -and $wfA.Right -le $wfB.Left + 1 -and (-not $wfTitle -or $wfTitle.Right -le $wfA.Left)) "chip $([int]$wfA.Left)-$([int]$wfA.Right), Leave $([int]$wfB.Left)-$([int]$wfB.Right), title to $(if ($wfTitle) { [int]$wfTitle.Right })"
}
Shot 'watch-player-chip'
$wfBefore = Wf-SamCount '*ended: * left.'
if ($wfLeave) { [void](Invoke-Element $wfLeave) }
Check "watch123 [$wfTag]: Leave on the chip: the chip goes, Sam is told, and the film stays" ((Wf-Gone 'Leave the watch party') -and [bool](Wait-Until { (Wf-SamCount '*ended: * left.') -gt $wfBefore } -Seconds 30 -PollMs 300) -and [bool](Find-Ui -Id 'PlayPauseButton')) ''
Start-Sleep -Milliseconds 600
Shot 'watch-player-left'
Step-Leave

# ---- 6b. a Join that joins nothing (the invite is a direct one made the older way, and this Nixie's Direct link is off): the card stays, the
# keyboard is on Join again, and when that card goes later it takes the keyboard from nothing the person went on with. The press's mark was left
# set: the card's going then put the keyboard back where it was before the card, out of whatever was being typed in.
if ($env:NIXIE_WATCH_DIRECT -ne '1') {
    Open-Nav 'Friends'
    $wfOnCard = Wf-Focus 'More for Sam'
    $null = Wf-Sam 'direct-on'
    $wfDid = Wf-Sam 'invite-hand'
    $wfJoin = Wf-Button "Join Sam's watch party" 30
    $wfOnJoin = Wf-Focus "Join Sam's watch party"
    Key 0x0D
    $wfSaid = Wf-Has 'This invite is for a direct link.' 10
    $wfJoin = Wf-Button "Join Sam's watch party" 5
    $wfNotNow = Wf-Button "Not now: turn down Sam's invite" 5
    Check "watch123 [$wfTag]: Join on an invite that needs Direct link says so, and the card stays with both buttons working" ($wfDid -eq 'ok' -and $wfSaid -and $wfJoin -and $wfNotNow -and $wfJoin.Current.IsEnabled -and $wfNotNow.Current.IsEnabled) "Sam's invite: $wfDid; said: $wfSaid"
    $wfAt = Wf-Lands "Join Sam's watch party" 3
    Check "watch123 [$wfTag]: and the keyboard is on Join again, not somewhere on the page" ($wfOnCard -and $wfOnJoin -and $wfAt -eq "Join Sam's watch party") "the keyboard is on: $wfAt"
    Shot 'watch-join-needs-direct'
    # the person goes on with something else; then Sam's newer invite takes the older one's place, so the older card goes
    $wfElse = Wf-Focus 'Add a friend'
    $null = Wf-Sam 'leave'
    $null = Wf-Sam 'direct-off'
    $wfDid = Wf-Sam 'invite-plain'
    Start-Sleep -Milliseconds 3000
    $wfAt = Wf-Lands 'Add a friend' 1
    Check "watch123 [$wfTag]: that card going later moves no keyboard: it stays where the person put it" ($wfElse -and $wfDid -eq 'ok' -and [bool](Wf-Button "Join Sam's watch party" 5) -and $wfAt -eq 'Add a friend') "Sam's newer invite: $wfDid; the keyboard is on: $wfAt"
    [void](Wf-Press "Not now: turn down Sam's invite")
    [void](Wf-Gone "Join Sam's watch party")
    [void](Wait-Until { (Wf-SamState) -like 'False|*' } -Seconds 15 -PollMs 200)
}

# ---- 7. the direct pass (NIXIE_WATCH_DIRECT=1: run.ps1 turned this Nixie's Direct link on, with a STUN list nobody answers, so the invite names this
# PC's own addresses only): a direct link between this Nixie and Sam's, then Sam with Direct link off, whom this Nixie follows into the relay's room
if ($env:NIXIE_WATCH_DIRECT -eq '1') {
    $wfOn = Wf-Sam 'direct-on'
    Wf-Screen
    Check "watch123 [$wfTag] direct: with Direct link on, the paragraph says when the relay is used" (Wf-Has "If your two PCs can't connect directly, or your friend has Direct link off, the party goes through Nixie's relay" 8) ''
    [void](Wf-Press 'Invite Sam to watch together' 10)
    Check "watch123 [$wfTag] direct: Invite: 'Waiting for Sam to join' (the address lookup first)" (Wf-Has 'Waiting for Sam to join' 30) "Sam's Direct link: $wfOn"
    $wfDid = Wf-Sam 'join'
    [void](Wf-Has 'Waiting for Sam to start something.' 40); Wf-Screen -Party
    Check "watch123 [$wfTag] direct: Sam pressed Join: 'Watching with Sam.', directly between the two" ($wfDid -eq 'ok' -and (Wf-Has 'Watching with Sam.' 40) -and (Wf-Has 'Connected directly between your two PCs.' 5)) "Sam's join: $wfDid; Sam's state: $(Wf-SamState)"
    Check "watch123 [$wfTag] direct: and Sam's side is connected, not through the relay" ([bool](Wait-Until { (Wf-SamState) -like 'True|True|False|*' } -Seconds 10 -PollMs 300)) "Sam's state: $(Wf-SamState)"
    Start-Sleep -Milliseconds 400
    Shot 'watch-direct'
    [void](Wf-Press 'Leave the watch party')
    Check "watch123 [$wfTag] direct: Leave ends it on both sides" ((Wf-Has 'You left the watch party.' 10) -and [bool](Wait-Until { (Wf-SamState) -like 'False|*' } -Seconds 40 -PollMs 300)) "Sam's state: $(Wf-SamState)"

    $wfOff = Wf-Sam 'direct-off'
    [void](Wf-Press 'Invite Sam to watch together' 10)
    [void](Wf-Has 'Waiting for Sam to join' 30)
    $wfDid = Wf-Sam 'join'
    [void](Wf-Has 'Waiting for Sam to start something.' 40); Wf-Screen -Party
    Check "watch123 [$wfTag] direct: Sam's Direct link is off: this Nixie follows into the room, with nothing pressed here" ($wfDid -eq 'ok' -and (Wf-Has 'Watching with Sam.' 40) -and (Wf-Has "Connected through Nixie's relay. It can't read or change what is sent." 5)) "Sam's join: $wfDid; Sam's Direct link: $wfOff; Sam's state: $(Wf-SamState)"
    Start-Sleep -Milliseconds 400
    Shot 'watch-direct-then-room'
    [void](Wf-Press 'Leave the watch party')
    [void](Wf-Has 'You left the watch party.' 10)
    Wf-Close
}

# ---- 7b. the screen is let go after every opening (the memory review's M1: each opening kept the whole screen and its view model until Nixie
# closed). It was opened above from the page's button and Sam's row, and invites showed their card; here 10 more times from Sam's row. (A title's
# menu and W in the player open it through the same one function, DialogCommands.WatchTogetherFor.) The app counts what is alive after a full collection at each navigation (NIXIE_HARNESS_LEAKS=1, set by run.ps1).
function Wf-Alive {
    $file = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $file) { return $null }
    $hit = Select-String -LiteralPath $file.FullName -Pattern '\[leak\] live objects: (.*?)(?: \{[\w.-]+ t\d+\})?$' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if ($hit) { $hit.Matches[0].Groups[1].Value.Trim() } else { $null }
}
function Wf-AliveCount([string]$Line, [string]$Type) { $n = 0; foreach ($part in @("$Line" -split ',\s*')) { if ($part.Trim() -match "^$Type\s+(\d+)$") { $n += [int]$Matches[1] } }; $n }
Open-Nav 'Friends'
$wfOpened = 0
for ($i = 1; $i -le 10; $i++) {
    if ((Wf-Press 'Watch together with Sam' 15) -and (Wf-Button 'Invite Sam to watch together' 10)) { $wfOpened++ }
    Wf-Close
    [void](Wf-Gone 'Invite Sam to watch together' 5)
}
Open-Nav 'Home'; Start-Sleep -Seconds 2
Open-Nav 'Friends'; Start-Sleep -Seconds 2
$wfAlive = Wf-Alive
Check "watch123 [$wfTag]: after 10 more openings from Sam's row, the screens and their view models are let go" ($wfOpened -eq 10 -and $null -ne $wfAlive -and (Wf-AliveCount $wfAlive 'WatchTogetherDialog') -le 1 -and (Wf-AliveCount $wfAlive 'WatchTogetherViewModel') -le 1 -and (Wf-AliveCount $wfAlive 'Border') -le 1) "opened $wfOpened of 10; screens alive $(Wf-AliveCount $wfAlive 'WatchTogetherDialog') (at most 1), their view models $(Wf-AliveCount $wfAlive 'WatchTogetherViewModel') (at most 1), invite cards $(Wf-AliveCount $wfAlive 'Border') (at most 1); the app's line: $wfAlive"

# ---- 8. the friend inbox turned off in Settings with an invite out: the invite is taken back first, so Sam's card goes at once (it stayed until
# the invite ran out, with a Join that could not work)
Open-Nav 'Friends'
[void](Wf-Press 'Watch together with Sam' 15)
[void](Wf-Press 'Invite Sam to watch together' 10)
[void](Wf-Has 'Waiting for Sam to join' 30)
Wf-Close
$wfCard = [bool](Wait-Until { (Wf-SamState) -like '*|True' } -Seconds 30 -PollMs 200)
Open-Nav 'Settings'
$wfSwitch = Wait-Until { Find-Ui -Name 'Friends' -Id 'FriendInboxSwitch' -OffscreenToo } -Seconds 15 -PollMs 250
$wfBefore = Wf-SamCount '*took the invite back*'
if ($wfSwitch) { $wfSwitch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
Check "watch123 [$wfTag]: the friend inbox turned off with an invite out: the window says the invite was taken back, and why" ([bool]$wfSwitch -and (Wf-Has 'The invite to Sam was taken back: you turned Friends off.' 10)) ''
Check "watch123 [$wfTag]: and Sam's card goes at once, with the word that it was taken back" ($wfCard -and [bool](Wait-Until { (Wf-SamState) -like 'False|*|False' } -Seconds 10 -PollMs 200) -and [bool](Wait-Until { (Wf-SamCount '*took the invite back*') -gt $wfBefore } -Seconds 10 -PollMs 300)) "Sam had the card: $wfCard; Sam's state: $(Wf-SamState)"
Start-Sleep -Milliseconds 400
Shot 'watch-inbox-off-invite-out'
