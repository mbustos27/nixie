# Nixie 1.23.12 (Watch together): one party between two real copies of Nixie, A (Alex) and B (Sam), each with its own data folder and its own fake server,
# over a relay on this PC. tools\ui-harness\watchparty\run.ps1 starts the relay and this. What a person must get, read off both windows and both servers:
#   1. they add each other;
#   2. A invites with no title picked, B presses Join on the card: B has the party bar at once, on the page it was on; A has it from Invite on;
#   3. A starts a film: B's Nixie starts it by itself, at A's place;
#   4. either one pauses, plays and seeks, and both follow;
#   5. B goes Back out of the player: the party goes on, and the bar brings B back in step;
#   6. A starts an episode, then the next one: B follows both;
#   7. Leave: both say why, and the bar goes;
#   8. the other order: B, who joined, starts the first title and A follows, with A's window minimized;
#   9. a title B's library doesn't have: B's bar says so and never names it.
# Part 'join' (NIXIE_PARTY_PART) stops after 3. Dot-sourced by drive.ps1: every name here starts with wp / Wp. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
. (Join-Path $PSScriptRoot 'prepare.ps1')
if (-not $env:NIXIE_PARTY_RELAY -or -not $env:NIXIE_PARTY_DATA_B) { throw 'NIXIE_PARTY_RELAY is not set: run tools\ui-harness\watchparty\run.ps1' }
$wpDirect = $env:NIXIE_PARTY_DIRECT -eq '1'   # both have Direct link on (a STUN list nobody answers, so their own addresses): no room in between
$wpTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME $env:NIXIE_FAKE_PROFILE $(if ($wpDirect) { 'direct' }) $(if ($wpToo) { 'too' })".Trim() -replace '\s+', ' '
$wpToo = $env:NIXIE_PARTY_SILO_TOO -eq '1'              # both at Silo's Jellyfin address, signing in to Silo too: A before the party, B once the bar says to
$wpNative = $env:NIXIE_FAKE_PROFILE -eq 'silo-native' -and -not $wpToo   # both on Silo's own API: its play reports, and 2-silo111-add.ps1's sign-in
$wpLayer = $env:NIXIE_FAKE_PROFILE -eq 'silo'            # both at Silo's Jellyfin address only: a title can't be looked for there (part 'layer')
$wpPart = if ($env:NIXIE_PARTY_PART) { $env:NIXIE_PARTY_PART } else { 'all' }
if (-not ('WpWindow' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class WpWindow {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int how);
}
"@
}
function Wp-Check([string]$Name, [bool]$Ok, [string]$Detail = '') { Check "party [$wpTag]: $Name" $Ok $Detail }

# ---- two copies: drive.ps1's own names (its window, process, data folder, server) are one copy's at a time
$script:wpCopies = @{}
$script:wpNow = 'A'
function Wp-Keep { $script:wpCopies[$script:wpNow] = @{ ui = $script:ui; hwnd = $script:hwnd; navPane = $script:navPane; url = $script:serverUrl; data = $script:DataDir; log = $script:requestLog; page = $script:page } }
function Wp-Use([string]$Who, [switch]$Behind) {
    if ($script:wpNow -ne $Who) {
        Wp-Keep
        $c = $script:wpCopies[$Who]
        $script:ui = $c.ui; $script:hwnd = $c.hwnd; $script:navPane = $c.navPane; $script:serverUrl = $c.url; $script:DataDir = $c.data; $script:requestLog = $c.log; $script:page = $c.page
        $script:wpNow = $Who
    }
    # as a person at that PC: its window in front (this private desktop only). -Behind leaves it where it is
    if (-not $Behind) { [void][WpWindow]::SetForegroundWindow($script:hwnd); Start-Sleep -Milliseconds 150 }
}
function Wp-StartB {
    $data = $env:NIXIE_PARTY_DATA_B
    $serverOut = Join-Path $Out 'server-b'
    New-Item -ItemType Directory -Force $data, $serverOut | Out-Null
    $command = (Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw -Encoding utf8 | ConvertFrom-Json).MpvBackendCommand
    [void](Initialize-HarnessSettings $data $command (@("FriendInboxRelay=$env:NIXIE_PARTY_RELAY") + $(if ($wpDirect) { 'DirectLink=true', 'StunServers=192.0.2.1:3478' })))
    [void](Initialize-HarnessMpvConf $data)
    $ready = Join-Path $serverOut 'ready.json'
    $a = @('-B', '-I', (Join-Path $PSScriptRoot '..\fakeserver\server.py'), '--out', $serverOut, '--media', $Media, '--ready-file', $ready, '--latency', '0', '--auth', 'strict')
    if ($env:NIXIE_FAKE_PROFILE) { $a += @('--profile', $env:NIXIE_FAKE_PROFILE) }
    $quoted = @($a | ForEach-Object { if ("$_" -match '[\s"]') { '"' + $_ + '"' } else { "$_" } })
    $s = Start-Process -FilePath $Python -ArgumentList $quoted -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $serverOut 'stdout.txt') -RedirectStandardError (Join-Path $serverOut 'stderr.txt')
    Add-Tracked -Process $s
    if (-not (Wait-Until { Test-Path $ready } -Seconds 60)) { throw "B's fake server did not start" }
    Wp-Keep
    $script:wpNow = 'B'
    $script:DataDir = $data; $script:requestLog = Join-Path $serverOut 'requests.jsonl'
    $script:serverUrl = (Get-Content $ready -Raw | ConvertFrom-Json).url
    $script:navPane = $null; $script:page = $null
    Start-App 'window_b_ms'
    [void](Wait-Until { Key 0x10; [OffscreenUi]::ClassOf($script:lastKeyWindow) -eq 'InputSiteWindowClass' } -Seconds 10 -PollMs 100)
    if ($wpNative) { $script:s1aOwn = $script:serverUrl -replace '127\.0\.0\.1', 'localhost' }   # B's own server, not A's
    Step-SignIn $false
    Wp-Keep
}

# ---- what a window shows
function Wp-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
function Wp-Button([string]$Name, [double]$Seconds = 0.5) { Wait-Ui -Name $Name -Type 'Button' -OffscreenToo -Seconds $Seconds }
function Wp-Press([string]$Name, [double]$Seconds = 8) { $b = Wp-Button $Name $Seconds; if (-not $b) { return $false }; [void](Invoke-Element $b); $true }
function Wp-Value([string]$Name) { $b = Find-Ui -Name $Name -Type 'Edit' -OffscreenToo; if ($b) { $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '' } }
# the party bar's line as drawn on the page ('' when no bar is drawn: a line that is not on screen doesn't count)
function Wp-Line { $t = Find-Ui -Id 'PartyBarLine' -Type 'Text'; if ($t) { try { "$($t.Current.Name)" } catch { '' } } else { '' } }
function Wp-Lines { @('PartyBarLine', 'PartyBarDetail') | ForEach-Object { $t = Find-Ui -Id $_ -Type 'Text'; if ($t) { try { $t.Current.Name } catch { } } } }
# the bar's line once it is like $Like; else what it says at the end
function Wp-Bar([string]$Like, [double]$Seconds = 10) {
    $got = Wait-Until { $l = Wp-Line; if ($l -and $l -like $Like) { $l } } -Seconds $Seconds -PollMs 200
    [pscustomobject]@{ Ok = [bool]$got; Said = $(if ($got) { "'$got'" } else { $l = Wp-Line; if ($l) { "the bar says '$l'" } else { 'no bar on the page' } }) }
}
function Wp-BarRect { $e = Find-Ui -Id 'PartyBarLeave' -Type 'Button'; if ($e) { $e.Current.BoundingRectangle } }
# the keyboard's place, for "the bar took no focus"
function Wp-Focused { $f = Focused-Element; if ($f) { "$($f.type) '$($f.name)'" } else { 'nothing' } }

# ---- what a copy's player does, as its own server hears it: the last report, moved on to now while it plays
function Wp-Play {
    if ($wpNative) {
        $n = @((Invoke-Server '/__harness/summary').reports | Where-Object { $_.kind -like 'Native*' -and $_.kind -ne 'NativeReplan' }) | Select-Object -Last 1
        if (-not $n -or $n.kind -in 'NativeStop', 'NativeEnded') { return $null }
        $at = [double]$n.position / 1e7
        return [pscustomobject]@{ item = $n.item; paused = [bool]$n.paused; at = $at; now = $(if ($n.paused) { $at } else { $at + ((Get-Epoch) - $n.t) }); t = $n.t }
    }
    $r = @(Get-Requests 0 | Where-Object { $_.route -in 'report-playing', 'report-progress', 'report-stopped' }) | Select-Object -Last 1
    if (-not $r -or $r.route -eq 'report-stopped') { return $null }
    $at = [double]$r.report.position / 1e7
    [pscustomobject]@{ item = $r.report.item; paused = [bool]$r.report.paused; at = $at; now = $(if ($r.report.paused) { $at } else { $at + ((Get-Epoch) - $r.t) }); t = $r.t }
}
function Wp-Id([string]$Id) { ($Id -replace '-', '').ToLowerInvariant() }
function Wp-Plays([string]$Id, [double]$Seconds = 40) {
    [bool](Wait-Until { $p = Wp-Play; if ($p -and (Wp-Id $p.item) -eq (Wp-Id $Id)) { $true } } -Seconds $Seconds -PollMs 300)
}
function Wp-Paused([bool]$Want, [double]$Seconds = 12) { [bool](Wait-Until { $p = Wp-Play; if ($p -and $p.paused -eq $Want) { $true } } -Seconds $Seconds -PollMs 200) }
# how far apart the two are, in seconds (null when one plays nothing)
function Wp-Apart {
    $was = $script:wpNow
    Wp-Use 'A' -Behind; $a = Wp-Play
    Wp-Use 'B' -Behind; $b = Wp-Play
    Wp-Use $was -Behind
    if ($a -and $b -and (Wp-Id $a.item) -eq (Wp-Id $b.item)) { [Math]::Round([Math]::Abs($a.now - $b.now), 1) } else { $null }
}
function Wp-InStep([double]$Within = 3, [double]$Seconds = 30) {
    $script:wpApart = $null
    [bool](Wait-Until { $d = Wp-Apart; $script:wpApart = $d; if ($null -ne $d -and $d -le $Within) { $true } } -Seconds $Seconds -PollMs 700)
}
function Wp-ApartText { if ($null -eq $script:wpApart) { 'one of them plays nothing (or another title)' } else { "$($script:wpApart) s apart" } }
function Wp-InPlayer([double]$Seconds = 10) { [bool](Wait-Until { -not (Find-Ui -Id 'TopTabs') -and -not (Find-Ui -Id 'TopTabsMenu') } -Seconds $Seconds -PollMs 200) }
function Wp-LeavePlayer { Key 0xA6; [bool](Wait-Until { (Find-Ui -Id 'TopTabs') -or (Find-Ui -Id 'TopTabsMenu') } -Seconds 15 -PollMs 200) }
# the player's bars, back when they have gone (Down, then Up: Tab doesn't bring them back), and a button of theirs
function Wp-BarButton([string]$Id) { Wait-Until { $b = Find-Ui -Id $Id -Type 'Button' -OffscreenToo; if ($b) { $b } else { Key 0x28; Start-Sleep -Milliseconds 250; Key 0x26 } } -Seconds 8 -PollMs 400 }
# a title's page by the search box: Silo's libraries are sorted without articles, so "A Quiet Harbor" is not on its first screen (8-silo111-native.ps1)
function Wp-Search([string]$Title, [string]$Page) {
    $box = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
    if (-not $box) { throw 'no search box' }
    [void][OffscreenUi]::SetFocus($box)
    try { ($box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($Title) } catch { }
    Start-Sleep -Milliseconds 600
    Key 0x0D
    Start-Sleep -Milliseconds 1500
    Open-Card $Title
    if (-not (Wait-ItemPage $Title 25)) { throw "the page of '$Title' did not open" }
    $script:page = $Page
    Start-Sleep -Seconds 1
}
if ($wpNative) { function Step-Series([bool]$Capture = $true) { Wp-Search $fixture.series.name 'series' } }
# a film's page, then Play (from the start)
function Wp-PlayMovie {
    if ($wpNative) { Wp-Search $fixture.movie.name 'movie' }
    else {
        Open-Library $fixture.movie.library
        Open-Card $fixture.movie.name
    }
    if (-not (Wait-ItemPage $fixture.movie.name 25)) { throw "the film's page did not open" }
    Start-Sleep -Milliseconds 800
    $b = Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'Play', $null) } -Seconds 10 -PollMs 200
    if (-not $b) { throw "no Play on the film's page" }
    [void](Invoke-Element $b)
    $script:page = 'player'
}
function Wp-Name([string]$Name) {
    Open-Nav 'Friends'
    # the name is in the Add a friend panel, over the link that carries it
    if (-not (Wp-Press 'Add a friend' 15)) { throw 'no Add a friend on the Friends page' }
    $box = Wait-Ui -Name 'Your name for friends' -Type 'Edit' -OffscreenToo -Seconds 8
    if (-not $box) { throw 'no name box in the Add a friend panel' }
    Set-ElementValue $box $Name
    Start-Sleep -Milliseconds 300
    [void](Wp-Press 'Save your name')
    Start-Sleep -Milliseconds 500
    [void](Wp-Press 'Close Add a friend' 5)
    Start-Sleep -Milliseconds 500
}

# Settings, Sign in to Silo too, by a code approved on "another device" (the fake's own API and its generated account, as 2-silo111-add.ps1 does)
function Wp-SiloToo {
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    Open-Nav 'Settings'
    if (-not (Wp-Press 'Sign in to Silo too' 30)) { return $false }
    $box = Wait-Ui -Name 'Silo address' -Type 'Edit' -OffscreenToo -Seconds 15
    if (-not $box) { return $false }
    Set-ElementValue $box $own
    [void](Wp-Press 'Continue' 5)
    [void](Wp-Press 'Use a code instead' 20)
    $code = Wait-Until { @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { ($_.Cached.Name -replace '\s', '') -match '^\d{8}$' } catch { $false } }) | Select-Object -First 1 } -Seconds 20 -PollMs 200
    if (-not $code) { return $false }
    $digits = $code.Cached.Name -replace '\s', ''
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $bearer = @{ Authorization = "Bearer $($login.access_token)" }
    [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/device/approve" -ContentType 'application/json' -Headers $bearer -TimeoutSec 10 -Body (@{ code = $digits } | ConvertTo-Json))
    [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers $bearer -TimeoutSec 10)
    $login = $null; $bearer = $null; $creds = $null
    # done: the card offers the way out, or (the title was waited for) the film came over it
    [bool](Wait-Until { (Find-Ui -Name 'Sign out of Silo' -Type 'Button' -OffscreenToo) -or (Wp-InPlayer 0.1) } -Seconds 30 -PollMs 200)
}

# ---- 1. two copies, friends
if ($wpToo) { Start-Sleep -Seconds 8; Wp-Check 'A signs in to Silo too' (Wp-SiloToo) '' }
Wp-StartB
foreach ($wpWho in 'A', 'B') {
    Wp-Use $wpWho
    Open-Nav 'Friends'
    [void](Wp-Press 'Watch together (Beta)' 15)
    [void](Wp-Press 'Turn on Friends' 10)
    [void](Wp-Has 'Nobody to invite yet.' 20)
    Key 0x1B; Start-Sleep -Milliseconds 800
    Wp-Name $(if ($wpWho -eq 'A') { 'Alex' } else { 'Sam' })
    [void](Wp-Press 'Add a friend' 15)
    if ($wpWho -eq 'A') {
        $wpLink = Wait-Until { $v = Wp-Value 'Your friend link'; if ($v) { $v } } -Seconds 20 -PollMs 200
        [void](Wp-Press 'Close Add a friend' 5)
    }
}
$wpBox = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Current.AutomationId -eq 'PasteBox' } catch { $false } }) | Select-Object -First 1
if ($wpBox) { Set-ElementValue $wpBox "$wpLink"; Start-Sleep -Milliseconds 500 }
Shot 'b-add-friend'
[void](Wp-Press 'Add or read what is in the box' 5)
Start-Sleep -Milliseconds 800
if (Wp-Has 'Their key' 3) { [void](Wp-Press 'Add') }
Wp-Use 'A'
Open-Nav 'Friends'
$wpAdd = Wp-Button 'Add Sam' 40
if ($wpAdd) { [void](Invoke-Element $wpAdd); [void](Wp-Has 'Their key' 8); [void](Wp-Press 'Add') }
$wpFriendsA = [bool](Wp-Button 'Watch together with Sam' 20)
Wp-Use 'B'
Open-Nav 'Friends'
$wpFriendsB = [bool](Wp-Button 'Watch together with Alex' 30)
Wp-Check 'two copies of Nixie are friends' ($wpFriendsA -and $wpFriendsB) "A has Sam: $wpFriendsA; B has Alex: $wpFriendsB"
if (-not ($wpFriendsA -and $wpFriendsB)) { Shot 'b-friends'; Wp-Use 'A'; Shot 'a-friends'; throw 'the two copies are not friends: nothing after this can run' }

# A invites B from the Friends page with no title, and B joins from the card on $Page; true when the card came
function Wp-Party([string]$Page) {
    Wp-Use 'B'
    Open-Nav $Page
    Start-Sleep -Milliseconds 1500
    Wp-Use 'A'
    Open-Nav 'Friends'
    [void](Wp-Press 'Watch together with Sam' 15)
    [void](Wp-Press 'Invite Sam to watch together' 10)
    Wp-Use 'B'
    [bool](Wp-Button "Join Alex's watch party" 40)
}

# ---- 2. an invite with no title, joined from the card
$wpCard = Wp-Party 'Home'
Wp-Use 'A'
Shot 'a-invited'
Key 0x1B; Start-Sleep -Milliseconds 800   # the screen closed (when it closed itself after Invite, Esc does nothing on this page)
$wpBar = Wp-Bar '*Sam*' 6
Wp-Check 'the one who invited has the party bar on the page, from Invite on' $wpBar.Ok $wpBar.Said
Wp-Use 'B'
$wpFocus = Wp-Focused
Shot 'b-card'
Wp-Check 'the invite is a card on the friend''s page' $wpCard ''
[void](Wp-Press "Join Alex's watch party")
$wpBar = Wp-Bar '*Alex*' 5
Wp-Check 'Join shows the party bar within 5 s, on the page it was on' $wpBar.Ok $wpBar.Said
$wpBar = Wp-Bar 'Waiting for Alex to start something*' 30
Wp-Check 'and says it waits for Alex to start something' $wpBar.Ok $wpBar.Said
Wp-Check 'with Leave' ([bool](Find-Ui -Name 'Leave the watch party' -Type 'Button')) ''
$wpFocus2 = Wp-Focused
Wp-Check 'the bar took no keyboard as it came' ($wpFocus2 -notlike '*Leave the watch party*') "before: $wpFocus; after: $wpFocus2"
Start-Sleep -Milliseconds 600
Shot 'b-joined'
Wp-Use 'A'
$wpBar = Wp-Bar '*Sam*' 15
Wp-Check 'the one who invited sees that Sam is in' ($wpBar.Ok -and $wpBar.Said -notlike '*to join*') $wpBar.Said
Shot 'a-connected'
$wpLog = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$wpWay = if ($wpDirect) { 'connected directly' } else { 'connected through the relay' }
Wp-Check "the two are $wpWay" ([bool](Select-String -LiteralPath $wpLog.FullName -Pattern "\[watch party\] $wpWay" -Quiet)) ''

# ---- Silo's Jellyfin address with no Silo sign-in: what it needs is said, nothing is named, and the same title opened by hand goes together
if ($wpLayer) {
    foreach ($wpKind in 'film', 'episode') {
        Wp-Use 'A'
        if ($wpKind -eq 'film') { Wp-PlayMovie; $wpItem = $fixture.movie } else { Step-Season $false; [void](Invoke-Element (Find-EpisodeRow)); $script:page = 'player'; $wpItem = $fixture.episode }
        $wpA = Wp-Plays $wpItem.id 45
        Wp-Use 'B'
        $wpBar = Wp-Bar 'Alex is watching something.' 30; $wpTexts = @(Wp-Lines) -join ' | '
        Shot "b-needs-silo-$wpKind"
        Wp-Check "${wpKind}: the bar says that a Silo sign-in is needed, and names nothing" ($wpA -and $wpBar.Ok -and $wpTexts -like '*Sign in to Silo too*' -and $wpTexts -notlike "*$($wpItem.name)*") $wpTexts
        Start-Sleep -Seconds 12   # looked for again after 10 s: the words stay
        Wp-Check "${wpKind}: and goes on saying it" ((@(Wp-Lines) -join ' | ') -eq $wpTexts) (@(Wp-Lines) -join ' | ')
        if ($wpKind -eq 'film') { Wp-PlayMovie } else { Step-Season $false; [void](Invoke-Element (Find-EpisodeRow)); $script:page = 'player' }
        Wp-Check "${wpKind}: opened by hand, the two go together" ((Wp-Plays $wpItem.id 45) -and (Wp-InStep 3 40)) (Wp-ApartText)
        Wp-Use 'A'; [void](Wp-LeavePlayer); Wp-Use 'B'; [void](Wp-LeavePlayer)
        foreach ($wpWho in 'A', 'B') { Wp-Use $wpWho -Behind; $script:page = 'library' }
    }
    [void](Wp-Press 'Leave the watch party' 8)
    $wpPart = 'layer'
}
else {
# ---- 3. pressing play is enough: A starts a film, B's window behind A's
$wpAt = Get-Epoch
Wp-PlayMovie
Wp-Check 'A plays the film' (Wp-Plays $fixture.movie.id 45) ''
Wp-Use 'B' -Behind
if ($wpToo) {
    Wp-Use 'B'
    $wpBar = Wp-Bar 'Alex is watching something.' 30; $wpTexts = @(Wp-Lines) -join ' | '
    Shot 'b-needs-silo'
    Wp-Check 'with no Silo sign-in, the bar says that one is needed, and names nothing' ($wpBar.Ok -and $wpTexts -like '*sign in to Silo too*' -and $wpTexts -notlike "*$($fixture.movie.name)*") $wpTexts
    Wp-Check 'B signs in to Silo too, from Settings' (Wp-SiloToo) ''
}
$wpStarted = Wp-Plays $fixture.movie.id 45
$wpSaid = @(Wp-Lines) -join ' | '
Shot 'b-followed'
Wp-Check "the friend's Nixie starts the same film by itself" ($wpStarted -and (Wp-InPlayer 5)) $(if ($wpStarted) { "$([int]((Get-Epoch) - $wpAt)) s after A pressed play" } else { "nothing plays there; the bar: '$wpSaid'" })
Wp-Check 'and the two are in step' (Wp-InStep 3 40) (Wp-ApartText)
Wp-Use 'A'; Shot 'a-playing'
}

if ($wpPart -eq 'all') {
    # ---- 4. pause, play and seek from either side
    Start-Sleep -Seconds 3
    Wp-Use 'B'; Key 0x4B
    $wpB = Wp-Paused $true; Wp-Use 'A' -Behind; $wpA = Wp-Paused $true
    Wp-Check 'the friend pauses: both are paused' ($wpA -and $wpB) "A paused: $wpA; B paused: $wpB"
    Shot 'a-paused-by-b'
    Start-Sleep -Seconds 3
    Wp-Use 'A' -Behind; $wpA = Wp-Paused $true 1; Wp-Use 'B' -Behind; $wpB = Wp-Paused $true 1
    Wp-Check 'and stay paused (nobody''s pause is undone)' ($wpA -and $wpB) "A paused: $wpA; B paused: $wpB"
    Wp-Use 'A'; Key 0x4B
    $wpA = Wp-Paused $false; Wp-Use 'B' -Behind; $wpB = Wp-Paused $false
    Wp-Check 'the leader plays on: both play' ($wpA -and $wpB) "A plays: $wpA; B plays: $wpB"
    [void](Wp-InStep 3 20)
    # five seconds a press: past where the film would be by now, so a film that only plays on is not taken for a jump
    Wp-Use 'B'; $wpFrom = (Wp-Play).now; $wpSince = Get-Epoch
    foreach ($i in 1..6) { Key 0x27; Start-Sleep -Milliseconds 200 }
    $wpMoved = [bool](Wait-Until { $p = Wp-Play; if ($p -and $p.now - (Get-Epoch) -gt $wpFrom - $wpSince + 20) { $true } } -Seconds 15 -PollMs 300)
    Wp-Use 'A' -Behind
    $wpFollowed = [bool](Wait-Until { $p = Wp-Play; if ($p -and $p.now - (Get-Epoch) -gt $wpFrom - $wpSince + 20) { $true } } -Seconds 15 -PollMs 300)
    Start-Sleep -Seconds 4
    $wpStep = Wp-InStep 3 20; Wp-Use 'B' -Behind; $p = Wp-Play
    $wpStays = $p -and $p.now - (Get-Epoch) -gt $wpFrom - $wpSince + 20
    Wp-Check 'the friend moves half a minute on: the leader follows, and nobody is pulled back' ($wpMoved -and $wpFollowed -and $wpStep -and $wpStays) "B moved: $wpMoved; A followed: $wpFollowed; it stays: $wpStays; $(Wp-ApartText)"
    Wp-Use 'A'; $wpFrom = (Wp-Play).now; $wpSince = Get-Epoch
    foreach ($i in 1..5) { Key 0x25; Start-Sleep -Milliseconds 200 }
    Wp-Use 'B' -Behind
    $wpBack = [bool](Wait-Until { $p = Wp-Play; if ($p -and $p.now - (Get-Epoch) -lt $wpFrom - $wpSince - 15) { $true } } -Seconds 15 -PollMs 300)
    Wp-Check 'the leader moves back: the friend follows' ($wpBack -and (Wp-InStep 3 20)) "B moved: $wpBack; $(Wp-ApartText)"
    # ---- 5. Back out of the player during the party
    Wp-Use 'B'
    $wpOut = Wp-LeavePlayer
    Start-Sleep -Seconds 4
    $wpBar = Wp-Bar '*Alex*' 10
    $wpGo = Find-Ui -Id 'PartyBarAction' -Type 'Button'
    Shot 'b-left-player'
    Wp-Check 'Back out of the player: the party goes on, and the bar offers to go back' ($wpOut -and $wpBar.Ok -and [bool]$wpGo) "$($wpBar.Said); the button: '$(if ($wpGo) { $wpGo.Current.Name })'"
    Wp-Check 'and the film does not open again by itself' (-not (Wp-InPlayer 1)) ''
    Wp-Use 'A' -Behind
    Wp-Check 'the leader''s film goes on' ([bool](Wp-Play)) ''
    Wp-Use 'B'
    if ($wpGo) { [void](Invoke-Element $wpGo) }
    Wp-Check 'the bar''s button brings the friend back in step' ((Wp-InPlayer 20) -and (Wp-InStep 3 45)) (Wp-ApartText)

    # ---- 6. an episode, then the next one
    Wp-Use 'A'
    [void](Wp-LeavePlayer)
    $script:page = 'library'
    Start-Sleep -Seconds 2
    Wp-Use 'B' -Behind; Shot 'b-leader-left'; Wp-Use 'A'
    Step-Season $false
    $wpRow = Find-EpisodeRow
    if (-not $wpRow) { throw 'no episode to play' }
    [void](Invoke-Element $wpRow); $script:page = 'player'
    $wpA = Wp-Plays $fixture.episode.id 45
    Wp-Use 'B' -Behind
    $wpB = Wp-Plays $fixture.episode.id 60
    Wp-Check 'the leader starts an episode: the friend''s film gives way to it, by itself' ($wpA -and $wpB) "A: $wpA; B: $wpB; the bar: '$((@(Wp-Lines)) -join ' | ')'"
    Shot 'b-episode'
    Wp-Use 'A'
    Start-Sleep -Seconds 2
    # (Shift+N is not seen as Shift+N on this desktop: a key posted to a window carries no modifier)
    $wpNextButton = Wp-BarButton 'NextButton'
    if ($wpNextButton) { [void](Invoke-Element $wpNextButton) }
    $wpNext = Wait-Until { $p = Wp-Play; if ($p -and (Wp-Id $p.item) -ne (Wp-Id $fixture.episode.id)) { $p.item } } -Seconds 40 -PollMs 300
    Wp-Use 'B' -Behind
    $wpB = $wpNext -and (Wp-Plays $wpNext 60)
    Wp-Check 'the next episode: the friend follows' ([bool]$wpNext -and $wpB -and (Wp-InStep 3 40)) "A went on: $([bool]$wpNext); B followed: $wpB; $(Wp-ApartText)"

    # ---- 7. Leave, from the bar, by the one who joined; the other is told why
    Wp-Use 'B'; [void](Wp-LeavePlayer)
    Wp-Use 'A'; [void](Wp-LeavePlayer)
    Wp-Use 'B'
    [void](Wp-Bar '*' 10)
    $wpLeft = Wp-Press 'Leave the watch party' 5
    $wpBarB = Wp-Bar '*left the watch party*' 6
    Shot 'b-left'
    Wp-Use 'A'
    $wpBarA = Wp-Bar '*Sam left*' 15
    Shot 'a-told'
    Wp-Check 'Leave: both bars say why' ($wpLeft -and $wpBarA.Ok -and $wpBarB.Ok) "B: $($wpBarB.Said); A: $($wpBarA.Said)"
    $wpGoneA = [bool](Wait-Until { -not (Wp-Line) } -Seconds 20 -PollMs 300); Wp-Use 'B'; $wpGoneB = [bool](Wait-Until { -not (Wp-Line) } -Seconds 20 -PollMs 300)
    Wp-Check 'and go a few seconds later' ($wpGoneA -and $wpGoneB) "A's went: $wpGoneA; B's went: $wpGoneB"

    # ---- 8. the other order: the one who joined starts the first title; the inviter's window is minimized
    $wpCard = Wp-Party 'Libraries'
    Wp-Use 'A'; Key 0x1B; Start-Sleep -Milliseconds 800
    Wp-Use 'B'
    [void](Wp-Press "Join Alex's watch party")
    $wpBar = Wp-Bar 'Waiting for Alex to start something*' 30
    Wp-Check 'a second party, joined from the Libraries page' ($wpCard -and $wpBar.Ok) $wpBar.Said
    [void][WpWindow]::ShowWindow($script:wpCopies['A'].hwnd, 6)   # A minimized
    Wp-PlayMovie
    $wpB = Wp-Plays $fixture.movie.id 45
    Wp-Use 'A' -Behind
    $wpA = Wp-Plays $fixture.movie.id 60
    Wp-Check 'the one who joined starts a film: the inviter''s Nixie follows, minimized as it is' ($wpA -and $wpB) "B: $wpB; A: $wpA"
    [void][WpWindow]::ShowWindow($script:hwnd, 9); [void](Wait-Until { -not [OffscreenUi]::IsIconic($script:hwnd) } -Seconds 8 -PollMs 100); Start-Sleep -Seconds 1
    Shot 'a-followed-minimized'
    Wp-Check 'and they are in step' (Wp-InStep 3 40) (Wp-ApartText)

    # ---- 9. a title this server doesn't have
    Wp-Use 'B'; [void](Wp-LeavePlayer); Wp-Use 'A'; [void](Wp-LeavePlayer)
    [void](Invoke-Server '/__harness/titles' 'POST' @{ remove = @($fixture.movie.name) })
    Start-Sleep -Seconds 3
    Wp-Use 'B'; Wp-PlayMovie
    Wp-Use 'A' -Behind
    $wpBar = Wp-Bar "*isn't available here*" 40
    Shot 'a-missing'
    $wpTexts = (@(Wp-Lines) -join ' | ')
    Wp-Check 'a title that isn''t in this library: the bar says so, and doesn''t name it' ($wpBar.Ok -and $wpTexts -notlike "*$($fixture.movie.name)*") $wpTexts
    Wp-Use 'B'; [void](Wp-LeavePlayer)
    [void](Wp-Press 'Leave the watch party' 8)
}

if ($wpPart -eq 'cases') {
    # a speed as the player's button says it ('' while it is normal)
    function Wp-Speed { $b = Wp-BarButton 'SpeedButton'; if ($b) { "$($b.Current.Name)" -replace '^Playback speed,?\s*', '' } else { 'no button' } }


    # how fast the film really runs, from two of its reports (the follower's speed button keeps saying that person's own choice)
    function Wp-Rate {
        $from = Get-Epoch   # the first report from now on: an older one can be from before the speed changed
        $one = Wait-Until { $p = Wp-Play; if ($p -and $p.t -ge $from) { $p } } -Seconds 20 -PollMs 300
        if (-not $one) { return 0 }
        $two = Wait-Until { $p = Wp-Play; if ($p -and $p.t - $one.t -ge 5) { $p } } -Seconds 40 -PollMs 400
        if ($two) { [Math]::Round(($two.at - $one.at) / ($two.t - $one.t), 2) } else { 0 }
    }

    # ---- Skip, by the one who follows (the film's intro runs to 1:39)
    Wp-Use 'B'; Key 0x53
    $wpB = [bool](Wait-Until { $p = Wp-Play; if ($p -and $p.now -gt 90) { $true } } -Seconds 10 -PollMs 300)
    Start-Sleep -Seconds 5
    $p = Wp-Play; $wpStays = $p -and $p.now -gt 90
    Wp-Use 'A' -Behind; $p = Wp-Play; $wpA = $p -and $p.now -gt 90
    Wp-Check 'the friend skips the intro: both are past it, and stay' ($wpB -and $wpStays -and $wpA) "B skipped: $wpB; stays: $wpStays; A followed: $wpA; B now at $([int](& { Wp-Use 'B' -Behind; (Wp-Play).now })) s"

    # ---- the leader plays faster, then closes the player
    Wp-Use 'A'
    for ($i = 0; $i -lt 10 -and (Wp-Speed) -notlike '1.5*'; $i++) { Key 0xDD; Start-Sleep -Milliseconds 300 }
    $wpFast = Wp-Speed
    Start-Sleep -Seconds 4
    Wp-Use 'B' -Behind; $wpFastB = Wp-Rate
    Wp-Use 'A'; [void](Wp-LeavePlayer); Start-Sleep -Seconds 4
    Wp-Use 'B' -Behind; $wpSlow = Wp-Rate; $wpGoes = Wp-Paused $false 3
    Shot 'b-leader-closed-fast'
    Wp-Check 'the leader closes the player at 1.5x: the friend''s film goes on, at its own speed' ($wpFast -like '1.5*' -and $wpFastB -gt 1.35 -and $wpFastB -lt 1.65 -and $wpSlow -gt 0.9 -and $wpSlow -lt 1.1 -and $wpGoes) "A at '$wpFast', B then really at $wpFastB; after: $wpSlow, B plays: $wpGoes"

    # ---- the leader's stream stops coming: the friend waits 15 s at most, and their play counts
    Wp-Use 'A'; [void](Invoke-Server '/__harness/streams' 'POST' @{ stall_after = 6000000 })
    Wp-PlayMovie
    Wp-Use 'B' -Behind
    [void](Wp-InStep 3 30)
    $wpWaits = Wp-Paused $true 100; $wpSince = Get-Epoch
    $wpSaid = @(Wp-Lines) -join ' | '
    Shot 'b-leader-stalled'
    $wpOn = Wp-Paused $false 25; $wpFor = [int]((Get-Epoch) - $wpSince)
    Wp-Check 'the leader''s stream stops: the friend waits, and not for longer than 15 s' ($wpWaits -and $wpOn -and $wpFor -le 19) "waited: $wpWaits; went on: $wpOn after $wpFor s; $wpSaid"
    Start-Sleep -Seconds 5
    Wp-Check 'and is not stopped again for it' (Wp-Paused $false 1) ''
    Wp-Use 'B'; Key 0x4B; $wpHeld = Wp-Paused $true; Start-Sleep -Seconds 1; Key 0x4B; $wpOn = Wp-Paused $false; Start-Sleep -Seconds 4
    Wp-Check 'the friend''s own pause and play count while the leader loads' ($wpHeld -and $wpOn -and (Wp-Paused $false 1)) "paused: $wpHeld; plays: $wpOn"
    Wp-Use 'A' -Behind; [void](Invoke-Server '/__harness/streams' 'POST' @{ stall_after = 0 })
    Wp-Use 'A'; [void](Wp-LeavePlayer); Wp-Use 'B'; [void](Wp-LeavePlayer)

    # ---- the watch screen is open as the leader's film comes: the player is not under it
    Wp-Use 'B'; Open-Nav 'Friends'; [void](Wp-Press 'Watch party' 15); Start-Sleep -Milliseconds 800
    $wpOpen = @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Current.Name -eq 'Leave the watch party' -and -not $_.Current.AutomationId.StartsWith('PartyBar') } catch { $false } }).Count
    Wp-Use 'A'; Wp-PlayMovie
    Wp-Use 'B' -Behind
    $wpB = (Wp-Plays $fixture.movie.id 45) -and (Wp-InPlayer 5); Start-Sleep -Seconds 1
    $wpLeft = [bool](Find-Ui -Name 'Watch together (Beta)' -Type 'Window' -OffscreenToo)
    Shot 'b-screen-was-open'
    Wp-Check 'the watch screen open as the film comes: it closes, and the film plays' ($wpOpen -ge 1 -and $wpB -and -not $wpLeft) "was open: $wpOpen; B plays: $wpB; still open: $wpLeft"
    Wp-Use 'B'; Start-Sleep -Seconds 3; Key 0x4B; $wpHeld = Wp-Paused $true; Key 0x4B; $wpOn = Wp-Paused $false
    Wp-Check 'and the keyboard is the player''s: K pauses and plays' ($wpHeld -and $wpOn) "paused: $wpHeld; plays: $wpOn; the keyboard is on: $(Wp-Focused)"

    # ---- a friend who watches something else is asked, in the player, and nothing is replaced before they press
    Wp-Use 'B'; [void](Wp-LeavePlayer); Start-Sleep -Seconds 4
    Step-Season $false
    $wpRow = Find-EpisodeRow; [void](Invoke-Element $wpRow); $script:page = 'player'
    $wpOwn = Wp-Plays $fixture.episode.id 45
    Wp-Use 'A'; [void](Wp-LeavePlayer); Wp-PlayMovie
    Wp-Use 'B'
    $wpAsk = Wait-Until { Find-Ui -Id 'PartyBarAction' -Type 'Button' } -Seconds 40 -PollMs 300
    $wpSaid = @(Wp-Lines) -join ' | '; $wpAt = Wp-Focused
    $wpStill = Wp-Plays $fixture.episode.id 1
    Shot 'b-asked-in-player'
    Wp-Check 'watching something else: the player asks, and the friend''s own episode plays on' ($wpOwn -and $wpAsk -and $wpStill -and $wpAt -notlike '*Watch it too*') "own episode: $wpOwn; still: $wpStill; the bar: '$wpSaid'; the keyboard is on: $wpAt"
    # by keyboard, in full screen: Tab from the player gets there
    Key 0x46
    $wpFull = [bool](Wait-WindowState $script:hwnd $true 8).FullScreen; Start-Sleep -Seconds 1
    $wpSeen = Find-Ui -Id 'PartyBarAction' -Type 'Button'
    Shot 'b-asked-in-full-screen'
    for ($i = 0; $i -lt 40 -and (Wp-Focused) -notlike '*Watch it too*'; $i++) { Key 0x09; Start-Sleep -Milliseconds 80 }
    $wpAt = Wp-Focused
    Wp-Check 'in full screen the question shows, and Tab reaches it' ($wpFull -and $wpSeen -and $wpAt -like '*Watch it too*') "full screen: $wpFull; shown: $([bool]$wpSeen); the keyboard is on: $wpAt after $i presses"
    if ($wpAt -like '*Watch it too*') { Key 0x0D } elseif ($wpAsk) { [void](Invoke-Element $wpAsk) }
    Wp-Check 'and pressed, it goes to what the leader plays' ((Wp-InStep 3 45) -and -not (Find-Ui -Id 'PartyBarAction' -Type 'Button')) (Wp-ApartText)
    Shot 'b-went-along'

    # ---- Back on the loading screen: the friend left the film, and it doesn't come again by itself
    Wp-Use 'A'; [void](Wp-LeavePlayer); Wp-Use 'B'; [void](Wp-LeavePlayer)
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @('PlaybackInfo', 6000)) })
    Wp-Use 'A'; Wp-PlayMovie
    Wp-Use 'B'
    $wpB = Wp-InPlayer 40; Start-Sleep -Milliseconds 700
    $wpOut = Wp-LeavePlayer
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
    Start-Sleep -Seconds 5
    $wpBar = Wp-Bar 'Alex is watching*' 5; $wpGo = Find-Ui -Id 'PartyBarAction' -Type 'Button'
    Shot 'b-back-while-loading'
    Wp-Check 'Back while the film loads: it counts as leaving it, with the way back in the bar' ($wpB -and $wpOut -and $wpBar.Ok -and $wpGo -and $wpGo.Current.Name -eq 'Watch it too' -and -not (Wp-InPlayer 1)) "$($wpBar.Said); the button: '$(if ($wpGo) { $wpGo.Current.Name })'"

    # ---- Leave before the film opens: nothing opens afterwards
    Wp-Use 'A'; [void](Wp-LeavePlayer)
    Wp-Use 'B' -Behind   # B's own server is the slow one
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @('(?i)/Items\?.*ids=', 6000)) })
    Wp-Use 'A'; Wp-PlayMovie
    Wp-Use 'B'
    $wpBar = Wp-Bar 'Alex is watching*' 20
    $wpLeft = Wp-Press 'Leave the watch party' 3
    Start-Sleep -Seconds 10
    Shot 'b-left-before-start'
    Wp-Check 'Leave while the film is being started: no player opens' ($wpBar.Ok -and $wpLeft -and -not (Wp-InPlayer 1) -and -not (Wp-Plays $fixture.movie.id 1)) $wpBar.Said
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
}

# ---- the end: B closed here, A by drive.ps1's own close; and B's log as A's is read
Wp-Use 'B'
$wpBad = @(Get-AppLogFailures (Join-Path $DataDir 'Logs') $runStarted @($AppLogFailures.Keys))
Wp-Check "B's app log has none of the lines that fail a run" ($wpBad.Count -eq 0) $(if ($wpBad.Count) { "$($wpBad.Count) line(s), first: $($wpBad[0].Says)" })
Step-Close 'close-b'
try { [void](Invoke-Server '/__harness/shutdown' 'POST') } catch { }
$script:wpCopies['B'].ui = $script:ui
$wpA = $script:wpCopies['A']
$script:ui = $wpA.ui; $script:hwnd = $wpA.hwnd; $script:navPane = $wpA.navPane; $script:serverUrl = $wpA.url; $script:DataDir = $wpA.data; $script:requestLog = $wpA.log
$script:wpNow = 'A'
