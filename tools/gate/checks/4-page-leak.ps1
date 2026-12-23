# The basics gate (Nixie 1.14.1, BH-1141-M2, class 4): a page left by the top bar is let go. In 1.14.0 every visit to Home
# left the Home page before it alive (its notice timer's Tick held it: a DispatcherQueueTimer isn't a XAML object, so page,
# timer, handler, page was a cycle no collection broke), and every visit to Settings left its page alive too (XAML holds the
# page's view model by a plain COM reference, and the view model held the page: Confirm, the Silo sign-in, a PropertyChanged
# handler): 21 to 50 MB a round. Against the fake server, with the app counting its live pages after a full collection at each
# navigation (NIXIE_HARNESS_LEAKS=1, a dev build's: "[leak] live pages: ..." in its log):
#   clicks    PL_ROUNDS times (6) Movies then Home on the top bar, by the pointer hook (a click as the user gives it; no UI
#             Automation reads in the rounds): Home pages alive at most 2 (the one shown, and one not yet collected), and
#             (1.23.1) library pages at most 2 (the one the frame keeps whole, and one not yet collected): 1.23.0 had 3, a
#             page for each view model Back keeps (the letter row's handler on it held the row's page)
#   settings  PL_ROUNDS times Settings (the Account menu's) then Home: Settings pages alive at most 1, Home pages at most 2,
#             and (1.23.1) Settings view models at most 3 ("[leak] live objects: ..."): 1.23.0 let each page go and kept
#             its view models and its theme tiles, one set more with every visit (4 to 5 MB each, with no end)
#   friends   (1.23) PL_ROUNDS times Friends (the Account menu's) then Home: Friends pages alive at most 1, their view models at most 3
#   find      (1.22.1) the same rounds with a word (PL_WORD, "glass") typed into Find a setting on each visit: the same bounds.
#             1.22.0 shipped keeping every Settings page (4 after 4 visits, 313 to 462 MB): this job covered it and was not run,
#             a release built on GitHub leaves the gate out (-NoGate). Run this job on the build PC for every release.
# The app's private bytes before and after each part are in the details (not bounded: the pages are).
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-page-leak.ps1 (NIXIE_LAYOUT the theme)
# Dot-sourced by drive.ps1: every name here starts with pl / Pl. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')
$plId = if ($env:GATE_ID) { $env:GATE_ID } else { 'page-leak' }
$plTheme = G2-Theme
$plRounds = if ($env:PL_ROUNDS) { [int]$env:PL_ROUNDS } else { 6 }
$plWord = if ($env:PL_WORD) { $env:PL_WORD } else { 'glass' }   # the word typed into Find a setting (the find part)

# the app's last "[leak] live pages" line ("DriveInHomePage 1, SettingsPage 1, ShellPage 1"), or '' when there is none
function Pl-Live {
    $file = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $file) { return '' }
    $hit = Select-String -LiteralPath $file.FullName -Pattern '\[leak\] live pages: (.*?)(?: \{[\w.-]+ t\d+\})?$' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if ($hit) { $hit.Matches[0].Groups[1].Value.Trim() } else { '' }
}
# a page type's count in the line, by its whole name; -Suffix counts every type ending so (each theme's Home page)
function Pl-Count([string]$Line, [string]$Page, [switch]$Suffix) {
    $n = 0
    $pattern = if ($Suffix) { "^\w*$Page\s+(\d+)$" } else { "^$Page\s+(\d+)$" }
    foreach ($part in @("$Line" -split ',\s*')) { if ($part.Trim() -match $pattern) { $n += [int]$Matches[1] } }
    $n
}
# the app's last "[leak] live objects" line (the pages' view models and what else is counted, alive after the same collection), or ''
function Pl-Models {
    $file = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $file) { return '' }
    $hit = Select-String -LiteralPath $file.FullName -Pattern '\[leak\] live objects: (.*?)(?: \{[\w.-]+ t\d+\})?$' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if ($hit) { $hit.Matches[0].Groups[1].Value.Trim() } else { '' }
}
$plModelsMost = 3   # Settings view models alive: the one just left, and what a collection has not reached yet
function Pl-PrivateMb { try { [Math]::Round((Get-Process -Id ([int]$script:ui.Id) -ErrorAction Stop).PrivateMemorySize64 / 1MB, 1) } catch { $null } }
# the app logs its line after each navigation: wait for one newer than the line before (or the time)
function Pl-WaitLine([string]$Before, [double]$Seconds = 6) {
    $line = Wait-Until { $l = Pl-Live; if ($l -and $l -ne $Before) { $l } } -Seconds $Seconds -PollMs 250
    if ($line) { $line } else { Pl-Live }
}

Start-Sleep -Seconds 2
if (-not (Pl-Live)) { Check "${plId} [$plTheme]: the app counts its live pages (NIXIE_HARNESS_LEAKS=1, a dev build)" $false 'no "[leak] live pages" line in the log'; return }

# --- clicks: Movies, then Home, on the top bar ------------------------------------------------------------------------
$plDone = 0
$plMb0 = Pl-PrivateMb
$plWhy = ''
try {
    $plPane = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id)
    $plHome = if ($plPane) { [OffscreenUi]::NavItem($plPane, 'Home') }
    $plMovies = if ($plPane) { [OffscreenUi]::NavItem($plPane, 'Movies') }
    if (-not $plHome -or -not $plMovies) { throw 'no Home or Movies tab on the top bar' }
    $plH = G2-Center $plHome; $plM = G2-Center $plMovies
    $plPane = $null; $plHome = $null; $plMovies = $null
    for ($i = 1; $i -le $plRounds; $i++) {
        [void][G2Pointer]::Send($script:hwnd, 1, $plM.X, $plM.Y); Start-Sleep -Seconds 3
        [void][G2Pointer]::Send($script:hwnd, 1, $plH.X, $plH.Y); Start-Sleep -Seconds 3
        $plDone = $i
    }
} catch { $plWhy = " (stopped: $($_.Exception.Message))" }
$plLine = Pl-WaitLine ''
$plHomes = Pl-Count $plLine 'HomePage' -Suffix
$plMb1 = Pl-PrivateMb
$plLibraries = Pl-Count $plLine 'LibraryPage' -Suffix
$plOk = [bool]($plDone -eq $plRounds -and $plHomes -ge 1 -and $plHomes -le 2 -and $plLibraries -le 2)
Check "${plId} [$plTheme, clicks]: after $plRounds rounds of Movies and Home on the top bar, the Home and library pages left are let go" $plOk (
    "{0} of {1} rounds{2}; Home pages alive {3} (at most 2), library pages {4} (at most 2); private bytes {5} MB before, {6} MB after; the app's line: {7}" -f $plDone, $plRounds, $plWhy, $plHomes, $plLibraries, $plMb0, $plMb1, $plLine)

# --- settings: Settings (the Account menu), then Home ------------------------------------------------------------------
$plDone = 0
$plWhy = ''
$plMb2 = Pl-PrivateMb
try {
    for ($i = 1; $i -le $plRounds; $i++) {
        Open-Nav 'Settings'; $script:page = 'nav:Settings'
        if (-not (Wait-Ui -Id 'FindBox' -Seconds 15)) { throw "round ${i}: Settings did not show" }
        Start-Sleep -Seconds 1
        Open-Nav 'Home'; $script:page = 'home'
        if (-not (Wait-Until { if (-not (Find-Ui -Id 'FindBox')) { $true } } -Seconds 15 -PollMs 250)) { throw "round ${i}: Home did not show" }
        Start-Sleep -Seconds 1
        $plDone = $i
    }
} catch { $plWhy = " (stopped: $($_.Exception.Message))" }
Start-Sleep -Seconds 1
$plLine = Pl-Live
$plSettings = Pl-Count $plLine 'SettingsPage'
$plHomes = Pl-Count $plLine 'HomePage' -Suffix
$plMb3 = Pl-PrivateMb
$plModelLine = Pl-Models
$plModels = Pl-Count $plModelLine 'SettingsViewModel'
$plOk = [bool]($plDone -eq $plRounds -and $plLine -and $plSettings -le 1 -and $plHomes -le 2 -and $plModelLine -and $plModels -le $plModelsMost)
Check "${plId} [$plTheme, settings]: after $plRounds rounds of Settings and Home, the Settings pages left and their view models are let go" $plOk (
    "{0} of {1} rounds{2}; Settings pages alive {3} (at most 1), Home pages {4} (at most 2), Settings view models {8} (at most {9}); private bytes {5} MB before, {6} MB after; the app's line: {7}; view models: {10}" -f $plDone, $plRounds, $plWhy, $plSettings, $plHomes, $plMb2, $plMb3, $plLine, $plModels, $plModelsMost, $plModelLine)

# --- find: the same rounds, a word typed into Find a setting on each visit (1.22.1) --------------------------------------
# 1.22.0 kept every Settings page (a handler on a view model XAML holds too), and what a page hooks only once words are typed
# is a second way to keep it: the word is typed, the list narrows, the box is emptied, then Home.
$plDone = 0
$plWhy = ''
$plTyped = 0
$plMb4 = Pl-PrivateMb
try {
    for ($i = 1; $i -le $plRounds; $i++) {
        Open-Nav 'Settings'; $script:page = 'nav:Settings'
        $plBox = Wait-Ui -Id 'FindBox' -Seconds 15
        if (-not $plBox) { throw "round ${i}: Settings did not show" }
        Start-Sleep -Seconds 1
        $plValue = $plBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $plValue.SetValue($plWord); Start-Sleep -Seconds 3
        if ("$($plValue.Current.Value)" -eq $plWord) { $plTyped++ }
        $plValue.SetValue(''); Start-Sleep -Seconds 1
        $plValue = $null; $plBox = $null
        Open-Nav 'Home'; $script:page = 'home'
        if (-not (Wait-Until { if (-not (Find-Ui -Id 'FindBox')) { $true } } -Seconds 15 -PollMs 250)) { throw "round ${i}: Home did not show" }
        Start-Sleep -Seconds 1
        $plDone = $i
    }
} catch { $plWhy = " (stopped: $($_.Exception.Message))" }
Start-Sleep -Seconds 1
$plLine = Pl-Live
$plSettings = Pl-Count $plLine 'SettingsPage'
$plHomes = Pl-Count $plLine 'HomePage' -Suffix
$plMb5 = Pl-PrivateMb
$plModels = Pl-Count (Pl-Models) 'SettingsViewModel'
$plOk = [bool]($plDone -eq $plRounds -and $plTyped -eq $plRounds -and $plLine -and $plSettings -le 1 -and $plHomes -le 2 -and $plModels -le $plModelsMost)
Check "${plId} [$plTheme, find]: after $plRounds rounds of Settings with ""$plWord"" typed into Find a setting, then Home, the Settings pages left are let go" $plOk (
    "{0} of {1} rounds{2}; the word was in the box in {3}; Settings pages alive {4} (at most 1), Home pages {5} (at most 2), Settings view models {9} (at most {10}); private bytes {6} MB before, {7} MB after; the app's line: {8}" -f $plDone, $plRounds, $plWhy, $plTyped, $plSettings, $plHomes, $plMb4, $plMb5, $plLine, $plModels, $plModelsMost)

# --- friends: Friends (the Account menu), then Home (1.23, the memory review's m4) ---------------------------------------
# The Friends page's view model listens to the app's inbox, friend status and names while the page is shown: a page left
# gives all of that back, or the services keep its view model, one more with every visit.
$plDone = 0
$plWhy = ''
$plMb6 = Pl-PrivateMb
try {
    for ($i = 1; $i -le $plRounds; $i++) {
        Open-Nav 'Friends'; $script:page = 'nav:Friends'
        if (-not (Wait-Ui -Name 'Add a friend' -Type 'Button' -Seconds 15)) { throw "round ${i}: Friends did not show" }
        Start-Sleep -Seconds 1
        Open-Nav 'Home'; $script:page = 'home'
        if (-not (Wait-Until { if (-not (Find-Ui -Name 'Add a friend' -Type 'Button')) { $true } } -Seconds 15 -PollMs 250)) { throw "round ${i}: Home did not show" }
        Start-Sleep -Seconds 1
        $plDone = $i
    }
} catch { $plWhy = " (stopped: $($_.Exception.Message))" }
Start-Sleep -Seconds 1
$plLine = Pl-Live
$plModelLine = Pl-Models
$plFriends = Pl-Count $plLine 'FriendsPage'
$plFriendModels = Pl-Count $plModelLine 'FriendsViewModel'
$plMb7 = Pl-PrivateMb
$plOk = [bool]($plDone -eq $plRounds -and $plLine -and $plModelLine -and $plFriends -le 1 -and $plFriendModels -le $plModelsMost)
Check "${plId} [$plTheme, friends]: after $plRounds rounds of Friends and Home, the Friends pages left and their view models are let go" $plOk (
    "{0} of {1} rounds{2}; Friends pages alive {3} (at most 1), their view models {4} (at most {5}); private bytes {6} MB before, {7} MB after; the app's line: {8}; and: {9}" -f $plDone, $plRounds, $plWhy, $plFriends, $plFriendModels, $plModelsMost, $plMb6, $plMb7, $plLine, $plModelLine)
