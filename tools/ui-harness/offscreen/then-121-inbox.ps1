# Nixie 1.21 (friend inbox): the inbox as the user meets it, against a relay on this PC (tools\friend-inbox, npm run relay) and two friends played by
# the opt-in Core test InboxHarnessPeer. tools\ui-harness\inbox\run.ps1 starts both and this:
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Setting FriendInboxRelay=<it> -Then offscreen\then-121-inbox.ps1   (NIXIE_INBOX_PEER=<folder>)
#   1. Settings has the switch, off, with what the relay sees; nothing asked the relay;
#   2. a nixie:// link opened as Windows does (a second Nixie.exe --link) asks "Add Robin?" in the Nixie that runs, with Robin's key, and that second one ends;
#      the no is the default; the yes turns the inbox on;
#   3. Robin's suggestion arrives by itself: Home's row;
#   4. Friends has this PC's link; Casey opens it, asks here, is answered;
#   5. a film's menu sends a suggestion to Casey; Casey's watch invite names a typed address: it gets no Join card (1.23, the security review's S1), is filled in under "Connect another way" and is not joined;
#   6. the switch off again;
#   7. (Classic only: nothing of it looks different in a theme) a second window of the same data folder: it says the other one has the inbox, and has
#      the inbox and the links, by itself, once that one is closed;
#   8. a key file that can't be read: Settings offers a new key, and says what it costs.
# Dot-sourced by drive.ps1: every name here starts with ib / Ib. ASCII only.
$ibPeer = $env:NIXIE_INBOX_PEER
if (-not $ibPeer) { throw 'NIXIE_INBOX_PEER is not set: run tools\ui-harness\inbox\run.ps1' }
$ibTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
function Ib-File([string]$Name) { Join-Path $ibPeer $Name }
function Ib-Read([string]$Name, [double]$Seconds = 30) { Wait-Until { if (Test-Path -LiteralPath (Ib-File $Name)) { , @(Get-Content -LiteralPath (Ib-File $Name)) } } -Seconds $Seconds -PollMs 200 }
function Ib-Press([string]$Name, [double]$Seconds = 8) {
    $b = Wait-Ui -Name $Name -Type 'Button' -OffscreenToo -Seconds $Seconds
    if (-not $b) { return $false }
    [void](Invoke-Element $b); $true
}
function Ib-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
function Ib-Value([string]$Name) { $b = Find-Ui -Name $Name -Type 'Edit' -OffscreenToo; if ($b) { $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '' } }
function Ib-Into($Element) {
    if ($Element) { try { $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch { [void][OffscreenUi]::SetFocus($Element) } }
    Start-Sleep -Milliseconds 900
}
# a film of Robin's in Home's Suggested by friends row, as the keyboard finds it: in the row's list, or in what holds the row's header
function Ib-RowCard {
    $isItem = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    $at = Find-Ui -Name 'Suggested by friends' -Type 'List' -Contains -OffscreenToo
    if (-not $at) { $at = Find-Ui -Name 'Suggested by friends' -Contains -OffscreenToo }
    for ($up = 0; $at -and $up -lt 4; $up++) {
        foreach ($item in $at.FindAll([System.Windows.Automation.TreeScope]::Descendants, $isItem)) { if ($item.Current.Name -match '^(Electric Ravenmoor|Island of Ashford)') { return $item } }
        $at = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($at)
    }
}
function Ib-Chosen($Box) {
    try { return $Box.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()[0].Current.Name } catch { }
    try { return $Box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { 'not read' }
}
function Ib-Switch { Find-Ui -Name 'Friends' -Id 'FriendInboxSwitch' -OffscreenToo }
function Ib-On { $s = Ib-Switch; $s -and $s.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }
function Ib-Settings {
    Open-Nav 'Settings'
    [void](Wait-Until { Ib-Switch } -Seconds 20 -PollMs 200)
    Ib-Into (Find-Ui -Name 'Friends, advanced' -Type 'Button' -OffscreenToo) # the part under it, so the whole of the switch's shows
    if (-not (Find-Ui -Name 'Friends' -Id 'FriendInboxSwitch')) { Ib-Into (Ib-Switch) }
}
# as Windows opens a nixie:// link: another Nixie.exe with --link; the exit code, or $null when it still runs after 20 s
function Ib-OpenLink([string]$Link) {
    $p = Start-Process -FilePath $Exe -ArgumentList @('--data-dir', ('"' + $DataDir + '"'), '--link', ('"' + $Link + '"')) -PassThru
    $null = $p.Handle
    if ($p.WaitForExit(20000)) { $p.ExitCode } else { try { $p.Kill() } catch { }; $null }
}

# ---- 1. off
Ib-Settings
Check "inbox121 [$ibTag]: Settings has the one Friends switch, off" ([bool](Ib-Switch) -and -not (Ib-On)) ''
Check "inbox121 [$ibTag]: it says what the server for it sees" (Ib-Has 'your IP address') ''
Shot 'inbox-settings-off'
Check "inbox121 [$ibTag]: off, no key is made" (-not (Test-Path -LiteralPath (Join-Path $DataDir 'inbox.json'))) ''

# ---- 2. the link
$ibRobin = @(Ib-Read 'robin.txt' 60)
Open-Nav 'Home'; Start-Sleep -Milliseconds 1500
$ibCode = Ib-OpenLink $ibRobin[0]
Check "inbox121 [$ibTag]: the Nixie a link starts hands it over and ends" ($ibCode -eq 0) "exit code $ibCode"
Check "inbox121 [$ibTag]: the Nixie that runs asks 'Add Robin?'" (Ib-Has 'Add Robin?' 10) ''
Check "inbox121 [$ibTag]: with Robin's key" (Ib-Has $ibRobin[1]) $ibRobin[1]
Check "inbox121 [$ibTag]: and what turning the inbox on means" ((Ib-Has 'This turns on Friends') -and (Ib-Has 'your IP address')) ''
Start-Sleep -Milliseconds 700
Shot 'inbox-add-robin'
Key 0x0D; Start-Sleep -Milliseconds 900
Check "inbox121 [$ibTag]: Enter is the no: nothing is added, the inbox stays off" (-not (Find-Ui -Name 'Add Robin?' -Contains) -and -not (Test-Path -LiteralPath (Join-Path $DataDir 'inbox.json'))) ''
$ibCode = Ib-OpenLink $ibRobin[0]
Check "inbox121 [$ibTag]: 'Turn on and add' adds" ((Ib-Press 'Turn on and add' 15) -and (Ib-Has 'Added Robin' 10)) "exit code $ibCode"

# ---- 3. Home
Check "inbox121 [$ibTag]: Robin's suggestion is said when it comes" (Ib-Has 'Robin suggests 2 titles.' 20) ''
$ibRow = Wait-Ui -Name 'Suggested by friends' -Contains -OffscreenToo -Seconds 40
Check "inbox121 [$ibTag]: Home gets the Suggested by friends row by itself" ([bool]$ibRow -and (Ib-Has 'Electric Ravenmoor' 10)) ''
Start-Sleep -Milliseconds 1500
$ibCard = Wait-Until { Ib-RowCard } -Seconds 15 -PollMs 300
Check "inbox121 [$ibTag]: the row has a card to reach" ([bool]$ibCard) ''
if ($ibCard) { [void][OffscreenUi]::SetFocus($ibCard); Start-Sleep -Milliseconds 1200 } else { Ib-Into $ibRow }
Shot 'inbox-home-row'

# ---- 4. Friends
Open-Nav 'Friends'
Check "inbox121 [$ibTag]: Add a friend opens the panel" ((Ib-Press 'Add a friend' 15) -and [bool](Wait-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo -Seconds 15)) ''
$ibLink = Wait-Until { $v = Ib-Value 'Your friend link'; if ($v) { $v } } -Seconds 10 -PollMs 200 # the box is there before its text
Check "inbox121 [$ibTag]: Friends has this PC's link" ($ibLink -like 'https://*/f#NXI1-*') ''
Check "inbox121 [$ibTag]: and Robin, in the friend inbox" ((Ib-Has 'More for Robin') -and (Ib-Has 'You''re friends')) ''
[IO.File]::WriteAllText((Ib-File 'app-link.txt'), $ibLink)
Check "inbox121 [$ibTag]: Casey opened it and asks here, with the page open" ([bool](Wait-Ui -Name 'Add Casey' -Type 'Button' -OffscreenToo -Seconds 30)) ''
Start-Sleep -Milliseconds 700
Shot 'inbox-friends-asking'
Check "inbox121 [$ibTag]: Add asks 'Add Casey?' with no word of turning on" ((Ib-Press 'Add Casey') -and (Ib-Has 'Their key' 8) -and -not (Find-Ui -Name 'This turns on Friends')) ''
Check "inbox121 [$ibTag]: Add makes them friends" ((Ib-Press 'Add') -and (Ib-Has 'You and Casey are friends now.' 10) -and (Ib-Has 'More for Casey' 5)) ''

# ---- 5. a suggestion out, a watch invite in
Open-Nav 'Home'
$ibCard = Wait-Until { Ib-RowCard } -Seconds 30 -PollMs 300
$ibFilm = @('Electric Ravenmoor', 'Island of Ashford') | Where-Object { $ibCard -and $ibCard.Current.Name -like "$_*" } | Select-Object -First 1
if ($ibCard) { [void][OffscreenUi]::SetFocus($ibCard); Start-Sleep -Milliseconds 500; Key 0x5D }
$ibItem = Wait-Ui -Name 'Suggest to a friend' -Type 'MenuItem' -Contains -Seconds 8
if ($ibItem) { [void](Invoke-Element $ibItem) }
$ibNote = Wait-Ui -Name 'Note (optional)' -Type 'Edit' -Seconds 8
$ibWho = Find-Ui -Name 'Friend' -Type 'ComboBox'
Check "inbox121 [$ibTag]: a film's menu asks who to suggest it to" ([bool]$ibNote -and [bool]$ibWho) $(if (-not $ibItem) { 'no menu item' } elseif ($ibWho) { "chosen, as a screen reader is told: '$(Ib-Chosen $ibWho)'" })
if ($ibNote) { $ibNote.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Tonight?') }
Start-Sleep -Milliseconds 700
Shot 'inbox-suggest'
[void](Ib-Press 'Send')
$ibGot = "$(Ib-Read 'casey-got.txt' 30)"
Check "inbox121 [$ibTag]: Casey gets it, with the note" ($ibFilm -and $ibGot -eq "$ibFilm|Tonight?") "$ibGot (card: $(if ($ibCard) { $ibCard.Current.Name }))"
Check "inbox121 [$ibTag]: Casey's watch invite is said" (Ib-Has 'Casey invites you to watch together' 20) ''
Open-Nav 'Friends'
[void](Ib-Press 'Watch together with Casey' 15) # with a friend on the page, the way in is their card's
# 1.23 (the security review's S1): Casey's invite names an address Casey typed (127.0.0.1 and a port). A friend's invite of that kind got the
# one-click card, whose Join dialed the address. It gets no card and no Join of its own: it is filled in under "Connect another way", as in 1.22
$ibJoin = Wait-Ui -Name "Join Casey's watch party" -Type 'Button' -OffscreenToo -Seconds 4
Check "inbox121 [$ibTag]: an invite that names a typed address has no Join card or button, and nothing is joined" (-not $ibJoin -and -not (Find-Ui -Name "Not now: turn down Casey's invite" -Type 'Button' -OffscreenToo) -and (Ib-Has 'Not watching with anyone.')) ''
$ibMore = Wait-Ui -Name 'Connect another way' -Type 'Button' -OffscreenToo -Seconds 5
if ($ibMore) { try { $ibMore.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch { }; Start-Sleep -Milliseconds 600 }
[void](Wait-Ui -Name "Paste your friend's invite" -Type 'Edit' -OffscreenToo -Seconds 10)
Check "inbox121 [$ibTag]: it is filled in under Connect another way, and says who sent it" ([bool]$ibMore -and [bool](Wait-Until { (Ib-Value "Paste your friend's invite").Length -gt 20 } -Seconds 10 -PollMs 200) -and (Ib-Has 'Casey sent this invite.' 5) -and (Ib-Has 'Not watching with anyone.')) "the box has $((Ib-Value "Paste your friend's invite").Length) characters"
# 1.23 (S1, the rest of it): before Join the screen says where that invite connects and that Casey sees this PC's IP address. On screen, above
# Join, and Join's own help text is the same line (what Narrator reads on the button). Loopback is not let off. Nothing is joined by looking.
$ibWords = 'This invite connects directly to 127.0.0.1:47820, not through the relay. Casey will see your IP address.'
Ib-Into (Wait-Ui -Name $ibWords -Type 'Text' -OffscreenToo -Seconds 5)
$ibLine = Find-Ui -Name $ibWords -Type 'Text'   # in view now, not only in the tree
$ibJoinOwn = Find-Ui -Name 'Join' -Type 'Button'
$ibA = if ($ibLine) { $ibLine.Current.BoundingRectangle }
$ibB = if ($ibJoinOwn) { $ibJoinOwn.Current.BoundingRectangle }
$ibHelp = if ($ibJoinOwn) { "$($ibJoinOwn.Current.HelpText)" } else { '' }
Check "inbox121 [$ibTag]: before Join it says where the invite connects and who sees this PC's IP address: in view above Join, and on Join for Narrator" ([bool]$ibLine -and [bool]$ibJoinOwn -and $ibA.Height -gt 0 -and $ibA.Width -gt 0 -and $ibA.Bottom -le ($ibB.Top + 1) -and $ibHelp -eq $ibWords -and (Ib-Has 'Not watching with anyone.')) "line $(if ($ibLine) { "$([int]$ibA.Left),$([int]$ibA.Top) $([int]$ibA.Width)x$([int]$ibA.Height)" } else { 'not in view' }); Join $(if ($ibJoinOwn) { "at y $([int]$ibB.Top)" } else { 'not in view' }); Join's help: '$ibHelp'"
Start-Sleep -Milliseconds 700
Shot 'inbox-watch-invite'
Key 0x1B; Start-Sleep -Milliseconds 700
Check "inbox121 [$ibTag]: and no card is left behind" (-not (Find-Ui -Name "Join Casey's watch party" -Type 'Button' -OffscreenToo)) ''

# ---- 6. off again
Ib-Settings
Check "inbox121 [$ibTag]: Settings says it is connected" ((Ib-On) -and (Ib-Has 'Connected.' 10)) ''
Shot 'inbox-settings-on'
$ibToggle = Ib-Switch
if ($ibToggle) { $ibToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
Check "inbox121 [$ibTag]: turned off, it says so" ((Ib-Has 'Off.' 8) -and -not (Ib-On)) ''
Open-Nav 'Friends'
Check "inbox121 [$ibTag]: Friends then says it is off, with the switch right there, and offers no link" ((Wait-Ui -Name 'Turn on Friends to see' -Contains -OffscreenToo -Seconds 10) -and [bool](Find-Ui -Name 'Friends' -Id 'InboxSwitch' -OffscreenToo) -and -not (Find-Ui -Name 'Your friend link' -Type 'Edit')) ''
Shot 'inbox-friends-off'

# ---- 7. two windows of one data folder
if ($env:NIXIE_LAYOUT -in @($null, '', 'Classic')) {
    # what a page can add to a link: a quote ends it and switches follow. The other folder must not appear, and no window opens
    $ibOther = Join-Path $ibPeer 'other-data'
    $p = Start-Process -FilePath $Exe -ArgumentList ('--data-dir "{0}" --link "{1}" --data-dir "{2}"' -f $DataDir, $ibRobin[0], $ibOther) -PassThru
    $null = $p.Handle; $ibWindow = $false
    $ibEnds = Wait-Until { if ([OffscreenUi]::MainWindow($p.Id) -ne [IntPtr]::Zero) { $script:ibWindow = $true }; if ($p.HasExited) { $true } } -Seconds 20 -PollMs 20
    if (-not $ibEnds) { try { $p.Kill() } catch { } }
    Check "inbox121 [$ibTag]: switches after a link are not read, and the start that hands over shows no window" ($ibEnds -and $p.ExitCode -eq 0 -and -not $script:ibWindow -and -not (Test-Path -LiteralPath $ibOther)) "ended: $([bool]$ibEnds); a window: $([bool]$script:ibWindow)"

    Ib-Settings
    $ibToggle = Ib-Switch
    if ($ibToggle) { $ibToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
    Check "inbox121 [$ibTag]: on again before the second window" (Ib-Has 'Connected.' 15) ''
    $ibFirst = @{ Ui = $script:ui; Hwnd = $script:hwnd; Pane = $script:navPane }
    $script:navPane = $null
    Start-App 'second_window_ms'
    Step-SignIn $false
    Ib-Settings
    Check "inbox121 [$ibTag]: the second window says the first has the inbox" (Ib-Has 'running in another Nixie window' 10) ''
    Shot 'inbox-second-window'
    $ibSecond = @{ Ui = $script:ui; Hwnd = $script:hwnd; Pane = $script:navPane }
    $script:ui = $ibFirst.Ui; $script:hwnd = $ibFirst.Hwnd
    Step-Close 'first window'
    $script:ui = $ibSecond.Ui; $script:hwnd = $ibSecond.Hwnd; $script:navPane = $ibSecond.Pane
    Check "inbox121 [$ibTag]: with the first closed, the second gets the inbox by itself" (Ib-Has 'Connected.' 30) ''
    $ibCode = Ib-OpenLink $ibRobin[0]
    Check "inbox121 [$ibTag]: and the links" ($ibCode -eq 0 -and (Ib-Has 'You and Robin are already friends.' 10)) "exit code $ibCode"
}

# ---- 8. a damaged key file, with no good copy
Ib-Settings
if (Ib-On) { (Ib-Switch).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); [void](Ib-Has 'Off.' 8); Start-Sleep -Milliseconds 500 }
Remove-Item -LiteralPath (Join-Path $DataDir 'inbox.json.bak') -ErrorAction SilentlyContinue
[IO.File]::WriteAllText((Join-Path $DataDir 'inbox.json'), '{')
$ibToggle = Ib-Switch
if ($ibToggle) { $ibToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
$ibKey = Wait-Ui -Name 'Make a new key' -Type 'Button' -OffscreenToo -Seconds 10
Check "inbox121 [$ibTag]: a damaged key file: Settings says so, offers a new key and says friends must add you again" ($ibKey -and (Ib-Has "couldn't read this PC's key for Friends") -and (Ib-Has 'Friends must add you again')) ''
Ib-Into $ibKey
Shot 'inbox-new-key'
Check "inbox121 [$ibTag]: the new key connects, the button goes, and the old file is kept" ((Ib-Press 'Make a new key') -and (Ib-Has 'Connected.' 15) -and -not (Find-Ui -Name 'Make a new key' -Type 'Button' -OffscreenToo) -and @(Get-ChildItem -LiteralPath $DataDir -Filter 'inbox.json.unreadable-*').Count -eq 1) ''
