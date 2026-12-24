# The basics gate's Silo-native profile (Nixie 1.11, S8): what a user sees on a native Silo server, and that Nixie asked Silo's
# Jellyfin layer nothing, against the fake server's silo-native profile only (never a real server nor the local Silo QA server).
# After 2-silo111-add.ps1's native sign-in (-Before), GATE_SILO111 names the job's case:
#   add      Home's rows; the native session kept (no token in the clear); a restart opens Home signed in with no sign-in again
#   pin      the PIN profile ("locked", PIN 1234): switched to by its PIN once (never retried), its own reads, Home again
#   browse   Home's rows; a library paged past one page (End: its last title by name, in view); the letter jump; the filters' facets
#            read; a search finds a title
#   pages    film, show, season, episode and person pages, each read natively
#   marks    Watched and Favourite on a film page, one native write each; a mark made in Silo's own web app comes back over the
#            events socket and Home follows it (Continue watching; S10: Home, as on Jellyfin, not the open film page)
#   play     Play (the delivery FAKESERVER_SILO's native_delivery names): the video shows, sequenced progress, a seek, the Back
#            key leaves with one stop at the spot
#   stall    (devlogs, the stall watch; the owner: "playback stops") the film plays and Silo's stream breaks mid-file
#            (FAKESERVER_SILO native_stream_fault: silent with its connection open, or closed and slow to answer again): the
#            backend's log says the stall, a Warning of its kind (waiting on the stream) after the break, said again at 15 s when
#            it lasts that long, and its end, with how long it lasted, once bytes flow again; a closed one's retry by its byte offset.
#            1.12.3 play: a silent one is reopened where it is after 10 s of no bytes, "Reconnecting" shows above the video, and
#            playback moves again by itself before the old connection's bytes come back (a closed one: the reopen or mpv's retry)
#   stall-seek  (the review, 1.12.2) as stall, silent, with a seek past what mpv holds asked in the silence: the seek not finished
#            after 15 s (a Warning, waiting on the stream); 1.12.3 play: then reopened 30 s after the seek (its own grace: a seek on a
#            transcode restarts the server's encoder), moving again by itself; no ordinary
#            stall beside it
#   next     a season's first episode, the Next media key starts the second: one stop for the first, a start for the second
#   tracks   on a transcode, an audio track change and a quality change, each a replan
#   refresh  a short-lived access token (FAKESERVER_SILO native_token_ttl) expires mid-play: refreshed, progress goes on, one stop
#   lost     (1.11.2) on a transcode, Audio > Japanese: Silo takes the replan, the player can't load its stream
#            (native_replan_media_fails): Nixie stops the session itself, one DELETE at the last spot Silo took
#   refused  (1.11.2) on a transcode, Audio > Japanese asks a replan Silo refuses (FAKESERVER_SILO native_replan_terminal): the
#            video goes on in the same session, and leaving sends exactly one stop
#   link     (1.11.1) a short-lived stream link (FAKESERVER_SILO native_st_ttl): before it runs out the player restarts at its spot on a
#            new plan (refresh_stream, a seek_reanchor replan of the same session), and the play goes on past the first link's end
#   paused   (1.12.2 hotfix) paused past Silo's paused timeout (FAKESERVER_SILO native_paused_timeout): still paused on its frame
#            30 s after, no new session, nothing more sent for the ended one; Play opens one new session from the spot and plays
#   refusal  a film Silo can't play (native_delivery terminal): words, never "Jellyfin", Go back to the film
#   upgrade  Silo answers 426 client_upgrade_required: Nixie says to update Nixie
#   burst    Silo's 429s with Retry-After on the catalog: Nixie waits them out (never early) and the library shows
#   images   signed artwork that expired (native_art_ttl): pictures read again with new signatures, none left broken
#   images-saved  (S9) Home's pictures shown, then a restart after every signature expired, with Silo's Home and catalog answers
#            held 20 s (so what shows is the saved Home alone): its cards show the same pictures at once (Nixie's own cache, by the
#            pictures' stable addresses), no picture link asked, none left broken
#   hide     (1.12, B8) "Hide show from Continue watching and Next up" (the menu key) on a Next up entry, then on a Continue watching
#            one, in every theme: its help text; the show leaves Home, the notice says the whole effect, one dismissal PUT on the
#            row's surface, nothing else written, the keyboard kept on Home's entries; Undo (Enter on it, then a click): back, one DELETE,
#            the keyboard back on the show's entry after the Enter (manifest\silo112-hide.psd1). 1.12 (the 1.12 bug hunt): then the
#            gamepad only: Y undoes it (the keyboard on the show's entry again); D-pad Down reaches the notice's Undo, Up goes back, A
#            undoes; and two notices (the hide, then a film off the watchlist from Home's row): apart, Ctrl+Z the newer's, Y the older's
#   collections-order (1.12, the bug hunt's m8) Collections' "The server's collections" row in Silo's own order: each library's
#            collections as collections/server lists them (the order the server's owner set, not the names'), then the profile's own
#            as collections lists them; collections/server read by the app and answered (manifest\silo112-collections.psd1)
#   images-outside (1.12.1) Silo's pictures given UNSIGNED, an item's on another host (as TMDb's), a collection's on Silo's own
#            (native_art_host outside): Home's and Movies' cards show them; the other host asked with no credential header, every one
#            answered
#   images-heroes (S9, the review) Home's hero and a film page's hero show their backdrops, opaque: the heroes fade in on ImageOpened,
#            and a Silo picture is filled after it is attached (SetSourceAsync); read through the dev build's hook (HarnessPointer kind 10)
#   cw-own   (1.12.3, has_more) Continue watching's section cut at its own limit (FAKESERVER_SILO native_continue_limit 20, no has_more):
#            Home reads on past it (catalog?source=section from 20) and shows a show's next episode from past the section's first 20
# Every case ends with Test-SiloZeroCompat (silo111-common.ps1). A case whose control the app doesn't have yet fails, naming it:
# a check never passes by being skipped.
#   NIXIE_FAKE_PROFILE=silo-native GATE_SILO111=<case>; run-offscreen.ps1 ... -Script wait:1 -NoA11y
#       -Before tools\gate\checks\2-silo111-add.ps1 -Then tools\gate\checks\8-silo111-native.ps1
# Dot-sourced by drive.ps1: every name here starts with sx / Sx (silo111-common.ps1's with s111 / S111-). ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')

$sxCase = if ($env:GATE_SILO111) { $env:GATE_SILO111 } else { 'add' }
$sxStart = if ($script:s1aSignedInAt) { $script:s1aSignedInAt } else { Get-Epoch }
$sxRowNames = @('Continue Watching', 'Continue watching', 'Recently Added', 'New in', 'New films', 'New shows', 'Next up') # 1.13 (D1): New films, New shows

function Sx-HomeRows {
    # (S10) a row's header; a profile with nothing under way has no Continue watching, and in Cinematic its rows start below the hero,
    # unrealised until scrolled to: so the page is scrolled down a step at a time (as drive.ps1's Step-Home does), then back to the top
    $found = Wait-Until { foreach ($n in $sxRowNames) { $t = Find-Ui -Name $n -Contains; if ($t) { return $t } } } -Seconds 15 -PollMs 300
    foreach ($sxStep in 35, 70, 100) {
        if ($found) { break }
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $sxStep)
        $found = Wait-Until { foreach ($n in $sxRowNames) { $t = Find-Ui -Name $n -Contains; if ($t) { return $t } } } -Seconds 5 -PollMs 300
    }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
    $found
}

function Sx-Cid([string]$Name, [string]$Kind = 'movie') {
    # a content id the fake gave a library title, from its own native read (the harness's, never the app's session)
    $q = [uri]::EscapeDataString($Name)
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    $found = Invoke-RestMethod -Uri "$own/api/v2/catalog?type=$Kind&limit=50&q=$q" -Headers $h -TimeoutSec 20
    [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
    $login = $null; $h = $null
    @($found.items | Where-Object { $_.title -eq $Name } | ForEach-Object { $_.content_id }) | Select-Object -First 1
}

function Sx-WebRead([string]$Path) {
    # (1.12, B8) a read of Silo's own API as the fake account (the harness's own native session, never the app's), signed out at once
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    try { Invoke-RestMethod -Uri "$own$Path" -Headers $h -TimeoutSec 20 }
    finally {
        [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
        $login = $null; $h = $null
    }
}

function Sx-RowTileNames([string]$Row) {
    # (1.12, m8) the names of a Collections row's tiles, left to right: its list (ShelfRow names it after the row) holds buttons named
    # "<name>, collection, <what it holds>"; in view or not
    $sxList = Find-Ui -Name $Row -Type 'List' -OffscreenToo
    if (-not $sxList) { return @() }
    $sxBtn = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    @($sxList.FindAll([System.Windows.Automation.TreeScope]::Descendants, $sxBtn) | ForEach-Object {
            try { [pscustomobject]@{ X = $_.Current.BoundingRectangle.X; Name = [string]$_.Current.Name } } catch { }
        } | Where-Object { $_.Name -match '^.+?, collection(, |$)' } | Sort-Object X | ForEach-Object { $_.Name -replace '^(.+?), collection(, .*)?$', '$1' })
}

function Sx-IsEpisodeOf([string]$Name, [string]$Show) {
    # (1.12, B8) an episode's card, sign entry or Up next line of the show: its name is the show, then the episode ("A Signal in Winter,
    # season 1 episode 5, ..." on a card; "A Signal in Winter S1 E5 ..." on DriveIn's sign and Editorial's lines). Not the show's own card
    # (a New in row's), nor a hero's Play or More info
    $Name -match ('^' + [regex]::Escape($Show) + '(, season \d+ episode \d+| S\d+ E\d+)')
}

function Sx-HomeEntry([string]$Show) {
    # (1.12, B8) the show's episode on Home, in every theme: a row's card (a list item: Classic's and DriveIn's BaseItemDtoCard, Cinematic's
    # CinematicStill), DriveIn's sign entry or Editorial's Up next line (buttons); in view or not
    $sxOne = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    $sxTwo = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.OrCondition($sxOne, $sxTwo))) |
        Where-Object { try { Sx-IsEpisodeOf ([string]$_.Cached.Name) $Show } catch { $false } }) | Select-Object -First 1
}

function Sx-FindEntry([string]$Show) {
    # (1.12, B8) the show's entry, the page scrolled down a step at a time until it is there (Cinematic's and DriveIn's rows are below a
    # hero or a lot, unrealised until scrolled to); left where it was found
    foreach ($sxStep in 0, 25, 50, 75, 100) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $sxStep)
        $sxAt = Wait-Until { Sx-HomeEntry $Show } -Seconds $(if ($sxStep -eq 0) { 20 } else { 3 }) -PollMs 300
        if ($sxAt) { return $sxAt }
    }
    # a long row (Cinematic's Up next: Continue watching, then Next up) realises its cards as they come into view: along it by the keyboard
    # (Right), as a user goes, from its first card
    foreach ($sxRow in @('Up next', 'Continue watching', 'Next up')) {
        $sxList = Find-Ui -Name $sxRow -Type 'List' -OffscreenToo
        if (-not $sxList) { continue }
        $sxCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
        $sxFirst = $sxList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $sxCond)
        if (-not $sxFirst) { continue }
        [void][OffscreenUi]::SetFocus($sxFirst)
        Start-Sleep -Milliseconds 300
        # 1.23.3: the row may stand far along (the keyboard was left on a next episode, behind every title under way on a Silo profile
        # whose next episodes come in Continue Watching's row), where its first cards are not realised: back to its start first (Left,
        # until the first card there stops changing), then along it
        $sxSame = 0; $sxWas = ''
        for ($sxI = 0; $sxI -lt 80 -and $sxSame -lt 6; $sxI++) {
            if ($sxAt = Sx-HomeEntry $Show) { return $sxAt }
            Key 0x25
            Start-Sleep -Milliseconds 150
            $sxHead = $sxList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $sxCond)
            $sxName = if ($sxHead) { try { [string]$sxHead.Current.Name } catch { '' } } else { '' }
            if ($sxName -eq $sxWas) { $sxSame++ } else { $sxSame = 0; $sxWas = $sxName }
        }
        $sxFirst = $sxList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $sxCond)
        if (-not $sxFirst) { continue }
        [void][OffscreenUi]::SetFocus($sxFirst)
        Start-Sleep -Milliseconds 300
        for ($sxI = 0; $sxI -lt 60; $sxI++) {
            if ($sxAt = Sx-HomeEntry $Show) { return $sxAt }
            Key 0x27
            Start-Sleep -Milliseconds 150
        }
    }
    $null
}

function Sx-Focused {
    # (1.12, B8) what has the keyboard: its name and class ('' when nothing in the window has it)
    $sxCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    $sxEl = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $sxCond) | Where-Object { try { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } catch { $false } })[0]
    if ($sxEl) { [pscustomobject]@{ Name = [string]$sxEl.Cached.Name; Class = [string]$sxEl.Cached.ClassName } } else { [pscustomobject]@{ Name = ''; Class = '' } }
}

function Sx-UnderWay {
    # (1.12, B8) a show under way in Continue watching that no theme shows on its hero or screen (they show the section's first in-progress
    # card): the next in-progress episode's show, from the harness's own native read of Home's section
    $sxSections = Sx-WebRead '/api/v2/home/sections?image_size=small'
    $sxCw = @($sxSections.sections | Where-Object { $_.section_type -eq 'continue_watching' })[0]
    if (-not $sxCw) { return $null }
    $sxItems = @((Sx-WebRead "/api/v2/home/sections/$($sxCw.id)/items?image_size=small").items | Where-Object { $_.item_source -eq 'in_progress' })
    @($sxItems | Select-Object -Skip 1 | Where-Object { $_.type -eq 'episode' -and $_.series_title } | ForEach-Object { [string]$_.series_title }) | Select-Object -First 1
}

function Sx-HideCase([string]$Show, [string]$Surface, [bool]$KeyUndo, [string]$Tag) {
    # (1.12, B8) one hide and its Undo, in the theme the job runs: the show's entry, the menu key, the entry's words and help text; chosen:
    # every entry of the show leaves Home at once, the notice says the whole effect (the review's Major), one dismissal PUT on the row's
    # surface and nothing else written, the keyboard left on Home's entries (not the page's top), no page opened. Undo: by the keyboard on
    # the notice (Enter on its Undo; the keyboard goes back to the show's entry) or invoked; the entry back, one DELETE
    $sxAt0 = Sx-FindEntry $Show
    S111-Check $sxCase "$Tag`: the show's entry is on Home" ([bool]$sxAt0) "$Show"
    if (-not $sxAt0) { return }
    [void][OffscreenUi]::SetFocus($sxAt0)
    Start-Sleep -Milliseconds 400
    Key 0x5D                                                             # the menu key on the entry: its menu
    $sxItem = Wait-Ui -Name 'Hide show from Continue watching and Next up' -Type 'MenuItem' -Seconds 5
    $sxHelp = if ($sxItem) { $sxItem.Current.HelpText } else { '' }
    S111-Check $sxCase "$Tag`: the entry's menu has ""Hide show from Continue watching and Next up"", its help text saying until when and the watch service" `
        ([bool]$sxItem -and $sxHelp -eq 'Until you watch an episode of it again. If a watch service is connected with dropped-show sync on, the server may tell it you dropped the show.') `
        $(if ($sxItem) { "on '$($sxAt0.Current.Name)'; help text: $sxHelp" } else { "no such entry on '$($sxAt0.Current.Name)'" })
    Shot "silo112-hide-$Tag-menu"
    if (-not $sxItem) { Key 0x1B; return }

    $sxAt = Get-Mark
    [void](Invoke-Element $sxItem)
    $sxGone = Wait-Until { if (-not (Sx-HomeEntry $Show)) { $true } } -Seconds 10 -PollMs 200
    $sxWords = "$Show is hidden from Continue watching and Next up until you watch it again. If a watch service is connected, Silo may tell it you dropped the show."
    $sxSaid = Wait-Ui -Name $sxWords -Type 'Text' -Seconds 5
    $sxPut = @(S111-Requests 'native-dismissal' $sxAt)
    $sxOther = @(Get-Requests $sxAt | Where-Object { $_.method -ne 'GET' -and $_.route -ne 'native-dismissal' -and $_.route -like 'native*' })
    S111-Check $sxCase "$Tag`: chosen, the show leaves Home at once, the notice says the whole effect, one dismissal (PUT $Surface, 204), nothing else written" `
        ([bool]$sxGone -and [bool]$sxSaid -and $sxPut.Count -eq 1 -and $sxPut[0].method -eq 'PUT' -and $sxPut[0].status -eq 204 -and "$($sxPut[0].path)" -like "*/home/dismissals/$Surface/*" -and $sxOther.Count -eq 0) `
        ("gone {0}; notice {1}; {2} dismissal(s){3}; other writes: {4}" -f [bool]$sxGone, [bool]$sxSaid, $sxPut.Count, $(if ($sxPut.Count) { " $($sxPut[0].method) $($sxPut[0].path) $($sxPut[0].status)" } else { '' }), (@($sxOther | ForEach-Object { "$($_.method) $($_.path)" }) -join ', '))
    # the keyboard stays on Home's entries (the one that took the hidden one's place), not thrown to the page's top or nowhere
    Start-Sleep -Milliseconds 900
    $sxF = Sx-Focused
    S111-Check $sxCase "$Tag`: the keyboard stays on Home's entries (a card, a sign entry or a line), not the show's" `
        ($sxF.Class -in @('BaseItemDtoCard', 'CinematicStill', 'Button') -and $sxF.Name -and -not $sxF.Name.StartsWith($Show) -and $sxF.Name -notmatch '^(Play|Resume|More info|Undo|Close)') `
        ("on '{0}' [{1}]" -f $sxF.Name, $sxF.Class)
    # still Home, read where the page is (Sx-HomeRows would scroll it to the top)
    $sxRows = @($sxRowNames | ForEach-Object { Find-Ui -Name $_ -Contains } | Where-Object { $_ })
    S111-Check $sxCase "$Tag`: no page opened (still Home)" (-not (Find-Ui -Name 'Full details' -Type 'Button' -Contains) -and ($sxRows.Count -ge 1 -or [bool]$sxSaid))
    Shot "silo112-hide-$Tag-hidden"

    $sxUndo = Wait-Ui -Name 'Undo' -Type 'Button' -Seconds 5
    $sxUAt = Get-Mark
    if ($sxUndo -and $KeyUndo) {
        [void][OffscreenUi]::SetFocus($sxUndo)
        Start-Sleep -Milliseconds 300
        $sxOn = (Sx-Focused).Name
        Key 0x0D                                                         # Enter on the notice's Undo
    }
    elseif ($sxUndo) { [void](Invoke-Element $sxUndo); $sxOn = '' }
    $sxBack = Wait-Until { Sx-HomeEntry $Show } -Seconds 10 -PollMs 200
    $sxDel = @(S111-Requests 'native-dismissal' $sxUAt)
    S111-Check $sxCase "$Tag`: Undo$(if ($KeyUndo) { ' (Enter, the keyboard on it)' }): the show's entry is back, one dismissal DELETE (204)" `
        ([bool]$sxUndo -and (-not $KeyUndo -or $sxOn -eq 'Undo') -and [bool]$sxBack -and $sxDel.Count -eq 1 -and $sxDel[0].method -eq 'DELETE' -and $sxDel[0].status -eq 204) `
        ("Undo {0}; the keyboard on '{1}' before; back {2}; {3} request(s)" -f [bool]$sxUndo, $sxOn, [bool]$sxBack, $sxDel.Count)
    if ($KeyUndo) {
        Start-Sleep -Milliseconds 900
        $sxF = Sx-Focused
        S111-Check $sxCase "$Tag`: the keyboard went back with the show's entry (the notice it was on is gone)" (Sx-IsEpisodeOf $sxF.Name $Show) ("on '{0}' [{1}]" -f $sxF.Name, $sxF.Class)
    }
    Shot "silo112-hide-$Tag-undone"
}

function Sx-Hide([string]$Show, [string]$Tag) {
    # (1.12) the show hidden by its entry's menu (the menu key, then the entry, as Sx-HideCase checks it in full): true once every entry
    # of it left Home
    $sxAt0 = Sx-FindEntry $Show
    if (-not $sxAt0) { S111-Check $sxCase "$Tag`: the show's entry is on Home" $false "$Show"; return $false }
    [void][OffscreenUi]::SetFocus($sxAt0)
    Start-Sleep -Milliseconds 400
    Key 0x5D
    $sxItem = Wait-Ui -Name 'Hide show from Continue watching and Next up' -Type 'MenuItem' -Seconds 5
    if (-not $sxItem) { Key 0x1B; S111-Check $sxCase "$Tag`: the entry's menu offers the hide" $false "on '$($sxAt0.Current.Name)'"; return $false }
    [void](Invoke-Element $sxItem)
    [bool](Wait-Until { if (-not (Sx-HomeEntry $Show)) { $true } } -Seconds 10 -PollMs 200)
}

function Sx-Undone([string]$Show, $Since) {   # $Since: a mark (Get-Mark), 1.12.2
    # (1.12) after an Undo of the hide: the show's entry back on Home, and the dismissal requests since (one DELETE, 204, is right)
    $sxBack = [bool](Wait-Until { Sx-HomeEntry $Show } -Seconds 10 -PollMs 200)
    [void](S111-Wait 'native-dismissal' $Since 5)
    Start-Sleep -Milliseconds 900                                       # a second request would be logged by now
    $sxDel = @(S111-Requests 'native-dismissal' $Since)
    [pscustomobject]@{ Back = $sxBack; Ok = ($sxBack -and $sxDel.Count -eq 1 -and $sxDel[0].method -eq 'DELETE' -and $sxDel[0].status -eq 204)
        Said = ("back {0}; {1} dismissal request(s){2}" -f $sxBack, $sxDel.Count, $(if ($sxDel.Count) { ': ' + (@($sxDel | ForEach-Object { "$($_.method) $($_.status)" }) -join ', ') } else { '' })) }
}

function Sx-DownToNotice([int]$Most = 30) {
    # (1.12, BH-112-M2) the gamepad's D-pad Down, a press at a time, until the keyboard is on a notice's Undo (from the bottom row: there
    # is no other way down to it with a gamepad); the presses it took, or 0 when it never got there
    for ($sxI = 1; $sxI -le $Most; $sxI++) {
        Key 0xCC                                                         # D-pad Down
        Start-Sleep -Milliseconds 200
        if ((Sx-Focused).Name -eq 'Undo') { return $sxI }
    }
    0
}

function Sx-HidePad([string]$Show, [string]$Tag) {
    # (1.12, the 1.12 bug hunt's BH-112-M2 and m2) the show hidden, then the gamepad only, in the job's theme. X (Y until 1.12.2, which made
    # Y search) with the keyboard where the hide left it (a neighbour's entry): the show back, one DELETE, the keyboard on the show's entry. Hidden again: D-pad Down reaches the
    # notice's Undo from the bottom row, D-pad Up goes back to the row, Down again and A: back, one DELETE, the keyboard on its entry
    if (-not (Sx-Hide $Show $Tag)) { S111-Check $sxCase "$Tag`: hidden by its menu" $false "$Show"; return }
    Start-Sleep -Milliseconds 900
    $sxFrom = Sx-Focused
    $sxAt = Get-Mark
    Key 0xC5                                                             # the gamepad's X (1.12.2: Y is search)
    $sxGot = Sx-Undone $Show $sxAt
    Start-Sleep -Milliseconds 600
    $sxF = Sx-Focused
    S111-Check $sxCase "$Tag`: the gamepad's X, with the keyboard where the hide left it: the show is back, one dismissal DELETE (204), the keyboard on the show's entry" `
        ($sxGot.Ok -and (Sx-IsEpisodeOf $sxF.Name $Show)) ("X on '{0}' [{1}]; {2}; then the keyboard on '{3}' [{4}]" -f $sxFrom.Name, $sxFrom.Class, $sxGot.Said, $sxF.Name, $sxF.Class)
    Shot "silo112-hide-$Tag-x"

    if (-not (Sx-Hide $Show $Tag)) { S111-Check $sxCase "$Tag`: hidden again by its menu" $false "$Show"; return }
    $sxT0 = Get-Date
    $sxPresses = Sx-DownToNotice
    $sxSecs = [math]::Round(((Get-Date) - $sxT0).TotalSeconds, 1)
    S111-Check $sxCase "$Tag`: D-pad Down, a press at a time, reaches the notice's Undo (from the bottom row)" ($sxPresses -gt 0) ("{0} press(es) in {1} s; the keyboard on '{2}'" -f $sxPresses, $sxSecs, (Sx-Focused).Name)
    if ($sxPresses -le 0) { Key 0xC5; [void](Sx-Undone $Show (Get-Mark)); return }
    Shot "silo112-hide-$Tag-down"
    Key 0xCB                                                             # D-pad Up: back where it came from
    Start-Sleep -Milliseconds 500
    $sxRow = Sx-Focused
    S111-Check $sxCase "$Tag`: D-pad Up from the notice goes back to the bottom row's entry" `
        ($sxRow.Class -in @('BaseItemDtoCard', 'CinematicStill', 'Button', 'EditorialPoster') -and $sxRow.Name -and $sxRow.Name -notmatch '^(Undo|Close)') ("on '{0}' [{1}]" -f $sxRow.Name, $sxRow.Class)
    Key 0xCC                                                             # D-pad Down: from the bottom row, straight onto it
    Start-Sleep -Milliseconds 400
    $sxOn = (Sx-Focused).Name
    S111-Check $sxCase "$Tag`: D-pad Down from the bottom row goes straight to the notice's Undo" ($sxOn -eq 'Undo') "on '$sxOn'"
    $sxAt = Get-Mark
    Key 0xC3                                                             # A on it
    $sxGot = Sx-Undone $Show $sxAt
    Start-Sleep -Milliseconds 600
    $sxF = Sx-Focused
    S111-Check $sxCase "$Tag`: A on the notice's Undo: the show is back, one dismissal DELETE (204), the keyboard on the show's entry" `
        ($sxGot.Ok -and (Sx-IsEpisodeOf $sxF.Name $Show)) ("{0}; then the keyboard on '{1}' [{2}]" -f $sxGot.Said, $sxF.Name, $sxF.Class)
    Shot "silo112-hide-$Tag-a"
}

function Sx-WatchlistCards {
    # (1.12.2, rows) the cards in Home's "Your watchlist" row, in view or not; none when the row isn't there
    $sxRow = Find-Ui -Name 'Your watchlist' -Type 'List' -OffscreenToo
    if (-not $sxRow) { $sxRow = Find-Ui -Name 'Your watchlist' -OffscreenToo }
    if (-not $sxRow) { return @() }
    $sxCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @($sxRow.FindAll([System.Windows.Automation.TreeScope]::Descendants, $sxCond))
}

function Sx-WatchlistCard([string]$Film) {
    # (1.12) the film's card in Home's "Your watchlist" row (not its card in another row), in view or not
    @(Sx-WatchlistCards | Where-Object { try { $_.Current.Name -like "$Film,*" } catch { $false } }) | Select-Object -First 1
}

function Sx-RowLists {
    # (1.12.2, rows) Home's rows as UI Automation lists that hold cards (their name the row's), top to bottom
    $sxListCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::List)
    $sxItemCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $sxListCond) | ForEach-Object {
        try { $c = $_.Cached; if ($c.Name -and -not $c.BoundingRectangle.IsEmpty -and $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $sxItemCond)) { [pscustomobject]@{ Name = [string]$c.Name; Top = $c.BoundingRectangle.Top } } } catch {}
    } | Sort-Object Top)
}

function Sx-FocusedCardRow {
    # (1.12.2, rows) the keyboard's element and, when it is a card (a list item), the name of the row (list) it is in
    $sxCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    $sxEl = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $sxCond) | Where-Object { try { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } catch { $false } })[0]
    if (-not $sxEl) { return [pscustomobject]@{ Name = ''; Type = ''; Row = '' } }
    $sxType = $sxEl.Cached.ControlType.ProgrammaticName -replace '^ControlType\.', ''
    $sxRowName = ''
    if ($sxType -eq 'ListItem') {
        $p = $sxEl
        for ($i = 0; $i -lt 4 -and $p; $i++) {
            $p = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($p)
            if ($p -and $p.Current.ControlType -eq [System.Windows.Automation.ControlType]::List) { $sxRowName = [string]$p.Current.Name; break }
        }
    }
    [pscustomobject]@{ Name = [string]$sxEl.Cached.Name; Type = $sxType; Row = $sxRowName }
}

function Sx-TwoNotices([string]$Show, [string]$Film) {
    # (1.12, the 1.12 bug hunt's m9) Home's notice (a hide) and then the window's (a film taken off the watchlist from Home's row): the two
    # apart, the window's above; Ctrl+Z undoes the newer (the watchlist's: one PUT, no dismissal request), then Y the older (the hide's: one
    # DELETE). Before: Ctrl+Z undid the hide and the two notices were drawn in the same spot
    $sxCid = Sx-Cid $Film 'movie'
    S111-Check $sxCase 'm9: the fake names the film' ([bool]$sxCid) "$Film"
    if (-not $sxCid) { return }
    [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxCid; watchlist = $true } })
    $sxCard = Wait-Until { Sx-WatchlistCard $Film } -Seconds 20 -PollMs 300
    S111-Check $sxCase "m9: Home's ""Your watchlist"" row has the film (put on it in Silo's own app)" ([bool]$sxCard) "$Film"
    if (-not $sxCard) { return }

    if (-not (Sx-Hide $Show 'm9')) { S111-Check $sxCase 'm9: hidden by its menu' $false "$Show"; return }
    $sxHidAt = Get-Date
    $sxCard = Sx-WatchlistCard $Film
    [void][OffscreenUi]::SetFocus($sxCard)
    Start-Sleep -Milliseconds 400
    Key 0x5D
    $sxRemove = Wait-Ui -Name 'Remove from watchlist' -Type 'MenuItem' -Seconds 5
    S111-Check $sxCase "m9: the row's card offers ""Remove from watchlist""" ([bool]$sxRemove) "on '$(try { $sxCard.Current.Name } catch { '' })'"
    if (-not $sxRemove) { Key 0x1B; Key 0xC5; return }
    # (1.12.2, rows, 1.12's Minor) the row's last title: the rows above it now (the one below may not be drawn yet: the row that takes
    # its place is the first one after these once it's gone, else the last of them)
    $sxRows = @(Sx-RowLists)
    $sxWlAt = [array]::IndexOf(@($sxRows | ForEach-Object { $_.Name }), 'Your watchlist')
    $sxAbove = if ($sxWlAt -gt 0) { @($sxRows[0..($sxWlAt - 1)] | ForEach-Object { $_.Name }) } else { @() }
    $sxLast = @(Sx-WatchlistCards).Count -eq 1
    $sxAt = Get-Mark
    [void](Invoke-Element $sxRemove)
    $sxHomeWords = "$Show is hidden from Continue watching and Next up until you watch it again. If a watch service is connected, Silo may tell it you dropped the show."
    $sxWlText = Wait-Ui -Name "Removed $Film from your watchlist." -Type 'Text' -Seconds 6
    $sxHomeText = Find-Ui -Name $sxHomeWords -Type 'Text'
    $sxUndos = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Undo')),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))))))
    $sxR = @($sxWlText, $sxHomeText) | ForEach-Object { if ($_) { [OffscreenUi]::RectOf($_) } else { $null } }
    $sxU = @($sxUndos | ForEach-Object { [OffscreenUi]::RectOf($_) } | Sort-Object Y)
    $sxApart = $sxWlText -and $sxHomeText -and $sxU.Count -eq 2 -and -not $sxR[0].IntersectsWith($sxR[1]) -and -not $sxU[0].IntersectsWith($sxU[1]) -and
        $sxR[0].Bottom -le $sxR[1].Top -and $sxU[0].Bottom -le $sxU[1].Top
    S111-Check $sxCase "m9: both notices show, apart: the window's (the watchlist's) above Home's (the hide's), their texts and Undo buttons never overlapping" ([bool]$sxApart) `
        ("watchlist notice {0}; Home's {1}; {2} Undo button(s): {3}" -f $(if ($sxWlText) { $sxR[0] } else { 'missing' }), $(if ($sxHomeText) { $sxR[1] } else { 'missing' }), $sxU.Count, (@($sxU | ForEach-Object { "$_" }) -join ' / '))
    Shot 'silo112-hide-m9-two'

    # (1.12.2, rows, 1.12's Minor) the row's last title gone: the row goes, and the keyboard is on a card of the row that took its
    # place, not on that row's See all (where WinUI's own fallback left it before)
    $sxGone = [bool](Wait-Until { if (-not (Find-Ui -Name 'Your watchlist' -Type 'List' -OffscreenToo)) { $true } } -Seconds 6 -PollMs 200)
    Start-Sleep -Milliseconds 800
    $sxK = Sx-FocusedCardRow
    $sxAfter = @(Sx-RowLists | ForEach-Object { $_.Name } | Where-Object { $_ -ne 'Your watchlist' })
    $sxNextRow = @($sxAfter | Where-Object { $sxAbove -notcontains $_ })[0]
    if (-not $sxNextRow -and $sxAbove.Count) { $sxNextRow = $sxAbove[-1] }
    S111-Check $sxCase "m9: the film the watchlist row's only title, taken off: the row goes, the keyboard on a card of the row that took its place, not its See all" `
        ($sxLast -and $sxGone -and $sxNextRow -and $sxK.Type -eq 'ListItem' -and $sxK.Row -eq $sxNextRow) ("only title {0}; row gone {1}; the keyboard on '{2}' [{3}] in '{4}' (the row in its place: '{7}'); rows before: {5}; after: {6}" -f $sxLast, $sxGone, $sxK.Name, $sxK.Type, $sxK.Row, (@($sxRows | ForEach-Object { $_.Name }) -join ' / '), ($sxAfter -join ' / '), $sxNextRow)

    # Ctrl+Z, as the keyboard sends it, with the keyboard on Home's entries (where the removal left it; a card when it was left nowhere)
    $sxF = Sx-Focused
    if (-not $sxF.Name) {
        $sxAnyCard = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))))[0]
        if ($sxAnyCard) { [void][OffscreenUi]::SetFocus($sxAnyCard); Start-Sleep -Milliseconds 300 }
    }
    $sxZAt = Get-Mark
    CK-Key 'Ctrl+Z'
    [void](S111-Wait 'native-watchlist-put' $sxZAt 6)
    Start-Sleep -Milliseconds 600
    $sxPuts = @(S111-Requests 'native-watchlist-put' $sxZAt)
    $sxDis = @(S111-Requests 'native-dismissal' $sxZAt)
    $sxStill = -not (Sx-HomeEntry $Show)
    $sxHeld = [math]::Round(((Get-Date) - $sxHidAt).TotalSeconds, 1)
    S111-Check $sxCase "m9: Ctrl+Z undoes the newer notice's (the film back on the watchlist: one PUT), not the hide (no dismissal request, the show still hidden)" `
        ($sxPuts.Count -eq 1 -and $sxDis.Count -eq 0 -and $sxStill) ("keyboard on '{0}' [{1}]; {2} watchlist PUT(s), {3} dismissal request(s); show still hidden {4}; {5} s after the hide" -f $sxF.Name, $sxF.Class, $sxPuts.Count, $sxDis.Count, $sxStill, $sxHeld)
    $sxYAt = Get-Mark
    Key 0xC5                                                             # then the gamepad's X (1.12.2; Y until then): the older one's
    $sxGot = Sx-Undone $Show $sxYAt
    $sxWl = @(S111-Requests 'native-watchlist-*' $sxYAt)
    S111-Check $sxCase "m9: then X undoes the hide's (the show back, one dismissal DELETE), nothing more on the watchlist" ($sxGot.Ok -and $sxWl.Count -eq 0) ("{0}; {1} watchlist request(s)" -f $sxGot.Said, $sxWl.Count)
    Shot 'silo112-hide-m9-undone'
    [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxCid; watchlist = $false } })
}

function Sx-WebApp([string]$Method, [string]$Path, [hashtable]$Body) {
    # a request of Silo's own web app (the harness's own native session as the fake account, never the app's), signed out at once
    $own = $script:serverUrl -replace '127\.0\.0\.1', 'localhost'
    $creds = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\..\ui-harness\fakeserver\credentials.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 10 -Body (@{ username = $creds.username; password = $creds.password } | ConvertTo-Json)
    $h = @{ Authorization = "Bearer $($login.access_token)"; 'X-Profile-Id' = 'prof-main' }
    try { Invoke-RestMethod -Method $Method -Uri "$own$Path" -Headers $h -ContentType 'application/json' -TimeoutSec 20 -Body ($Body | ConvertTo-Json -Depth 6) }
    finally {
        [void](Invoke-RestMethod -Method Post -Uri "$own/api/v2/auth/logout" -Headers @{ Authorization = $h.Authorization } -TimeoutSec 10)
        $login = $null; $h = $null
    }
}

# 1.11 (S10): Home's Continue watching card of a title (its name: the title and a share watched, "1% watched" at least), any theme's
function Sx-ContinueCard([string]$Title, [int]$Seconds = 20) {
    Wait-Until {
        @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                try { $n = $_.Cached.Name; $n -and $n.Contains($Title) -and $n -match '\d+% watched' } catch { $false } }) | Select-Object -First 1
    } -Seconds $Seconds -PollMs 300
}

function Sx-OpenBySearch([string]$Title, [string]$Page) {
    # (S10) a showcase title's page, found as a user finds one in a big library: the search box. The silo-native libraries are sorted
    # by name without articles (Movies has 320 titles), so "A Quiet Harbor" and "A Signal in Winter" are never on their library's first
    # screen, and drive.ps1's Step-Movie and Step-Series (a card of the library's first screen) can't open them
    $box = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
    if (-not $box) { throw 'no search box' }
    [void][OffscreenUi]::SetFocus($box)
    try { ($box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($Title) } catch { }
    Start-Sleep -Milliseconds 600
    Key 0x0D
    Open-Card $Title
    $opened = Wait-ItemPage $Title
    Check "$Page page opened" ([bool]$opened) $Title
    $script:page = $Page
    Start-Sleep -Seconds 2
}

function Sx-StepMovie { Sx-OpenBySearch $fixture.movie.name 'movie' }

# (S10) the show's page, then drive.ps1's Step-Season from it (it opens the series only when not on its page)
function Sx-StepSeries { Sx-OpenBySearch $fixture.series.name 'series' }

# (S10) any media card in view: the shared card (BaseItemDtoCard) or Editorial's poster
function Sx-AnyCard {
    $one = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'BaseItemDtoCard')
    $two = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'EditorialPoster')
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.OrCondition($one, $two)))) | Select-Object -First 1
}

function Sx-PlayFilm {
    # the showcase film's page, its Play: the video shows; the native start's report
    if ($script:page -ne 'movie') { Sx-StepMovie }
    $at = Get-Epoch
    $play = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
    if (-not $play) { S111-Check $sxCase 'the film page has a Play button' $false; return $null }
    [void](Invoke-Element $play)
    $lit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 100
    S111-Check $sxCase 'the video shows' ([bool]$lit) "$lit% not black"
    $start = Wait-Until { S111-Reports 'NativeStart' $at | Select-Object -First 1 } -Seconds 20 -PollMs 300
    S111-Check $sxCase 'playback started natively (POST /playback/start, protocol v3)' ([bool]$start) $(if ($start) { "delivery $($start.delivery)" } else { 'no start' })
    $script:page = 'player'
    @{ At = $at; Start = $start }
}

function Sx-Leave([double]$Since, [string]$Session) {
    # the Back key leaves the player: one stop, carrying its OWN final sample (the fake reports it apart from the progress), at the spot
    # the player had reached: at or past the last progress, within the 5 s between samples and the leave's own time
    $at = Get-Epoch
    Key 0xA6
    $stop = Wait-Until { S111-Reports 'NativeStop' $at | Where-Object { -not $Session -or $_.play_session -eq $Session } | Select-Object -First 1 } -Seconds 30 -PollMs 300
    Start-Sleep -Seconds 2
    $stops = @(S111-Reports 'NativeStop' $Since | Where-Object { -not $Session -or $_.play_session -eq $Session })
    $last = @(S111-Reports 'NativeProgress' $Since | Where-Object { -not $Session -or $_.play_session -eq $Session }) | Select-Object -Last 1
    $own = if ($stop -and $stop.sample) { [double]$stop.sample.position / 1e7 } else { -1 }
    $prev = if ($last) { [double]$last.position / 1e7 } else { -1 }
    $ahead = $own - $prev
    S111-Check $sxCase 'leaving sends one stop (DELETE /playback/{id}) with its own final sample, at the spot the player had reached' `
        ($stops.Count -eq 1 -and $own -ge 0 -and $prev -ge 0 -and $ahead -ge -1 -and $ahead -le 15) `
        ("{0} stop(s); the stop's own sample {1}; the last progress at {2:N1} s" -f $stops.Count, $(if ($own -ge 0) { '{0:N1} s' -f $own } else { 'none (a stop must carry one)' }), $prev)
    $script:page = 'movie'
}

# 1.12.3 play: the reopen after a silent stream (docs\BRIDGE.md section 5 reconnecting), for the stall and stall-seek cases. Their
# Sx-StallLines and Sx-StallAt are defined by the case before these run.
function Sx-ReconnectNote {
    # the player page's "Reconnecting" note (the notice bar above the video), in view: its words and when it was read
    $e = Find-Ui -Name 'Reconnecting' -Contains
    if (-not $e) { return $null }
    try { if ($e.Current.IsOffscreen) { return $null }; @{ Name = [string]$e.Current.Name; At = Get-Epoch } } catch { $null }
}

function Sx-ReopenChecks([string]$Began, [string]$Reopen, [double]$Flowed, $P, [double]$MinGap = 7) {
    # waiting on a stream with no bytes coming in for 10 s, the backend reopens the play where it is (its tracks kept), and it moves
    # again by itself: before the old connection's bytes came back ($Flowed; 0 when that is not the point). $MinGap: the least time
    # from the stall's first line to the reopen (a stuck seek is said at 15 s and reopened 30 s after the seek: 15 s later)
    $beganAt = Sx-StallAt $Began
    $reopenAt = if ($Reopen) { Sx-StallAt $Reopen } else { 0 }
    S111-Check $sxCase 'the backend reopens the play by itself after 10 s of no bytes: a Warning, 1 of 3' `
        ($Reopen -and $Reopen -match '\[ WARNING\]' -and $Reopen -match 'reopening the play where it is \(1 of 3\)' -and $beganAt -gt 0 -and $reopenAt - $beganAt -ge $MinGap -and ($Flowed -le 0 -or $reopenAt -lt $Flowed)) `
        $(if ($Reopen) { "$($Reopen.Substring(24)); $([Math]::Round($reopenAt - $beganAt, 1)) s after the stall was said" } else { 'no reopen line' })
    $moved = @(Sx-StallLines 'playback moved again, in a new play, ' | Where-Object { (Sx-StallAt $_) -ge $reopenAt }) | Select-Object -First 1
    $movedAt = if ($moved) { Sx-StallAt $moved } else { 0 }
    S111-Check $sxCase 'and playback moves again by itself in the reopened play (Information), nothing pressed' `
        ($moved -and $moved -match '\[    INFO\]' -and $reopenAt -gt 0 -and $movedAt -ge $reopenAt -and ($Flowed -le 0 -or $movedAt -lt $Flowed)) `
        $(if ($moved) { "$($moved.Substring(24))$(if ($Flowed -gt 0) { "; $([Math]::Round($Flowed - $movedAt, 1)) s before the old connection's bytes came back" })" } else { 'no new play moved' })
    # what the user sees: the note, then the film going on past where it stopped (Silo's progress), and no "stopped" words
    S111-Check $sxCase 'the player page says "Reconnecting" above the video meanwhile' ([bool]$script:sxNote -and $script:sxNote.Name -match 'The stream stopped\. Reconnecting') `
        $(if ($script:sxNote) { "'$($script:sxNote.Name)', read $([Math]::Round($script:sxNote.At - $reopenAt, 1)) s after the reopen line" } else { 'no note seen' })
    $stoppedAt = if ($Began -match '(playback stopped at|, at) (\d+):(\d\d):(\d\d)') { [int]$Matches[2] * 3600 + [int]$Matches[3] * 60 + [int]$Matches[4] } else { -1 }
    $past = Wait-Until { S111-Reports 'NativeProgress' $P.At | Where-Object { [double]$_.position / 1e7 -ge $stoppedAt + 3 -and [double]$_.t -ge $reopenAt } | Select-Object -First 1 } -Seconds 25 -PollMs 500
    S111-Check $sxCase 'Silo hears the film going on past the spot it stopped at' ([bool]$past -and $stoppedAt -ge 0 -and $reopenAt -gt 0) `
        $(if ($past) { "progress at $([Math]::Round([double]$past.position / 1e7, 1)) s; it stopped at $stoppedAt s" } else { "no progress past $stoppedAt s" })
    $lost = @(Sx-StallLines 'the stream is still silent .* no more reopens')
    $words = @(S111-Texts | Where-Object { $_ -match "didn't bring it back|could not be opened again" })
    S111-Check $sxCase 'no give-up, and no stream-lost words on the page' ($lost.Count -eq 0 -and $words.Count -eq 0) "$($lost.Count) give-up line(s); $($words -join ' | ')"
}
# end 1.12.3 play

function Sx-Cards {
    # (S9) the media cards in view (Classic's BaseItemDtoCard), by name: their rectangles on the screen; at most 6
    $sxRoot = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    $sxCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'BaseItemDtoCard')
    $sxOut = [ordered]@{}
    foreach ($sxE in $sxRoot.FindAll([System.Windows.Automation.TreeScope]::Descendants, $sxCond)) {
        try {
            $sxR = $sxE.Current.BoundingRectangle
            if (-not $sxE.Current.IsOffscreen -and $sxR.Width -ge 60 -and $sxR.Height -ge 60 -and -not $sxOut.Contains($sxE.Current.Name)) { $sxOut[$sxE.Current.Name] = $sxR }
        } catch { }
        if ($sxOut.Count -ge 6) { break }
    }
    $sxOut
}

function Sx-Art($sxCards, [string]$sxShot) {
    # (S9) each card's picture in a shot: the share of its upper half in colour (the fake's art is a saturated gradient; a card
    # with no picture shows the theme's plain tile and its title) and its mean colour there, as "share|r,g,b"
    $sxW = New-Object OffscreenUi+RECT
    [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$sxW)
    $sxBmp = [System.Drawing.Bitmap]::FromFile($sxShot)
    try {
        $sxOut = [ordered]@{}
        foreach ($sxName in @($sxCards.Keys)) {
            $sxR = $sxCards[$sxName]
            $sxX0 = [Math]::Max(0, [int]($sxR.X - $sxW.L) + 4); $sxY0 = [Math]::Max(0, [int]($sxR.Y - $sxW.T) + 4)
            $sxX1 = [Math]::Min($sxBmp.Width, [int]($sxR.X - $sxW.L + $sxR.Width) - 4); $sxY1 = [Math]::Min($sxBmp.Height, [int]($sxR.Y - $sxW.T + $sxR.Height / 2))
            $sxN = 0; $sxC = 0; $sxSr = 0; $sxSg = 0; $sxSb = 0
            for ($sxY = $sxY0; $sxY -lt $sxY1; $sxY += 4) {
                for ($sxX = $sxX0; $sxX -lt $sxX1; $sxX += 4) {
                    $sxP = $sxBmp.GetPixel($sxX, $sxY)
                    $sxMax = [Math]::Max($sxP.R, [Math]::Max($sxP.G, $sxP.B)); $sxMin = [Math]::Min($sxP.R, [Math]::Min($sxP.G, $sxP.B))
                    $sxN++; $sxSr += $sxP.R; $sxSg += $sxP.G; $sxSb += $sxP.B
                    if ($sxMax - $sxMin -ge 60) { $sxC++ }
                }
            }
            $sxOut[$sxName] = if ($sxN) { [pscustomobject]@{ Share = [Math]::Round($sxC / $sxN, 2); R = [int]($sxSr / $sxN); G = [int]($sxSg / $sxN); B = [int]($sxSb / $sxN) } } else { $null }
        }
        $sxOut
    } finally { $sxBmp.Dispose() }
}

# (S9) the dev build's pointer hook (HarnessPointer, "NixieHarnessPointer"): kind 10 logs the window's named pictures
if (-not ('SxPointer' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SxPointer {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static bool Post(IntPtr main, int kind) { return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)kind, IntPtr.Zero); }
}
"@
}

function Sx-PictureLines([string]$sxLogs) {
    foreach ($sxF in @(Get-ChildItem $sxLogs -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        Get-Content -LiteralPath $sxF.FullName -Encoding utf8 | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_.Contains('[harness] pictures: ') }
    }
}

function Sx-Pictures {
    # (S9) the window's named pictures as the app draws them ("Owner.Name opacity X shown|hidden WxH"), from its log
    $sxLogs = Join-Path $DataDir 'Logs'
    $sxSeen = @(Sx-PictureLines $sxLogs).Count
    [void][SxPointer]::Post($script:hwnd, 10)
    $sxLine = Wait-Until { $sxL = @(Sx-PictureLines $sxLogs); if ($sxL.Count -gt $sxSeen) { $sxL[-1] } } -Seconds 10 -PollMs 250
    if (-not $sxLine) { return @() }
    @(($sxLine -replace '^.*\[harness\] pictures: ', '') -split '; ' | ForEach-Object {
        if ($_ -match '^(\w*)\.(\w+) opacity ([\d.]+) (shown|hidden) (\d+)x(\d+)$') {
            [pscustomobject]@{ Owner = $Matches[1]; Name = $Matches[2]; Opacity = [double]$Matches[3]; Shown = $Matches[4] -eq 'shown'; Width = [int]$Matches[5]; Height = [int]$Matches[6] }
        }
    })
}

function Sx-Said($sxList) { (@($sxList) | ForEach-Object { "$($_.Owner).$($_.Name) $($_.Opacity) $(if ($_.Shown) { 'shown' } else { 'hidden' }) $($_.Width)x$($_.Height)" }) -join '; ' }

function Sx-Drawn($sxList, [string]$sxOwner, [string[]]$sxNames) {
    # the pictures of a control drawn: shown, opaque (0.99: a fade ended), decoded
    @(@($sxList) | Where-Object { $_.Owner -eq $sxOwner -and $sxNames -contains $_.Name -and $_.Shown -and $_.Opacity -ge 0.99 -and $_.Width -gt 0 })
}

switch ($sxCase) {
    'add' {
        S111-Check $sxCase "Home shows its rows (Silo's home sections)" ([bool](Sx-HomeRows))
        $sxHome = S111-Requests 'native-home*' $sxStart
        S111-Check $sxCase 'Home was read natively (GET /home/sections)' ($sxHome.Count -ge 1) "$($sxHome.Count) read(s)"
        # 1.10's check (then-110-native.ps1, 2-silo-add-then.ps1): the kept native session is a DPAPI blob, and no token is in the clear,
        # in snake_case or SiloKept's PascalCase (AccessToken, RefreshToken)
        $sxKept = S111-KeptSession
        S111-Check $sxCase 'the kept native session is DPAPI-protected, no token in the clear in the settings' ($sxKept.Dpapi -and -not $sxKept.Clear) `
            "blob $($sxKept.Bytes) bytes, DPAPI $($sxKept.Dpapi); a token in the clear: $($sxKept.Clear)"
        Shot 'silo111-add-home'
        Start-Sleep -Seconds 3
        Step-Close 'restart'
        $sxAgain = Get-Mark
        $script:navPane = $null
        Start-App 'restart_window_ms'
        $sxShell = Wait-Until { $sxP = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($sxP -and ([OffscreenUi]::NavItem($sxP, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $sxP } } -Seconds 90 -PollMs 200
        S111-Check "$sxCase, restart" 'Home opens signed in, no page asks' ([bool]$sxShell -and -not (Find-Ui -Id 'TxtUrl') -and -not (Find-Ui -Name 'Silo username' -Type 'Edit'))
        if ($sxShell) { $script:navPane = $sxShell; $script:page = 'home' }
        S111-Check "$sxCase, restart" 'Home shows its rows' ([bool](Sx-HomeRows))
        $sxSignIns = @(Get-Requests $sxAgain | Where-Object { $_.path -match '(?i)^/api/v2/auth/(login|device/start)$' })
        S111-Check "$sxCase, restart" 'no sign-in again (the kept session; a refresh is fine)' ($sxSignIns.Count -eq 0) "$($sxSignIns.Count) sign-in request(s)"
        Shot 'silo111-add-restart'
    }
    'pin' {
        S111-Check $sxCase "Home shows the primary profile's rows" ([bool](Sx-HomeRows))
        $sxAt = Get-Mark
        $sxSwitch = Wait-Until { foreach ($sxN in @('Switch profile', 'Profiles', 'Change profile')) { $sxB = Find-Ui -Name $sxN -Contains; if ($sxB) { return $sxB } } } -Seconds 5 -PollMs 200
        if (-not $sxSwitch) {
            $sxAcct = Find-Ui -Name 'Account, ' -Type 'Button' -Contains
            if ($sxAcct) { [void](Invoke-Element $sxAcct); $sxSwitch = Wait-Until { Find-Ui -Name 'Switch profile' -Contains } -Seconds 5 -PollMs 200 }
        }
        S111-Check $sxCase 'the app offers a profile switch (Account > Switch profile)' ([bool]$sxSwitch) 'needs: a Switch profile control (S1, B9)'
        if ($sxSwitch) {
            [void](Invoke-Element $sxSwitch)
            $sxLocked = Wait-Until { Find-Ui -Name 'locked' -Contains } -Seconds 10 -PollMs 200
            if ($sxLocked) { try { ($sxLocked.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $sxLocked) } }
            $sxPin = Wait-Until { Find-Ui -Name 'PIN' -Type 'Edit' -Contains } -Seconds 10 -PollMs 200
            S111-Check $sxCase 'the PIN profile asks for its PIN' ([bool]$sxPin)
            if ($sxPin) {
                Set-ElementValue $sxPin '1234'
                $sxGo = Wait-Until { foreach ($sxN in @('Continue', 'Unlock', 'OK')) { $sxB = [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, $sxN); if ($sxB) { return $sxB } } } -Seconds 5 -PollMs 200
                if ($sxGo) { [void](Invoke-Element $sxGo) } else { Key 0x0D }
                $sxAfter = Wait-Until { $sxR = @(Get-Requests $sxAt | Where-Object { $_.profile -eq 'prof-locked' -and $_.route -like 'native-home*' -and $_.status -eq 200 }); if ($sxR.Count) { $sxR } } -Seconds 30 -PollMs 300
                $sxChecks = @(S111-Requests 'native-verify-pin' $sxAt)
                $sxRefused = @(Get-Requests $sxAt | Where-Object { $_.report.problem -eq 'profile_verification_required' })
                S111-Check $sxCase 'one PIN check (never retried), then the PIN profile''s own reads with its proof' ($sxChecks.Count -eq 1 -and $sxChecks[0].status -eq 200 -and [bool]$sxAfter -and $sxRefused.Count -eq 0) `
                    "$($sxChecks.Count) PIN check(s); its Home reads: $(@($sxAfter).Count); refused for want of the proof: $($sxRefused.Count)"
                S111-Check $sxCase "Home shows the PIN profile's rows" ([bool](Sx-HomeRows))
            }
        }
        Shot 'silo111-pin'
    }
    'browse' {
        S111-Check $sxCase "Home shows its rows (Silo's home sections)" ([bool](Sx-HomeRows))
        $sxAt = Get-Mark
        Open-Library $fixture.movie.library
        # (S10) its first screen's titles (the showcase film sorts under Q in 320 titles, off the first screen)
        $sxFirst = Wait-Until { Sx-AnyCard } -Seconds 30 -PollMs 250
        $sxBrowse = S111-Requests 'native-browse' $sxAt
        S111-Check $sxCase "the $($fixture.movie.library) library shows its titles, read natively" ([bool]$sxFirst -and $sxBrowse.Count -ge 1) "$($sxBrowse.Count) read(s)"
        # (S10) no check of GET /catalog/filters: opening a library reads no filters on either server (GetFilters is unused in Nixie,
        # docs\SILO-NATIVE.md), so S8's expectation was beyond parity
        if ($sxFirst) {
            [void][OffscreenUi]::SetFocus($sxFirst)
            Start-Sleep -Milliseconds 600
            $sxEndAt = Get-Epoch
            Key 0x23   # End
            Start-Sleep -Seconds 4
            $sxPages = @(S111-Requests 'native-browse' $sxAt | Where-Object { $_.query.cursor -or $_.query.seek })
            $sxFocused = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
            $sxFname = if ($sxFocused) { ($sxFocused | ConvertFrom-Json).name } else { '' }
            S111-Check $sxCase 'End takes the keyboard to the library''s last title, read past its first page (a cursor or seek)' ([bool]$sxFname -and $sxPages.Count -ge 1) `
                "focused '$sxFname'; reads past the first page: $($sxPages.Count)"
            Shot 'silo111-browse-end'
            Key 0x24   # Home
            Start-Sleep -Seconds 2
            $sxJumpAt = Get-Mark
            Key 0x4D   # M: the letter jump
            Start-Sleep -Seconds 3
            $sxFocused = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id)
            $sxFname = if ($sxFocused) { ($sxFocused | ConvertFrom-Json).name } else { '' }
            $sxJumpReads = @(S111-Requests 'native-browse' $sxJumpAt | Where-Object { $_.query.name_prefix -or $_.query.seek })
            S111-Check $sxCase 'the letter jump (M) puts the keyboard on a title starting with M' ($sxFname -match '^(The |A |An )?[Mm]') "focused '$sxFname'; reads with name_prefix or seek: $($sxJumpReads.Count)"
            Shot 'silo111-browse-letter'
        }
        $sxBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
        $sxWord = ($fixture.movie.name -split ' ' | Where-Object { $_.Length -ge 4 } | Select-Object -First 1)
        if ($sxBox -and $sxWord) {
            $sxSAt = Get-Mark
            [void][OffscreenUi]::SetFocus($sxBox)
            try { ($sxBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($sxWord) } catch { }
            Start-Sleep -Milliseconds 600
            Key 0x0D
            $sxHit = Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 20 -PollMs 300
            $sxQ = @(S111-Requests 'native-search' $sxSAt)
            S111-Check $sxCase "a search for '$sxWord' finds '$($fixture.movie.name)', read natively (GET /catalog?q=)" ([bool]$sxHit -and $sxQ.Count -ge 1) "$($sxQ.Count) search read(s)"
            Shot 'silo111-browse-search'
        }
        else { S111-Check $sxCase 'the search box' $false 'not found' }
    }
    'pages' {
        $sxAt = Get-Mark
        Sx-StepMovie
        $sxFilm = S111-Requests 'native-item' $sxAt
        S111-Check $sxCase 'the film page was read natively (GET /catalog/items/{id})' ($sxFilm.Count -ge 1) "$($sxFilm.Count) read(s)"
        $sxCastAt = Get-Mark
        $sxPerson = $null
        # (S10) the cast row's cards (CastCard, named "<name>, <role>" for Narrator; S8 looked for " as ", which no card says)
        $sxCastCard = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'CastCard')))) | Select-Object -First 1
        $sxCastName = if ($sxCastCard) { ($sxCastCard.Cached.Name -split ', ')[0] } else { '' }
        if ($sxCastName) {
            # (S10, b2) a cast card opens nothing in Nixie (CastCard.cs: "a person's page is not part of this release"), on either server: a
            # person's page is reached from search, as a user reaches it. The person found by name (catalog/people?q=), then their page:
            # their films and shows (catalog?source=person)
            $sxBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
            if ($sxBox) {
                [void][OffscreenUi]::SetFocus($sxBox)
                try { ($sxBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($sxCastName) } catch { }
                Start-Sleep -Milliseconds 600
                Key 0x0D
                $sxFound = Wait-Until { Find-MediaCard $sxCastName } -Seconds 20 -PollMs 300
                if ($sxFound) { [void](Invoke-Element $sxFound) }
                $sxPerson = Wait-Until { Get-Requests $sxCastAt | Where-Object { $_.route -like 'native-*' -and "$(@($_.query.source)[0])" -eq 'person' } | Select-Object -First 1 } -Seconds 20 -PollMs 300
            }
        }
        S111-Check $sxCase 'a cast member''s page (from search) lists their titles, read natively (catalog?source=person)' ([bool]$sxPerson) $(if ($sxCastName) { $sxCastName } else { 'no cast card on the film page' })
        $sxSAt = Get-Mark
        Sx-StepSeries
        Step-Season $false
        $sxShow = S111-Requests 'native-item' $sxSAt
        $sxSeasons = S111-Requests 'native-seasons' $sxSAt
        $sxEps = S111-Requests 'native-item-episodes' $sxSAt
        S111-Check $sxCase 'the show and season pages were read natively (the show, its seasons, a season''s episodes)' ($sxShow.Count -ge 1 -and $sxSeasons.Count -ge 1 -and $sxEps.Count -ge 1) `
            "items $($sxShow.Count), seasons $($sxSeasons.Count), episodes $($sxEps.Count)"
        $sxEpAt = Get-Mark
        $sxRow = Find-EpisodeRow
        $sxDetails = Find-Ui -Name "$($fixture.episode.name) details" -Contains
        if ($sxDetails) { [void](Invoke-Element $sxDetails) }
        elseif ($sxRow) {
            [void][OffscreenUi]::SetFocus($sxRow); Key 0x5D   # the menu key: its menu offers the episode's page
            # (S10, b2) then its "Episode details" (3-menus.ps1's entry), which S8's step never picked
            $sxEntry = Wait-Until { Find-Ui -Name 'Episode details' -Type 'MenuItem' } -Seconds 5 -PollMs 200
            if ($sxEntry) { [void](Invoke-Element $sxEntry) }
        }
        $sxEpPage = Wait-Until { S111-Requests 'native-item' $sxEpAt | Where-Object { $_.path -match '/episode-' } | Select-Object -First 1 } -Seconds 15 -PollMs 300
        S111-Check $sxCase 'the episode''s page was read natively' ([bool]$sxEpPage) 'needs: an episode page (details link or the row''s menu)'
        Shot 'silo111-pages'
    }
    'marks' {
        Sx-StepMovie
        $sxAt = Get-Mark
        $sxSockets = @((S111-Native).sockets | Where-Object { $_.channels -contains 'user_state' })
        S111-Check $sxCase 'the app listens on Silo''s events socket (user_state)' ($sxSockets.Count -ge 1) "$($sxSockets.Count) socket(s)"
        $sxOff = Wait-Ui -Name "Mark $($fixture.movie.name) as watched" -Type 'Button' -Seconds 10
        if ($sxOff) {
            ([System.Windows.Automation.TogglePattern]$sxOff.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Toggle()
            $sxOn = Wait-Ui -Name "Mark $($fixture.movie.name) as unwatched" -Type 'Button' -Seconds 10
            $sxWrites = @(S111-Requests 'native-watched' $sxAt)
            S111-Check $sxCase 'Watched on the film page: one native mark (POST /watched/{id}), and the button says so' ([bool]$sxOn -and $sxWrites.Count -eq 1 -and $sxWrites[0].method -eq 'POST' -and $sxWrites[0].status -eq 204) `
                "$($sxWrites.Count) write(s)"
        }
        else { S111-Check $sxCase 'the film page''s Watched button' $false 'not found' }
        $sxFAt = Get-Mark
        $sxFav = Wait-Ui -Name 'to favorites' -Type 'Button' -Contains -Seconds 5
        if ($sxFav) {
            try { ([System.Windows.Automation.TogglePattern]$sxFav.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)).Toggle() } catch { [void](Invoke-Element $sxFav) }
            $sxFavd = S111-Wait 'native-favorite' $sxFAt 10
            S111-Check $sxCase 'Favourite on the film page: one native write (PUT /favorites/{id})' ([bool]$sxFavd -and $sxFavd.method -eq 'PUT' -and $sxFavd.status -eq 204)
        }
        else { S111-Check $sxCase 'the film page''s Favourite button' $false 'not found' }
        Shot 'silo111-marks'
        # 1.11 (S10): a mark made in Silo's own web app is followed on HOME, as on Jellyfin, where only Home listens to the server's
        # user-data messages (an open item page doesn't, on either kind of server; S8's first version asked the film page to follow,
        # which is beyond parity). The film is put in progress from "the web app" (syncProgress as the same profile) and Home opened:
        # Continue watching shows it; then the web app marks it watched, and Home takes it out of Continue watching with no R.
        $sxCid = Sx-Cid $fixture.movie.name
        [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxCid; played = $false } }) # unwatched again (the app marked it)
        [void](Sx-WebApp 'POST' '/api/v2/sync/progress' @{ items = @(@{ media_item_id = $sxCid; position_ms = 1000; duration_ms = 0; force_overwrite = $true }) })
        Open-Nav 'Home'
        $script:page = 'home'
        $sxCard = Sx-ContinueCard $fixture.movie.name 30
        S111-Check $sxCase 'Home''s Continue watching shows the film the web app put in progress' ([bool]$sxCard) $(if ($sxCard) { $sxCard.Current.Name } else { 'no card names it with a share watched' })
        if ($sxCard) {
            $sxMarkAt = Get-Mark
            $sxTold = (Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxCid; played = $true } }).done.mark
            $sxGone = Wait-Until { if (-not (Sx-ContinueCard $fixture.movie.name 1)) { $true } } -Seconds 20 -PollMs 500
            $sxRead = @(Get-Requests $sxMarkAt | Where-Object { $_.route -like 'native-item*' -and $_.path -match [regex]::Escape($sxCid) })
            S111-Check $sxCase 'a mark made in Silo''s own web app comes over the socket, and Home takes the film out of Continue watching (no R)' ([bool]$sxGone -and [int]$sxTold.told -ge 1) `
                "socket frames sent: $($sxTold.told); the app's reads of the title after it: $($sxRead.Count)"
        }
        Shot 'silo111-marks-home'
    }
    'play' {
        $sxWant = (Invoke-Server '/__harness/silo').native_delivery
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            S111-Check $sxCase "Silo's plan named $sxWant, and the player played it" ($sxP.Start.delivery -eq $sxWant) "delivery $($sxP.Start.delivery)"
            Start-Sleep -Seconds 7
            Send-PlayerKey 0x27 ([char]0)   # Right: a seek
            Start-Sleep -Seconds 7
            # (S10, b2) read after the seek: the fake logs a request when it ends, and a direct file's first GET lasts until the seek's
            # new range ends it (read at once it was "0 media requests" once in 2 runs, the video showing)
            $sxMedia = @(Wait-Until { $m = @(Get-Requests $sxP.At | Where-Object { $_.route -in @('native-stream', 'native-hls', 'native-segment') -and $_.status -lt 300 }); if ($m.Count) { , $m } } -Seconds 10 -PollMs 300 | Where-Object { $_ })
            S111-Check $sxCase "the media came from the plan's URL (its signed reference, no token added)" ($sxMedia.Count -ge 1 -and -not @($sxMedia | Where-Object { $_.report.auth -ne 'st' }).Count) `
                "$($sxMedia.Count) media request(s): $((@($sxMedia | ForEach-Object { $_.report.auth }) | Sort-Object -Unique) -join ', ')"
            $sxProg = @(S111-Reports 'NativeProgress' $sxP.At | Where-Object { $_.play_session -eq $sxP.Start.play_session })
            $sxSeqs = @($sxProg | ForEach-Object { [int]$_.sequence })
            $sxRising = ($sxSeqs.Count -ge 2) -and -not @(1..($sxSeqs.Count - 1) | Where-Object { $sxSeqs[$_] -le $sxSeqs[$_ - 1] }).Count
            $sxRefused = @(Get-Requests $sxP.At | Where-Object { $_.route -like 'native-playback-*' -and $_.status -ge 400 })
            S111-Check $sxCase 'progress every few seconds with a rising sequence, none refused' ($sxRising -and $sxRefused.Count -eq 0) "sequences $($sxSeqs -join ','); refused: $(($sxRefused | ForEach-Object { "$($_.route) $($_.status) $($_.report.problem)" }) -join '; ')"
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'stall' {
        # devlogs (2026-12-06, the stall watch): the break, from the fake's log (report.fault), and the backend's [stall] lines
        $sxFault = (Invoke-Server '/__harness/silo').native_stream_fault
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $sxLog = Join-Path $DataDir 'Logs\mpv-backend.log'
            function Sx-StallLines([string]$Pattern) { @(Get-Content -LiteralPath $sxLog -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match "\] stall: \[stall\] $Pattern" }) }
            # the backend's lines are local time with milliseconds after a comma
            function Sx-StallAt([string]$Line) {
                try { ([DateTimeOffset][datetime]::ParseExact($Line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss,fff', [Globalization.CultureInfo]::InvariantCulture)).ToUnixTimeMilliseconds() / 1000.0 } catch { 0 }
            }
            # 1.12.3 play: or the reopen's new play moving (BRIDGE.md section 5 reconnecting); meanwhile the player page's
            # "Reconnecting" note, read as it shows (it goes once playback moves on)
            $script:sxNote = $null
            $sxEnded = Wait-Until {
                if (-not $script:sxNote) { $script:sxNote = Sx-ReconnectNote }
                $l = Sx-StallLines 'playback moved again( after |, in a new play, )'; if ($l.Count) { $l } } -Seconds ([int]$sxFault.for_s + 75) -PollMs 300
            # the fake logs a response when it ends: a silent one only when its silence is over, long after a reopen
            [void](Wait-Until { if (@(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-stream' -and $_.report.fault }).Count) { $true } } -Seconds ([int]$sxFault.for_s + 20) -PollMs 500)
            $sxStream = @(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-stream' -and $_.report.range_from -ne $null })
            $sxBroke = @($sxStream | Where-Object { $_.report.fault }) | Select-Object -First 1
            # when the bytes stopped, and when they flowed again: silent, the fake's own times; closed, the close and the held
            # request's answer (its end less its sending)
            $sxStopped = 0; $sxFlowed = 0
            if ($sxBroke -and $sxBroke.report.fault -eq 'silent') { $sxStopped = [double]$sxBroke.report.silent_from; $sxFlowed = [double]$sxBroke.report.silent_until }
            if ($sxBroke -and $sxBroke.report.fault -eq 'close') {
                $sxStopped = [double]$sxBroke.t
                $sxHeld = @($sxStream | Where-Object { $_.report.fault_wait_ms }) | Select-Object -First 1
                if ($sxHeld) { $sxFlowed = [double]$sxHeld.t - [double]$sxHeld.ms / 1000.0 + [double]$sxHeld.report.fault_wait_ms / 1000.0 }
                # 1.12.3 play (the gate's run, 8 Dec): the held request is logged only when it ends, and mpv can keep it open to
                # the leave: then the window's end, when the fake answers any request held in it
                elseif ($sxStopped -gt 0) { $sxFlowed = $sxStopped + [double]$sxFault.for_s }
            }
            S111-Check $sxCase "Silo's stream broke mid-file ($($sxFault.kind), at $($sxFault.at_s) s of the film, for $($sxFault.for_s) s)" ($sxBroke -and $sxBroke.report.fault -eq $sxFault.kind -and $sxFlowed -gt $sxStopped) `
                $(if ($sxBroke) { "fault $($sxBroke.report.fault) at byte $($sxBroke.report.fault_at); the bytes flowed again $([Math]::Round($sxFlowed - $sxStopped, 1)) s after" } else { "no faulty response in $($sxStream.Count) stream request(s)" })
            $sxBegan = @(Sx-StallLines 'playback stopped at ') | Select-Object -First 1
            S111-Check $sxCase 'the backend says the stall when it begins: a Warning, waiting on the stream, after the break' `
                ($sxBegan -and $sxBegan -match '\[ WARNING\]' -and $sxBegan -match ': waiting on the stream \(paused-for-cache \w+; buffering [^;]+; cache [^;]+ ahead; underrun \w+; eof \w+; last input rate [^;]+; forward [^;]+; frames [^;]+; sound [^;]+; stream warnings \d+' -and (Sx-StallAt $sxBegan) -ge $sxStopped) `
                $(if ($sxBegan) { $sxBegan.Substring(24) } else { 'no [stall] line' })
            # 1.12.3 play: a silent stream is reopened by itself (10 s of no bytes); a closed one Silo is slow to answer again may
            # be, or may come back first (mpv's own retry): either way playback moves again with nothing pressed
            $sxReopen = @(Sx-StallLines 'the stream is silent \(no bytes for ') | Select-Object -First 1
            if ($sxFault.kind -eq 'silent' -or $sxReopen) {
                $sxEnd = @(Sx-StallLines 'over after [\d.]+ s: ') | Select-Object -First 1
                Sx-ReopenChecks $sxBegan $sxReopen $(if ($sxFault.kind -eq 'silent') { $sxFlowed } else { 0 }) $sxP
                $sxLasted = 0
            }
            else {
                $sxEnd = @($sxEnded) | Select-Object -First 1
                $sxLasted = if ($sxEnd -match 'moved again after ([\d.]+) s') { [double]$Matches[1] } else { 0 }
                S111-Check $sxCase 'and its end once bytes flow again: Information, how long it lasted, waiting on the stream' `
                    ($sxEnd -and $sxEnd -match '\[    INFO\]' -and $sxEnd -match 'moved again after [\d.]+ s \(waiting on the stream; ' -and $sxFlowed -gt 0 -and (Sx-StallAt $sxEnd) -ge $sxFlowed -and $sxLasted -ge 2) `
                    $(if ($sxEnd) { "$($sxEnd.Substring(24)); the bytes flowed again $([Math]::Round((Sx-StallAt $sxEnd) - $sxFlowed, 1)) s before it" } else { 'no end line' })
            }
            $sxStill = @(Sx-StallLines 'still stopped after 15 s: ')   # @(): one line comes back a string
            if ($sxLasted -ge 16) {
                S111-Check $sxCase 'a stall of more than 15 s is said once more at 15 s, a Warning' ($sxStill.Count -eq 1 -and $sxStill[0] -match '\[ WARNING\]' -and $sxStill[0] -match 'still stopped after 15 s: waiting on the stream') "$($sxStill.Count) line(s)"
            }
            if ($sxFault.kind -eq 'close') {
                # mpv reads ahead: the close and its retry come long before the stall (the gate's first run: 12 s), so the lines
                # count the play's warnings, the stall's own among them
                $sxRetry = @(Get-Content -LiteralPath $sxLog -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match '\[ WARNING\] mpv: (curl|stream|ffmpeg)[\w/]*: .*(retrying \(#\d+\) from \d+|Will reconnect at \d+)' }) | Select-Object -First 1
                S111-Check $sxCase "mpv's retry of the closed stream reaches the log at Warning, with its count and byte offset" ([bool]$sxRetry) `
                    $(if ($sxRetry) { $sxRetry.Substring(24) } else { 'no retry line from curl, stream or ffmpeg' })
                S111-Check $sxCase "and the stall's lines name it: the play's stream warnings, the last one's byte offset" `
                    ($sxBegan -match 'stream warnings [1-9]\d* in this play, the last \S+.* from byte \d+\)$' -and $sxEnd -match 'stream warnings [1-9]\d* in this play, \d+ in the stall, the last \S+.* from byte \d+\)$') `
                    $(if ($sxEnd -match '(stream warnings [^)]*)') { $Matches[1] } else { 'none' })
            }
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'stall-seek' {
        # the review (1.12.2, Major): a seek into Silo's silent connection. libmpv's curl waits on it for ever and mpv keeps
        # `seeking` on until playback restarts (measured: the whole silence; paused-for-cache off), so no ordinary stall is
        # said: the watch says the seek not finished after 15 s (a Warning, waiting on the stream) and its end when it lands
        $sxFault = (Invoke-Server '/__harness/silo').native_stream_fault
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $sxLog = Join-Path $DataDir 'Logs\mpv-backend.log'
            function Sx-StallLines([string]$Pattern) { @(Get-Content -LiteralPath $sxLog -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match "\] stall: \[stall\] $Pattern" }) }
            function Sx-StallAt([string]$Line) {
                try { ([DateTimeOffset][datetime]::ParseExact($Line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss,fff', [Globalization.CultureInfo]::InvariantCulture)).ToUnixTimeMilliseconds() / 1000.0 } catch { 0 }
            }
            # mpv holds the film up to the silence (at_s); Right x6 (5 s each) asks a spot past it, so the seek must read the stream
            Start-Sleep -Seconds 2
            $sxSeekAt = [DateTimeOffset]::Now.ToUnixTimeMilliseconds() / 1000.0
            foreach ($i in 1..6) { Send-PlayerKey 0x27 ([char]0); Start-Sleep -Milliseconds 250 }
            # 1.12.3 play: or the reopen's new play moving (the seek's stream silent all along: reopened 30 s after the seek)
            $script:sxNote = $null
            $sxEnded = Wait-Until {
                if (-not $script:sxNote) { $script:sxNote = Sx-ReconnectNote }
                $l = Sx-StallLines '(the seek finished after |playback moved again, in a new play, )'; if ($l.Count) { $l } } -Seconds ([int]$sxFault.for_s + 60) -PollMs 300
            [void](Wait-Until { if (@(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-stream' -and $_.report.fault }).Count) { $true } } -Seconds ([int]$sxFault.for_s + 20) -PollMs 500)
            $sxSeeks = @(Get-Content -LiteralPath $sxLog -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match '\] bridge: <- seek(_relative)? \(id \d+\)' -and (Sx-StallAt $_) -ge $sxSeekAt - 1 })
            S111-Check $sxCase 'the Right key asked seeks while the stream was silent' ($sxSeeks.Count -ge 1) "$($sxSeeks.Count) seek command(s)"
            $sxBroke = @(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-stream' -and $_.report.fault }) | Select-Object -First 1
            $sxStopped = 0; $sxFlowed = 0
            if ($sxBroke -and $sxBroke.report.fault -eq 'silent') { $sxStopped = [double]$sxBroke.report.silent_from; $sxFlowed = [double]$sxBroke.report.silent_until }
            S111-Check $sxCase "Silo's stream went silent mid-file (at $($sxFault.at_s) s of the film, for $($sxFault.for_s) s) and the seek came in the silence" `
                ($sxFlowed -gt $sxStopped -and $sxStopped -le $sxSeekAt -and $sxSeekAt + 15 -lt $sxFlowed) `
                $(if ($sxBroke) { "fault $($sxBroke.report.fault) at byte $($sxBroke.report.fault_at); the seek $([Math]::Round($sxSeekAt - $sxStopped, 1)) s into it; the bytes flowed again $([Math]::Round($sxFlowed - $sxStopped, 1)) s after it began" } else { 'no faulty response' })
            $sxBegan = @(Sx-StallLines 'a seek has not finished after ') | Select-Object -First 1
            $sxBeganAt = Sx-StallAt $sxBegan
            S111-Check $sxCase 'the backend says the stuck seek at 15 s: a Warning, waiting on the stream, with the facts' `
                ($sxBegan -and $sxBegan -match '\[ WARNING\]' -and $sxBegan -match 'a seek has not finished after 15\.\d s, at \d+:\d\d:\d\d: waiting on the stream \(paused-for-cache \w+; buffering [^;]+; cache [^;]+ ahead; underrun \w+; eof \w+; last input rate [^;]+; forward [^;]+; frames [^;]+; sound [^;]+; stream warnings \d+' -and $sxBeganAt -ge $sxSeekAt + 14 -and $sxBeganAt -lt $sxFlowed) `
                $(if ($sxBegan) { "$($sxBegan.Substring(24)); $([Math]::Round($sxBeganAt - $sxSeekAt, 1)) s after the first Right" } else { 'no [stall] line for the seek' })
            # 1.12.3 play: silent since the seek, the play is reopened 30 s after the seek (the review: at the seek's 15.5 s it killed
            # a transcode still starting), and moves again by itself before the old connection's bytes come back
            $sxReopen = @(Sx-StallLines 'the stream is silent \(no bytes for ') | Select-Object -First 1
            Sx-ReopenChecks $sxBegan $sxReopen $sxFlowed $sxP 13
            $sxReopenAt = if ($sxReopen) { Sx-StallAt $sxReopen } else { 0 }
            S111-Check $sxCase 'the stuck seek is reopened only 30 s after the seek (its own grace), not when it is said' `
                ($sxReopenAt -gt 0 -and $sxReopenAt - $sxSeekAt -ge 29) `
                $(if ($sxReopen) { "$([Math]::Round($sxReopenAt - $sxSeekAt, 1)) s after the first Right" } else { 'no reopen line' })
            $sxEnd = @(Sx-StallLines 'playback moved again, in a new play, ') | Select-Object -First 1
            # the seek is the stall: no ordinary one said beside it, from the first Right to its end
            $sxEndAt = if ($sxEnd) { Sx-StallAt $sxEnd } else { [double]::MaxValue }
            $sxOther = @(Sx-StallLines '(playback stopped at|still stopped after) ' | Where-Object { (Sx-StallAt $_) -ge $sxSeekAt -and (Sx-StallAt $_) -le $sxEndAt })
            S111-Check $sxCase 'no ordinary stall said for the seek (its lines only)' ($sxOther.Count -eq 0) "$($sxOther.Count) other [stall] line(s)"
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'next' {
        if ($script:page -ne 'series') { Sx-StepSeries }
        Step-Season $false
        $sxAt = Get-Epoch
        $sxPlay = Wait-Ui -Id 'PlayButton' -Seconds 10
        if ($sxPlay) { [void](Invoke-Element $sxPlay) } else { $sxRow = Find-EpisodeRow; if ($sxRow) { [void](Invoke-Element $sxRow) } }
        $sxFirst = Wait-Until { S111-Reports 'NativeStart' $sxAt | Select-Object -First 1 } -Seconds 40 -PollMs 300
        S111-Check $sxCase 'the first episode starts natively' ([bool]$sxFirst)
        Start-Sleep -Seconds 6
        Key 0xB0   # Next (the media key)
        $sxTwo = Wait-Until { $sxS = @(S111-Reports 'NativeStart' $sxAt); if ($sxS.Count -ge 2) { $sxS } } -Seconds 40 -PollMs 300
        $sxStops = @(S111-Reports 'NativeStop' $sxAt | Where-Object { $sxFirst -and $_.play_session -eq $sxFirst.play_session })
        S111-Check $sxCase 'the Next key starts the second episode, after one stop for the first' ([bool]$sxTwo -and $sxTwo[1].content_id -ne $sxTwo[0].content_id -and $sxStops.Count -eq 1) `
            "starts: $((@($sxTwo) | ForEach-Object { $_.content_id }) -join ', '); stops of the first: $($sxStops.Count)"
        if ($sxTwo) { Start-Sleep -Seconds 6; Sx-Leave $sxTwo[1].t $sxTwo[1].play_session }
    }
    'tracks' {
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            # (S10, b2) the player's own menus, as playback-basics (6-playback.ps1) and then-160-player.ps1 reach them: the bars brought up
            # by the harness's pointer over the video (then-keys-matrix.ps1's helpers), the Audio and subtitles menu (TracksButton: the
            # AudioTracks radio list, or Cinematic's panel of "Audio: <track>" buttons) and the Quality list (QualityButton: "3 Mbps, 480p")
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            # (S10, b2 gate fix) the pointer move is the dev build's hook (HarnessPointer), so the job is Dev (manifest\silo111.psd1), as
            # playback-basics is: on the release package the bars never came up and both checks read "no ... button". Then, as
            # playback-basics starts: windowed, and the keyboard on the player (KM-HomeKeyboard's click on an empty spot of the bar)
            function Sx-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
            Start-Sleep -Seconds 5
            KM-SetWindowed
            KM-HomeKeyboard
            foreach ($sxT in @(@{ Name = 'Audio'; Pick = 'Japanese'; Op = 'track_change' }, @{ Name = 'Quality'; Pick = '480p'; Op = 'quality_change' })) {
                $sxTAt = Get-Epoch
                $sxWhy = ''
                if ($sxT.Name -eq 'Audio') {
                    $sxB = Sx-Bar 'TracksButton'
                    if ($sxB) {
                        [void](Invoke-Element $sxB)
                        [void](Wait-Until { if ((Find-Ui -Id 'TracksMenu') -or (Find-Ui -Name 'Audio: ' -Type 'Button' -Contains)) { $true } } -Seconds 4 -PollMs 150)
                        Shot 'silo111-tracks-audio-menu'
                        $sxG = Find-Ui -Id 'AudioTracks'
                        $sxItem = if ($sxG) {
                            @($sxG.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))) |
                                Where-Object { $_.Current.Name.StartsWith($sxT.Pick) }) | Select-Object -First 1
                        }
                        else {
                            @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                                Where-Object { try { $_.Cached.Name.StartsWith("Audio: $($sxT.Pick)") -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1
                        }
                        if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the menu lists no '$($sxT.Pick)'" }
                        [void](KM-Press 'Esc')
                    }
                    else { $sxWhy = 'no Audio and subtitles button'; Shot 'silo111-tracks-no-audio-button' }
                }
                else {
                    $sxB = Sx-Bar 'QualityButton'
                    if ($sxB) {
                        [void][OffscreenUi]::SetFocus($sxB)
                        Start-Sleep -Milliseconds 300
                        Key 0x0D
                        $sxList = Wait-Until { Find-Ui -Name 'Quality' -Type 'List' } -Seconds 6 -PollMs 150
                        Shot 'silo111-tracks-quality-menu'
                        $sxItem = if ($sxList) {
                            @($sxList.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
                                Where-Object { $_.Current.Name -match [regex]::Escape($sxT.Pick) }) | Select-Object -First 1
                        }
                        if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the Quality menu lists no '$($sxT.Pick)'" }
                    }
                    else { $sxWhy = 'no Quality button'; Shot 'silo111-tracks-no-quality-button' }
                }
                $sxRe = Wait-Until { S111-Reports 'NativeReplan' $sxTAt | Where-Object { $_.operation -eq $sxT.Op } | Select-Object -First 1 } -Seconds 20 -PollMs 300
                S111-Check $sxCase "$($sxT.Name) > $($sxT.Pick): a replan ($($sxT.Op)) and the video goes on" ([bool]$sxRe -and [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7) -gt 20) `
                    $(if ($sxWhy) { $sxWhy } elseif ($sxRe) { "delivery $($sxRe.delivery)" } else { 'no replan' })
                Start-Sleep -Seconds 4
            }
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'lost' {
        # 1.11.2: Silo takes a mid-play change (a replan), but the player can't load its new stream (FAKESERVER_SILO
        # native_replan_media_fails): mpv's stop() sends nothing after an aborted load, so Nixie stops the session itself (the
        # backend's `reported` failed): exactly one DELETE, at the last spot Silo took, and none more after Back
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            function Sx-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
            Start-Sleep -Seconds 5
            KM-SetWindowed
            KM-HomeKeyboard
            $sxSid = $sxP.Start.play_session
            $sxAt = Get-Epoch
            $sxWhy = ''
            $sxB = Sx-Bar 'TracksButton'
            if ($sxB) {
                [void](Invoke-Element $sxB)
                [void](Wait-Until { if ((Find-Ui -Id 'TracksMenu') -or (Find-Ui -Name 'Audio: ' -Type 'Button' -Contains)) { $true } } -Seconds 4 -PollMs 150)
                $sxG = Find-Ui -Id 'AudioTracks'
                $sxItem = if ($sxG) {
                    @($sxG.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))) |
                        Where-Object { $_.Current.Name.StartsWith('Japanese') }) | Select-Object -First 1
                }
                else {
                    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                        Where-Object { try { $_.Cached.Name.StartsWith('Audio: Japanese') -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1
                }
                if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the menu lists no 'Japanese'" }
                [void](KM-Press 'Esc')
            }
            else { $sxWhy = 'no Audio and subtitles button'; Shot 'silo111-lost-no-audio-button' }
            $sxRe = Wait-Until { S111-Reports 'NativeReplan' $sxAt | Where-Object { $_.play_session -eq $sxSid } | Select-Object -First 1 } -Seconds 20 -PollMs 300
            $sxStop = Wait-Until { S111-Reports 'NativeStop' $sxAt | Where-Object { $_.play_session -eq $sxSid } | Select-Object -First 1 } -Seconds 45 -PollMs 500
            $sxBefore = @(S111-Reports 'NativeProgress' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and $sxRe -and [double]$_.t -le [double]$sxRe.t }) | Select-Object -Last 1
            $sxOwn = if ($sxStop -and $sxStop.sample) { [double]$sxStop.sample.position / 1e7 } else { -1 }
            $sxPrev = if ($sxBefore) { [double]$sxBefore.position / 1e7 } else { -1 }
            Shot 'silo111-lost'
            S111-Check $sxCase 'Silo takes the replan and the player can''t load its stream: Nixie stops the session itself, at the last spot Silo took' `
                ([bool]$sxRe -and [bool]$sxStop -and $sxOwn -ge 0 -and $sxPrev -ge 0 -and [Math]::Abs($sxOwn - $sxPrev) -le 1) `
                $(if ($sxWhy) { $sxWhy } else { "replan $(if ($sxRe) { $sxRe.operation } else { 'none' }); stop $(if ($sxStop) { 'sent' } else { 'none in 45 s' }); its sample {0:N1} s; the last progress Silo took before the replan {1:N1} s" -f $sxOwn, $sxPrev })
            Key 0xA6
            Start-Sleep -Seconds 4
            $sxAll = @(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-playback-stop' })
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            S111-Check $sxCase 'the play ends with exactly one DELETE, and no new start' ($sxAll.Count -eq 1 -and $sxStarts.Count -eq 1) "$($sxAll.Count) DELETE(s); $($sxStarts.Count) start(s)"
        }
    }
    'refused' {
        # 1.11.2: a mid-play change Silo refuses (a terminal replan): the play goes on with the plan it had, and its one stop is the leave's
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            function Sx-Bar([string]$Id) { $e = Find-Ui -Id $Id; if (-not $e) { KM-OvMove; $e = Wait-Until { Find-Ui -Id $Id } -Seconds 3 -PollMs 100 }; $e }
            Start-Sleep -Seconds 5
            KM-SetWindowed
            KM-HomeKeyboard
            $sxSid = $sxP.Start.play_session
            $sxAt = Get-Epoch
            $sxWhy = ''
            $sxB = Sx-Bar 'TracksButton'
            if ($sxB) {
                [void](Invoke-Element $sxB)
                [void](Wait-Until { if ((Find-Ui -Id 'TracksMenu') -or (Find-Ui -Name 'Audio: ' -Type 'Button' -Contains)) { $true } } -Seconds 4 -PollMs 150)
                $sxG = Find-Ui -Id 'AudioTracks'
                $sxItem = if ($sxG) {
                    @($sxG.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton))) |
                        Where-Object { $_.Current.Name.StartsWith('Japanese') }) | Select-Object -First 1
                }
                else {
                    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
                        Where-Object { try { $_.Cached.Name.StartsWith('Audio: Japanese') -and -not $_.Cached.IsOffscreen } catch { $false } }) | Select-Object -First 1
                }
                if ($sxItem) { [void](Invoke-Element $sxItem) } else { $sxWhy = "the menu lists no 'Japanese'" }
                [void](KM-Press 'Esc')
            }
            else { $sxWhy = 'no Audio and subtitles button'; Shot 'silo111-refused-no-audio-button' }
            $sxRe = Wait-Until { S111-Reports 'NativeReplan' $sxAt | Where-Object { $_.play_session -eq $sxSid -and $_.refused } | Select-Object -First 1 } -Seconds 20 -PollMs 300
            Start-Sleep -Seconds 8
            $sxAfter = @(S111-Reports 'NativeProgress' ($sxAt + 4) | Where-Object { $_.play_session -eq $sxSid })
            $sxStops = @(S111-Reports 'NativeStop' $sxP.At)
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            $sxLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
            Shot 'silo111-refused'
            S111-Check $sxCase 'Audio > Japanese asks a replan Silo refuses, and the video goes on in the same session (progress, the picture, no stop, no new start)' `
                ([bool]$sxRe -and $sxAfter.Count -ge 1 -and $sxLit -gt 20 -and $sxStops.Count -eq 0 -and $sxStarts.Count -eq 1) `
                $(if ($sxWhy) { $sxWhy } else { "refused: $(if ($sxRe) { $sxRe.refused } else { 'no replan' }); progress after it $($sxAfter.Count); $sxLit% lit; stops $($sxStops.Count); starts $($sxStarts.Count)" })
            Sx-Leave $sxP.At $sxSid
            $sxAll = @(Get-Requests $sxP.At | Where-Object { $_.route -eq 'native-playback-stop' })
            S111-Check $sxCase 'the play ends with exactly one DELETE' ($sxAll.Count -eq 1) "$($sxAll.Count) DELETE(s)"
        }
    }
    'refresh' {
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_token_ttl
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            Start-Sleep -Seconds ([Math]::Min(170, $sxTtl + 20))
            $sxRefreshed = @(S111-Requests 'native-refresh' $sxP.At | Where-Object { $_.status -eq 200 })
            $sxLate = @(S111-Reports 'NativeProgress' ($sxP.At + $sxTtl + 2) | Where-Object { $_.play_session -eq $sxP.Start.play_session })
            $sxDeadToken = @(Get-Requests $sxP.At | Where-Object { $_.status -eq 401 -and $_.route -notlike 'native-refresh' })
            S111-Check $sxCase "the access token ($sxTtl s) is refreshed mid-play and progress goes on after it" ($sxRefreshed.Count -ge 1 -and $sxLate.Count -ge 1) `
                "refreshes $($sxRefreshed.Count); progress after the first token's end $($sxLate.Count); 401s answered $($sxDeadToken.Count)"
            Sx-Leave $sxP.At $sxP.Start.play_session
        }
    }
    'link' {
        # 1.11.1 (docs\BRIDGE.md section 7, "A stream link that runs out"): Silo's signed reference lives with its plan; on HLS every
        # segment asks with it. Before it runs out (90 s before, never in the plan's first half) the item restarts at its spot on a new
        # plan: a seek_reanchor replan of the same session, no new start, no stop; then progress and the picture go on past its end
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_st_ttl
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            Start-Sleep -Seconds ([Math]::Min(170, $sxTtl + 25))
            $sxSid = $sxP.Start.play_session
            $sxRe = @(S111-Reports 'NativeReplan' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and $_.operation -eq 'seek_reanchor' })
            $sxFirst = $sxRe | Select-Object -First 1
            $sxBefore = if ($sxFirst) { @(S111-Reports 'NativeProgress' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and [double]$_.t -le [double]$sxFirst.t }) | Select-Object -Last 1 }
            $sxGap = if ($sxFirst -and $sxBefore) { [Math]::Abs([double]$sxFirst.position - [double]$sxBefore.position) / 1e7 } else { -1 }
            $sxWhen = if ($sxFirst) { [double]$sxFirst.t - $sxP.At } else { -1 }
            S111-Check $sxCase "before the stream link ($sxTtl s) runs out, the item restarts at its spot on a new plan (a seek_reanchor replan of its session)" `
                ($sxRe.Count -ge 1 -and $sxWhen -gt 0 -and $sxWhen -lt $sxTtl -and $sxGap -ge 0 -and $sxGap -le 12) `
                ("{0} re-anchor(s); the first {1:N0} s into the play, {2:N1} s from the last progress before it" -f $sxRe.Count, $sxWhen, $sxGap)
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            $sxStops = @(S111-Reports 'NativeStop' $sxP.At)
            $sxLate = @(S111-Reports 'NativeProgress' ($sxP.At + $sxTtl + 2) | Where-Object { $_.play_session -eq $sxSid })
            $sxExpired = @(Get-Requests $sxP.At | Where-Object { $_.report.problem -eq 'st_expired' })
            $sxLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
            S111-Check $sxCase 'the play goes on past the first link''s end in the same session: progress, the picture, no expired link asked, no new start or stop' `
                ($sxLate.Count -ge 1 -and $sxLit -gt 20 -and $sxExpired.Count -eq 0 -and $sxStarts.Count -eq 1 -and $sxStops.Count -eq 0) `
                "progress after the first link's end $($sxLate.Count); $sxLit% lit; expired links asked $($sxExpired.Count); starts $($sxStarts.Count); stops $($sxStops.Count)"
            Shot 'silo111-link'
            Sx-Leave $sxP.At $sxSid
        }
    }
    'paused' {
        # 1.12.2 hotfix (docs\BRIDGE.md section 7, "A session Silo ended"; the owner's and a friend's bug, 6 Dec): Silo ends a play
        # session that stays paused too long (FAKESERVER_SILO native_paused_timeout, 410 playback_session_paused_timeout). The player
        # stays paused on its frame with no new session and nothing more sent for the ended one; Play opens one new session from the
        # spot and plays. (1.12.1 restarted it at once and played on, unwatched.) mpv read over its IPC pipe (then-keys-matrix.ps1)
        $sxTo = [int](Invoke-Server '/__harness/silo').native_paused_timeout
        $sxP = Sx-PlayFilm
        if ($sxP -and $sxP.Start) {
            $env:NIXIE_MATRIX_ONLY = 'helpers'
            . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-keys-matrix.ps1')
            $env:NIXIE_MATRIX_ONLY = $null
            KM-ConnectPipe
            $sxSid = $sxP.Start.play_session
            Start-Sleep -Seconds 6
            KM-SetPaused $true
            $sxSpot = KM-Num 'time-pos'
            S111-Check $sxCase 'K pauses the film' ((KM-Bool 'pause') -and $null -ne $sxSpot) "paused $(KM-Bool 'pause') at $sxSpot s"
            $sxEnd = Wait-Until { S111-Reports 'NativeEnded' $sxP.At | Where-Object { $_.play_session -eq $sxSid -and $_.why -eq 'paused' } | Select-Object -First 1 } -Seconds ($sxTo + 40) -PollMs 500
            $sx410 = Wait-Until { @(S111-Requests 'native-playback-progress' $sxP.At | Where-Object { $_.status -eq 410 }) | Select-Object -First 1 } -Seconds 15 -PollMs 300
            S111-Check $sxCase "Silo ends the paused session after its paused timeout ($sxTo s), and Nixie hears it (a progress answered 410)" ([bool]$sxEnd -and [bool]$sx410) `
                "ended: $(if ($sxEnd) { $sxEnd.why } else { 'no' }); 410 progress: $([bool]$sx410)"
            $sxHeard = if ($sx410) { [double]$sx410.t } else { Get-Epoch }
            Start-Sleep -Seconds 30
            $sxPos = KM-Num 'time-pos'
            $sxStarts = @(S111-Reports 'NativeStart' $sxP.At)
            $sxAfter = @(S111-Requests 'native-playback-progress' ($sxHeard + 1))   # before Play: none at all
            $sxLit = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
            S111-Check $sxCase '30 s after Silo ended it: still paused on the same frame, the picture shown, no new session, nothing more sent for the ended one' `
                ((KM-Bool 'pause') -and $null -ne $sxPos -and [Math]::Abs([double]$sxPos - [double]$sxSpot) -lt 0.5 -and $sxLit -gt 20 -and $sxStarts.Count -eq 1 -and $sxAfter.Count -eq 0 -and @(S111-Reports 'NativeStop' $sxP.At).Count -eq 0) `
                "paused $(KM-Bool 'pause'); at $sxPos s (paused at $sxSpot s); $sxLit% lit; starts $($sxStarts.Count); progress sent after: $($sxAfter.Count); stops $(@(S111-Reports 'NativeStop' $sxP.At).Count)"
            Shot 'silo-paused-out'
            $sxPlayAt = Get-Epoch
            KM-SetPaused $false
            $sxNew = Wait-Until { S111-Reports 'NativeStart' $sxPlayAt | Select-Object -First 1 } -Seconds 30 -PollMs 300
            $sxFrom = if ($sxNew) { [double]$sxNew.position / 1e7 } else { -1 }
            Start-Sleep -Seconds 8
            $sxPos2 = KM-Num 'time-pos'
            $sxNewProg = if ($sxNew) { @(S111-Reports 'NativeProgress' $sxPlayAt | Where-Object { $_.play_session -eq $sxNew.play_session -and -not $_.paused }) } else { @() }
            S111-Check $sxCase 'Play: one new session from the spot, and it plays (the time moves, progress for the new session)' `
                ([bool]$sxNew -and [Math]::Abs($sxFrom - [double]$sxSpot) -le 2 -and -not (KM-Bool 'pause') -and $null -ne $sxPos2 -and [double]$sxPos2 -gt [double]$sxSpot + 3 -and $sxNewProg.Count -ge 1 -and @(S111-Reports 'NativeStart' $sxPlayAt).Count -eq 1) `
                ("new start: {0}, from {1:N1} s (paused at {2} s); paused {3}; now at {4} s; its progress {5}" -f [bool]$sxNew, $sxFrom, $sxSpot, (KM-Bool 'pause'), $sxPos2, $sxNewProg.Count)
            if ($sxNew) { Sx-Leave $sxPlayAt $sxNew.play_session }
            $sxOld = @(S111-Reports 'NativeStop' $sxP.At | Where-Object { $_.play_session -eq $sxSid })
            S111-Check $sxCase 'no stop is sent for the session Silo ended' ($sxOld.Count -eq 0) "$($sxOld.Count) stop(s) of it"
        }
    }
    'refusal' {
        Sx-StepMovie
        $sxPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
        if ($sxPlay) { [void](Invoke-Element $sxPlay) }
        $sxBack = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back') } -Seconds 30 -PollMs 300
        $sxTexts = @(S111-Texts)
        $sxWhy = @($sxTexts | Where-Object { $_ -match "can.t (be )?play|isn.t playable|can.t play" })
        S111-Check $sxCase 'a film Silo can''t play says why in words and offers Go back' ([bool]$sxBack -and $sxWhy.Count -ge 1) "words: $($sxWhy | Select-Object -First 1)"
        S111-Check $sxCase 'no word on screen says Jellyfin' (-not @($sxTexts | Where-Object { $_ -match 'Jellyfin' }).Count) (@($sxTexts | Where-Object { $_ -match 'Jellyfin' }) -join ' | ')
        Shot 'silo111-refusal'
        if ($sxBack) { [void](Invoke-Element $sxBack); S111-Check $sxCase 'Go back returns to the film''s page' ([bool](Wait-ItemPage $fixture.movie.name)) }
    }
    'upgrade' {
        [void](S111-Modes @{ native_upgrade = 426 })
        Key 0x52   # R: read again
        Start-Sleep -Seconds 5
        $sxTexts = @(S111-Texts)
        $sxWords = @($sxTexts | Where-Object { $_ -match 'update Nixie|Update Nixie|newer Nixie' })
        S111-Check $sxCase 'Silo''s 426 client_upgrade_required: Nixie asks to be updated, in words, never "Jellyfin"' ($sxWords.Count -ge 1 -and -not @($sxTexts | Where-Object { $_ -match 'Jellyfin' }).Count) "words: $($sxWords | Select-Object -First 1)"
        Shot 'silo111-upgrade'
        [void](S111-Modes @{ native_upgrade = 0 })
    }
    'burst' {
        [void](S111-Modes @{ native_burst = @{ count = 2; retry_after = 3; match = '^/catalog' } })
        $sxAt = Get-Mark
        Open-Library $fixture.movie.library
        $sxCard = Wait-Until { Sx-AnyCard } -Seconds 40 -PollMs 300   # (S10) the first screen's titles (the showcase film sorts under Q)
        $sxB = (S111-Native).burst
        S111-Check $sxCase 'two 429s with Retry-After 3 s: the library shows once they''re past, no request came early' ([bool]$sxCard -and [int]$sxB.sent -eq 2 -and [int]$sxB.early -eq 0) `
            "sent $($sxB.sent), early $($sxB.early), left $($sxB.left)"
        Shot 'silo111-burst'
        [void](S111-Modes @{ native_burst = $null })
    }
    'images' {
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_art_ttl
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds ($sxTtl + [Math]::Ceiling($sxTtl / 8) + 2)   # every URL Home was given has expired
        $sxAt = Get-Mark
        Open-Library $fixture.movie.library
        Start-Sleep -Seconds 3
        Open-Nav 'Home'
        Start-Sleep -Seconds 6
        $sxArt = @(Get-Requests $sxAt | Where-Object { $_.route -eq 'native-artwork' })
        $sxExpired = @($sxArt | Where-Object { $_.report.problem -eq 'artwork_expired' } | ForEach-Object { $_.path } | Sort-Object -Unique)
        $sxServed = @($sxArt | Where-Object { $_.status -eq 200 } | ForEach-Object { $_.path } | Sort-Object -Unique)
        $sxBroken = @($sxExpired | Where-Object { $sxServed -notcontains $_ })
        S111-Check $sxCase "artwork past its signature's life is read again with a new one, none left broken" ($sxServed.Count -ge 1 -and $sxBroken.Count -eq 0) `
            "served $($sxServed.Count) picture(s); expired answers for $($sxExpired.Count), never served again: $($sxBroken.Count)"
        Shot 'silo111-images'
    }
    'images-saved' {
        # (S9) Home with its pictures; every signature it was given expires; a restart: the saved Home's cards show the same pictures at
        # once, drawn from Nixie's own cache (no expired link asked, nothing broken)
        $sxTtl = [int](Invoke-Server '/__harness/silo').native_art_ttl
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds 8                                             # the pictures in view arrive
        $sxCards = Sx-Cards
        Shot 'silo111-images-saved-before'
        $sxBefore = Sx-Art $sxCards $shots['silo111-images-saved-before']
        $sxArtOnes = @($sxBefore.Keys | Where-Object { $sxBefore[$_] -and $sxBefore[$_].Share -ge 0.3 })
        S111-Check $sxCase 'Home shows cards with their pictures before the restart' ($sxArtOnes.Count -ge 2) `
            ("{0} card(s) in view, {1} with a picture: {2}" -f $sxCards.Count, $sxArtOnes.Count, (($sxBefore.Keys | ForEach-Object { "$($_.Split(',')[0])=$($sxBefore[$_].Share)" }) -join '; '))
        Start-Sleep -Seconds ($sxTtl + [Math]::Ceiling($sxTtl / 8) + 2)   # every URL Home was given has expired
        # Silo's Home and catalog answers held 20 s across the restart: no fresh link can arrive, so the cards are the saved Home's own
        # (a fast server's fresh read would repaint them within a second and hide a saved page with no pictures)
        [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @(, @('^/api/v2/(home|catalog)', 20000)) })
        Step-Close 'restart'
        $sxAgain = Get-Mark
        $script:navPane = $null
        Start-App 'restart_window_ms'
        $sxShell = Wait-Until { $sxP = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($sxP -and ([OffscreenUi]::NavItem($sxP, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $sxP } } -Seconds 90 -PollMs 200
        if ($sxShell) { $script:navPane = $sxShell; $script:page = 'home' }
        S111-Check "$sxCase, restart" 'Home opens with its rows' ([bool]$sxShell -and [bool](Sx-HomeRows))
        Start-Sleep -Seconds 4
        $sxCards2 = Sx-Cards
        Shot 'silo111-images-saved-after'
        $sxHeld = @(Get-Requests $sxAgain | Where-Object { $_.path -match '^/api/v2/(home|catalog)' -and $_.status -eq 200 })
        [void](Invoke-Server '/__harness/latency' 'POST' @{ default = 0; rules = @() })
        S111-Check "$sxCase, restart" 'the shot is the saved Home alone (no Home or catalog answer had come)' ($sxHeld.Count -eq 0) "$($sxHeld.Count) answered"
        $sxAfter = Sx-Art $sxCards2 $shots['silo111-images-saved-after']
        # the same card, the same picture: in colour as before, and the same colours (within a little: the glass over it)
        $sxSame = @($sxArtOnes | Where-Object {
            $sxB = $sxBefore[$_]; $sxA = $sxAfter[$_]
            $sxA -and $sxA.Share -ge 0.6 * $sxB.Share -and ([Math]::Abs($sxA.R - $sxB.R) + [Math]::Abs($sxA.G - $sxB.G) + [Math]::Abs($sxA.B - $sxB.B)) -le 60 })
        $sxMissing = @($sxArtOnes | Where-Object { $sxSame -notcontains $_ } | ForEach-Object { "$($_.Split(',')[0])=$(if ($sxAfter[$_]) { $sxAfter[$_].Share } else { 'not in view' })" })
        S111-Check "$sxCase, restart" 'the saved Home shows each card''s picture again, past every signature''s life (none broken, none blank)' `
            ($sxArtOnes.Count -ge 2 -and $sxMissing.Count -eq 0) "$($sxSame.Count) of $($sxArtOnes.Count) the same; not: $($sxMissing -join '; ')"
        $sxArt = @(Get-Requests $sxAgain | Where-Object { $_.route -eq 'native-artwork' })
        $sxRefused = @($sxArt | Where-Object { $_.status -ne 200 })
        S111-Check "$sxCase, restart" 'no expired or unsigned picture link asked (the cache by stable address; links signed again)' ($sxRefused.Count -eq 0) `
            "$($sxArt.Count) picture request(s) since the restart, $($sxRefused.Count) refused: $((@($sxRefused | ForEach-Object { $_.report.problem }) | Sort-Object -Unique) -join ', ')"
    }
    'images-outside' {
        # 1.12.1 (the owner's 1.12.0 Home, every poster blank): a real Silo that doesn't proxy its pictures hands them out UNSIGNED, an
        # item's as TMDb's or TVDB's own address on their host (FAKESERVER_SILO native_art_host outside: the fake's second port), a
        # collection's root-relative on Silo's own. Home's cards and the Movies library's cards show their pictures; every picture asked
        # of the other host went as it was given (no token, cookie or Silo header) and was answered (1.12.0 asked none: it took each for a
        # saved address and read its item again instead; the Core tests count those reads, which the fake's sign-in reads would hide here)
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds 8                                             # the pictures in view arrive
        foreach ($sxWhere in 'Home', 'Movies') {
            if ($sxWhere -eq 'Movies') {
                Open-Library $fixture.movie.library
                [void](Wait-Until { Sx-AnyCard } -Seconds 30 -PollMs 250)
                Start-Sleep -Seconds 8
            }
            $sxCards = Sx-Cards
            $sxShot = "silo111-images-outside-$($sxWhere.ToLowerInvariant())"
            Shot $sxShot
            $sxArt = Sx-Art $sxCards $shots[$sxShot]
            $sxWith = @($sxArt.Keys | Where-Object { $sxArt[$_] -and $sxArt[$_].Share -ge 0.3 })
            S111-Check $sxCase "$sxWhere's cards show their pictures, given unsigned on another host (every card in view has pixels)" `
                ($sxCards.Count -ge 3 -and $sxWith.Count -eq $sxCards.Count) `
                ("{0} card(s) in view, {1} with a picture: {2}" -f $sxCards.Count, $sxWith.Count, (($sxArt.Keys | ForEach-Object { "$($_.Split(',')[0])=$(if ($sxArt[$_]) { $sxArt[$_].Share } else { 'none' })" }) -join '; '))
        }
        $sxOut = @(Get-Requests $sxStart | Where-Object { $_.route -eq 'outside-art' })
        $sxCarried = @($sxOut | Where-Object { @($_.credentials).Count -gt 0 })
        $sxBad = @($sxOut | Where-Object { [int]$_.status -ne 200 })
        $sxHosts = (@($sxOut | ForEach-Object { [string]$_.host }) | Sort-Object -Unique) -join ', '
        $sxNames = (@($sxCarried | ForEach-Object { @($_.credentials) }) | Sort-Object -Unique) -join ', '
        S111-Check $sxCase 'the pictures were asked of the other host as Silo gave them: no token, cookie or Silo header, every one answered' `
            ($sxOut.Count -ge 6 -and $sxCarried.Count -eq 0 -and $sxBad.Count -eq 0) `
            ("{0} request(s) to {1}; with a credential header: {2} ({3}); not answered 200: {4}" -f $sxOut.Count, $sxHosts, $sxCarried.Count, $sxNames, $sxBad.Count)
        # 1.12.2 (the 1.12.1 review's nit): each says Nixie's own User-Agent (1.12.1 sent none)
        $sxAgents = (@($sxOut | ForEach-Object { "$($_.ua)" }) | Sort-Object -Unique) -join '; '
        S111-Check $sxCase 'each picture request to the other host said Nixie''s own User-Agent' `
            ($sxOut.Count -ge 1 -and @($sxOut | Where-Object { "$($_.ua)" -notmatch '^Nixie/\S+ \(' }).Count -eq 0) "User-Agent(s): $(if ($sxAgents) { $sxAgents } else { 'none' })"
    }
    'images-heroes' {
        S111-Check $sxCase 'Home shows its rows' ([bool](Sx-HomeRows))
        Start-Sleep -Seconds 6                                             # the hero's first backdrop arrives and fades in
        $sxHome = @(Sx-Pictures)
        S111-Check $sxCase "the app said how its pictures are drawn (the dev build's hook)" ($sxHome.Count -ge 1) (Sx-Said $sxHome)
        $sxHero = @($sxHome | Where-Object { $_.Owner -eq 'HomeHero' })
        S111-Check $sxCase "Home's hero shows its backdrop, faded in to opaque (ImageOpened of a bitmap filled after it was attached)" `
            (@(Sx-Drawn $sxHero 'HomeHero' @('BackdropTop', 'BackdropBottom')).Count -ge 1) (Sx-Said $sxHero)
        if (@($sxHero | Where-Object { $_.Name -eq 'Logo' })) {
            S111-Check $sxCase "Home's hero's logo is drawn" (@(Sx-Drawn $sxHero 'HomeHero' @('Logo')).Count -ge 1) (Sx-Said $sxHero)
        }
        Shot 'silo111-images-heroes-home'
        # the item the hero shows, by its More info: its page's hero (ItemHero, as a film page's)
        $sxMore = Find-Ui -Name 'More info about ' -Type 'Button' -Contains
        $sxTitle = if ($sxMore) { $sxMore.Current.Name -replace '^More info about ', '' } else { '' }
        if ($sxMore) { [void](Invoke-Element $sxMore) }
        # the page is in when its hero is (the hook's report), its backdrop given 3 s more to arrive
        $sxItem = @()
        for ($sxTry = 0; $sxTry -lt 20 -and $sxItem.Count -eq 0; $sxTry++) {
            Start-Sleep -Seconds 1
            $sxItem = @(@(Sx-Pictures) | Where-Object { $_.Owner -eq 'ItemHero' })
        }
        S111-Check $sxCase "the hero's More info opens its item's page" ([bool]$sxMore -and $sxItem.Count -ge 1) "the hero showed '$sxTitle' when its button was found (it turns its slides)"
        if ($sxItem.Count) { $script:page = 'item' }
        Start-Sleep -Seconds 3
        $sxItem = @(@(Sx-Pictures) | Where-Object { $_.Owner -eq 'ItemHero' })
        S111-Check $sxCase "the item page's hero shows its backdrop, opaque" (@(Sx-Drawn $sxItem 'ItemHero' @('BackdropImage')).Count -ge 1) (Sx-Said $sxItem)
        if (@($sxItem | Where-Object { $_.Name -eq 'LogoImage' })) {
            S111-Check $sxCase "the item page's logo is drawn" (@(Sx-Drawn $sxItem 'ItemHero' @('LogoImage')).Count -ge 1) (Sx-Said $sxItem)
        }
        Shot 'silo111-images-heroes-item'
    }
    'hide' {
        # 1.12 (B8): "Hide show from Continue watching and Next up" on a Next up entry and on a Continue watching one, in the job's theme
        # (Sx-HideCase): its menu entry says what Silo's hide does (its help text the rest); chosen, every entry of the show leaves Home at
        # once, the notice says the whole effect, one native dismissal (PUT), nothing else written, the keyboard kept on Home's entries, no
        # page opened; the notice's Undo puts the entry back with the dismissal's DELETE (and the keyboard with it, from the notice)
        $sxShow = $fixture.series.name
        $sxSid = Sx-Cid $sxShow 'series'
        $sxFirst = if ($sxSid) { (Sx-WebRead "/api/v2/catalog/items/$sxSid`?image_size=small").play_content_id }
        S111-Check $sxCase 'the fake names the showcase show and its first episode' ([bool]$sxFirst) "$sxShow"
        # its first episode watched (as Silo's web app would), so its second is up next; Home asked again (R)
        [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxFirst; played = $true } })
        # 1.12.3: Continue watching's first card is Editorial's hero, with no Hide (as an under-way hero's): another show's
        # episode under way (not the first two, which the continue case reads) marked watched after it, so its next episode is first
        $sxCwSec = @((Sx-WebRead '/api/v2/home/sections?image_size=small').sections | Where-Object { $_.section_type -eq 'continue_watching' })[0]
        $sxDecoy = if ($sxCwSec) {
            @((Sx-WebRead "/api/v2/home/sections/$($sxCwSec.id)/items?image_size=small").items | Where-Object { $_.item_source -eq 'in_progress' }) |
                Select-Object -Skip 2 | Where-Object { $_.type -eq 'episode' -and $_.series_title -and $_.series_title -ne $sxShow } | Select-Object -First 1
        }
        S111-Check $sxCase 'a later mark on another show under way (so the showcase show is not the first card)' ([bool]$sxDecoy) "$($sxDecoy.series_title)"
        if ($sxDecoy) { [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = [string]$sxDecoy.content_id; played = $true } }) }
        [void](Sx-HomeRows)
        Key 0x52
        # 1.12.2: SX_HIDE_PARTS picks parts (default all: nextup,continue,pad,two), for a rerun of one
        $sxParts = @(if ($env:SX_HIDE_PARTS) { $env:SX_HIDE_PARTS -split ',' | ForEach-Object { $_.Trim() } } else { 'nextup', 'continue', 'pad', 'two' })
        # Next up, its Undo by the keyboard on the notice; then a Continue watching episode's, its Undo invoked (as a click)
        if ($sxParts -contains 'nextup') { Sx-HideCase $sxShow 'next_up' $true 'nextup' }
        if ($sxParts -contains 'continue') {
            $sxUnder = Sx-UnderWay
            S111-Check $sxCase 'the fake has a show under way past the first in Continue watching' ([bool]$sxUnder) "$sxUnder"
            if ($sxUnder) { Sx-HideCase $sxUnder 'continue_watching' $false 'continue' }
        }
        # 1.12 (the 1.12 bug hunt, BH-112-M2, m2, m9): the gamepad only (Y; D-pad Down into the notice, Up back, Down and A), and two
        # notices (Home's hide, then a film taken off the watchlist from Home's row): apart, Ctrl+Z the newer's, Y the older's
        if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\chord-keys.ps1') }
        if ($sxParts -contains 'pad') { Sx-HidePad $sxShow 'pad' }
        if ($sxParts -contains 'two') { Sx-TwoNotices $sxShow $fixture.movie.name }
        if ($sxFirst) { [void](Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = $sxFirst; played = $false } }) }
    }
    'collections-order' {
        # 1.12 (the bug hunt's m8: the fake answered collections/server 404, so this never ran): Collections' "The server's collections"
        # row in Silo's own order, as Silo's apps show it: the server's collections in the order its owner set (the fake's isn't the
        # names'), then the profile's own in the profile's order; never sorted by name
        $sxServer = @(@((Sx-WebRead '/api/v2/collections/server').libraries) | ForEach-Object { @($_.collections) } | ForEach-Object { [string]$_.title })
        $sxOwn = @(@((Sx-WebRead '/api/v2/collections').items) | ForEach-Object { [string]$_.name })
        $sxNamed = [string[]]@($sxServer)
        [Array]::Sort($sxNamed, [StringComparer]::OrdinalIgnoreCase)
        S111-Check $sxCase "the fake lists the server's collections (collections/server) in an owner's order that isn't the names'" `
            ($sxServer.Count -ge 3 -and ($sxServer -join '|') -ne ($sxNamed -join '|')) ($sxServer -join '; ')
        $sxWant = @($sxServer) + @($sxOwn)
        Open-Nav 'Collections'
        [void](Wait-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo -Seconds 20)
        $sxRow = "The server's collections"
        $sxNeed = [Math]::Min(4, $sxWant.Count)
        # 1.16: the page opens on Tonight's pick and its rows, so the server's collections lie a screen or more down: scroll to them
        foreach ($sxPct in 0, 25, 50, 75, 100) {
            [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $sxPct); Start-Sleep -Milliseconds 700
            if (@(Sx-RowTileNames $sxRow).Count -ge $sxNeed) { break }
        }
        $sxShown = @(Wait-Until { $sxT = @(Sx-RowTileNames $sxRow); if ($sxT.Count -ge $sxNeed) { $sxT } } -Seconds 30 -PollMs 300)
        $sxExpect = @($sxWant | Select-Object -First $sxShown.Count)
        S111-Check $sxCase "Collections' row '$sxRow' shows Silo's collections in Silo's own order (the server's in its owner's order, then the profile's)" `
            ($sxNeed -ge 1 -and $sxShown.Count -ge $sxNeed -and ($sxShown -join '|') -eq ($sxExpect -join '|')) `
            ("shown: {0}; Silo's: {1}" -f ($sxShown -join '; '), ($sxWant -join '; '))
        $sxRead = @(S111-Requests 'native-collections-server' $sxStart | Where-Object { [int]$_.status -eq 200 })
        S111-Check $sxCase "the app read Silo's collections/server, answered" ($sxRead.Count -ge 1) "$($sxRead.Count) read(s) answered 200"
        Shot 'silo112-collections-order'
    }
    'cw-own' {
        # 1.12.3 (has_more): Continue watching's section set to its own limit (FAKESERVER_SILO native_continue_limit 20): Silo sends its
        # first 20 cards with item_limit 20, total_count 20 and no has_more (the QA server, 2026-12-08). Home reads on past them
        # (catalog?source=section from 20), so a show whose next episode is past the section's first 20 is on Home. 1.11 to 1.12.2 read on
        # only on has_more: Continue watching and Next up together stopped at those 20
        $sxSections = Sx-WebRead '/api/v2/home/sections?image_size=small'
        $sxCwId = @(@($sxSections.sections) | Where-Object { $_.section_type -eq 'continue_watching' } | ForEach-Object { [string]$_.id })[0]
        $sxOwn = if ($sxCwId) { Sx-WebRead "/api/v2/home/sections/$sxCwId/items?image_size=small&item_limit=100" }
        S111-Check $sxCase 'the fake answers Continue watching cut at its own limit as Silo does: 20 cards, item_limit 20, total_count 20, no has_more' `
            ($sxOwn -and @($sxOwn.items).Count -eq 20 -and [int]$sxOwn.item_limit -eq 20 -and [int]$sxOwn.total_count -eq 20 -and -not $sxOwn.has_more) `
            $(if ($sxOwn) { "$(@($sxOwn.items).Count) cards, item_limit $($sxOwn.item_limit), total_count $($sxOwn.total_count), has_more $(if ($sxOwn.has_more) { 'sent' } else { 'not sent' })" } else { 'no section' })
        $sxAll = if ($sxCwId) { @((Sx-WebRead "/api/v2/catalog?source=section&scope=home&section_id=$sxCwId&limit=100&image_size=small").items) } else { @() }
        $sxPast = @($sxAll | Select-Object -Skip 20 | Where-Object { $_.item_source -eq 'next_up' -and $_.series_title } | ForEach-Object { [string]$_.series_title }) | Select-Object -First 1
        S111-Check $sxCase 'the fake has a show whose next episode is past the section''s first 20' ([bool]$sxPast) "$(@($sxAll).Count) cards in the section; $sxPast"
        [void](Sx-HomeRows)
        if ($sxPast) {
            $sxAt = Sx-FindEntry $sxPast
            S111-Check $sxCase 'Home shows the next episode of a show past the section''s own limit (read on with no has_more)' ([bool]$sxAt) `
                $(if ($sxAt) { [string]$sxAt.Cached.Name } else { "$sxPast is not on Home" })
        }
        $sxMore = @(S111-Requests 'native-catalog-section' $sxStart | Where-Object { [int]$_.status -eq 200 -and @($_.query.seek)[0] -eq '20' })
        S111-Check $sxCase 'the app read the section on from where its 20 ended (catalog?source=section&seek=20), answered' ($sxMore.Count -ge 1) "$($sxMore.Count) read(s)"
        Shot 'silo1122-cw-own'
    }
    default { S111-Check $sxCase 'GATE_SILO111 names a case' $false "'$sxCase'" }
}

[void](Test-SiloZeroCompat $sxCase)
