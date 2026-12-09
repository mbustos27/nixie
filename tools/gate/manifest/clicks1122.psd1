# The basics gate (Nixie 1.12.2, "fewer clicks", stream clicks): F1, a Continue watching entry plays on a press, and F2, a gamepad's B is
# Back everywhere and its Y is search. Against the fake server only (its Jellyfin profile, and its silo-native profile for F1 on Silo);
# never a real server nor the local Silo QA server. The jobs' cases are in checks\4-clicks.ps1 (GATE_CLICKS). Its own file, so no other
# stream writes it.
@{ Checks = @(
    @{
        Id = 'clicks-resume'; Class = 4; Owner = 'clicks1122'
        What = 'In every theme, the film''s Continue watching entry (Classic''s and Drive-in''s card, Cinematic''s still, Editorial''s Up next line; a newer title leads the row, as heroes leave the newest out) plays at once on a press, from the saved spot the server holds (within 30 s after it), no page between: by a click''s way (Invoke), by Enter with the keyboard put on it right after Home showed, and by a gamepad''s A; the Back key leaves, one stop. Its help text says what the press does (Resume or Play the film); its menu has "Details" first and no Play, and Details opens the film''s page, nothing played; Enter on Up next''s entry (the next episode) still opens its page, nothing played'
        Kind = 'then'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_CLICKS = 'resume' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 10
        Fails173 = 'revert-run on 1.12.1 (the release package, Classic; 9 of 20 fail): a click, Enter and A on the entry each open the film''s page, nothing played (saved at 240 s, so no stop on Back); no help text; the menu''s first entry is Play, with no Details'
    }
    @{
        Id = 'clicks-resume-silo'; Class = 4; Owner = 'clicks1122'
        What = 'On a native Silo server, in every theme: as clicks-resume (the press plays from the saved spot, natively: NativeStart at it; Narrator''s help text; Details first; Up next opens its page), and a press on a title Silo can''t play (a terminal decision) says why in words with Go back, never "Jellyfin", Go back returning to Home; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; GATE_CLICKS = 'resume' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 12
        Fails173 = 'as clicks-resume (the press opens the page on 1.12.1); not revert-run on Silo'
    }
    @{
        Id = 'clicks-pad'; Class = 4; Owner = 'clicks1122'
        What = 'In every theme, on Movies, a gamepad only: B on a card''s open menu and on the open Account menu closes it, the page staying (the keyboard back on the card); Y puts the keyboard in the search box and B takes it back to the card it came from; typed into, the suggestions close on the first B (the keyboard staying in the box) and the keyboard goes back to the card on the second; a search run, B goes back to Movies; B on the film''s page right after it opened goes back to Movies; a held B goes back once (Movies, never Home); B in the player steps back one thing, or leaves as its Back button with the bars up and the keyboard on the player (1.12.5, PlayerEscape.ForPad: still playing with no stop, or the film''s page with one Stopped); Editorial: B closes a poster''s details in place first'
        Kind = 'then'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_CLICKS = 'pad' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 12
        Fails173 = 'revert-run on 1.12.1 (the release package, Classic; 7 of 17 fail): Y does nothing (the keyboard stays on the card), so both suggestions cases and the search''s B fail; B on the film''s page, right after it opened, and a held B do nothing (no Back); B on menus and in the player passed there too (B was already Esc). Its player check failed there as well, measured after the bar had faded: it now looks right after B'
    }
    @{
        Id = 'clicks-double'; Class = 4; Owner = 'clicks1122'
        What = 'In every theme (the Cinematic bug hunt''s F6): a quick double press, Enter or a gamepad''s A, 60 or 200 ms apart, on Movies'' card of the film opens its page, which stays (never back at once, never the film playing), the keyboard on its Play, and one Back returns to the card (Editorial''s poster opens its details in place: not tried); on the film''s Continue watching entry (F1) it plays the film once, nothing else, and the player stays'
        Kind = 'then'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_CLICKS = 'double' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'revert-run on 1.12.1 (the release package, Classic, run as not Dev; 8 of 15 fail): Enter 60 ms and A 60 and 200 ms apart opened the page and went straight back (the keyboard on the card); Enter 200 ms apart played the film (3 starts); the Continue watching entry opens its page there (F1), so its cases fail as such. Dev: whether the player stays is seen by waking its bar with the pointer hook'
    }
    @{
        Id = 'clicks-reach'; Class = 4; Owner = 'clicks1122'
        What = 'In every theme (the Cinematic bug hunt''s F8; Cinematic alone until 1.13''s qol stream gave the others a short way up), at 1920 x 1080: from Movies'' grid the D-pad alone reaches a section (All), Sort, Filter and View: Up, then Right along what Up reached (past a dozen Made by Nixie sections, then from the last one to the toolbar; the details count the presses), and Up from the grid''s right-hand cards; after that walk, Up from the A to Z reaches the section shown (All), though the walk left the sections'' one tab stop on the last section it passed; the walk opens nothing (Editorial: Right along the sections goes on through the genres to More filters, and Up from there reaches the toolbar). 1.12.3 counted the other themes'' walk without passing it: Classic and Drive-in reached Sort in about 20 presses, Editorial''s toolbar and genre chips not at all; qol-reach (manifest\qol113.psd1) passes their short way'
        Kind = 'then'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_CLICKS = 'reach' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 8
        Fails173 = 'revert-run on 1.12.1 (the release package, Cinematic; 2 of 8 fail): the walk never reaches a section, Sort, Filter or View (Up goes from the grid to the A to Z, the stage''s Play and the top bar''s Home), and Up from the A to Z goes to the stage''s Play; on 1.12.3 before the tab strip''s fix (CinematicTabStrip.FocusSelected), 1 of 9 fails: after the walk along the sections, Up from the A to Z goes to the stage''s Play'
    }
    @{
        Id = 'clicks-kept'; Class = 4; Owner = 'clicks1122'
        What = 'In every theme (1.12.3, the restart sweep): Movies sorted by Date added (Sort, then its menu, by a click''s way: UI Automation''s Invoke, so the release package runs it) and turned to oldest first (Enter on the direction button), its view changed (the View menu: Large posters, then List where the theme offers it), and See all of the server''s collections turned Z to A (Space on its direction button); then Nixie closed and started again on the same data folder (the remembered sign-in): Movies opened anew says the same sort (Sort''s Narrator name and words, the direction button''s name) and the same view, and the See all grid still runs Z to A'
        Kind = 'then'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_CLICKS = 'kept'; FAKESERVER_COLLECTIONS = '1'; FAKESERVER_COLLIDE = '1' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 8
        Fails173 = 'revert-run on 1.12.1 (the release package, Classic; 2 of 13 fail): after the restart Movies opens Title A to Z (Sort "Title, A to Z, Sort", the direction "A to Z, switch to Z to A") and See all of the server''s collections runs A to Z again; the view (List) was kept there too (since 1.4.0), so that check passes on both'
    }
    @{
        Id = 'clicks-keptbig'; Class = 4; Owner = 'clicks1122'
        What = 'In Classic and Cinematic, at real scale (the Archive, 152,800 films, its pages coming for about a minute; 1.12.3, the review''s Major): Date added picked once by Sort and its menu (newest first, kept), then the Archive opened anew from Home: Sort says Date added, newest first; its pages still come after the grid shows, asked of the server in that sort (the fake''s log); the first card in view is the newest title as the server orders it, and stays the first while the pages come (none lands above it); the keyboard the arrival put on it stays on it, in view; Right moves it to the next card in view, and Enter opens that card''s own page'
        Kind = 'then'; Then = 'tools\gate\checks\4-clicks.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ GATE_CLICKS = 'keptbig'; FAKESERVER_BIG_LIBRARY = '152800' }
        Themes = @('Classic', 'Cinematic'); Sizes = 'none'; Dev = $false; Minutes = 15
        Fails173 = 'run on 1.12.3 before the fix (this branch''s build, Classic; 6 of 15 fail): the first card in view was a title A to Z (The Archive and the Archive 2), not the newest; newer titles landed above it from 16 s; the keyboard''s card left the view at 20 s; Right went to a card that was no longer the second in view; and the close crashed (0xC000027B: the grid''s queued pass read a closing page, LibraryGridHost.QueueView, fixed with it). Sort''s name was read too early there (since waited for); the pages-in-the-sort check came after (its pages came by title there, so it fails too)'
    }
) }
