# The basics gate (Nixie 1.14.5, wip/1145-big): a library of 50,000 to 190,000 titles pages in without stalls. 1.14.3's libflow
# measured, at 190,000 (sg1143-libflow, 2026-12-10): a page's own time on the window grew with the library (12 ms a page under
# 20,000 titles, 60 ms past 160,000), spiked 0.5 to 1.1 s now and then, and the last page held the window about 1 s while the
# Filter menu's lists were made again from every title. Against the fake server's big Archive only (FAKESERVER_BIG_LIBRARY), never
# a real server nor the local QA servers. The check's script is checks\4-libflow.ps1. Its own file, so no other stream writes it.
@{ Checks = @(
    # Silo first (the owner, 2026-12-11: development focuses on Silo): the fake server's silo-native profile, Silo's own catalog (~1.5 KB
    # a title with its signed pictures, 200 a request), its own page order (a database collation: punctuation passed over) and sort names
    @{
        Id       = 'libflow-silo-50k'
        Class    = 4
        Owner    = 'libflow1145'
        What     = 'on a native Silo server, its Shows Archive of 50,000 shows (Silo-shaped titles with their pictures, real-world title shapes, half with Silo''s own sort_title; 1,000 a page in Silo''s order) opened in Editorial: while every page comes in after the first screen, the window never holds over 200 ms and FreezeWatch says no hitch, the last page included; the first screen holds it at most 1 s; the working set grows at most 30 MB per 1,000 titles; no page makes the rows in view anew'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_SHOWS = '50000'; FAKESERVER_REAL_TITLES = '1'; FAKESERVER_SORT_TITLES = '1'; LF_LIBRARY = 'Shows Archive'; LF_SECONDS = '1200'; LF_MAX_MS = '200'; LF_MB_PER_K = '30'; LF_DRAWN = '1'
                     FAKESERVER_SILO = '{"native_art_host": "outside"}' }
        RunArgs  = @{ LatencyRule = '^/api/v2/catalog\?library_id=[^&]+&type=series&sort=170' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 20
        Fails173 = 'PENDING: before/after numbers'
    }
    @{
        Id       = 'libflow-silo-190k'
        Class    = 4
        Owner    = 'libflow1145'
        What     = 'on a native Silo server, its Archive of 190,000 films (the owner''s scale; Silo-shaped titles with their pictures, half with Silo''s own sort_title; 1,000 a page in Silo''s order, a database collation) opened in Editorial: while every page comes in after the first screen, the window never holds over 250 ms and FreezeWatch says no hitch, the last page included; the first screen holds it at most 1 s; the working set grows at most 30 MB per 1,000 titles. About 30 minutes: nightly, and by name (-Checks libflow-silo-190k) when the library''s paging or Filter menu changes'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_LIBRARY = '190000'; FAKESERVER_REAL_TITLES = '1'; FAKESERVER_SORT_TITLES = '1'; LF_LIBRARY = 'Archive'; LF_TITLES = '190000'; LF_SECONDS = '2400'; LF_MAX_MS = '250'; LF_MB_PER_K = '30'
                     FAKESERVER_SILO = '{"native_art_host": "outside"}' }
        RunArgs  = @{ LatencyRule = '^/api/v2/catalog\?library_id=[^&]+&type=movie&sort=170' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 45
        Tier     = 'nightly'
        Fails173 = 'PENDING: before/after numbers'
    }
    # Jellyfin second: the fake's plain Jellyfin Archive
    @{
        Id       = 'libflow-50k'
        Class    = 4
        Owner    = 'libflow1145'
        What     = 'the Archive of 50,000 titles opened in Editorial: while every page comes in after the first screen (1,000 a page), the window never holds over 200 ms (a WM_NULL round trip every 15 ms) and FreezeWatch says no hitch, the last page included; the first screen holds it at most 1 s; the working set grows at most 25 MB per 1,000 titles'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '50000'; LF_SECONDS = '900'; LF_MAX_MS = '200'; LF_MB_PER_K = '25' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 14
        Fails173 = 'PENDING: before/after numbers'
    }
    @{
        Id       = 'libflow-190k'
        Class    = 4
        Owner    = 'libflow1145'
        What     = 'the Archive of 190,000 titles (the owner''s scale) opened in Editorial: while every page comes in after the first screen (1,000 a page), the window never holds over 250 ms and FreezeWatch says no hitch, the last page included; the first screen holds it at most 1 s; the working set grows at most 25 MB per 1,000 titles. About 25 minutes: nightly, and by name (-Checks libflow-190k) when the library''s paging or Filter menu changes'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '190000'; LF_SECONDS = '1800'; LF_MAX_MS = '250'; LF_MB_PER_K = '25' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 34
        Tier     = 'nightly'
        Fails173 = 'PENDING: before/after numbers'
    }
) }
