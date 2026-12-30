# The Friends page (people first) in each of its states, in the real Nixie, against a relay on this PC and five friends played by the opt-in
# Core test FriendsPageHarnessPeer, who do what this script tells them. tools\ui-harness\friends\run.ps1 starts them and this:
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Setting FriendInboxRelay=<it>,FriendInbox=true -Then offscreen\then-124-friends.ps1   (NIXIE_FRIENDS_PEER=<folder>)
#   1. someone from 1.23 with the inbox on and friend status off: the update turned nothing on, and the page offers it;
#   2. one switch: off (its line, Details), on again by keyboard, with nobody there yet;
#   3. Add a friend: name, link, box in one panel; Robin asks: the tab counts it; Add;
#   4. the card asks what Robin sees, with nothing chosen and nothing shared (three choices in a row, one sentence under them); Online, then Watching a film and an episode, then Away;
#   5. what Robin sees changes only when it is chosen, and Nothing takes it back;
#   6. suggestions: one this library has (Play), one it hasn't (it says so); the tab counts them on other pages too;
#   7. Suggest on the card: a title found by typing; Esc leaves it;
#   8. five friends: cards in columns, none over another, none out of the window;
#   9. off: Robin is told, and nothing of friends is left on the page's switch.
# Every state has a picture at 1920 and in a narrow window. Dot-sourced by drive.ps1: every name here starts with fr / Fr. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
$frPeer = $env:NIXIE_FRIENDS_PEER
if (-not $frPeer) { throw 'NIXIE_FRIENDS_PEER is not set: run tools\ui-harness\friends\run.ps1' }
$frTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
function Fr-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "friends124 [$frTag]: $What" $Ok $Detail }
function Fr-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
function Fr-Gone([string]$Text, [double]$Seconds = 10) { [bool](Wait-Until { if (-not (Find-Ui -Name $Text -Contains -OffscreenToo)) { $true } } -Seconds $Seconds -PollMs 200) }
function Fr-Order([string]$Who, [string]$Order, [string]$What = '') { # done once the friend took it
    $file = Join-Path $frPeer "$Who.$Order.txt"
    [IO.File]::WriteAllText("$file.tmp", $What); Move-Item -LiteralPath "$file.tmp" -Destination $file
    # File.Exists, not Test-Path: that throws "Access is denied" on a file that is just being deleted
    [bool](Wait-Until { if (-not [IO.File]::Exists($file)) { $true } } -Seconds 30 -PollMs 150)
}
function Fr-Sees([string]$Who) { $f = Join-Path $frPeer "$Who-sees.txt"; if (Test-Path -LiteralPath $f) { try { [IO.File]::ReadAllText($f) } catch { '' } } else { '' } }
function Fr-Focus([string]$Name, [string]$Type = 'Button', [switch]$Contains) {
    $b = Wait-Ui -Name $Name -Type $Type -Contains:$Contains -OffscreenToo -Seconds 8
    if (-not $b) { return $false }
    [void][OffscreenUi]::SetFocus($b); Start-Sleep -Milliseconds 400
    $f = Focused-Element
    [bool]($f -and $(if ($Contains) { $f.name -like "*$Name*" } else { $f.name -eq $Name }))
}
function Fr-Press([string]$Name, [int]$Vk = 0x0D, [switch]$Contains) { if (-not (Fr-Focus $Name -Contains:$Contains)) { return $false }; Key $Vk; Start-Sleep -Milliseconds 600; $true }
function Fr-On { $f = Focused-Element; if ($f) { [string]$f.name } else { 'nothing' } }
function Fr-Top { # to the page's top, for a picture that begins there
    $b = Find-Ui -Name 'Add a friend' -Type 'Button' -OffscreenToo
    if ($b) { [void][OffscreenUi]::SetFocus($b); Start-Sleep -Milliseconds 500 }
}
# controls of the page past the window's right edge (a notice's own Close keeps its last place after the notice has gone: not the page's)
function Fr-PastEdge {
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    $edge = $win.Current.BoundingRectangle.Right
    $isButton = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $isButton) | Where-Object { $_.Current.Name -ne 'Close the notice' } | Where-Object { $r = $_.Current.BoundingRectangle; -not $r.IsEmpty -and $r.Width -gt 0 -and $r.Right -gt $edge + 1 } | ForEach-Object { $_.Current.Name })
}
function Fr-Shots([string]$Name, [switch]$Here) {
    foreach ($size in @(@('wide', 1920, 1080), @('narrow', 760, 1000))) {
        [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, $size[1], $size[2]); Start-Sleep -Milliseconds 1100
        if (-not $Here) { Fr-Top }
        Shot "friends-$Name-$($size[0])"
        $past = @(Fr-PastEdge)
        Fr-Check "$Name, $($size[0]): no button is past the window's edge" ($past.Count -eq 0) ($past -join ' | ')
    }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 700
}
# the page's own rules: one accent button (filled as the lead friend's is), one Details, two columns side by side at 1920
function Fr-Box([string]$Name, [string]$Type = '') { $e = Find-Ui -Name $Name -Type $Type -Contains -OffscreenToo; if ($e) { $e.Current.BoundingRectangle } }
function Fr-Tab { $t = Find-Ui -Name 'Friends' -Type 'TabItem' -Contains; if ($t) { [string]$t.Current.Name } else { '' } }
function Fr-TabIs([string]$Want, [double]$Seconds = 15) { [bool](Wait-Until { if ((Fr-Tab) -eq $Want) { $true } } -Seconds $Seconds -PollMs 200) }

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080)
[void](Wait-Until { if (Test-Path -LiteralPath (Join-Path $frPeer 'ready.txt')) { $true } } -Seconds 90 -PollMs 300)
# ---- 1. from before the update: the inbox on, friend status off
Fr-Check "Friends is a tab in the bar, with no number while nothing waits" (Fr-TabIs 'Friends') (Fr-Tab)
Open-Nav 'Friends'
Fr-Check "status off as before the update: the page says so and has the button" ((Fr-Has 'Friend status is off' 15) -and [bool](Find-Ui -Name 'Turn on friend status' -Type 'Button' -OffscreenToo))
Fr-Shots 'status-off'
[void](Fr-Press 'Turn on friend status')
Fr-Check "the button goes once pressed, and the keyboard is on Add a friend" ((Fr-Gone 'Friend status is off') -and (Fr-On) -eq 'Add a friend') "the keyboard is on: $(Fr-On)"
Fr-Check "on, with nobody: it says how to begin" (Fr-Has 'No friends yet' 5)
Fr-Shots 'nobody'

# ---- 2. one switch
function Fr-Switch([string]$Id) { Find-Ui -Name 'Friends' -Id $Id -OffscreenToo }
$frMore = Find-Ui -Name 'More options' -OffscreenToo
if ($frMore) { [void][OffscreenUi]::SetFocus($frMore); Start-Sleep -Milliseconds 300; Key 0x0D; Start-Sleep -Milliseconds 900 }
$frSwitch = Wait-Until { Fr-Switch 'InboxSwitchMore' } -Seconds 8
Fr-Check "the switch is under More options while it is on" ([bool]$frSwitch)
if ($frSwitch) { [void][OffscreenUi]::SetFocus($frSwitch); Start-Sleep -Milliseconds 400; Key 0x20 }
Fr-Check "off: the page says what turning it on gives, and what its server sees" ((Fr-Has 'Turn on Friends to see' 15) -and (Fr-Has 'your IP address'))
if ($frMore) { [void][OffscreenUi]::SetFocus($frMore); Start-Sleep -Milliseconds 300; Key 0x0D; Start-Sleep -Milliseconds 700 }
Fr-Shots 'off'
$frDetails = Find-Ui -Name 'Details of what is shared and what the server can see' -OffscreenToo
if ($frDetails) { [void][OffscreenUi]::SetFocus($frDetails); Start-Sleep -Milliseconds 300; Key 0x0D; Start-Sleep -Milliseconds 900 }
Fr-Check "Details opens the whole of it, by keyboard" (Fr-Has 'encrypted, so it can' 3)
Fr-Check "and which titles can go, there alone" (Fr-Has 'TMDb' 3)
Shot 'friends-off-details'
if ($frDetails) { [void][OffscreenUi]::SetFocus($frDetails); Start-Sleep -Milliseconds 300; Key 0x0D; Start-Sleep -Milliseconds 700 }
$frSwitch = Fr-Switch 'InboxSwitch'
if ($frSwitch) { [void][OffscreenUi]::SetFocus($frSwitch); Start-Sleep -Milliseconds 400; Key 0x20 }
Fr-Check "on by keyboard: status with it, and the keyboard is on the page's first control" ((Fr-Gone 'Turn on Friends to see' 20) -and -not (Fr-Has 'Friend status is off') -and [bool](Wait-Until { if ((Fr-On) -eq 'Add a friend') { $true } } -Seconds 5)) "the keyboard is on: $(Fr-On)"

# ---- 3. adding
[void](Fr-Press 'Add a friend')
$frName = Wait-Ui -Name 'Your name for friends' -Type 'Edit' -OffscreenToo -Seconds 8
Fr-Check "the panel opens on the name" ((Fr-On) -eq 'Your name for friends') "the keyboard is on: $(Fr-On)"
if ($frName) { $frName.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Sam'); Start-Sleep -Milliseconds 300; [void](Fr-Press 'Save your name') }
$frLinkOf = { $b = Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo; if ($b) { [string]$b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '' } }
Start-Sleep -Milliseconds 800
$frLink = & $frLinkOf
Fr-Check "the link to send is there once the name is saved" ($frLink.Length -gt 40)
Fr-Shots 'add-panel' -Here
[void](Fr-Focus 'Copy your friend link'); Key 0x1B; Start-Sleep -Milliseconds 600
Fr-Check "Esc closes the panel, and the keyboard is on Add a friend" (-not (Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo) -and (Fr-On) -eq 'Add a friend') "the keyboard is on: $(Fr-On)"
[void](Fr-Order 'Robin' 'ask' $frLink)
Fr-Check "Robin asks, with the page open" ([bool](Wait-Ui -Name 'Add Robin' -Type 'Button' -OffscreenToo -Seconds 40))
Fr-Check "the tab says one thing waits" (Fr-TabIs 'Friends (1)') (Fr-Tab)
Fr-Shots 'request'
[void](Fr-Press 'Add Robin')
$frYes = Wait-Ui -Name 'Add' -Type 'Button' -Seconds 10
if ($frYes) { Start-Sleep -Milliseconds 600; Shot 'friends-add-question'; [void][OffscreenUi]::SetFocus($frYes); Start-Sleep -Milliseconds 300; Key 0x0D }

# ---- 4. the card
Fr-Check "Robin's card asks what Robin sees" (Fr-Has 'What does Robin see?' 20)
$frChoices = @('Nothing', 'Online status', "What I'm watching" | ForEach-Object { Find-Ui -Name "Robin sees: $_" -Type 'Button' -Contains -OffscreenToo })
Fr-Check "three choices, none chosen" ($frChoices.Count -eq 3 -and -not (Fr-Has ', chosen.')) "$($frChoices.Count)"
Fr-Check "the tab has no number any more" (Fr-TabIs 'Friends') (Fr-Tab)
Fr-Check "Robin shares: Online" ((Fr-Order 'Robin' 'online') -and (Fr-Has 'Robin, Online' 40))
Start-Sleep -Seconds 6
Fr-Check "nothing is shared with Robin before an answer" ((Fr-Sees 'Robin') -notmatch 'Online|Watching|Away') (Fr-Sees 'Robin')
Fr-Shots 'online-asks'
$frAt = [DateTime]::UtcNow
Fr-Check "by keyboard: Online status" (Fr-Press 'Robin sees: Online status' -Contains)
Fr-Check "Robin is told Online, and no title" ([bool](Wait-Until { if ((Fr-Sees 'Robin') -eq 'Online|') { $true } } -Seconds 30 -PollMs 150)) "'$(Fr-Sees 'Robin')' after $([int]([DateTime]::UtcNow - $frAt).TotalSeconds) s"
Fr-Check "the choice is marked, the keyboard stays on it, and one sentence says it" ((Fr-On) -like 'Robin sees: Online status, chosen*' -and (Fr-Has "Robin can see when you're online." 20)) "the keyboard is on: $(Fr-On)"
Fr-Check "with a friend, Watch together is on the card alone" (-not (Find-Ui -Name 'Watch together (Beta)' -Type 'Button' -OffscreenToo))
Fr-Check "what was said leaves by itself" ([bool](Wait-Until { if (-not (Find-Ui -Id 'NoticeText')) { $true } } -Seconds 25 -PollMs 400))
Fr-Shots 'online'
[void](Fr-Order 'Robin' 'watch' 'movie|Electric Ravenmoor|15429541')
$frAt = [DateTime]::UtcNow
Fr-Check "Watching, with the film's name" (Fr-Has 'Robin, Watching Electric Ravenmoor' 40) "after $([int]([DateTime]::UtcNow - $frAt).TotalSeconds) s"
Fr-Check "the film opens from the card: this library has it" ([bool](Wait-Ui -Name 'Details of Electric Ravenmoor' -Type 'Button' -OffscreenToo -Seconds 20))
Start-Sleep -Milliseconds 1500
Fr-Shots 'watching-film'
[void](Fr-Order 'Robin' 'watch' 'show|The Distant Tide|8512026|2|5')
Fr-Check "an episode: the show, the season and the episode" ((Fr-Has 'Watching The Distant Tide' 40) -and (Fr-Has 'Season 2, episode 5' 5))
Start-Sleep -Milliseconds 1500
Fr-Shots 'watching-episode'
[void](Fr-Order 'Robin' 'rest'); [void](Fr-Order 'Robin' 'away')
Fr-Check "Away" (Fr-Has 'Robin, Away' 40)
Fr-Shots 'away'

# ---- 5. changed, and taken back
[void](Fr-Press 'Robin sees: Nothing' -Contains)
Fr-Check "Nothing: Robin is told at once" ([bool](Wait-Until { if ((Fr-Sees 'Robin') -match '^Offline') { $true } } -Seconds 30 -PollMs 150)) (Fr-Sees 'Robin')
Start-Sleep -Milliseconds 900
Shot 'friends-notice'
[void](Fr-Press "Robin sees: What I'm watching" -Contains)
Fr-Check "What I'm watching: the card says so, and Robin sees Online while nothing plays" ((Fr-Has "Robin can see when you're online and what you're watching" 20) -and [bool](Wait-Until { if ((Fr-Sees 'Robin') -eq 'Online|') { $true } } -Seconds 30 -PollMs 150)) (Fr-Sees 'Robin')

# ---- 6. suggestions
Open-Nav 'Home'; Start-Sleep -Milliseconds 1200
[void](Fr-Order 'Robin' 'suggest' 'movie|Electric Ravenmoor|15429541|The one with the train.')
Start-Sleep -Milliseconds 2500
[void](Fr-Order 'Robin' 'suggest' 'movie|The Long Way to a Small Northern Harbor Town|987654321|')
Fr-Check "two suggestions, on Home: the tab counts them" (Fr-TabIs 'Friends (2)' 40) (Fr-Tab)
Shot 'friends-tab-count'
Open-Nav 'Friends'
Fr-Check "the one this library has can be played from its card" ([bool](Wait-Ui -Name 'Play Electric Ravenmoor' -Type 'Button' -OffscreenToo -Seconds 20))
Fr-Check "the other says it isn't in this library" (Fr-Has "Not in this library" 5)
Fr-Check "and Robin's note" (Fr-Has 'The one with the train.')
Start-Sleep -Milliseconds 1200
Fr-Shots 'suggestions'
$frLead = Fr-Box 'Watch together with Robin' 'Button'; $frSide = Fr-Box 'Dismiss the suggestion from Robin' 'Button'
Fr-Check "two columns at 1920: what Robin sent is beside Robin, not under" ($frLead -and $frSide -and $frSide.Left -gt 1180 -and $frLead.Right -lt 1150) "$frLead | $frSide"
Fr-Check "a poster's Play is reached by keyboard" (Fr-Focus 'Play Electric Ravenmoor')
Start-Sleep -Milliseconds 500
Shot 'friends-poster-focus'
[void](Fr-Order 'Robin' 'watch' 'movie|Electric Ravenmoor|15429541')
[void](Fr-Has 'Robin, Watching Electric Ravenmoor' 40); Start-Sleep -Milliseconds 1800
Fr-Shots 'full'
[void](Fr-Order 'Robin' 'rest')

# ---- 7. Suggest, on the card
[void](Fr-Press 'Suggest a title to Robin')
$frBox = Wait-Ui -Name 'Film or show' -Type 'Edit' -OffscreenToo -Seconds 10
Fr-Check "Suggest asks for a film or show" ([bool]$frBox)
if ($frBox) {
    $frBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('distant')
    Fr-Check "typing finds titles of this library" ([bool](Wait-Ui -Name 'The Distant Tide' -Contains -OffscreenToo -Seconds 10))
    Start-Sleep -Milliseconds 700
    Fr-Shots 'suggest' -Here
    Key 0x1B
    Fr-Check "Esc leaves it, and the keyboard is back on Suggest" ([bool](Wait-Until { if ((Fr-On) -eq 'Suggest a title to Robin') { $true } } -Seconds 6)) "the keyboard is on: $(Fr-On)"
}

# ---- 7b. our list
function Fr-List([string]$Want) { [bool](Wait-Until { $f = Join-Path $frPeer 'Robin-list.txt'; if ((Test-Path -LiteralPath $f) -and $(try { [IO.File]::ReadAllText($f) } catch { '' }) -eq $Want) { $true } } -Seconds 40 -PollMs 200) }
Fr-Check "with one friend the list has its place, and says how it begins" (Fr-Has 'Films and shows you both want to see.' 5)
[void](Fr-Order 'Robin' 'list' 'movie|Electric Ravenmoor|15429541')
Fr-Check "Robin begins one: the page asks once, and shows no title before the yes" ((Fr-Has 'Robin wants to keep a list with you, with 1 title on it' 40) -and -not (Find-Ui -Name 'Remove Electric Ravenmoor from our list' -Type 'Button' -OffscreenToo))
Fr-Check "nothing of this PC's is on it before the yes" (Fr-List 'Waiting|Electric Ravenmoor')
Fr-Shots 'list-asked'
[void](Fr-Press 'Keep a list with Robin')
Fr-Check "a yes by keyboard: the title is there with who added it, and the keyboard is on the list's menu" ((Fr-Has 'Added by Robin' 15) -and (Fr-On) -eq 'More for our list') "the keyboard is on: $(Fr-On)"
Fr-Check "and Robin's Nixie knows" (Fr-List 'Shared|Electric Ravenmoor')
[void](Fr-Press 'Add The Long Way to a Small Northern Harbor Town to our list')
Fr-Check "Add to our list on a suggestion: it is on both" ((Fr-Has 'Added by you' 15) -and (Fr-List 'Shared|Electric Ravenmoor,The Long Way to a Small Northern Harbor Town'))
[void](Fr-Order 'Robin' 'list' 'show|The Distant Tide|8512026')
Fr-Check "Robin adds a show: it comes by itself" ([bool](Wait-Ui -Name 'Remove The Distant Tide from our list' -Type 'Button' -OffscreenToo -Seconds 40))
Fr-Check "a film here can be watched together from its poster; a show and a film this library lacks can't" ([bool](Find-Ui -Name 'Watch Electric Ravenmoor together with Robin' -Type 'Button' -OffscreenToo) -and -not (Find-Ui -Name 'Watch The Distant Tide together with Robin' -Type 'Button' -OffscreenToo) -and -not (Find-Ui -Name 'Watch The Long Way to a Small Northern Harbor Town together with Robin' -Type 'Button' -OffscreenToo))
Start-Sleep -Milliseconds 1500
Fr-Shots 'list'
if (Fr-Focus 'Remove Electric Ravenmoor from our list') { Start-Sleep -Milliseconds 600; Shot 'friends-list-focus' }
Key 0x0D; Start-Sleep -Milliseconds 700
Fr-Check "Remove by keyboard: off both, an Undo beside the line, and the keyboard on the next title's Remove" ((Fr-Has 'Removed Electric Ravenmoor from our list, for Robin too.' 5) -and (Fr-On) -like 'Remove * from our list' -and (Fr-List 'Shared|The Distant Tide,The Long Way to a Small Northern Harbor Town')) "the keyboard is on: $(Fr-On)"
[void](Fr-Press 'Undo remove')
Fr-Check "Undo: back on both, still added by Robin" ((Fr-Has 'Electric Ravenmoor is back on the list.' 5) -and (Fr-List 'Shared|Electric Ravenmoor,The Distant Tide,The Long Way to a Small Northern Harbor Town'))
# a gamepad, from the page's top: the D-pad alone reaches the list and the friend's card, and A presses what it is on
function Fr-Pad([int[]]$Ways, [string]$Want, [int]$Most = 24) {
    $script:frWay = @(Fr-On)
    for ($i = 0; $i -lt $Most -and (Fr-On) -notlike $Want; $i++) {
        $was = Fr-On
        foreach ($vk in $Ways) { Key $vk; Start-Sleep -Milliseconds 350; if ((Fr-On) -ne $was) { break } } # the next way when this one leads nowhere
        if ((Fr-On) -eq $was) { break }
        $script:frWay += Fr-On
    }
    (Fr-On) -like $Want
}
Fr-Top
$frPad = Fr-Pad @(0xCC, 0xCE) 'Remove * from our list' # down, else right
if ($frPad) { Shot 'friends-list-pad' }
Fr-Check "gamepad: the D-pad goes from Add a friend to a title's Remove" $frPad ($script:frWay -join ' > ')
$frOff = if ($frPad) { (Fr-On) -replace '^Remove (.*) from our list$', '$1' }
if ($frPad) { Key 0xC3; Start-Sleep -Milliseconds 700 }
Fr-Check "gamepad: A takes it off" ([bool]$frOff -and (Fr-Has "Removed $frOff from our list" 5))
if ($frOff -and (Fr-Focus 'Undo remove')) { Key 0xC3 }
Fr-Check "gamepad: A on Undo puts it back" ([bool]$frOff -and (Fr-List 'Shared|Electric Ravenmoor,The Distant Tide,The Long Way to a Small Northern Harbor Town'))
[void](Fr-Focus 'Details of Electric Ravenmoor')
$frPad = Fr-Pad @(0xCD, 0xCB) 'Watch together with Robin' # left, else up
Fr-Check "gamepad: from the posters to the friend's Watch together" $frPad ($script:frWay -join ' > ')
[void](Fr-Order 'Robin' 'unlist' 'movie|Electric Ravenmoor|15429541')
Fr-Check "Robin takes it off: it goes here too" ([bool](Wait-Until { if (-not (Find-Ui -Name 'Remove Electric Ravenmoor from our list' -Type 'Button' -OffscreenToo)) { $true } } -Seconds 40 -PollMs 300))
[void](Fr-Press 'Details of Electric Ravenmoor') # the suggestion's poster: the film's own page
$frMenu = Wait-Ui -Name 'More options for Electric Ravenmoor' -Type 'Button' -Seconds 20 # the film page's own (each names its title)
if ($frMenu) { Start-Sleep -Milliseconds 900; [void](Invoke-Element $frMenu) }
$frItem = Wait-Ui -Name 'Add to our list' -Type 'MenuItem' -Seconds 8
Shot 'friends-title-menu'
if ($frItem) { [void](Invoke-Element $frItem) }
Fr-Check "a title's own menu adds it, says so, and Robin has it" ([bool]$frItem -and (Fr-Has 'Added Electric Ravenmoor to your list with Robin.' 8) -and (Fr-List 'Shared|Electric Ravenmoor,The Distant Tide,The Long Way to a Small Northern Harbor Town'))
Open-Nav 'Friends'
[void](Fr-Order 'Robin' 'leave')
Fr-Check "Robin leaves: it says so, and the titles stay" ((Fr-Has 'Robin left this list.' 40) -and [bool](Find-Ui -Name 'Remove The Distant Tide from our list' -Type 'Button' -OffscreenToo))
Fr-Shots 'list-left'
[void](Fr-Press 'More for our list')
$frItem = Wait-Ui -Name 'Leave this list' -Type 'MenuItem' -Seconds 8
Fr-Check "the list's menu has Leave, and opening it leaves nothing" ([bool]$frItem -and [bool](Find-Ui -Name 'Remove The Distant Tide from our list' -Type 'Button' -OffscreenToo))
if ($frItem) { [void][OffscreenUi]::SetFocus($frItem); Start-Sleep -Milliseconds 300; Key 0x27; Start-Sleep -Milliseconds 600; Shot 'friends-list-leave'; Key 0x0D }
Fr-Check "a second press leaves: the titles go, and the keyboard is on the page's first control" ((Fr-Has 'The list is gone from this PC. Robin had left it.' 8) -and (Fr-On) -eq 'Add a friend' -and -not (Find-Ui -Name 'Remove The Distant Tide from our list' -Type 'Button' -OffscreenToo)) "the keyboard is on: $(Fr-On)"

# ---- 8. five friends
$frMade = $true
foreach ($who in @('Ava', 'Ben', 'Cleo', 'Dev')) {
    [void](Fr-Order $who 'ask' $frLink)
    if (-not (Wait-Ui -Name "Add $who" -Type 'Button' -OffscreenToo -Seconds 40)) { $frMade = $false; continue }
    [void](Fr-Press "Add $who")
    $frYes = Wait-Ui -Name 'Add' -Type 'Button' -Seconds 10
    if ($frYes) { Start-Sleep -Milliseconds 500; [void][OffscreenUi]::SetFocus($frYes); Start-Sleep -Milliseconds 300; Key 0x0D }
    if (-not (Fr-Has "What does $who see?" 20)) { $frMade = $false }
}
Fr-Check "four more friends" $frMade
[void](Fr-Order 'Ava' 'online'); [void](Fr-Order 'Ben' 'away'); [void](Fr-Order 'Cleo' 'watch' 'show|The Distant Tide|8512026|1|2')
[void](Fr-Has 'Cleo, Watching The Distant Tide' 40)
[void](Fr-Press 'Dev sees: Nothing' -Contains)
Start-Sleep -Milliseconds 1500
$frRects = @('Robin', 'Ava', 'Ben', 'Cleo', 'Dev' | ForEach-Object { $c = Find-Ui -Name "Watch together with $_" -Type 'Button' -OffscreenToo; if ($c) { , $c.Current.BoundingRectangle } })
$frOver = 0
for ($a = 0; $a -lt $frRects.Count; $a++) { for ($b = $a + 1; $b -lt $frRects.Count; $b++) { if ($frRects[$a].IntersectsWith($frRects[$b])) { $frOver++ } } }
Fr-Check "each of the five has Watch together, none over another" ($frRects.Count -eq 5 -and $frOver -eq 0) "$($frRects.Count) buttons, $frOver over another"
Fr-Shots 'five'
if (Fr-Focus 'More for Dev') { Start-Sleep -Milliseconds 700; Shot 'friends-five-last' }

# ---- 9. off
$frMore = Find-Ui -Name 'More options' -OffscreenToo
if ($frMore) { [void][OffscreenUi]::SetFocus($frMore); Start-Sleep -Milliseconds 300; Key 0x0D; Start-Sleep -Milliseconds 900 }
$frSwitch = Wait-Until { Fr-Switch 'InboxSwitchMore' } -Seconds 8
Shot 'friends-more-options'
if ($frSwitch) { [void][OffscreenUi]::SetFocus($frSwitch); Start-Sleep -Milliseconds 400; Key 0x20 }
Fr-Check "off with friends: the switch is back at the top, and the page doesn't say there are no friends" ((Fr-Has 'Turn on Friends to see' 20) -and (Fr-Has 'The friends you add show here while Friends is on' 5) -and -not (Fr-Has 'No friends yet'))
Fr-Check "off: Robin is told Offline" ([bool](Wait-Until { if ((Fr-Sees 'Robin') -match '^Offline') { $true } } -Seconds 40 -PollMs 200)) (Fr-Sees 'Robin')
Fr-Shots 'off-with-friends'
