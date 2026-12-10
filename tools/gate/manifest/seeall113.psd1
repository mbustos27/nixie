# The basics gate (Nixie 1.13, "fewer clicks", stream seeall): F5, See all on every row that holds more. Against the fake server only (its
# Jellyfin profile; Silo's Home rows are read whole, so its See all has nothing past them); never a real server nor the local Silo QA server.
# The cases are in checks\4-seeall113.ps1. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'seeall-rows'; Class = 4; Owner = 'seeall113'
        What = 'In every theme: Home''s See all goes past its row (Classic and Drive-in: Continue watching''s, by a click''s way, holds the server''s whole resume list, past 12, read in pages from its start; Up next''s, by Enter on the link, past 24, Drive-in''s sign link saying "All of Up next (24+)"; Cinematic and Editorial: the merged Up next past 12 + 24); End reaches the grid''s last card, in view, "m of m"; Enter on it and Back: the grid again with that card focused, its rest still there; R there reads the rest again; the film''s More like this See all goes past the row''s 12 from the library index (at most 100), End reaching the last'
        Kind = 'then'; Then = 'tools\gate\checks\4-seeall113.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 10
        Fails173 = 'revert-run on 1.12.5 (a Debug build of de8acc54, Classic; 9 of 17 fail): Continue watching''s grid holds the row''s 12 of the server''s 25, Up next''s its 24 of 26, More like this''s its 12, no page asked, so End stops at 12 and 24; R asks nothing again. On 1.13 before its R fix (the rest kept for Back told to go in the page''s OnNavigatedFrom, after the new view model had read it) the R case failed in every theme'
    }
) }
