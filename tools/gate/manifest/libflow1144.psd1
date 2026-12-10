# The basics gate (Nixie 1.14.4, wip/1144-libui): a big library loads smoothly with real-sized titles and their pictures. The owner's
# 1.14.3 log (2026-12-10): a Silo library of about 12,500 shows read 1,000 titles a page held the window 278 to 565 ms after every page,
# though the page's own work on the window was 3 to 21 ms; 1.14.3's libflow passed on the fake's small Jellyfin titles with no pictures.
# Against the fake server's silo-native profile only (Silo's own catalog: ~1.5 KB a title with its signed pictures, 200 a request), never
# a real server nor the local Silo QA server. The check's script is checks\4-libflow.ps1. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'libflow-real'
        Class    = 4
        Owner    = 'libflow1144'
        What     = 'on a native Silo server, its Shows Archive of 12,500 shows (Silo-shaped titles of ~1.5 KB with their pictures, 1,000 a page) opened in Editorial in a maximised window: while every page comes in after the first screen, the window never holds over 200 ms (a WM_NULL round trip every 15 ms) and FreezeWatch says no hitch; the first screen holds it at most 1 s; the working set grows at most 30 MB per 1,000 titles; after the first screen no page makes the rows in view anew, and each poster asks for one picture (the app''s [perf] library drawn lines). The titles are real-shaped (FAKESERVER_REAL_TITLES: some begin with punctuation, ''Til Death, "Weird Al"; FAKESERVER_SORT_TITLES: half carry Silo''s own sort_title, punctuation kept) and Silo''s catalog sorts them as its database does (punctuation passed over)'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_SHOWS = '12500'; FAKESERVER_REAL_TITLES = '1'; FAKESERVER_SORT_TITLES = '1'; LF_LIBRARY = 'Shows Archive'; LF_MAX_MS = '200'; LF_MB_PER_K = '30'; LF_DRAWN = '1'
                     FAKESERVER_SILO = '{"native_art_host": "outside"}' }
        # each of a page's five requests of 200 a little slower, as the owner's (a page of 1,000 in about a second)
        RunArgs  = @{ LatencyRule = '^/api/v2/catalog\?library_id=[^&]+&type=series&sort=170' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 12
        Fails173 = 'run on 1.14.3''s 5bf06aee (a Debug build, this PC, 2026-12-10, 2:37 PM): while the 12,500 loaded the window held 932 ms at most (14 holds over 100 ms, 9 [freeze] hitches, one a page), 54.9 MB per 1,000 titles, and no [perf] library drawn lines; with its draw counters only (2:26 PM): every page''s punctuation-led titles went in among the grid''s first, the lines were made from title 0 and said anew, and 10 rows, 160 posters and 320 pictures were made again a page, laid out 392 to 741 ms after; 825 ms at most, 42.5 MB. On this branch (2:57 PM, alone): 173 ms at most (1 over 100 ms, no hitch), 17.8 MB, no row made anew after the first screen, 148 pictures for 164 posters; with half the titles carrying Silo''s sort_title (FAKESERVER_SORT_TITLES, 3:16 PM, alone) 192 ms, 18.6 MB; with its picture fix reverted (2:45 PM) 164 posters asked 328 and this check failed. Run beside another big-library check it held 215 ms once (2:55 PM): rerun alone'
    }
) }
