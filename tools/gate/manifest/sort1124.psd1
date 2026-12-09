# The basics gate (Nixie 1.12.5, stream sort; the owner, 2026-12-08: the window froze for about 35 s right after a sort was picked on a library
# page, in Editorial, on a native Silo sign-in, 191,000 titles in the library index). Against the fake server only (its silo-native profile at
# the owner's shape: 152,800 films in the Archive, 37,700 shows); never a real server nor the local Silo QA server. The check's script is
# checks\4-sort.ps1. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'sort-big'; Class = 4; Owner = 'sort1124'
        What = 'On a native Silo server at real scale (the Archive''s 152,800 films, its pages still coming; 190,500 titles in the index), Date added picked by Sort and its menu: the new order is in within 1.5 s of the pick by the app''s own clock and its first cards in view within 6 s; no frame over 3 s for 25 s after it; every page in within 150 s of the pick; the keyboard on a card stays on it across a fold of later pages; once every page is in, Title picked back the same; the window''s share of each sort at most 250 ms and of each fold of later pages at most 600 ms; the log says each sort''s time with its count and no title (the frames over 50 ms and the [freeze] lines are said, not judged: in a dev build on a shared machine they are the collector''s and the loading''s own)'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\4-sort.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_LIBRARY = '152800'; FAKESERVER_BIG_SHOWS = '37700' }
        Themes = @('Editorial', 'Classic'); Sizes = 'none'; Dev = $true; Minutes = 20
        Fails173 = 'before the fix (e0425e50): Date added picked at 3,349 titles: 25 s after it 13.7 s of frames over 50 ms, the longest 1,161 ms, the first cards after 3.2 s; from 30,000 titles the window stopped answering for 1 to 3 s every 2 s, and the pages were not all in after 300 s (146,349 of 152,800)'
    }
) }
