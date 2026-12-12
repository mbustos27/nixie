# The basics gate (Nixie 1.14.5, wip/1145-holds): libflow-real (manifest libflow1144.psd1, Editorial) in the other three themes. After
# 1.14.4 a big Silo library still held the window 234 to 262 ms (each theme alone; 283 to 355 three at once) while it loaded in Classic and
# Drive-in, 171 ms in Cinematic: each fold of later pages into the grid's order (LibraryViewModel's, behind the window) landed as a reset of
# the whole list, and the grid's ItemsRepeater made every card in view again. 1.14.5 gives it the titles with a key each (LibraryGridItems).
# Against the fake server's silo-native profile only, never a real server nor the local Silo QA server. The check's script is
# checks\4-libflow.ps1. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'libflow-real-themes'
        Class    = 4
        Owner    = 'libflow1145'
        What     = 'libflow-real in Classic, Drive-in and Cinematic: on a native Silo server, its Shows Archive of 12,500 shows (Silo-shaped titles of ~1.5 KB with their pictures, 1,000 a page) opened in a maximised window: while every page comes in after the first screen, the window never holds over 200 ms (a WM_NULL round trip every 15 ms) and FreezeWatch says no hitch; the first screen holds it at most 1 s; the working set grows at most 30 MB per 1,000 titles; after the first screen no fold or page makes the cards in view anew (the app''s [perf] library cards lines: at most 12 made); after the last page the poster with the keyboard says its place of every title'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_BIG_SHOWS = '12500'; FAKESERVER_REAL_TITLES = '1'; FAKESERVER_SORT_TITLES = '1'; LF_LIBRARY = 'Shows Archive'; LF_MAX_MS = '200'; LF_MB_PER_K = '30'; LF_CARDS = '1'
                     FAKESERVER_SILO = '{"native_art_host": "outside"}' }
        RunArgs  = @{ LatencyRule = '^/api/v2/catalog\?library_id=[^&]+&type=series&sort=170' }
        Themes   = @('Classic', 'DriveIn', 'Cinematic')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 12
        Fails173 = 'run on 1.14.4''s f7d498d6 (a Debug build, this PC, 2026-12-11, 4:16 PM, each theme alone): while the 12,500 loaded the window held 234 ms at most in Classic, 262 in Drive-in, 171 in Cinematic (no [freeze] hitch); each hold over 200 ms was the layout right after a fold landed (its reset made every card in view again). With the fix reverted and the counter kept (4:35 PM, Classic and Drive-in alone): 102 cards made after the first screen in each (34 a fold), 324 and 218 ms; this check failed in both. On this branch (4:24 PM, alone): 0 cards made after the first screen, folds 3 to 11 ms on the window; Cinematic 103 ms, Drive-in 186, Classic 236 once (one page''s own 249 ms while the library index read the same library behind it) and no hold over 100 ms rerun alone (4:30 PM); the final build (5:12 PM, alone): no hold over 100 ms in the load in any of the three, first screen 197 to 533 ms, 17 to 20 MB per 1,000 titles. Run beside other big-library checks: rerun alone'
    }
    @{
        # the same on a Jellyfin server (the fake's Archive of 20,000 films, its pages as fast as the fake answers): Silo comes first
        # (the owner, 2026-12-11), so a variant kept to the nightly runs
        Id       = 'libflow-themes'
        Class    = 4
        Owner    = 'libflow1145'
        What     = 'libflow in Classic, Drive-in and Cinematic: the Archive of 20,000 titles on a Jellyfin server opened in a maximised window: while every page comes in after the first screen (1,000 a page), the window never holds over 200 ms and FreezeWatch says no hitch; the first screen holds it at most 1 s; the working set grows at most 25 MB per 1,000 titles; after the first screen no fold or page makes the cards in view anew'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '20000'; LF_MAX_MS = '200'; LF_MB_PER_K = '25'; LF_CARDS = '1' }
        Themes   = @('Classic', 'DriveIn', 'Cinematic')
        Sizes    = 'none'
        Tier     = 'nightly'
        Dev      = $false
        Minutes  = 10
        Fails173 = 'a guard, not this fix''s revert check: the fake''s Jellyfin pages come in Nixie''s own order, so nothing folds. On 1.14.4''s f7d498d6 (a Debug build, this PC, 2026-12-11, 5:20 PM, each theme alone) the window held 132 ms at most in Cinematic, 190 in Classic, 189 in Drive-in (no [freeze] hitch), and the cards check could not pass (no [perf] library cards lines before 1.14.5); on this branch (5:15 PM, alone) 130, 112 and 198 ms, 0 cards made after the first screen. The holds left (100 to 200 ms) come while the library index reads the same library behind the window (its people pass); Editorial''s libflow holds 136 to 201 ms the same way'
    }
) }
