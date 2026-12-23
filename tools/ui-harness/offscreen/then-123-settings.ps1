# Nixie 1.23 (the settings pass): Settings as a person meets it, off-screen, one theme per run (NIXIE_LAYOUT).
#   groups   the group titles are there, top to bottom: Appearance, Home, Collections, ..., Memory, Updates, Advanced, About.
#   find     "spotlight" and "franchises" (rows an expander makes from a list) find Made by Nixie collections, not "No settings match";
#            "letter keys" finds Letter keys on Home; "skipping" leaves the six skip settings and hides Glass; Esc shows everything again.
#            "friend inbox", "direct link" and "friend status" each bring their card on screen (the 1.23 social merge).
#   hand     a list the find opened: shut by the person it stays shut at the next key; opened again by them, Esc leaves it open.
#   rows     a row the page gets late: a seeded skip rule's show and the test user's name typed, each row's own button is on screen.
#            Typing starts no mpv backend (the show's name is read from the backend's file); the person opening Skip rules does,
#            once, and gets each rule's row. "sign-ins", "sign-ins saved" and "remove server" open the saved server's card.
#            The part FAILS when its fixtures could not be seeded (it was left out without a word).
#   reach    Tab from Find a setting goes through every control with a name; Home's four switches come after Glass's group and before
#            Collections; nothing is skipped (a stop with no name fails).
#   fit      the window sized to 1280x800 and then to 900x600 (a walk fails if the window is not the size it is named for), Tab goes
#            down the whole page: every control it lands on is in view and whole (nothing cut at
#            a side or left under the window's edge), with a picture at fourteen of them.
#   open     every list on the page opened, at 900x600: Tab reaches what is inside, each stop named, in view and whole.
#   SP_PARTS=groups,find,reach,fit,open picks parts. run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\ui-harness\offscreen\then-123-settings.ps1
# Dot-sourced by drive.ps1: every name here starts with sp / Sp-. ASCII only.
. (Join-Path $PSScriptRoot '..\..\gate\checks\g2-common.ps1')
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'chord-keys.ps1') }
if (-not (Get-Command SrRows -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'search-common.ps1') }
$spTheme = G2-Theme
$spOnly = if ($env:SP_PARTS) { @($env:SP_PARTS -split ',') } else { @('groups', 'find', 'hand', 'rows', 'reach', 'fit', 'open') }

$spId = if ($env:GATE_ID) { $env:GATE_ID } else { 'settings123' }
function Sp-Check([string]$Part, [string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}, {2}]: {3}' -f $spId, $Part, $spTheme, $What) $Ok $Detail }
function Sp-Find { Find-Ui -Name 'Find a setting' -Type 'Edit' }
function Sp-There([string]$Name, [string]$Type = '') { [bool](Find-Ui -Name $Name -Type $Type -OffscreenToo) }
function Sp-Type([string]$Text) {
    $box = Sp-Find
    [void][OffscreenUi]::SetFocus($box); Start-Sleep -Milliseconds 400
    $kw = [OffscreenUi]::KeyWindow($script:hwnd, $script:ui.Id)
    foreach ($ch in $Text.ToCharArray()) { [void][SgSearch.W]::PostMessage($kw, 0x0102, [IntPtr][int]$ch, [IntPtr]1); Start-Sleep -Milliseconds 80 }
    Start-Sleep -Milliseconds 1000
}
function Sp-Clear {
    [void][OffscreenUi]::SetFocus((Sp-Find)); Start-Sleep -Milliseconds 300
    Key 0x1B; Start-Sleep -Milliseconds 900
}
function Sp-Top($Element) { try { [double]$Element.Current.BoundingRectangle.Y } catch { [double]::NaN } }

# rows: one skip rule for a made-up show, written where the mpv backend keeps them (skip-rules.json in its folder, keyed by the
# fake server's and the test user's ids, as the fake makes them), before Settings is opened. Not on the Silo profile (other ids).
$spShow = 'Zebra Crossing'
$spSeeded = $false
$spSignIn = 'harness-two'
$spUser = try { "$((Get-Content (Join-Path $PSScriptRoot '..\fakeserver\credentials.json') -Raw | ConvertFrom-Json).username)" } catch { '' }
if ($spOnly -contains 'rows' -and $env:NIXIE_FAKE_PROFILE -ne 'silo-native' -and $spUser) {
    $spMd5 = { param($t) (([Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($t)) | ForEach-Object { $_.ToString('x2') }) -join '') }
    $spKey = '{0}:{1}:{2}' -f (& $spMd5 'ffh-server'), (& $spMd5 ('ffh-user:' + $spUser)), ('ab' * 16)
    $spRules = @{ version = 2; shows = @{ $spKey = @{ name = $spShow; rules = @(@{ id = 'sp-rule-1'; anchor = 'start'; start = 30; end = 70; action = $null; origin = 'marked'; created = 0 }); intros = @{}; seasons = @{}; candidates = @(); refused = $false } } }
    $spDir = Join-Path $DataDir 'mpv-backend'
    [void](New-Item -ItemType Directory -Force $spDir)
    [IO.File]::WriteAllText((Join-Path $spDir 'skip-rules.json'), ($spRules | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
    # and one saved sign-in (Quick Connect saves the server only): the fake's second user, with an empty password protected as
    # Nixie protects one, written into the closed app's settings; started again, the run signs in as before. The server's name
    # ("Harness Jellyfin (fake)") has no "two" in it, so only the sign-in's row has the words typed below
    Step-Close 'settings123-seed'
    Add-Type -AssemblyName System.Security
    $spFile = Join-Path $DataDir 'LocalSettings.json'
    $spSettings = Get-Content -LiteralPath $spFile -Raw -Encoding utf8 | ConvertFrom-Json
    $spServers = @($spSettings.Servers | Where-Object { $null -ne $_ })
    if (-not $spSettings.PSObject.Properties['Entropy']) {
        $spBytes = New-Object byte[] 20
        [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($spBytes)
        $spSettings | Add-Member -NotePropertyName Entropy -NotePropertyValue ([Convert]::ToBase64String($spBytes))
    }
    $spNone = [Security.Cryptography.ProtectedData]::Protect([byte[]]@(), [Convert]::FromBase64String($spSettings.Entropy), 'CurrentUser')
    $spServers[0].Users = @([pscustomobject]@{ Username = $spSignIn; Password = [Convert]::ToBase64String($spNone) })
    $spSettings.Servers = $spServers
    [IO.File]::WriteAllText($spFile, ($spSettings | ConvertTo-Json -Depth 20), [Text.UTF8Encoding]::new($false))
    $script:navPane = $null
    Start-App 'settings123_seed_window_ms'
    $spPage = Wait-Until {
        if (Find-Ui -Id 'TxtUrl' -Type 'Edit') { 'server' }
        elseif ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use Quick Connect')) { 'signin' }
        else { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { 'home' } }
    } -Seconds 30 -PollMs 150
    if ($spPage -eq 'server') { Step-SignIn $false }
    elseif ($spPage -eq 'signin') { Step-SignIn $false -OnSignInPage }
    $script:page = 'home'
    Start-Sleep -Seconds 1
    $spSeeded = $true
}

CK-Key 'Ctrl+,'
$spBox = Wait-Until { Sp-Find } -Seconds 20 -PollMs 200
Sp-Check 'open' 'Settings opens with Find a setting' ([bool]$spBox) ''
if (-not $spBox) { return }
Start-Sleep -Milliseconds 2500   # the playback preferences load
# how often the app started the mpv backend so far (its log's "Starting the mpv backend" lines): the rows part holds typing to none
function Sp-Starts {
    $n = 0
    foreach ($f in @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue)) { $n += @(Select-String -LiteralPath $f.FullName -Pattern 'Starting the mpv backend' -ErrorAction SilentlyContinue).Count }
    $n
}
$spStarts0 = Sp-Starts

# SyncPlay: Jellyfin's groups. On a Silo sign-in (NIXIE_FAKE_PROFILE=silo-native) its button is off and the card says what works instead
$spSync = Find-Ui -Name 'Choose a group for SyncPlay' -Type 'Button' -OffscreenToo
$spSyncOn = $false; try { $spSyncOn = [bool]$spSync.Cached.IsEnabled } catch { try { $spSyncOn = [bool]$spSync.Current.IsEnabled } catch { } }
$spSiloWords = [bool](Find-Ui -Name 'Not available on Silo' -Type 'Text' -Contains -OffscreenToo)
if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native') {
    Sp-Check 'silo' "SyncPlay's button is off on a Silo sign-in, and the card says so" ([bool]$spSync -and -not $spSyncOn -and $spSiloWords) "button there: $([bool]$spSync), enabled: $spSyncOn, says Not available on Silo: $spSiloWords"
    Sp-Check 'silo' 'the Silo profile card and each source line show' ((Sp-There 'Save to Silo profile' 'Button') -and [bool](Find-Ui -Name 'Silo profile' -Type 'Text' -OffscreenToo)) ''
} else {
    Sp-Check 'silo' "SyncPlay's button works on a Jellyfin sign-in" ([bool]$spSync -and $spSyncOn -and -not $spSiloWords) "button there: $([bool]$spSync), enabled: $spSyncOn, says Not available on Silo: $spSiloWords"
}

if ($spOnly -contains 'groups') {
    $spWant = @('Appearance', 'Home', 'Collections', 'Look up lists online', 'Playback', 'Audio and subtitles', 'Servers and accounts', 'Other devices', 'Integrations', 'Memory', 'Updates', 'Advanced', 'About')
    # (their order is the Tab order's below and FluentFin.Core.Tests' SettingsPass123Tests: a part scrolled out reports no place)
    $spLost = @($spWant | Where-Object { -not (Find-Ui -Name $_ -Type 'Text' -OffscreenToo) })
    Sp-Check 'groups' 'every group has its title' ($spLost.Count -eq 0) "missing: $($spLost -join ', ')"
}

if ($spOnly -contains 'find') {
    foreach ($spPair in @(@('spotlight', 'Made by Nixie collections'), @('franchises', 'Made by Nixie collections'), @('letter keys', 'Letter keys on Home'))) {
        Sp-Type $spPair[0]
        $spNone = Find-Ui -Name 'No settings match' -Type 'Text' -Contains
        $spFound = Sp-There $spPair[1]
        $spGlass = Sp-There 'Glass' 'ComboBox'
        Shot ("settings123-find-{0}-{1}" -f ($spPair[0] -replace ' ', '-'), $spTheme)
        Sp-Check 'find' ('"{0}" finds {1} and hides the rest' -f $spPair[0], $spPair[1]) ($spFound -and -not $spNone -and -not $spGlass) "found $spFound; No settings match: $([bool]$spNone); Glass still there: $spGlass"
        if ($spPair[0] -eq 'spotlight') {
            # the switch itself is on screen: the list it is in opened; and shut again once the box is empty
            $spRow = Find-Ui -Name 'Spotlight' -Type 'Button'
            Sp-Clear
            Start-Sleep -Milliseconds 600
            Sp-Check 'find' '"spotlight" opens the list, so the Spotlight switch is on screen, and Esc shuts it again' ([bool]$spRow -and -not (Find-Ui -Name 'Spotlight' -Type 'Button')) "switch while typed: $([bool]$spRow); after Esc: $([bool](Find-Ui -Name 'Spotlight' -Type 'Button'))"
            continue
        }
        Sp-Clear
    }
    Sp-Type 'skipping'
    $spSkips = @('Show Skip intro and Skip credits', 'Look up intros online', 'Ads and previews the server marks', 'Learn skips from my seeks', 'When a show has a skip rule')
    $spMissing = @($spSkips | Where-Object { -not (Sp-There $_) })
    Shot "settings123-find-skipping-$spTheme"
    Sp-Check 'find' '"skipping" leaves the skip settings and hides the rest' ($spMissing.Count -eq 0 -and -not (Sp-There 'Glass' 'ComboBox') -and -not (Sp-There 'Quality at home' 'ComboBox')) "missing: $($spMissing -join ', ')"
    Sp-Clear
    # the review's m2: a word of the Skipping note ("Intros, credits, ads ...") is not the group's title: only the cards that say it
    Sp-Type 'credits'
    $spSay = @('Show Skip intro and Skip credits', 'Look up intros online') | Where-Object { -not (Sp-There $_) }
    $spNot = @('Learn skips from my seeks', 'When a show has a skip rule', 'Ads and previews the server marks') | Where-Object { Sp-There $_ }
    Shot "settings123-find-credits-$spTheme"
    Sp-Check 'find' '"credits" shows the two skip settings that say it, not all six' (@($spSay).Count -eq 0 -and @($spNot).Count -eq 0) "missing: $(@($spSay) -join ', '); shown though they don't say it: $(@($spNot) -join ', ')"
    Sp-Clear
    Sp-Check 'find' 'Esc shows every setting again' ((Sp-There 'Glass' 'ComboBox') -and (Sp-There 'Keyboard shortcuts')) ''
    # 1.23 (the social merge): what the Friends and Watch together work keeps in Settings is found by the words a person would
    # type. Friend status has no switch here (it is on the Friends page): the words bring the Friend inbox card, opened, whose
    # Status line says where friends are added. Not on the Silo profile's run (groups only).
    foreach ($spPair in @(@('friend inbox', 'FriendInboxSwitch'), @('direct link', 'Direct link'), @('friend status', 'FriendInboxStatus'))) {
        Sp-Type $spPair[0]
        $spNone = Find-Ui -Name 'No settings match' -Type 'Text' -Contains
        $spFound = if ($spPair[1] -match '^FriendInbox') { [bool](Wait-Until { Find-Ui -Id $spPair[1] } -Seconds 5 -PollMs 300) } else { [bool](Find-Ui -Name $spPair[1] -Type 'Button') }
        $spGlass = Sp-There 'Glass' 'ComboBox'
        Shot ("settings123-find-{0}-{1}" -f ($spPair[0] -replace ' ', '-'), $spTheme)
        Sp-Check 'find' ('"{0}" finds it on screen ({1}) and hides the rest' -f $spPair[0], $spPair[1]) ($spFound -and -not $spNone -and -not $spGlass) "on screen: $spFound; No settings match: $([bool]$spNone); Glass still there: $spGlass"
        Sp-Clear
        Start-Sleep -Milliseconds 400
    }
}

# hand (the review's m1): the person's own hand on a list the find opened wins. Shut by them with the words still in the box, it
# stays shut at the next key (the find opened it again); opened again by them, it stays open when the box is emptied (Esc shut it)
if ($spOnly -contains 'hand') {
    $spEc = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
    function Sp-List { Find-Ui -Name 'Made by Nixie collections' -Type 'Button' -OffscreenToo }
    function Sp-ListOpen { try { (Sp-List).GetCurrentPattern($spEc).Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } catch { $false } }
    Sp-Type 'spotlight'
    $spWasOpen = Sp-ListOpen
    try { (Sp-List).GetCurrentPattern($spEc).Collapse() } catch { }
    Start-Sleep -Milliseconds 500
    Sp-Type ' spot'   # more keys, the same list still found by its row
    $spStaysShut = -not (Sp-ListOpen)
    Shot "settings123-hand-shut-$spTheme"
    Sp-Check 'hand' 'a list the find opened, shut by the person: more keys do not open it again' ($spWasOpen -and $spStaysShut -and (Sp-There 'Made by Nixie collections')) "opened by the find: $spWasOpen; shut after more keys: $spStaysShut"
    try { (Sp-List).GetCurrentPattern($spEc).Expand() } catch { }
    Start-Sleep -Milliseconds 500
    Sp-Clear
    Start-Sleep -Milliseconds 600
    $spStaysOpen = Sp-ListOpen
    Sp-Check 'hand' 'opened again by the person: Esc leaves it open' $spStaysOpen "open after Esc: $spStaysOpen"
    try { (Sp-List).GetCurrentPattern($spEc).Collapse() } catch { }
    Start-Sleep -Milliseconds 400
    # and the other order: the find's own list, untouched, is still shut by Esc; one the person had open before is left open
    try { (Sp-List).GetCurrentPattern($spEc).Expand() } catch { }
    Start-Sleep -Milliseconds 400
    Sp-Type 'spotlight'
    Sp-Clear
    Start-Sleep -Milliseconds 600
    $spTheirs = Sp-ListOpen
    Sp-Check 'hand' 'a list the person had open before typing: Esc leaves it open' $spTheirs "open after Esc: $spTheirs"
    try { (Sp-List).GetCurrentPattern($spEc).Collapse() } catch { }
    Start-Sleep -Milliseconds 400
}

# rows (the review's M1): a row the page gets late is found too. A skip rule's show (read from the mpv player only when the list
# opens, so the find reads them at its first words) and a saved sign-in's name (its server's card is made only once in view):
# each typed, its own button is on screen, in the list the find opened
if ($spOnly -contains 'rows' -and -not $spSeeded -and $env:NIXIE_FAKE_PROFILE -ne 'silo-native') {
    # the second review's Minor: the part was left out without a word when its fixtures could not be made (a check never passes by being skipped)
    Sp-Check 'rows' 'the rows part has its fixtures (a seeded skip rule and a seeded sign-in)' $false "not seeded, so nothing of the rows part ran: the fake server's credentials.json gave the test user's name: $([bool]$spUser)"
}
if ($spOnly -contains 'rows' -and $spSeeded) {
    Sp-Type 'zebra'
    $spForget = Wait-Until { Find-Ui -Name "Forget everything for $spShow" -Type 'Button' } -Seconds 25 -PollMs 300
    Shot "settings123-rows-rule-$spTheme"
    Sp-Check 'rows' 'a skip rule''s show typed: its Forget button is on screen, not "No settings match"' ([bool]$spForget -and -not (Find-Ui -Name 'No settings match' -Type 'Text' -Contains) -and -not (Sp-There 'Glass' 'ComboBox')) "button: $([bool]$spForget)"
    # the second review's Major: the find reads the shows from the backend's file. Nothing typed since Settings opened (the find and
    # hand parts' words, and this show's name with its list opened by the find) started the mpv backend, which then ran until sign-out or exit
    Start-Sleep -Seconds 2
    $spStarts1 = Sp-Starts
    Sp-Check 'rows' 'typing into Find a setting starts no mpv backend, also when it finds a skip rule''s show and opens the list' ($spStarts1 -eq $spStarts0) "the app's `"Starting the mpv backend`" lines: $spStarts0 when Settings opened, $spStarts1 now"
    # and the way in that does start it, as before: the person opens Skip rules themselves (here: shuts the list the find opened
    # and opens it again, the words still in the box, so the list is in view), and the backend's own list comes, each rule a row
    $spEcRows = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
    $spNoRule = -not (Find-Ui -Name "from the start of $spShow" -Type 'Button' -Contains)   # the file gave the show's row only
    try { (Find-Ui -Name 'Skip rules' -Type 'Button').GetCurrentPattern($spEcRows).Collapse() } catch { }
    Start-Sleep -Milliseconds 600
    try { (Find-Ui -Name 'Skip rules' -Type 'Button').GetCurrentPattern($spEcRows).Expand() } catch { }
    $spRule = Wait-Until { Find-Ui -Name "from the start of $spShow" -Type 'Button' -Contains } -Seconds 30 -PollMs 300
    $spStarts2 = Sp-Starts
    Shot "settings123-rows-rule-opened-$spTheme"
    Sp-Check 'rows' 'Skip rules opened by the person: the mpv backend is asked, once, and the show''s rule has its own row and Forget' ($spNoRule -and [bool]$spRule -and $spStarts2 -eq ($spStarts1 + 1)) "the rule's Forget button before: $(-not $spNoRule), after: $([bool]$spRule); `"Starting the mpv backend`" lines: $spStarts1 before, $spStarts2 after"
    Sp-Clear
    try { (Find-Ui -Name 'Skip rules' -Type 'Button' -OffscreenToo).GetCurrentPattern($spEcRows).Collapse() } catch { }   # theirs now: Esc leaves it open
    Start-Sleep -Milliseconds 500
    # the second review's Minor: what every saved server's card says finds the servers ("sign-ins", "saved" and "remove server" found nothing)
    # (the button is made only when the card opens, so finding it at all means the find showed the card and opened it)
    foreach ($spWord in @('sign-ins', 'sign-ins saved', 'remove server')) {
        Sp-Type $spWord
        $spCard = Wait-Until { Find-Ui -Name 'Remove server Harness' -Type 'Button' -Contains -OffscreenToo } -Seconds 10 -PollMs 300
        if ($spWord -eq 'remove server') { Shot "settings123-rows-server-$spTheme" }
        Sp-Check 'rows' ('"{0}" finds the saved server and opens its card, with its Remove server button' -f $spWord) ([bool]$spCard -and -not (Find-Ui -Name 'No settings match' -Type 'Text' -Contains)) "button: $([bool]$spCard)"
        Sp-Clear
        Start-Sleep -Milliseconds 400
    }
    Sp-Type $spSignIn
    $spRemove = Wait-Until { Find-Ui -Name "Remove the sign-in for $spSignIn" -Type 'Button' } -Seconds 10 -PollMs 300
    Shot "settings123-rows-signin-$spTheme"
    Sp-Check 'rows' 'a saved sign-in''s name typed: its Remove sign-in button is on screen, in its server''s opened card' ([bool]$spRemove -and -not (Sp-There 'Glass' 'ComboBox')) "button: $([bool]$spRemove)"
    Sp-Clear
    Start-Sleep -Milliseconds 600
    Sp-Check 'rows' 'Esc shuts both lists again and shows every setting' (-not (Find-Ui -Name "Remove the sign-in for $spSignIn" -Type 'Button') -and -not (Find-Ui -Name "Forget everything for $spShow" -Type 'Button') -and (Sp-There 'Glass' 'ComboBox')) ''
}

# Tab from Find a setting to the page's end: each stop as the keyboard meets it (name, type, place), a picture at the stops named
function Sp-Walk([string]$Label, [string[]]$Pictures) {
    # from wherever the page is scrolled to: the box is found out of view too, and the keyboard going to it brings it back
    [void][OffscreenUi]::SetFocus((Find-Ui -Name 'Find a setting' -Type 'Edit' -OffscreenToo)); Start-Sleep -Milliseconds 900
    $stops = New-Object System.Collections.ArrayList
    # the review's M2: a walk named for a size is made at that size, or it fails (the "1280x800" walk ran in the window as it
    # opened, 1936x1048, in every run before)
    if ($Label -match '(\d+)x(\d+)$') {
        $at = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$at)
        $is = '{0}x{1}' -f ($at.R - $at.L), ($at.B - $at.T)
        $right = [Math]::Abs(($at.R - $at.L) - [int]$Matches[1]) -le 2 -and [Math]::Abs(($at.B - $at.T) - [int]$Matches[2]) -le 2
        Sp-Check 'fit' "the window is $($Matches[1])x$($Matches[2]) for the walk named so" $right "the window is $is"
        if (-not $right) { return , $stops }
    }
    $last = ''; $same = 0; $n = 0
    for ($i = 0; $i -lt 220; $i++) {
        Key 0x09; Start-Sleep -Milliseconds 160
        $now = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
        if (-not $now) { break }
        # the page scrolls a stop into view and a card settles its width: a place read meanwhile is read again once it is still
        $w = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$w)
        $r = ($now | ConvertFrom-Json).rect
        if (-not $r -or $r[0] -lt $w.L -or ($r[0] + $r[2]) -gt $w.R -or $r[1] -lt $w.T -or ($r[1] + $r[3]) -gt $w.B) {
            Start-Sleep -Milliseconds 700
            $again = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
            if ($again) { $now = $again }
        }
        if ($now -eq $last) { $same++; if ($same -ge 2) { break } else { continue } }
        $same = 0; $last = $now
        $j = $now | ConvertFrom-Json
        if ($j.name -in @('Back', 'Find a setting') -and $stops.Count -gt 3) { break }   # past the page's last control
        [void]$stops.Add($j)
        if ($Pictures -contains "$($j.name)") { $n++; Start-Sleep -Milliseconds 500; Shot ('settings123-{0}-{1}-{2:00}' -f $spTheme, $Label, $n) }
    }
    , $stops
}
# the stops not whole inside the window (a control the keyboard is on must be in view, and never cut at a side)
# -OpenLists: an open list's header stop is as tall as the list under it, so its foot may be under the window's edge; its top may not
function Sp-Cut($Stops, [switch]$OpenLists) {
    $w = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$w)
    @($Stops | Where-Object { -not $_.rect -or $_.rect[0] -lt $w.L -or ($_.rect[0] + $_.rect[2]) -gt $w.R -or $_.rect[1] -lt $w.T -or $_.rect[1] -ge $w.B -or (-not ($OpenLists -and $_.rect[3] -gt 110) -and ($_.rect[1] + $_.rect[3]) -gt $w.B) } |
        ForEach-Object { '{0} at {1}' -f $_.name, $(if ($_.rect) { $_.rect -join ',' } else { 'no place' }) })
}
$spPictures = @('Glass', "Include shows I'm rewatching", 'Tidy collection names', 'Awards and genres from Wikidata', 'Trending from Trakt', 'Quality at home', 'Mini player size', 'Show Skip intro and Skip credits', 'Skip rules',
    'Hide the mouse pointer with the controls', 'Next episode countdown', 'Enter a code for Quick Connect', 'Memory limit', 'mpv backend', 'Contribute')

if ($spOnly -contains 'reach') {
    [void](G2-Size '1280x800')
    $spStops = Sp-Walk '1280x800' $spPictures
    $spNames = @($spStops | ForEach-Object { "$($_.name)" })
    $spUnnamed = @($spStops | Where-Object { -not $_.name })
    [IO.File]::WriteAllText((Join-Path $Out "settings123-tab-$spTheme.txt"), (($spStops | ForEach-Object { "$($_.type)`t$($_.name)" }) -join "`r`n"), [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $Out "settings123-tab-$spTheme-1280x800.txt"), (($spStops | ForEach-Object { "$($_.type)`t$($_.name)`t$($_.rect -join ',')" }) -join "`r`n"), [Text.UTF8Encoding]::new($false))
    Sp-Check 'reach' 'Tab reaches the page end to end, every stop with a name' ($spStops.Count -ge 60 -and $spUnnamed.Count -eq 0) "$($spStops.Count) stops, $($spUnnamed.Count) unnamed: $(($spUnnamed | ForEach-Object { $_.type }) -join ', ')"
    $spAt = { param($n) [array]::IndexOf($spNames, $n) }
    $spGlassAt = & $spAt 'Glass'; $spRe = & $spAt "Include shows I'm rewatching"; $spNew = & $spAt 'A New in row for each library'; $spLetters = & $spAt 'Letter keys on Home'
    $spTidy = & $spAt 'Tidy collection names'
    Sp-Check 'reach' "Home's switches come after Appearance and before Collections, Letter keys with them" ($spGlassAt -ge 0 -and $spGlassAt -lt $spRe -and $spRe -lt $spNew -and $spNew + 1 -eq $spLetters -and $spLetters -lt $spTidy) "Glass $spGlassAt, rewatching $spRe, New in $spNew, Letter keys $spLetters, Tidy names $spTidy"
    $spQ = & $spAt 'Quality at home'; $spSkip = & $spAt 'Show Skip intro and Skip credits'; $spDbl = & $spAt 'Double-click the video for full screen'; $spVol = [array]::FindIndex([string[]]$spNames, [Predicate[string]] { param($n) $n -like 'Volume step*' })
    $spAud = & $spAt 'Preferred audio language'; $spMem = & $spAt 'Memory limit'; $spAdv = & $spAt 'mpv backend'; $spKeys = & $spAt 'Keyboard shortcuts'
    Sp-Check 'reach' 'Playback goes quality, the volume step, skipping, in the player, then Audio and subtitles' ($spQ -ge 0 -and $spQ -lt $spVol -and $spVol -lt $spSkip -and $spSkip -lt $spDbl -and $spDbl -lt $spAud) "quality $spQ, volume $spVol, skip $spSkip, double-click $spDbl, audio $spAud"
    Sp-Check 'reach' 'Advanced comes after Memory and Updates, just before About' ($spMem -ge 0 -and $spMem -lt $spAdv -and $spAdv -lt $spKeys) "memory $spMem, mpv backend $spAdv, keyboard shortcuts $spKeys"
    $spCut = Sp-Cut $spStops
    Sp-Check 'fit' 'at 1280x800 every control the keyboard reaches is in view, whole' ($spCut.Count -eq 0) ($spCut -join '; ')
}

if ($spOnly -contains 'fit') {
    [void](G2-Size '900x600')
    $spNarrow = Sp-Walk '900x600' $spPictures
    $spCut = Sp-Cut $spNarrow
    [IO.File]::WriteAllText((Join-Path $Out "settings123-tab-$spTheme-900x600.txt"), (($spNarrow | ForEach-Object { "$($_.type)`t$($_.name)`t$($_.rect -join ',')" }) -join "`r`n"), [Text.UTF8Encoding]::new($false))
    Sp-Check 'fit' 'at 900x600 the keyboard still reaches the same controls' ($spNarrow.Count -ge 60) "$($spNarrow.Count) stops"
    Sp-Check 'fit' 'at 900x600 every control the keyboard reaches is in view, whole' ($spCut.Count -eq 0) ($spCut -join '; ')
    [void](G2-Size '1280x800')
}

# every list opened (each expander on the page), at 900x600: what is inside is reached by Tab and whole too
if ($spOnly -contains 'open') {
    [void](G2-Size '900x600')
    $spCond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsExpandCollapsePatternAvailableProperty, $true)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    $spOpened = 0
    foreach ($spE in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $spCond))) {
        try { ($spE.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand(); $spOpened++; Start-Sleep -Milliseconds 250 } catch { }
    }
    Start-Sleep -Milliseconds 1500
    $spAll = Sp-Walk 'open-900x600' @('Awards and genres from Wikidata', 'Wikidata query endpoint', 'TMDb API Read Access Token', 'MDBList key', 'Hide them after', 'mpv backend command', 'Spotlight', 'STUN servers, one per line')
    [IO.File]::WriteAllText((Join-Path $Out "settings123-tab-$spTheme-open-900x600.txt"), (($spAll | ForEach-Object { "$($_.type)`t$($_.name)`t$($_.rect -join ',')" }) -join "`r`n"), [Text.UTF8Encoding]::new($false))
    $spCut = Sp-Cut $spAll -OpenLists
    $spUnnamed = @($spAll | Where-Object { -not $_.name })
    Sp-Check 'open' 'with every list open, Tab reaches what is inside, each stop with a name' ($spOpened -ge 10 -and $spAll.Count -ge 100 -and $spUnnamed.Count -eq 0) "$spOpened lists opened, $($spAll.Count) stops, $($spUnnamed.Count) unnamed"
    Sp-Check 'open' 'at 900x600 with every list open, every control the keyboard reaches is in view, whole' ($spCut.Count -eq 0) ($spCut -join '; ')
    [void](G2-Size '1280x800')
}
