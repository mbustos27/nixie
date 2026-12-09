# The basics gate (Nixie 1.13, the qol stream: the quality-of-life batch, briefs\qol-pass-2026-12-07.md): #2 the countdown's way out,
# #4 Back from far down, #8 and #27 a season's menu and counts and a list row's menu, and the short way up to a library's toolbar. Against
# the fake server only (its Jellyfin profile); never a real server nor the local Silo QA server. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'qol-countdown'; Class = 6; Owner = 'qol113'
        What = 'Near the end of an episode, during the Next episode countdown, in a window and in full screen: Esc, then a gamepad''s B, stops it: the prompt stays named Next episode with no count, Keep watching goes, the player stays (in full screen still), and 14 s on the same episode still plays; Shift+N during the countdown plays the next episode at once'
        Kind = 'then'; Then = 'tools\gate\checks\6-qol-countdown.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Themes = @('Classic', 'Cinematic'); Sizes = 'none'; Dev = $true; Minutes = 10
        Fails173 = 'new in 1.13 (the qol stream): the base build (de8acc54), Classic, 2026-12-09: 20/31, Esc and B left the countdown running (in full screen they left it) and the pill had no Play now'
    }
    @{
        Id = 'qol-menus'; Class = 4; Owner = 'qol113'
        What = 'In every theme, the big series (seasons of 13): a season not shown says "0 of 13 watched" (Editorial: Not started) in its Narrator name; its own menu (the menu key) has Mark as watched and no Play; Mark as watched marks that season on the server, its name says all of it is watched, and nothing else happens (the page and the season shown stay, no other title marked, the menu closed); Mark as unwatched takes it back. On Season 1''s own page (not on Silo), Season 2 marked from its button''s menu: its button says so at once, keeps the keyboard (on the series page too), and its menu then offers Mark as unwatched, which takes it back (the review of the qol stream, Major 1 and Minor 5). Movies in List view (Classic, Drive-in, Cinematic): the film''s row has the card''s menu, its Mark as watched marks the film alone and the row says so, Movies staying in List view'
        Kind = 'then'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_QOL = 'menus'; FAKESERVER_BIG_SERIES = '3x13' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 9
        Fails173 = 'new in 1.13 (the qol stream): the base build (de8acc54), Classic, 2026-12-09: 9/16, a season''s button had no menu and no count, and a list row had no menu'
    }
    @{
        Id = 'qol-menus-silo'; Class = 4; Owner = 'qol113'
        What = 'On a native Silo server (Classic, Editorial): the big series opened by search; a season not shown says how much of it is watched; its menu has Mark as watched and no Play; Mark as watched marks it and nothing else happens; Mark as unwatched takes it back; one POST and one DELETE of Silo''s own watched/season-... mark; no "Jellyfin" on the page; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; GATE_QOL = 'menus'; FAKESERVER_BIG_SERIES = '3x13' }
        Themes = @('Classic', 'Editorial'); Sizes = 'none'; Dev = $false; Minutes = 8
        Fails173 = 'new in 1.13 (the qol stream): as qol-menus, on Silo'
    }
    @{
        Id = 'qol-reach'; Class = 4; Owner = 'qol113'
        What = 'In Classic, Drive-in and Editorial at 1920 x 1080 (the short way up): from Movies'' grid the D-pad''s Up reaches a section in at most 4 presses, one more Up is Sort, and Right along the toolbar reaches Filter and View; Editorial: Right past the last section goes on to the genres, and Up from a genre is Sort; the walk opens nothing. (Cinematic''s header line has its own way, clicks-reach)'
        Kind = 'then'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_QOL = 'reach' }
        Themes = @('Classic', 'DriveIn', 'Editorial'); Sizes = 'none'; Dev = $false; Minutes = 6
        Fails173 = 'new in 1.13 (the qol stream): on the base Up from a section went to the top bar (Classic and Drive-in reached Sort only Right along a dozen sections, round, Left and Up; Editorial never); the base build, Classic, 2026-12-09: 8/10, one more Up was the top bar''s Back'
    }
    @{
        Id = 'qol-far'; Class = 4; Owner = 'qol113'
        What = 'In every theme: Back from a card at the end of Movies (End, then Left twice) gives the same card the keyboard, on screen, within 3 s; and Back from a card of Home''s lowest row the same'
        Kind = 'then'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_QOL = 'far' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 6
        Fails173 = 'new in 1.13 (the qol stream): #4 was already built (1.7.5''s Back, the back row''s library and home cells); this row adds the far end of a library and Home''s lowest row'
    }
    @{
        Id = 'qol-search'; Class = 4; Owner = 'qol113'
        What = 'Recent searches (#11): a search run, then Back: the search box given the keyboard opens no list by itself; Down in the empty box lists "Recent search: sunny" then "Clear recent searches"; Down and Enter on the search opens its results again; "sunn" typed and emptied before its answer came (held 3 s): Down lists the recent searches and the late answer never replaces them (the review of the qol stream, Minor 3); Up and Enter on Clear empties them (the list shuts, the box stays empty with the keyboard, Home stays), and Down then opens nothing'
        Kind = 'then'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_QOL = 'search'; FAKESERVER_SEARCH = 'sunny' }
        Themes = @('Classic', 'Editorial'); Sizes = 'none'; Dev = $false; Minutes = 5
        Fails173 = 'new in 1.13 (the qol stream): the base build (de8acc54), Classic, 2026-12-09: 9/11, Down in the empty box opened nothing'
    }
    @{
        Id = 'qol-search-silo'; Class = 4; Owner = 'qol113'
        What = 'On a native Silo server (Classic): as qol-search (the recent search listed and searched again, Clear empties them), and no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; GATE_QOL = 'search'; FAKESERVER_SEARCH = 'sunny' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $false; Minutes = 5
        Fails173 = 'new in 1.13 (the qol stream): as qol-search, on Silo'
    }
    @{
        Id = 'qol-settings'; Class = 7; Owner = 'qol113'
        What = 'Find a setting (#14): Settings (Ctrl+,) has the box; "countdown" leaves the Next episode countdown and hides Glass; words nothing has say "No settings match"; Esc empties the box and every setting shows again; "accent" finds Accent color and "double-click" In the player''s double-click switch, the rest hidden (the 1.13 integration); left with words in it and opened again, the box is empty and every setting shown. The review of the qol stream (Minor 2): "player" found, Windows Media Player picked, the box emptied: the mpv-only cards stay hidden (mpv picked again: back); "countdown" typed while the playback preferences load (held 8 s) finds nothing yet; once in, the countdown shows, "No settings match" goes, the languages stay hidden'
        Kind = 'then'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_QOL = 'settings' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $false; Minutes = 5
        Fails173 = 'new in 1.13 (the qol stream): the base build (de8acc54), Classic, 2026-12-09: 6/7, Settings has no Find a setting'
    }
    @{
        Id = 'qol-hints'; Class = 4; Owner = 'qol113'
        What = 'Gamepad hints (#21): on Home a gamepad''s D-pad shows the footer''s hints (A Select, Y Search, Menu More options) on screen, none before; a keyboard key hides them, the gamepad shows them again; Classic, 1280 x 800, Home''s notice up (a Continue watching card removed): they add X Undo and sit above the notice, clear of its Undo, and X undoes it and they drop the X; on a film''s page B Back is among them'
        Kind = 'then'; Then = 'tools\gate\checks\4-qol113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_QOL = 'hints' }
        Themes = @('Classic', 'DriveIn'); Sizes = 'none'; Dev = $false; Minutes = 4
        Fails173 = 'new in 1.13 (the qol stream): the base build (de8acc54), Classic, 2026-12-09: 8/13, no hints; a build without the lift above notices: 11/13'
    }
) }
