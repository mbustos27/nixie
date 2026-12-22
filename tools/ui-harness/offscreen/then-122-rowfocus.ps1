# Nixie 1.22 (accessibility audit, FR-2): on the Friends page, Add, Don't add, Dismiss and Remove take their own row out of its list.
# Nixie 1.23 (friends, modern): a request's button is "Add <name>" (it was "Answer <name>"), Remove is in the friend's "..." menu
# ("More for <name>"), with an Undo, and the page's first control is Add a friend.
# Where the keyboard lands afterwards, read from the running Nixie as a screen reader is told (the focused element's name):
# the same button of the row that takes its place, else of the row before, else the page's first control.
# tools\ui-harness\rowfocus\run.ps1 starts the relay, the friends (the Core test RowFocusHarnessPeer) and this:
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Setting FriendInboxRelay=<it> -Then offscreen\then-122-rowfocus.ps1   (NIXIE_ROWFOCUS_PEER=<folder>)
#   1. Robin's link adds Robin and turns the inbox on; four people ask (Ava, Ben, Cleo, Dev), Robin sends three suggestions;
#   2. Don't add on the first row: the next row's Don't add;
#   3. Answer on the last row, yes in its window: once the window has closed, the row before's Answer (the least sure case);
#   4. Answer on a row, no in its window: the row stays, and so does the keyboard;
#   5. Answer on the first of two, yes: the next row's Answer; on the only row, yes: the page's first control;
#   6. Dismiss on the first suggestion: the next one's Dismiss, with Undo offered; again; on the only one: the page's first control;
#   7. Remove in the first friend's menu: the next one's "..."; Undo brings the friend back; in the last one's menu: the one before;
#      a held Enter on "..." opens the menu and removes nobody, and Esc gives the keyboard back; on the only friend: the page's first control.
# Every press is a key posted to the window, as the keyboard's (Enter), never a UI Automation Invoke: Invoke moves no focus.
# Dot-sourced by drive.ps1: every name here starts with rf / Rf. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
$rfPeer = $env:NIXIE_ROWFOCUS_PEER
if (-not $rfPeer) { throw 'NIXIE_ROWFOCUS_PEER is not set: run tools\ui-harness\rowfocus\run.ps1' }
$rfTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
$rfFirst = 'Add a friend'
function Rf-File([string]$Name) { Join-Path $rfPeer $Name }
function Rf-Read([string]$Name, [double]$Seconds = 30) { Wait-Until { if (Test-Path -LiteralPath (Rf-File $Name)) { , @(Get-Content -LiteralPath (Rf-File $Name)) } } -Seconds $Seconds -PollMs 200 }
function Rf-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
# the names of the page's buttons that start with $Prefix, top to bottom (the list's rows in order)
function Rf-Rows([string]$Prefix) {
    $isButton = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $isButton) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like "$Prefix*" })
}
function Rf-Focus([string]$Name) {
    $b = Wait-Ui -Name $Name -Type 'Button' -OffscreenToo -Seconds 8
    if (-not $b) { return $false }
    [void][OffscreenUi]::SetFocus($b); Start-Sleep -Milliseconds 500
    $f = Focused-Element
    [bool]($f -and $f.name -eq $Name)
}
# the focused element's name once it is $Want (up to $Seconds), else what has the focus at the end ('nothing' when nothing has)
function Rf-Lands([string]$Want, [double]$Seconds = 6) {
    $got = Wait-Until { $f = Focused-Element; if ($f -and $f.name -eq $Want) { $f.name } } -Seconds $Seconds -PollMs 150
    if ($got) { return $got }
    $f = Focused-Element
    if ($f) { "$($f.name) ($($f.type))" } else { 'nothing' }
}
# Enter on the button named $Press, then where the keyboard is; $Dialog: the button (or, with -DialogType MenuItem, the menu's item) to press
# by keyboard in what opens first
function Rf-Step([string]$What, [string]$Press, [string]$Want, [string]$Dialog, [string]$DialogType = 'Button') {
    if (-not (Rf-Focus $Press)) { Check "rowfocus122 [$rfTag]: $What" $false "could not put the keyboard on '$Press'"; return }
    Key 0x0D
    if ($Dialog) {
        $d = Wait-Ui -Name $Dialog -Type $DialogType -Seconds 10
        if (-not $d) { Check "rowfocus122 [$rfTag]: $What" $false "'$Dialog' did not open"; return }
        Start-Sleep -Milliseconds 600
        [void][OffscreenUi]::SetFocus($d); Start-Sleep -Milliseconds 300
        Key 0x0D
        [void](Wait-Until { -not (Find-Ui -Name $Dialog -Type $DialogType) } -Seconds 10 -PollMs 150)
    }
    $got = Rf-Lands $Want
    Check "rowfocus122 [$rfTag]: $What" ($got -eq $Want) "the keyboard is on: $got (wanted: $Want)"
}

# ---- 1. the lists
$rfRobin = @(Rf-Read 'robin.txt' 60)
Open-Nav 'Home'; Start-Sleep -Milliseconds 1500
$rfLink = Start-Process -FilePath $Exe -ArgumentList @('--data-dir', ('"' + $DataDir + '"'), '--link', ('"' + $rfRobin[0] + '"')) -PassThru
$null = $rfLink.Handle
if (-not $rfLink.WaitForExit(20000)) { try { $rfLink.Kill() } catch { } }
$rfAdd = Wait-Ui -Name 'Turn on and add' -Type 'Button' -Seconds 15
if ($rfAdd) { [void](Invoke-Element $rfAdd) }
Start-Sleep -Milliseconds 400
Shot 'friends-added-by-link'
# "Added Robin. Once they add you too..." or, when Robin's yes came back first, "You and Robin are friends now."
$rfSaid = Wait-Until { if ((Rf-Has 'Added Robin' 0.2) -or (Rf-Has 'You and Robin are friends now' 0.2)) { $true } } -Seconds 15 -PollMs 100
# Robin suggests nothing until this is written, so no suggestion's own line is said over that one: it has to be seen
[IO.File]::WriteAllText((Rf-File 'added-seen.txt'), "$([bool]$rfSaid)")

Open-Nav 'Friends'
Check "rowfocus122 [$rfTag]: it says Robin is added (the inbox is on)" ([bool]$rfSaid) ''
Check "rowfocus122 [$rfTag]: and Robin is there as a card" (Rf-Has 'More for Robin' 15) ''
# the link is in the Add a friend panel: opened and closed by keyboard, which leaves the keyboard on the button.
# Opened with a held Enter (the press, four of the keyboard's repeats, the key up): the panel puts the keyboard on Copy, and the repeats
# must not press it (Copy says "Your link is copied"). The clipboard itself is not read or written here: it is the one of the person
# at this PC, whose desktop shares it with the hidden one.
[void](Rf-Focus $rfFirst); Key 0x0D
$rfScan = [OffscreenUi]::ScanCode(0x0D)
foreach ($rfI in 1..4) {
    Start-Sleep -Milliseconds 120
    [void][OffscreenUi]::PostMessage($script:lastKeyWindow, 0x0100, [IntPtr]0x0D, [IntPtr][long](1 -bor ($rfScan -shl 16) -bor (1 -shl 30)))
}
[void][OffscreenUi]::PostMessage($script:lastKeyWindow, 0x0101, [IntPtr]0x0D, [IntPtr][long](1 -bor ($rfScan -shl 16) -bor (1 -shl 30) -bor 0x80000000))
[void](Wait-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo -Seconds 15)
Start-Sleep -Milliseconds 600
Check "rowfocus122 [$rfTag]: a held Enter on Add a friend opens the panel and presses nothing in it: nothing says the link was copied, and the panel is still open" (-not (Rf-Has 'Your link is copied' 0.3) -and -not (Rf-Has 'clipboard' 0.3) -and [bool](Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo)) ''
$rfMine = Wait-Until { $b = Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo; if ($b) { $v = $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; if ($v) { $v } } } -Seconds 10 -PollMs 200
[IO.File]::WriteAllText((Rf-File 'app-link.txt'), "$rfMine")
$rfF = Focused-Element
Check "rowfocus122 [$rfTag]: the add panel opens with the keyboard on Copy, beside this PC's link" ($rfMine -and $rfF -and $rfF.name -eq 'Copy your friend link') "the keyboard is on: $(if ($rfF) { $rfF.name } else { 'nothing' })"
Start-Sleep -Milliseconds 500
Shot 'friends-add-panel'
Key 0x1B
$rfGot = Rf-Lands $rfFirst
Check "rowfocus122 [$rfTag]: Esc closes it and the keyboard is back on Add a friend" ($rfGot -eq $rfFirst -and -not (Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo)) "the keyboard is on: $rfGot"
[void](Rf-Read 'asked.txt' 60)
[void](Rf-Read 'suggested.txt' 60)
function Rf-Asking { @(Rf-Rows 'Add ' | Where-Object { $_ -ne 'Add a friend' -and $_ -notlike 'Add or read*' }) }
$rfAsking = Wait-Until { $r = @(Rf-Asking); if ($r.Count -ge 4) { , $r } } -Seconds 40 -PollMs 300
Check "rowfocus122 [$rfTag]: four people ask, with the page open" ($rfAsking -and $rfAsking.Count -eq 4) "$($rfAsking -join ' | ')"
$rfSuggest = Wait-Until { $r = @(Rf-Rows 'Dismiss the suggestion'); if ($r.Count -ge 3) { , $r } } -Seconds 40 -PollMs 300
Check "rowfocus122 [$rfTag]: three suggestions show" ($rfSuggest -and $rfSuggest.Count -eq 3) "$(@($rfSuggest).Count)"
Start-Sleep -Milliseconds 700
Shot 'rowfocus-lists'

if ($rfAsking -and $rfAsking.Count -eq 4) {
    $rfWho = @($rfAsking | ForEach-Object { $_ -replace '^Add ', '' })   # in the list's order
    # ---- 2. Don't add, first row
    Rf-Step "Don't add on the first row: the next row's Don't add" "Don't add $($rfWho[0])" "Don't add $($rfWho[1])"
    Check "rowfocus122 [$rfTag]: and that row is gone" (-not (Find-Ui -Name "Add $($rfWho[0])" -Type 'Button' -OffscreenToo)) ''
    # ---- 3. Add, last row, yes: after the window closes
    Rf-Step "Add on the last row, then Add: the row before's Add, once the window has closed" "Add $($rfWho[3])" "Add $($rfWho[2])" 'Add'
    Shot 'rowfocus-after-answer'
    # ---- 4. Add, no: nothing goes
    Rf-Step "Add, then Don't add in its window: the row stays and the keyboard is back on its Add" "Add $($rfWho[1])" "Add $($rfWho[1])" "Don't add"
    # ---- 5. Add, first of two, yes; then the only row
    Rf-Step "Add on the first of two, then Add: the next row's Add" "Add $($rfWho[1])" "Add $($rfWho[2])" 'Add'
    Rf-Step "Add on the only row, then Add: the page's first control" "Add $($rfWho[2])" $rfFirst 'Add'
}

# ---- 6. Dismiss (before the friends are removed: a friend's suggestions go with the friend)
$rfSuggest = @(Rf-Rows 'Dismiss the suggestion')
if ($rfSuggest.Count -ge 3) {
    # the three have one name (all from Robin): told apart by their place, so the keyboard is put on each by Tab from the one before
    $rfAll = { @(Rf-Rows 'Dismiss the suggestion').Count }
    [void](Rf-Focus $rfSuggest[0])
    Key 0x0D; Start-Sleep -Milliseconds 1200
    $rfF = Focused-Element
    Check "rowfocus122 [$rfTag]: Dismiss on the first suggestion: the next one's Dismiss" ($rfF -and $rfF.name -eq $rfSuggest[1] -and (& $rfAll) -eq 2) "the keyboard is on: $(if ($rfF) { $rfF.name } else { 'nothing' }); $(& $rfAll) left"
    Check "rowfocus122 [$rfTag]: and Undo is offered" ([bool](Find-Ui -Name 'Undo dismiss' -Type 'Button' -OffscreenToo)) ''
    Key 0x0D; Start-Sleep -Milliseconds 1200
    $rfF = Focused-Element
    Check "rowfocus122 [$rfTag]: Dismiss again: the one that is left" ($rfF -and $rfF.name -eq $rfSuggest[2] -and (& $rfAll) -eq 1) "the keyboard is on: $(if ($rfF) { $rfF.name } else { 'nothing' }); $(& $rfAll) left"
    Key 0x0D
    $rfGot = Rf-Lands $rfFirst
    Check "rowfocus122 [$rfTag]: Dismiss on the only suggestion: the page's first control" ($rfGot -eq $rfFirst -and (& $rfAll) -eq 0) "the keyboard is on: $rfGot"
    Shot 'rowfocus-no-suggestions'
} else {
    Check "rowfocus122 [$rfTag]: suggestions to dismiss" $false "$($rfSuggest.Count) show"
}

# ---- 6b. Nixie 1.23 (friend status): what friends chose to share shows on their cards, and this PC's own choice for a friend arrives at
# the friend's end of the relay and is taken back there. Before the friends are removed.
function Rf-Share([string]$Friend, [string]$Choice) {
    if (-not (Rf-Focus "More for $Friend")) { return $false }
    Key 0x0D
    $m = Wait-Ui -Name "Share with $Friend" -Seconds 8
    if (-not $m) { return $false }
    Start-Sleep -Milliseconds 400
    [void][OffscreenUi]::SetFocus($m); Start-Sleep -Milliseconds 300
    Key 0x0D
    $c = Wait-Ui -Name $Choice -Seconds 8
    if (-not $c) { return $false }
    Start-Sleep -Milliseconds 500
    if ($Choice -eq 'Online status') { Shot 'friends-share-menu' }
    [void][OffscreenUi]::SetFocus($c); Start-Sleep -Milliseconds 300
    Key 0x0D
    [void](Wait-Until { -not (Find-Ui -Name "Share with $Friend") } -Seconds 8 -PollMs 150)
    $true
}
# Friend status is off until the person turns it on (More options): until then the page says so, no card says where a friend is though
# Robin's Nixie shares it, and no friend has a Share with menu
Check "rowfocus122 [$rfTag]: status: off until turned on: the page says so and where the switch is" ((Rf-Has 'Friend status is off' 5) -and (Rf-Has 'Its switch is under More options')) ''
Check "rowfocus122 [$rfTag]: status: off: no card says where a friend is" (-not (Rf-Has 'Robin, Watching') -and -not (Rf-Has ', Online') -and -not (Rf-Has ', Away')) ''
Shot 'friends-status-off'
$rfMore = Find-Ui -Name 'More options' -OffscreenToo
if ($rfMore) { try { $rfMore.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch { try { $rfMore.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } } }
$rfSwitch = Wait-Ui -Name 'Friend status' -Id 'StatusSwitch' -OffscreenToo -Seconds 8
$rfWasOff = $rfSwitch -and $rfSwitch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'Off'
Check "rowfocus122 [$rfTag]: status: its switch is under More options, off, beside what turning it on sends" ($rfWasOff -and (Rf-Has 'Off until you turn it on' 3) -and (Rf-Has 'leave a sealed status for you')) ''
Start-Sleep -Milliseconds 400
Shot 'friends-status-switch'
if ($rfSwitch) { $rfSwitch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
Check "rowfocus122 [$rfTag]: status: turned on: the page no longer says it is off" ([bool](Wait-Until { if (-not (Rf-Has 'Friend status is off' 0.2)) { $true } } -Seconds 10 -PollMs 200)) ''
if ($rfMore) { try { $rfMore.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { } }
Start-Sleep -Milliseconds 500
Check "rowfocus122 [$rfTag]: status: Robin's card says what Robin is watching" ([bool](Wait-Ui -Name 'Robin, Watching Electric Ravenmoor' -Contains -OffscreenToo -Seconds 90)) ''
Check "rowfocus122 [$rfTag]: status: a friend who shares it is Online" ([bool](Wait-Ui -Name ', Online' -Contains -OffscreenToo -Seconds 60)) ''
if ($rfWho -and $rfWho[0] -ne 'Ben') {
    Check "rowfocus122 [$rfTag]: status: Ben, behind for a while, is Away" ([bool](Wait-Ui -Name 'Ben, Away' -Contains -OffscreenToo -Seconds 60)) ''
}
Check "rowfocus122 [$rfTag]: status: the page says nobody sees this PC until picked, and what the relay sees" ((Rf-Has 'nobody does until then') -and (Rf-Has 'sees which keys share')) ''
Check "rowfocus122 [$rfTag]: status: nobody was picked: no card says they see anything" (-not (Rf-Has "Sees when you're online") -and -not (Rf-Has 'and what you')) ''
Start-Sleep -Milliseconds 500
Shot 'friends-status'
$rfOk = Rf-Share 'Robin' 'Online status'
# the notice says what was chosen; that Robin sees it is said on the card, and only once Robin's Nixie took it
Check "rowfocus122 [$rfTag]: status: Share with Robin, Online status, by keyboard: it says what was chosen, and the card says Robin sees it once Robin's Nixie took it" ($rfOk -and (Rf-Has 'Robin is set to Online status.' 8) -and (Rf-Has "Sees when you're online" 30)) ''
$rfGot = Rf-Lands 'More for Robin'
Check "rowfocus122 [$rfTag]: status: and the keyboard is back on Robin's menu button" ($rfGot -eq 'More for Robin') "the keyboard is on: $rfGot"
$rfSees = "$(Rf-Read 'robin-sees.txt' 60)"
Check "rowfocus122 [$rfTag]: status: Robin's Nixie is told this PC is online, and no title" ($rfSees -eq 'Online|') "'$rfSees'"
Shot 'friends-sharing'
$rfOk = Rf-Share 'Robin' 'Nothing'
Check "rowfocus122 [$rfTag]: status: Nothing again: it says so, and the card no longer says Robin sees anything" ($rfOk -and (Rf-Has 'Robin sees nothing of your status now.' 8) -and -not (Rf-Has "Sees when you're online" 0.5)) ''
Check "rowfocus122 [$rfTag]: status: and Robin's Nixie is told so at once" ("$(Rf-Read 'robin-sees-off.txt' 60)" -eq 'Offline') ''

# ---- 7. Remove, in the friend's "..." menu
$rfFriends = Wait-Until { $r = @(Rf-Rows 'More for '); if ($r.Count -ge 4) { , $r } } -Seconds 20 -PollMs 300
Check "rowfocus122 [$rfTag]: four friends, each with its menu (Robin and the three added)" ($rfFriends -and $rfFriends.Count -eq 4) "$($rfFriends -join ' | ')"
Shot 'friends-cards'
if ($rfFriends -and $rfFriends.Count -eq 4) {
    $rfName = @($rfFriends | ForEach-Object { $_ -replace '^More for ', '' })
    # the menu as it opens by keyboard: what it holds, and that it does only that (nobody is removed by opening it)
    if (Rf-Focus $rfFriends[0]) {
        Key 0x0D
        $rfItem = Wait-Ui -Name "Remove $($rfName[0])" -Type 'MenuItem' -Seconds 8
        $rfShare = Find-Ui -Name "Share with $($rfName[0])" -Type 'MenuItem'
        Check "rowfocus122 [$rfTag]: a friend's menu has Share with and Remove, by name" ([bool]$rfItem -and [bool]$rfShare) ''
        Start-Sleep -Milliseconds 500
        Shot 'friends-menu'
        Key 0x1B
        $rfGot = Rf-Lands $rfFriends[0]
        Check "rowfocus122 [$rfTag]: Esc closes the menu: the keyboard is back on its button and nobody is removed" ($rfGot -eq $rfFriends[0] -and @(Rf-Rows 'More for ').Count -eq 4) "the keyboard is on: $rfGot"
    }
    Rf-Step "Remove in the first friend's menu: the next friend's menu button" $rfFriends[0] $rfFriends[1] "Remove $($rfName[0])" 'MenuItem'
    Check "rowfocus122 [$rfTag]: it says who was removed, and offers Undo" ((Rf-Has "Removed $($rfName[0])" 5) -and [bool](Find-Ui -Name 'Undo remove' -Type 'Button' -OffscreenToo)) ''
    Shot 'friends-removed-undo'
    # Undo, by keyboard: the friend is back, and the keyboard is not lost with the button that goes
    if (Rf-Focus 'Undo remove') {
        Key 0x0D
        $rfBack = Wait-Until { $r = @(Rf-Rows 'More for '); if ($r.Count -eq 4) { , $r } } -Seconds 10 -PollMs 200
        Check "rowfocus122 [$rfTag]: Undo brings the friend back" ($rfBack -and $rfBack -contains $rfFriends[0] -and (Rf-Has "$($rfName[0]) is back." 5)) "$($rfBack -join ' | ')"
        $rfGot = Rf-Lands $rfFirst
        Check "rowfocus122 [$rfTag]: and the keyboard is on the page's first control, not nowhere" ($rfGot -eq $rfFirst) "the keyboard is on: $rfGot"
        Check "rowfocus122 [$rfTag]: and Undo is gone" (-not (Find-Ui -Name 'Undo remove' -Type 'Button' -OffscreenToo)) ''
        $rfFriends = @(Rf-Rows 'More for ')
        $rfName = @($rfFriends | ForEach-Object { $_ -replace '^More for ', '' })
    }
    Rf-Step "Remove in the first friend's menu again: the next friend's menu button" $rfFriends[0] $rfFriends[1] "Remove $($rfName[0])" 'MenuItem'
    Rf-Step "Remove in the last friend's menu: the one before's menu button" $rfFriends[3] $rfFriends[2] "Remove $($rfName[3])" 'MenuItem'
    # a held Enter: the press, then four of the keyboard's repeats (bit 30: the key was down), then the key up
    if (Rf-Focus $rfFriends[1]) {
        Key 0x0D
        $rfScan = [OffscreenUi]::ScanCode(0x0D)
        foreach ($rfI in 1..4) {
            Start-Sleep -Milliseconds 120
            [void][OffscreenUi]::PostMessage($script:lastKeyWindow, 0x0100, [IntPtr]0x0D, [IntPtr][long](1 -bor ($rfScan -shl 16) -bor (1 -shl 30)))
        }
        [void][OffscreenUi]::PostMessage($script:lastKeyWindow, 0x0101, [IntPtr]0x0D, [IntPtr][long](1 -bor ($rfScan -shl 16) -bor (1 -shl 30) -bor 0x80000000))
        Start-Sleep -Milliseconds 1500
        $rfLeft = @(Rf-Rows 'More for ')
        Check "rowfocus122 [$rfTag]: a held Enter on a friend's menu button removes nobody" ($rfLeft.Count -eq 2) "left: $($rfLeft -join ' | ')"
        Check "rowfocus122 [$rfTag]: and changes nobody's sharing" (-not (Rf-Has 'is set to' 0.3) -and -not (Rf-Has 'sees nothing' 0.3)) ''
        Key 0x1B; Start-Sleep -Milliseconds 400
        if (Find-Ui -Name "Remove $($rfName[1])" -Type 'MenuItem') { Key 0x1B; Start-Sleep -Milliseconds 400 }   # a submenu was open: once more for the menu
        $rfGot = Rf-Lands $rfFriends[1]
        Check "rowfocus122 [$rfTag]: Esc gives the keyboard back to that button" ($rfGot -eq $rfFriends[1]) "the keyboard is on: $rfGot"
    }
    Rf-Step "Remove in the first of two: the one that is left" $rfFriends[1] $rfFriends[2] "Remove $($rfName[1])" 'MenuItem'
    Rf-Step "Remove on the only friend: the page's first control" $rfFriends[2] $rfFirst "Remove $($rfName[2])" 'MenuItem'
    Check "rowfocus122 [$rfTag]: with nobody left the page says so" (Rf-Has 'No friends yet' 5) ''
    Shot 'rowfocus-no-friends'
}
[IO.File]::WriteAllText((Rf-File 'stop'), '')
