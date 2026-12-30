# Nixie 1.13, the clear stream: what a viewer reads, in the current NIXIE_LAYOUT theme, with the once-only hints and offers
# asked for (a harness run has none: prepare.ps1's HintsDone) and the two keyless lists on (the run line is under the guard
# below: a dev build sends them to the fake server, OutsideHubFactory; a release package would ask the real hosts, so the gate's
# entry is Dev and this script stops at once unless the app's log says the fake server takes them).
# Covers: Home's hints one at a time, each with an X: "Getting around" closed by its X (and only closed: still Home, the next one
# waits for the next visit); "Franchise names and awards are on" with Turn off (both lookups off in the settings file, still
# Home); neither comes back. The Collections page: the line under Made by Nixie (where it is made, what Saved means); the trending
# offer with its two buttons, closed by its X (still Collections, nothing turned on), and away after leaving and coming back.
# Shots <tag>-<name>-1920.png. Dot-sourced by drive.ps1: every name here starts with c113.

$c113Tag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { 'clear-' + $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'clear-classic' }
$c113Settings = Join-Path $DataDir 'LocalSettings.json'

function C113-Setting([string]$Name) {
    try { (Get-Content -LiteralPath $c113Settings -Raw | ConvertFrom-Json).$Name } catch { $null }
}

# the X of an InfoBar found by its x:Name (never a search for "Close" across the window: the caption button has that name too)
function C113-CloseOf([string]$BarId) {
    $bar = Find-Ui -Id $BarId
    if (-not $bar) { return $null }
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Close')),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    $bar.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

# the page the top bar has lit (its selected entry's name), as then-topbar160.ps1 reads it
function C113-Lit {
    $pane = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id)
    if (-not $pane) { return '' }
    $tabs = $pane.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)))
    @($tabs | Where-Object { $sp = $null; -not $_.Current.IsOffscreen -and $_.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$sp) -and $sp.Current.IsSelected } | ForEach-Object { $_.Current.Name }) -join ','
}

# ---- the guard (BH-170-q1): the app's outside requests go to the fake server; else nothing more is done ---------------------
$c113Log = Get-ChildItem -LiteralPath (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
$c113Fake = $c113Log -and (Select-String -LiteralPath $c113Log.FullName -Pattern '\[outside\] harness run: every outside source goes to "?http://127\.0\.0\.1:' -Quiet)
Check "clear ($c113Tag): the app sends its outside requests to the fake server" ([bool]$c113Fake) $(if ($c113Log) { $c113Log.Name } else { 'no app log' })
if (-not $c113Fake) { return }
# Run, once the guard holds (tools\gate\manifest\clear113.psd1):
#   $env:FAKESERVER_COLLECTIONS='1'
#   run-offscreen.ps1 ... -Script home -Setting HintsDone=false -Setting 'QueuedHints=["home-tour","outside-on"]'
#     -Setting HintsStarted=true -Setting LookUpTmdbExports=true -Setting LookUpWikidata=true -Then offscreen\then-113-clear.ps1
[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080)
Start-Sleep -Milliseconds 800

# ---- Home: the first hint, then its X -------------------------------------------------------------------------------------
$c113Tour = Wait-Ui -Id 'HintBar' -Seconds 20
$c113Title = Wait-Ui -Name 'Getting around' -Type 'Text' -Seconds 5
$c113TourSaid = Wait-Ui -Name 'The top bar has Home' -Contains -Type 'Text' -OffscreenToo -Seconds 5
Check "clear ($c113Tag): the first Home says Getting around, with the top bar's pages" ($c113Tour -and $c113Title -and $c113TourSaid) "bar $([bool]$c113Tour), title $([bool]$c113Title), message $([bool]$c113TourSaid)"
$c113X = C113-CloseOf 'HintBar'
Check "clear ($c113Tag): the hint has an X" ([bool]$c113X) ''
Shot "$c113Tag-home-tour-1920"
if ($c113X) {
    [void](Invoke-Element $c113X)
    $c113Gone = Wait-Until { if (-not (Find-Ui -Name 'Getting around' -Type 'Text')) { $true } } -Seconds 5 -PollMs 150
    Check "clear ($c113Tag): its X closes it" ([bool]$c113Gone) ''
    Start-Sleep -Milliseconds 600
    Check "clear ($c113Tag): and only closes it (still Home, no other hint pushed in its place)" ((C113-Lit) -eq 'Home') "lit: $(C113-Lit)"
    Check "clear ($c113Tag): the next hint waits for the next visit" (-not (Find-Ui -Name 'Franchise names and awards are on' -Type 'Text')) ''
    $c113Seen = Wait-Until { $s = C113-Setting 'SeenHints'; if (@($s) -contains 'home-tour') { $true } } -Seconds 5 -PollMs 250
    Check "clear ($c113Tag): Getting around is kept as seen" ([bool]$c113Seen) "$(C113-Setting 'SeenHints' | ConvertTo-Json -Compress)"
}

# ---- Collections: the line under Made by Nixie, and the trending offer under it ---------------------------------------------
Open-Nav 'Collections'
$c113Line = Wait-Ui -Id 'MadeByNixieSource' -Type 'Text' -OffscreenToo -Seconds 60
Check "clear ($c113Tag): under Made by Nixie, a line says where it is made" ($c113Line -and $c113Line.Current.Name -like 'Made on this PC from the server*') $(if ($c113Line) { $c113Line.Current.Name } else { 'no line' })
Check "clear ($c113Tag): no hint on another page" (-not (Find-Ui -Name 'Franchise names and awards are on' -Type 'Text') -and -not (Find-Ui -Name 'Getting around' -Type 'Text')) ''
# the offer sits under the heading (below the server's rows, out of view on arrival): Tab from the page's first tile (the arrival's
# keyboard) reaches its first button and brings it whole into view
$c113Trakt = Wait-Ui -Name 'Turn on Trakt' -Type 'Button' -OffscreenToo -Seconds 10
$c113Tmdb = Find-Ui -Name 'Turn on TMDb trending' -Type 'Button' -OffscreenToo
Check "clear ($c113Tag): Collections offers the trending rows, Trakt and TMDb, one click each" ($c113Trakt -and $c113Tmdb) "Trakt $([bool]$c113Trakt), TMDb $([bool]$c113Tmdb)"
function C113-Focus { $x = [string][OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($x) { $x | ConvertFrom-Json } }
[void](Wait-Until { $x = C113-Focus; if ($x -and $x.name -like '*, collection*') { $true } } -Seconds 8 -PollMs 200)   # the arrival's tile
Start-Sleep -Milliseconds 500
$c113Tabs = 0
while ($c113Tabs -lt 25 -and (C113-Focus).name -ne 'Turn on Trakt') { Key 0x09; $c113Tabs++; Start-Sleep -Milliseconds 300 }
Check "clear ($c113Tag): Tab reaches the offer's first button from the page's first tile" ((C113-Focus).name -eq 'Turn on Trakt') "$c113Tabs Tab(s), focus on $((C113-Focus).name)"
Start-Sleep -Milliseconds 900
$c113Bar = Find-Ui -Id 'TrendingOfferBar'
$c113LineNow = Find-Ui -Id 'MadeByNixieSource' -Type 'Text'
$c113Win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
$c113R = if ($c113Bar) { [OffscreenUi]::RectOf($c113Bar) }
# UI Automation clips a bounding box to what is drawn: a bar cut by the window's edge is short (26 px when it was)
$c113In = $c113R -and $c113LineNow -and (Find-Ui -Name 'Turn on Trakt' -Type 'Button') -and $c113R.Height -ge 80 -and $c113R.Top -ge [OffscreenUi]::RectOf($c113LineNow).Bottom - 1 -and $c113R.Bottom -le $c113Win.Bottom - 8
Check "clear ($c113Tag): and brings it whole into view, under the line" ([bool]$c113In) $(if ($c113R) { "bar $c113R, line $(if ($c113LineNow) { [OffscreenUi]::RectOf($c113LineNow) } else { 'not drawn' }), window $c113Win" } else { 'no bar drawn' })
Check "clear ($c113Tag): the offer says what is sent" ([bool](Find-Ui -Name 'your account, the server and what you watch are never sent' -Contains -Type 'Text' -OffscreenToo)) ''
Shot "$c113Tag-collections-offer-1920"
$c113OX = Wait-Until { C113-CloseOf 'TrendingOfferBar' } -Seconds 3 -PollMs 150
Check "clear ($c113Tag): the offer has an X" ([bool]$c113OX) ''
if ($c113OX) {
    [void](Invoke-Element $c113OX)
    $c113OGone = Wait-Until { if (-not (Find-Ui -Name 'Turn on Trakt' -Type 'Button' -OffscreenToo) -and -not (Find-Ui -Name 'Turn on TMDb trending' -Type 'Button' -OffscreenToo)) { $true } } -Seconds 5 -PollMs 150
    Check "clear ($c113Tag): its X closes it" ([bool]$c113OGone) ''
    Start-Sleep -Milliseconds 800
    Check "clear ($c113Tag): and turns nothing on, and stays on Collections" ((C113-Setting 'LookUpTrakt') -ne $true -and (C113-Setting 'LookUpTmdbTrending') -ne $true -and (Find-Ui -Id 'MadeByNixieSource' -Type 'Text' -OffscreenToo)) "Trakt $(C113-Setting 'LookUpTrakt'), TMDb trending $(C113-Setting 'LookUpTmdbTrending')"
    Shot "$c113Tag-collections-closed-1920"
}

# ---- Home again: the second hint, and Turn off ------------------------------------------------------------------------------
Open-Nav 'Home'
# the title and the message (the bar's message is drawn a moment after its title)
$c113Outside = Wait-Ui -Name 'Franchise names and awards are on' -Type 'Text' -Seconds 20
$c113Said = Wait-Ui -Name 'nothing about you, the server or what you watch' -Contains -Type 'Text' -OffscreenToo -Seconds 5
Check "clear ($c113Tag): the next Home says franchise names and awards are on, and that nothing about you is sent" ($c113Outside -and $c113Said) "title $([bool]$c113Outside), message $([bool]$c113Said)"
# (1.14.1: waited for: the bar's buttons are drawn a moment after its message; read once, 56 ms after the title, it was not there yet)
$c113Off = Wait-Ui -Name 'Turn off' -Type 'Button' -Seconds 3
$c113HX = Wait-Until { C113-CloseOf 'HintBar' } -Seconds 3 -PollMs 150
Check "clear ($c113Tag): with Turn off and an X" ($c113Off -and $c113HX) "Turn off $([bool]$c113Off), X $([bool]$c113HX)"
Shot "$c113Tag-home-outside-1920"
if ($c113Off) {
    [void](Invoke-Element $c113Off)
    $c113Both = Wait-Until { if ((C113-Setting 'LookUpTmdbExports') -eq $false -and (C113-Setting 'LookUpWikidata') -eq $false) { $true } } -Seconds 8 -PollMs 250
    Check "clear ($c113Tag): Turn off turns both lookups off" ([bool]$c113Both) "TMDb exports $(C113-Setting 'LookUpTmdbExports'), Wikidata $(C113-Setting 'LookUpWikidata')"
    Check "clear ($c113Tag): and the hint goes, still on Home" (-not (Find-Ui -Name 'Franchise names and awards are on' -Type 'Text') -and (C113-Lit) -eq 'Home') "lit: $(C113-Lit)"
}

# ---- neither comes back, nor the offer ------------------------------------------------------------------------------------
Open-Nav 'Collections'
[void](Wait-Ui -Id 'MadeByNixieSource' -Type 'Text' -OffscreenToo -Seconds 30)
Start-Sleep -Milliseconds 800
Check "clear ($c113Tag): the trending offer stays away after its X" (-not (Find-Ui -Name 'Turn on Trakt' -Type 'Button' -OffscreenToo) -and -not (Find-Ui -Name 'Trending rows' -Type 'Text' -OffscreenToo)) ''
Open-Nav 'Home'
Start-Sleep -Milliseconds 1500
Check "clear ($c113Tag): no hint comes back on Home" (-not (Find-Ui -Name 'Turn off' -Type 'Button') -and -not (Find-Ui -Name 'Getting around' -Type 'Text') -and -not (Find-Ui -Name 'Franchise names and awards are on' -Type 'Text')) ''
Shot "$c113Tag-home-after-1920"

# ---- the Journal: called so in the account menu and on its page (it said Diary) ---------------------------------------------
$c113Journal = $true
try { Open-Nav 'Journal' } catch { $c113Journal = $false; Say "clear: the account menu has no Journal: $($_.Exception.Message)" }
$c113Head = if ($c113Journal) { Wait-Ui -Name 'Journal' -Type 'Text' -Seconds 15 }
Check "clear ($c113Tag): the account menu's Journal opens the page headed Journal" ($c113Journal -and [bool]$c113Head) ''
Start-Sleep -Milliseconds 800
$c113Diary = Find-Ui -Name 'Diary' -Contains -OffscreenToo
Check "clear ($c113Tag): no Diary anywhere on it" (-not $c113Diary) $(if ($c113Diary) { "'$($c113Diary.Current.Name)' ($($c113Diary.Current.ControlType.ProgrammaticName), id '$($c113Diary.Current.AutomationId)', $($c113Diary.Current.ClassName))" })
# Nixie 1.19 (social, D4, D5, D2): the fake's played episodes make the Journal's rows once it syncs (the Sync button; the fake keeps a
# played history). A row writes its episode as the app does ("Show S2 E4", never the export's "S02 E04"), and its options button
# names its row. Not vacuous: the check fails when no row ever appears.
$c119Sync = Find-Ui -Name 'Sync with' -Type 'Button' -Contains
if ($c119Sync) { try { $c119Sync.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } }
$c119Row = Wait-Ui -Name ' E' -Type 'ListItem' -Contains -OffscreenToo -Seconds 30
Check "social ($c113Tag): the Journal shows rows after a sync" ([bool]$c119Row) 'no ListItem with an episode code appeared in 30 s'
if ($c119Row) {
    Check "social ($c113Tag): a row says S2 E4, never S02 E04" ($c119Row.Current.Name -match ' S\d{1,2} E\d{1,3}' -and $c119Row.Current.Name -notmatch ' S0\d E\d\d') "'$($c119Row.Current.Name)'"
    $c119Opt = Wait-Ui -Name 'Entry options for' -Type 'Button' -Contains -OffscreenToo -Seconds 10 # Editorial fades the page in: the row's button is realized a moment later
    Check "social ($c113Tag): a row's options button names its row" ([bool]$c119Opt -and $c119Opt.Current.Name -match 'Entry options for .+ S\d') $(if ($c119Opt) { "'$($c119Opt.Current.Name)'" } else { 'no such button' })
}
Shot "$c113Tag-journal-1920"

# Nixie 1.19 (social): the Friends page opens from its tab and has its named controls, and says what to do with no friends yet.
# Home shows no "Suggested by friends" row with an empty inbox.
# Nixie 1.23 (friends, modern): one "Add a friend" button opens the panel with the box and the add buttons; the 1.19 code is under More options;
# the inbox's switch is on the page beside what its server sees. Esc closes the panel and gives the keyboard back to the button.
$c119Friends = $true
try { Open-Nav 'Friends' } catch { $c119Friends = $false; Say "social: the top bar has no Friends: $($_.Exception.Message)" }
$c119Head = if ($c119Friends) { Wait-Ui -Name 'Friends' -Type 'Text' -Seconds 15 }
Check "social ($c113Tag): the top bar's Friends opens the page" ($c119Friends -and [bool]$c119Head) ''
Check "social ($c113Tag): Friends says what shows there once it is on" ([bool](Find-Ui -Name 'The friends you add show here' -Contains -OffscreenToo)) ''
Check "social ($c113Tag): Friends says it is off, with its switch and what its server sees" ([bool](Find-Ui -Name 'Turn on Friends to see' -Contains -OffscreenToo) -and [bool](Find-Ui -Name 'Friends' -Id 'InboxSwitch' -OffscreenToo) -and [bool](Find-Ui -Name 'your IP address' -Contains -OffscreenToo)) ''
Check "social ($c113Tag): the add panel is closed until asked for" (-not (Find-Ui -Name 'Add or read what is in the box' -OffscreenToo)) ''
# keyboard first: Tab alone reaches Add a friend with no click, Enter opens the panel with the keyboard in it, Tab reaches its controls, and Esc
# closes it with the keyboard back on the button; the Back in the top bar is a way up (it returns to the page the user came from, the Journal)
$c119Seen = @{}
for ($c119i = 0; $c119i -lt 30 -and -not $c119Seen['Add a friend']; $c119i++) {
    Key 0x09
    Start-Sleep -Milliseconds 120
    $c119f = C113-Focus
    if ($c119f -and $c119f.name -eq 'Add a friend') { $c119Seen[$c119f.name] = $true }
}
Check "social ($c113Tag): Tab alone reaches Add a friend" ([bool]$c119Seen['Add a friend']) ''
Key 0x0D
Start-Sleep -Milliseconds 700
$c119f = C113-Focus
Check "social ($c113Tag): Enter opens the panel with the keyboard in its box" ($c119f -and $c119f.name -eq 'Paste a friend link, a friend code or a suggestion') "the keyboard is on: $(if ($c119f) { $c119f.name } else { 'nothing' })"
foreach ($c119Name in @('Your name for friends', 'Save your name', 'Paste a friend link, a friend code or a suggestion', 'Add or read what is in the box', 'Paste from the clipboard and add', 'Close Add a friend')) {
    Check "social ($c113Tag): the add panel has '$c119Name'" ([bool](Find-Ui -Name $c119Name -OffscreenToo)) ''
}
for ($c119i = 0; $c119i -lt 6 -and $c119Seen.Count -lt 4; $c119i++) {
    Key 0x09
    Start-Sleep -Milliseconds 120
    $c119f = C113-Focus
    if ($c119f -and $c119f.name -in @('Add or read what is in the box', 'Paste from the clipboard and add', 'Close Add a friend')) { $c119Seen[$c119f.name] = $true }
}
Check "social ($c113Tag): Tab reaches Add, Paste and add, and Done in the panel" ($c119Seen.Count -eq 4) "reached: $($c119Seen.Keys -join ', ')"
Start-Sleep -Milliseconds 300
Shot "$c113Tag-friends-add-1920"
Key 0x1B
Start-Sleep -Milliseconds 700
$c119f = C113-Focus
Check "social ($c113Tag): Esc closes the panel and the keyboard is back on Add a friend" (-not (Find-Ui -Name 'Add or read what is in the box' -OffscreenToo) -and $c119f -and $c119f.name -eq 'Add a friend') "the keyboard is on: $(if ($c119f) { $c119f.name } else { 'nothing' })"
# More options holds the 1.19 code (the name is in the add panel), closed until asked for
$c119More = Find-Ui -Name 'More options' -OffscreenToo
Check "social ($c113Tag): More options is there, closed" ([bool]$c119More -and -not (Find-Ui -Name 'Your friend code' -OffscreenToo)) ''
if ($c119More) { try { $c119More.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch { try { $c119More.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } } }
Start-Sleep -Milliseconds 700
foreach ($c119Name in @('Your friend code', 'Copy your friend code')) {
    Check "social ($c113Tag): More options has '$c119Name'" ([bool](Find-Ui -Name $c119Name -OffscreenToo)) ''
}
$c119Back = Find-Ui -Name 'Back' -Type 'Button'
$c119BackOk = $false
if ($c119Back) { try { $c119Back.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $c119BackOk = [bool](Wait-Ui -Name 'Journal' -Type 'Text' -Seconds 10) } catch { } }
Check "social ($c113Tag): Back from Friends returns to the page before it" $c119BackOk $(if (-not $c119Back) { 'no Back button' })
Open-Nav 'Friends'
[void](Wait-Ui -Name 'Friends' -Type 'Text' -Seconds 15)
Start-Sleep -Milliseconds 900 # the account menu has closed and the page is drawn before the picture
Shot "$c113Tag-friends-1920"
# Nixie 1.19 (Watch together, Beta): the invite screen opens from Friends, says there is no party, makes an invite (or says why not), Leave ends it,
# and Esc closes the screen with the page still there (a way out by key; the Close button is the way by mouse)
$c119Wt = Find-Ui -Name 'Watch together (Beta)' -OffscreenToo
if ($c119Wt) { try { $c119Wt.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } }
# 1.23: the older ways are under "Connect another way", closed
$c119More = Wait-Ui -Name 'Connect another way' -Type 'Button' -Seconds 10
if ($c119More) { try { $c119More.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch { }; Start-Sleep -Milliseconds 500 }
$c119Make = Wait-Ui -Name 'Make an invite' -Type 'Button' -Seconds 10
Check "social ($c113Tag): Watch together opens its screen from Friends" ([bool]$c119Make) ''
Check "social ($c113Tag): the screen says there is no party yet" ([bool](Find-Ui -Name 'Not watching with anyone.' -Contains -OffscreenToo)) ''
if ($c119Make) { try { $c119Make.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } }
Start-Sleep -Milliseconds 800
$c119Copy = Find-Ui -Name 'Copy the invite' -OffscreenToo
$c119Said = Find-Ui -Name 'Type the address' -Contains -OffscreenToo
Check "social ($c113Tag): Make an invite shows an invite to copy, or says why not" ([bool]$c119Copy -or [bool]$c119Said) ''
Shot "$c113Tag-watch-together"
$c119Leave = Find-Ui -Name 'Leave the watch party' -OffscreenToo
if ($c119Copy) {
    Check "social ($c113Tag): Leave is there while a party runs" ([bool]$c119Leave) ''
    if ($c119Leave) { try { $c119Leave.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { } }
    Start-Sleep -Milliseconds 600
    Check "social ($c113Tag): Leave ends the party and says so" ([bool](Find-Ui -Name 'You left the watch party.' -Contains -OffscreenToo) -and -not (Find-Ui -Name 'Copy the invite' -OffscreenToo)) ''
}
Key 0x1B
Start-Sleep -Milliseconds 800
Check "social ($c113Tag): Esc closes the Watch together screen and Friends is still there" (-not (Find-Ui -Name 'Make an invite' -OffscreenToo) -and [bool](Find-Ui -Name 'Add a friend' -Type 'Button' -OffscreenToo)) ''
Open-Nav 'Home'
Start-Sleep -Milliseconds 1500
Check "social ($c113Tag): no Suggested by friends row on Home with an empty inbox" (-not (Find-Ui -Name 'Suggested by friends' -Contains)) ''

# Nixie 1.19: a real suggestion, by the pointer alone (every press is the button's own, no key): add a friend, add what they sent, dismiss it,
# undo, and see it on Home as a row of the film this library has. The two codes are made by an opt-in test (SocialHarnessFixture) from
# the fake library's own films; the run skips this part without NIXIE_SOCIAL_FIXTURE.
$c119Fx = $env:NIXIE_SOCIAL_FIXTURE
if ($c119Fx -and (Test-Path -LiteralPath $c119Fx)) {
    $c119Lines = @(Get-Content -LiteralPath $c119Fx)
    function C119-Say([string]$Box) {
        $b = Find-Ui -Name 'Paste a friend link, a friend code or a suggestion' -OffscreenToo
        if (-not $b) { [void](C119-Press 'Add a friend'); $b = Wait-Ui -Name 'Paste a friend link, a friend code or a suggestion' -OffscreenToo -Seconds 5 }
        if ($b) { try { $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Box) } catch { } } }
    function C119-Press([string]$Name) { $b = Find-Ui -Name $Name -OffscreenToo; if ($b) { try { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return $true } catch { } }; $false }
    Open-Nav 'Friends'
    [void](Wait-Ui -Name 'Add a friend' -Type 'Button' -Seconds 15)
    C119-Say $c119Lines[0]; [void](C119-Press 'Add or read what is in the box'); Start-Sleep -Milliseconds 800
    Check "social ($c113Tag): a pasted friend code adds the friend, as a card" ([bool](Find-Ui -Name 'More for Robin' -OffscreenToo) -and [bool](Find-Ui -Name 'Added by code' -Contains -OffscreenToo)) ''
    C119-Say $c119Lines[1]; [void](C119-Press 'Add or read what is in the box'); Start-Sleep -Milliseconds 800
    Check "social ($c113Tag): a pasted pack shows its titles to find" ([bool](Find-Ui -Name 'Electric Ravenmoor' -Contains -OffscreenToo)) ''
    Check "social ($c113Tag): the suggestion has a Dismiss for its sender" ([bool](Find-Ui -Name 'Dismiss the suggestion from Robin' -OffscreenToo)) ''
    [void](C119-Press 'Dismiss the suggestion from Robin'); Start-Sleep -Milliseconds 700
    Check "social ($c113Tag): Dismiss takes the suggestion away and offers Undo" (-not (Find-Ui -Name 'Dismiss the suggestion from Robin' -OffscreenToo) -and [bool](Find-Ui -Name 'Undo dismiss' -OffscreenToo)) ''
    [void](C119-Press 'Undo dismiss'); Start-Sleep -Milliseconds 700
    Check "social ($c113Tag): Undo brings the suggestion back" ([bool](Find-Ui -Name 'Dismiss the suggestion from Robin' -OffscreenToo)) ''
    Open-Nav 'Home'
    $c119Row = Wait-Ui -Name 'Suggested by friends' -Contains -OffscreenToo -Seconds 40
    Start-Sleep -Milliseconds 1200
    Check "social ($c113Tag): Home has the Suggested by friends row with a film this library has" ([bool]$c119Row -and [bool](Find-Ui -Name 'Electric Ravenmoor' -Contains -OffscreenToo)) $(if (-not $c119Row) { 'no row' } else { 'no card' })
    # the row is below the fold: bring its header into view, then look at it (and count its cards: the row's own, not Continue watching's)
    if ($c119Row) { try { $c119Row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch { Key 0x22; Key 0x22 } }
    Start-Sleep -Milliseconds 600
    Key 0x22
    Start-Sleep -Milliseconds 900
    Shot "$c113Tag-home-suggested-1920"
}
