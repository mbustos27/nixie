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
#   player    (1.23, PL_PARTS=player, the job page-leak-player, on the fake Silo) a film played from Home and left by Back
#             PL_ROUNDS times: player pages alive at most 1, player view models at most 1 (below); then (1.23.1, PL_COUNTDOWN
#             rounds) an episode played to its credits, the Up next prompt counting down (Drive-in: under its board), left by
#             Back: no player page, no player view model
#   library  (1.23.1, PL_PARTS=library, the job page-leak-library) a film opened from the library, then the library scrolled
#             to its end, PL_ROUNDS times each: library pages alive at most 2 (below)
# The app's private bytes before and after each part are in the details (not bounded: the pages are).
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-page-leak.ps1 (NIXIE_LAYOUT the theme)
# Dot-sourced by drive.ps1: every name here starts with pl / Pl. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')
$plId = if ($env:GATE_ID) { $env:GATE_ID } else { 'page-leak' }
$plTheme = G2-Theme
$plRounds = if ($env:PL_ROUNDS) { [int]$env:PL_ROUNDS } else { 6 }
$plWord = if ($env:PL_WORD) { $env:PL_WORD } else { 'glass' }   # the word typed into Find a setting (the find part)
$plParts = @("$env:PL_PARTS" -split ',' | Where-Object { $_ })   # empty: clicks, settings, find, friends; player or library: that part alone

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

# --- player (1.23): a film played from Home and left by Back, PL_ROUNDS times (PL_PARTS=player: this part alone) ---------
# Until 1.23 every play kept its player page, its view model and the controls' whole tree (7 pages after 6 plays, about 65 MB,
# 22 threads and 700 handles a play, Drive-in on the fake Silo): the controls' heartbeat, a DispatcherQueueTimer, held its Tick
# handler and so the controls, their view model, the page's view model and the page. A press on the film's Continue watching
# entry plays it at once (clicks-resume), the Back key leaves; one play first, uncounted, so what the first play loads (libmpv,
# the backend) is there before the memory is read; then Settings and Home, so the last page left is let go too. At most 1 player
# page and 1 player view model ("[leak] live view models: ...", a second line of the same dev build) may be left.
if ($plParts -contains 'player') {
    $plStartKinds = if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native') { @('NativeStart', 'NativeProgress') } else { @('Playing', 'Progress') }
    function Pl-Starts([double]$Since) { @((Invoke-Server '/__harness/summary').reports | Where-Object { $_.t -ge $Since -and $_.kind -in $plStartKinds }).Count }
    function Pl-Models {
        $file = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (-not $file) { return $null }
        $hit = Select-String -LiteralPath $file.FullName -Pattern '\[leak\] live view models: (.*?)(?: \{[\w.-]+ t\d+\})?$' -ErrorAction SilentlyContinue | Select-Object -Last 1
        if ($hit) { $hit.Matches[0].Groups[1].Value.Trim() } else { $null }
    }
    function Pl-Proc { try { $p = Get-Process -Id ([int]$script:ui.Id) -ErrorAction Stop; [pscustomobject]@{ Mb = [Math]::Round($p.PrivateMemorySize64 / 1MB, 1); Threads = $p.Threads.Count; Handles = $p.HandleCount } } catch { $null } }
    # a part-watched film's entry in Home's Continue watching row (Classic's and Drive-in's card; Cinematic's and Editorial's Up
    # next), in view or not: the first one, whichever film it is (a native Silo's row is Silo's own list, a Jellyfin's the
    # films with a saved spot); a press on it plays it at once
    # Classic's, Drive-in's and Cinematic's entry says "45% watched"; Editorial's Up next line says what is left ("1h 12m left",
    # "in progress"), and "next episode" for one not started, which is left out
    $plWatched = ', \d+% watched|, [^,]* left$|, in progress$'
    function Pl-Entry {
        $kinds = New-Object System.Windows.Automation.OrCondition(
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)),
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        foreach ($list in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::List))) |
                Where-Object { try { $_.Cached.Name -in @('Continue watching', 'Up next') } catch { $false } })) {
            $hit = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $kinds) | Where-Object { try { $_.Current.Name -match $plWatched } catch { $false } }) | Select-Object -First 1
            if ($hit) { return $hit }
        }
        $null
    }
    # the entry, the page scrolled down a step at a time until it is there (rows below a hero are made as they come into view)
    function Pl-FindEntry {
        foreach ($step in 0, 25, 50, 75, 100) {
            [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $step)
            $at = Wait-Until { Pl-Entry } -Seconds $(if ($step -eq 0) { 15 } else { 3 }) -PollMs 300
            if ($at) { return $at }
        }
        $null
    }
    # one play: the entry pressed, the server told it plays, 2 s of it, the Back key, Home again
    function Pl-Play([int]$Round) {
        # two saved spots, as another device left them a moment ago (a Jellyfin's row needs them; a hero leaves the newest out
        # of the row, and the play before made its film the newest); R asks Home again
        [void](Invoke-Server '/__harness/position' 'POST' @{ id = $plFilm.id; seconds = $plSpot })
        Start-Sleep -Milliseconds 50
        [void](Invoke-Server '/__harness/position' 'POST' @{ id = $plLead.id; seconds = [math]::Round($plSpot / 2, 1) })
        Key 0x52
        Start-Sleep -Milliseconds 1500
        $entry = Pl-FindEntry
        if (-not $entry) { throw "round ${Round}: no part-watched film in Home's Continue watching" }
        $at = Get-Epoch
        [void](Invoke-Element $entry)
        $entry = $null
        if (-not (Wait-Until { if ((Pl-Starts $at) -gt 0) { $true } } -Seconds 45 -PollMs 400)) { throw "round ${Round}: nothing played within 45 s of the press" }
        $script:page = 'player'
        Start-Sleep -Seconds 2
        Key 0xA6   # the Back key
        if (-not (Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -and ((Find-Ui -Name 'Continue watching' -Type 'List' -OffscreenToo) -or (Find-Ui -Name 'Up next' -Type 'List' -OffscreenToo))) { $true } } -Seconds 25 -PollMs 300)) { throw "round ${Round}: Back did not show Home" }
        $script:page = 'home'
        Start-Sleep -Milliseconds 1500
    }
    $plFilm = $fixture.movie
    $plLead = $fixture.documentary
    $plSpot = 0.0
    $plDone = 0; $plWhy = ''; $plP0 = $null
    try {
        $plRuntime = [double](Invoke-Server '/__harness/position' 'POST' @{ id = $plFilm.id; seconds = 0 }).runtime_seconds
        if ($plRuntime -le 60) { throw "the fake names no film to play (runtime $plRuntime s)" }
        $plSpot = [math]::Round(0.3 * $plRuntime, 1)
        Pl-Play 0
        [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()   # the driver's own references to the app's elements
        $plP0 = Pl-Proc
        for ($i = 1; $i -le $plRounds; $i++) { Pl-Play $i; $plDone = $i }
        [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()
        Open-Nav 'Settings'; $script:page = 'nav:Settings'
        if (-not (Wait-Ui -Id 'FindBox' -Seconds 15)) { throw 'Settings did not show after the plays' }
        Start-Sleep -Seconds 1
        Open-Nav 'Home'; $script:page = 'home'
        if (-not (Wait-Until { if (-not (Find-Ui -Id 'FindBox')) { $true } } -Seconds 15 -PollMs 250)) { throw 'Home did not show after the plays' }
    } catch { $plWhy = " (stopped: $($_.Exception.Message))"; Shot "page-leak-player-stopped" }
    Start-Sleep -Seconds 2
    $plLine = Pl-Live
    $plModels = Pl-Models
    $plPages = Pl-Count $plLine 'VideoPlayerPage'
    $plVms = if ($null -eq $plModels) { $null } else { Pl-Count $plModels 'VideoPlayerViewModel' }
    $plP1 = Pl-Proc
    $plPer = if ($plP0 -and $plP1 -and $plDone -gt 0) { [Math]::Round(($plP1.Mb - $plP0.Mb) / $plDone, 1) } else { $null }
    $plOk = [bool]($plDone -eq $plRounds -and $plLine -and $plPages -le 1 -and $null -ne $plVms -and $plVms -le 1)
    Check "${plId} [$plTheme, player]: after $plRounds plays from Home, each left by Back, the player pages and their view models are let go" $plOk (
        "{0} of {1} plays{2}; player pages alive {3} (at most 1), player view models {4} (at most 1); private bytes {5} MB after the first play, {6} MB after the last ({7} MB a play); threads {8} to {9}, handles {10} to {11}; the app's lines: {12} | {13}" -f
        $plDone, $plRounds, $plWhy, $plPages, $(if ($null -eq $plVms) { 'not counted (no "[leak] live view models" line: an older build)' } else { $plVms }),
        $(if ($plP0) { $plP0.Mb }), $(if ($plP1) { $plP1.Mb }), $plPer, $(if ($plP0) { $plP0.Threads }), $(if ($plP1) { $plP1.Threads }), $(if ($plP0) { $plP0.Handles }), $(if ($plP1) { $plP1.Handles }), $plLine, $plModels)

    # --- the countdown (1.23.1, PL_COUNTDOWN rounds): an episode played to its credits, so the Up next prompt counts down (in
    # Drive-in under its marquee board, which is made when it first stands), then the Back key; PL_COUNTDOWN times; then Settings
    # and Home. No player page and no player view model may be left: the board, its tubes and the prompt hold nothing of the page.
    $plCount = if ($env:PL_COUNTDOWN) { [int]$env:PL_COUNTDOWN } else { 0 }
    if ($plCount -le 0) { return }
    function Pl-Prompt { $x = Find-Ui -Id 'NextPill'; if ($x -and -not $x.Current.IsOffscreen -and $x.Current.Name -match '^Next episode in \d+') { $x.Current.Name } }
    function Pl-BoardUp { $h = Find-Ui -Id 'UpNextHeading'; [bool]($h -and -not $h.Current.IsOffscreen) }
    $plCdDone = 0; $plCdWhy = ''; $plBoards = 0; $plC0 = $null; $plSaid = ''
    try {
        $plShow = Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false }
        $plEpisode = @($plShow.episodes | Where-Object { $_.name -eq $fixture.episode.name }) | Select-Object -First 1
        if (-not $plEpisode) { $plEpisode = @($plShow.episodes | Sort-Object season, index) | Select-Object -First 1 }
        if (-not $plEpisode -or [double]$plEpisode.runtime -le 120) { throw 'the fake names no episode to play to its credits' }
        # a native Silo's credits are its last 45 s, a Jellyfin's fake's the last 40: 10 s before the earlier of the two
        $plNear = [math]::Round([double]$plEpisode.runtime - 55, 1)
        if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native') {
            # a native Silo sorts its Shows without the leading article, so the series is not among the first cards: its letter first
            Open-Library $fixture.series.library
            $plLetter = Wait-Until { Find-Ui -Name 'Jump to S' -Type 'Button' } -Seconds 20 -PollMs 250
            if ($plLetter) { [void](Invoke-Element $plLetter); Start-Sleep -Seconds 3 }
            $script:page = "library:$($fixture.series.library)"
        }
        Step-Season $false
        # One play that is not counted, from before every credits mark, so the app has read Silo's markers of the file and keeps
        # them. Until they are in, the player goes by the fake's "Credits" chapter (100 s before the end), and a play resumed
        # after that chapter's own countdown moves on to the next episode at once: the first counted round did, in 1 run of 3.
        [void](Invoke-Server '/__harness/position' 'POST' @{ id = $plEpisode.id; seconds = [math]::Round([double]$plEpisode.runtime - 110, 1) })
        Key 0x52
        Start-Sleep -Milliseconds 2000
        $plRow = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 250
        if (-not $plRow) { throw "the countdown's first play: no row for the episode on the season's page" }
        [void](Invoke-Element $plRow)
        $plRow = $null
        $script:page = 'player'
        if (-not (Wait-Ui -Id 'PlayPauseButton' -OffscreenToo -Seconds 30)) { throw "the countdown's first play: the player did not show" }
        Start-Sleep -Seconds 4
        Key 0xA6   # the Back key
        if (-not (Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -and (Find-EpisodeRow)) { $true } } -Seconds 25 -PollMs 300)) { throw "the countdown's first play: Back did not show the season's page" }
        $script:page = 'season'
        Start-Sleep -Milliseconds 1500
        $plC0 = Pl-Proc
        for ($i = 1; $i -le $plCount; $i++) {
            # the episode not watched, left 10 s before its credits a moment ago; the season's page asked again (R) so its row has it
            [void](Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $false })
            [void](Invoke-Server '/__harness/position' 'POST' @{ id = $plEpisode.id; seconds = $plNear })
            Key 0x52
            Start-Sleep -Milliseconds 2000
            $plRow = Wait-Until { Find-EpisodeRow } -Seconds 20 -PollMs 250
            if (-not $plRow) { throw "countdown round ${i}: no row for the episode on the season's page" }
            [void](Invoke-Element $plRow)
            $plRow = $null
            $script:page = 'player'
            $plSaid = Wait-Until { Pl-Prompt } -Seconds 75 -PollMs 200
            if (-not $plSaid) { throw "countdown round ${i}: the Up next prompt did not count down within 75 s of the press" }
            Start-Sleep -Milliseconds 700
            if (Pl-BoardUp) { $plBoards++ }
            if ($i -eq 1) { Shot "page-leak-player-countdown" }
            Key 0xA6   # the Back key
            if (-not (Wait-Until { if (-not (Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -and (Find-EpisodeRow)) { $true } } -Seconds 25 -PollMs 300)) { throw "countdown round ${i}: Back did not show the season's page" }
            $script:page = 'season'
            Start-Sleep -Milliseconds 1500
            $plCdDone = $i
        }
        [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()
        Open-Nav 'Settings'; $script:page = 'nav:Settings'
        if (-not (Wait-Ui -Id 'FindBox' -Seconds 15)) { throw 'Settings did not show after the countdowns' }
        Start-Sleep -Seconds 1
        Open-Nav 'Home'; $script:page = 'home'
        if (-not (Wait-Until { if (-not (Find-Ui -Id 'FindBox')) { $true } } -Seconds 15 -PollMs 250)) { throw 'Home did not show after the countdowns' }
    } catch { $plCdWhy = " (stopped: $($_.Exception.Message))"; Shot "page-leak-player-countdown-stopped" }
    Start-Sleep -Seconds 2
    $plLine = Pl-Live
    $plModels = Pl-Models
    $plPages = Pl-Count $plLine 'VideoPlayerPage'
    $plVms = if ($null -eq $plModels) { $null } else { Pl-Count $plModels 'VideoPlayerViewModel' }
    $plC1 = Pl-Proc
    # Drive-in alone has the board: it must have stood every round there, and never in another theme
    $plBoardOk = if ($plTheme -eq 'DriveIn') { $plBoards -eq $plCount } else { $plBoards -eq 0 }
    Check "${plId} [$plTheme, player, countdown]: after $plCount plays to the Up next countdown, each left by Back, no player page and no player view model is left" (
        [bool]($plCdDone -eq $plCount -and $plBoardOk -and $plLine -and $plPages -eq 0 -and $null -ne $plVms -and $plVms -eq 0)) (
        "{0} of {1} countdowns{2}; the last prompt '{3}'; Drive-in's board stood in {4}; player pages alive {5} (0), player view models {6} (0); private bytes {7} MB before the first, {8} MB after the last; the app's lines: {9} | {10}" -f
        $plCdDone, $plCount, $plCdWhy, $plSaid, $plBoards, $plPages, $(if ($null -eq $plVms) { 'not counted' } else { $plVms }), $(if ($plC0) { $plC0.Mb }), $(if ($plC1) { $plC1.Mb }), $plLine, $plModels)
    return
}

# --- library (PL_PARTS=library: this part alone, the job page-leak-library): a title opened, and the library's end ----------
# Two sets of PL_ROUNDS rounds, counted the way a person browses:
#   title   Movies, a film's page (Editorial: its details in place, then Full details), then Home
#   end     Movies, the library scrolled to its end, then Home (the scroll is read back: it has to have moved)
# At most 2 library pages may be left after each set (the one the frame keeps whole, and one not yet collected).
# 1.23.1: until then Editorial kept every library page left with a row parked (8 alive after 8 rounds, private bytes 319 to
# 683 MB; a full collection went from 171 to 1,121 ms). Its lines' template selector kept the rows' template, and an
# ItemsRepeater holds its selector by a plain COM reference: a row pushed out of the grid (by a title's details, or at the
# library's end) is parked in a pool on that template, so grid, selector, template, pool, grid was a cycle nothing broke
# (EditorialLineTemplateSelector). 1.23.0's letter row fix (the clicks part) did not reach it: no click there parks a row.
if ($plParts -contains 'library') {
    $plLibMost = 2
    $plDone = 0; $plWhy = ''; $plMb0 = Pl-PrivateMb
    try {
        for ($i = 1; $i -le $plRounds; $i++) {
            Open-Nav 'Movies'; $script:page = 'nav:Movies'
            $plCard = Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 20 -PollMs 300
            if (-not $plCard) { throw "round ${i}: the film's card did not show in the library" }
            $plBefore = Pl-Live
            [void](Invoke-Element $plCard)
            $plCard = $null
            $plOpened = Wait-Until { $l = Pl-Live; if ($l -and $l -ne $plBefore) { $true } } -Seconds 4 -PollMs 250
            if (-not $plOpened) {
                # Editorial: a card opens the film's drawer in the library; Full details opens its page
                $plFull = Wait-Ui -Name 'Full details of ' -Type 'Button' -Contains -OffscreenToo -Seconds 5
                if ($plFull) { [void](Invoke-Element $plFull); $plFull = $null; $plOpened = Wait-Until { $l = Pl-Live; if ($l -and $l -ne $plBefore) { $true } } -Seconds 15 -PollMs 250 }
            }
            if (-not $plOpened) { throw "round ${i}: the film's page did not open" }
            $script:page = 'item'
            Start-Sleep -Seconds 2
            Open-Nav 'Home'; $script:page = 'home'
            Start-Sleep -Seconds 3
            $plDone = $i
        }
    } catch { $plWhy = " (stopped: $($_.Exception.Message))"; Shot 'page-leak-library-stopped' }
    Start-Sleep -Seconds 2
    $plLine = Pl-Live
    $plLibraries = Pl-Count $plLine 'LibraryPage' -Suffix
    $plMb1 = Pl-PrivateMb
    $plOk = [bool]($plDone -eq $plRounds -and $plLine -and $plLibraries -le $plLibMost)
    Check "${plId} [$plTheme, library]: after $plRounds rounds of Movies, a film's page and Home, the library pages left are let go" $plOk (
        "{0} of {1} rounds{2}; library pages alive {3} (at most {8}); private bytes {4} MB before, {5} MB after; the app's lines: {6} | {7}" -f $plDone, $plRounds, $plWhy, $plLibraries, $plMb0, $plMb1, $plLine, (Pl-Models), $plLibMost)

    $plDone = 0; $plWhy = ''; $plAt = @()
    try {
        for ($i = 1; $i -le $plRounds; $i++) {
            Open-Nav 'Movies'; $script:page = 'nav:Movies'
            $plCard = Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 20 -PollMs 300
            if (-not $plCard) { throw "round ${i}: the film's card did not show in the library" }
            $plCard = $null
            Start-Sleep -Seconds 1
            [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 50); Start-Sleep -Milliseconds 700
            [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 100); Start-Sleep -Milliseconds 1200
            # asked again once the scroll has settled: what comes back is where the library is now
            $plAt += [Math]::Round([OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 100), 0); Start-Sleep -Milliseconds 500
            Open-Nav 'Home'; $script:page = 'home'
            Start-Sleep -Seconds 3
            $plDone = $i
        }
    } catch { $plWhy = " (stopped: $($_.Exception.Message))"; Shot 'page-leak-library-end-stopped' }
    Start-Sleep -Seconds 2
    $plLine = Pl-Live
    $plLibraries = Pl-Count $plLine 'LibraryPage' -Suffix
    $plMoved = [bool]($plAt.Count -eq $plRounds -and @($plAt | Where-Object { $_ -lt 90 }).Count -eq 0)
    $plOk = [bool]($plDone -eq $plRounds -and $plLine -and $plMoved -and $plLibraries -le $plLibMost)
    Check "${plId} [$plTheme, library end]: after $plRounds rounds of Movies, the library scrolled to its end and Home, the library pages left are let go" $plOk (
        "{0} of {1} rounds{2}; the library's scroll after each: {3} percent (each at least 90); library pages alive {4} (at most {5}); private bytes {6} MB before, {7} MB after; the app's lines: {8} | {9}" -f $plDone, $plRounds, $plWhy, ($plAt -join ' '), $plLibraries, $plLibMost, $plMb1, (Pl-PrivateMb), $plLine, (Pl-Models))
    return
}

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
