# The basics gate (Nixie 1.14.5, wip/1145-big): a library of 50,000 to 190,000 titles pages in with a page's own work flat and a quick
# last page. 1.14.3's libflow measured, at 190,000 (sg1143-libflow, 2026-12-10): a page's own time on the window grew with the library (12 ms a page under
# 20,000 titles, 60 ms past 160,000), spiked 0.5 to 1.1 s now and then, and the last page held the window about 1 s while the
# Filter menu's lists were made again from every title. Against the fake server's big Archive only (FAKESERVER_BIG_LIBRARY), never
# a real server nor the local QA servers. The check's script is checks\4-libflow.ps1. Its own file (libflow1145big: the 1.14.5 holds
# stream has libflow1145.psd1), so no other stream writes it.
@{ Checks = @(
    # Silo first (the owner, 2026-12-11: development focuses on Silo): the fake server's silo-native profile, Silo's own catalog (~1.5 KB
    # a title with its signed pictures, 200 a request), its own page order (a database collation: punctuation passed over) and sort names
    @{
        Id       = 'libflow-silo-50k'
        Class    = 4
        Owner    = 'libflow1145big'
        What     = 'on a native Silo server, its Shows Archive of 50,000 shows (Silo-shaped titles with their pictures, real-world title shapes, half with Silo''s own sort_title; 1,000 a page in Silo''s order) opened in Editorial: while every page comes in after the first screen, the window never holds over 300 ms and FreezeWatch says no hitch, the last page included; the first screen holds it at most 1 s; the working set grows at most 30 MB per 1,000 titles; no page makes the rows in view anew; once every page is in, the app''s own work holds the window at most 300 ms ([perf] lines)'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_SHOWS = '50000'; FAKESERVER_REAL_TITLES = '1'; FAKESERVER_SORT_TITLES = '1'; LF_LIBRARY = 'Shows Archive'; LF_SECONDS = '1200'; LF_MAX_MS = '300'; LF_MB_PER_K = '30'; LF_DRAWN = '1'; LF_LAST_MS = '300'
                     FAKESERVER_SILO = '{"native_art_host": "outside"}' }
        RunArgs  = @{ LatencyRule = '^/api/v2/catalog\?library_id=[^&]+&type=series&sort=170' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 20
        Fails173 = '1.14.4 (e3574acb) fails it: the window held 870 ms at most, 10 holds over 100 ms, 1 [freeze] line, and every page in held it 821 ms (the Filter menu''s lists made from every title). 1.14.5 (wip/1145-big b57cc8db): 196 ms at most, 2 over 100 ms, no [freeze] line, every page in 43 ms; 21.9 MB per 1,000 titles'
    }
    @{
        Id       = 'libflow-silo-190k'
        Class    = 4
        Owner    = 'libflow1145big'
        What     = 'on a native Silo server, its Archive of 190,000 films (the owner''s scale; Silo-shaped titles with their pictures, half with Silo''s own sort_title; 1,000 a page in Silo''s order, a database collation) opened in Editorial: once every page is in, the app''s own work holds the window at most 500 ms, and a page''s own work past 80 % of the library is at most 25 ms (the median; it grew with the library); the first screen holds it at most 1 s; the working set grows at most 30 MB per 1,000 titles; the window''s holds while it loads are reported, not checked (LF_HOLDS=report: at this size some remain that the paging doesn''t make). About 10 minutes: nightly, and by name (-Checks libflow-silo-190k) when the library''s paging or Filter menu changes'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_LIBRARY = '190000'; FAKESERVER_REAL_TITLES = '1'; FAKESERVER_SORT_TITLES = '1'; LF_LIBRARY = 'Archive'; LF_TITLES = '190000'; LF_SECONDS = '2400'; LF_MAX_MS = '250'; LF_MB_PER_K = '30'; LF_HOLDS = 'report'; LF_LAST_MS = '500'; LF_PAGE_MS = '25'
                     FAKESERVER_SILO = '{"native_art_host": "outside"}' }
        RunArgs  = @{ LatencyRule = '^/api/v2/catalog\?library_id=[^&]+&type=movie&sort=170' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 15
        Tier     = 'nightly'
        Fails173 = '1.14.4 (e3574acb) fails it: every page in held the window 1,547 ms (1,359 ms the Filter menu''s lists and counts) and a page''s own time grew with the library to 63.9 ms (the median past 152,000 titles: the A to Z read every title again); holds 2,451 ms at most, 33 over 100 ms, 3 [freeze] lines. 1.14.5 (wip/1145-big b57cc8db): every page in 137 ms, a page 9.7 ms (the median in the first fifth) and 9.9 ms (the last fifth); holds 2,290 ms at most, 16 over 100 ms, 2 [freeze] lines (reported: the first call into XAML on a page waits now and then, whichever call it is); 16.9 MB per 1,000 titles; 266 s in all'
    }
    # Jellyfin second: the fake's plain Jellyfin Archive
    @{
        Id       = 'libflow-50k'
        Class    = 4
        Owner    = 'libflow1145big'
        What     = 'the Archive of 50,000 titles opened in Editorial (1,000 a page): once every page is in, the app''s own work holds the window at most 150 ms, and a page''s own work past 80 % of the library is at most 15 ms (the median; in 1.14.4 it grew with the library); the first screen holds it at most 1 s; the working set grows at most 25 MB per 1,000 titles; the window''s holds while it loads are reported, not checked (LF_HOLDS=report: holds of 0.4 to 0.6 s remain at this size, in 1.14.4 too, when no page work runs)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '50000'; LF_SECONDS = '900'; LF_MAX_MS = '200'; LF_MB_PER_K = '25'; LF_HOLDS = 'report'; LF_LAST_MS = '150'; LF_PAGE_MS = '15' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 14
        Fails173 = '1.14.4 (e3574acb) fails it: every page in held the window 283 ms and a page''s own time grew to 21.8 ms (the median past 40,000 titles); holds 530 ms at most, 7 over 100 ms, 1 [freeze] line. 1.14.5 (wip/1145-big b57cc8db), twice: every page in 44 and 54 ms, a page 8.7 ms (the median, last fifth); holds 477 and 571 ms at most (no page work then), 7 and 8 over 100 ms, no [freeze] line; 15.3 to 17 MB per 1,000 titles'
    }
    @{
        Id       = 'libflow-190k'
        Class    = 4
        Owner    = 'libflow1145big'
        What     = 'the Archive of 190,000 titles (the owner''s scale) opened in Editorial (1,000 a page): once every page is in, the app''s own work holds the window at most 500 ms, and a page''s own work past 80 % of the library is at most 25 ms (the median); the first screen holds it at most 1 s; the working set grows at most 25 MB per 1,000 titles; the window''s holds while it loads are reported, not checked (LF_HOLDS=report). About 25 minutes: nightly, and by name (-Checks libflow-190k) when the library''s paging or Filter menu changes'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '190000'; LF_SECONDS = '1800'; LF_MAX_MS = '250'; LF_MB_PER_K = '25'; LF_HOLDS = 'report'; LF_LAST_MS = '500'; LF_PAGE_MS = '25' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 34
        Tier     = 'nightly'
        Fails173 = '1.14.4 (e3574acb) fails it: every page in held the window 1,035 ms (849 ms the Filter menu''s lists) and a page''s own time grew to 58 ms (the median past 152,000 titles); holds 1,697 ms at most, 22 over 100 ms, 2 [freeze] lines; 1,045 s in all. 1.14.5 (wip/1145-big b57cc8db): every page in 191 ms, a page 8.9 ms (first fifth) and 7.7 ms (last fifth); holds 1,559 ms at most, 15 over 100 ms, no [freeze] line; 16.7 MB per 1,000 titles; 642 s in all'
    }
) }
