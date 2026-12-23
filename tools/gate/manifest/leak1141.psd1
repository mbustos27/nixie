# The basics gate (Nixie 1.14.1, BH-1141-M2, wip/1141-leak): a page left by the top bar is let go. In 1.14.0 each visit to Home
# kept the Home page before it alive for good (its notice timer's Tick held it), and each visit to Settings kept the Settings page
# before it: 21 to 50 MB a round (tools\gate\checks\4-page-leak.ps1). Its own file, so no other stream writes it.
# 1.22.1: 1.22.0 kept every Settings page again (a handler on its Direct link view model). This job fails on it and was not
# run for that release (its build on GitHub leaves the gate out). The find part is new: a word typed on each visit.
@{ Checks = @(
    @{
        Id       = 'page-leak'
        Class    = 4
        Owner    = 'leak1141'
        What     = 'Movies then Home on the top bar 6 times by clicks, then Settings then Home 6 times, then the same 6 times with a word typed into Find a setting: the app''s live pages after a full collection hold at most 2 Home pages, at most 2 library pages, at most 1 Settings page and at most 3 of its view models, and after 6 rounds of Friends then Home at most 1 Friends page and at most 3 of its view models (each visit no longer keeps the page before it)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-page-leak.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_HARNESS_LEAKS = '1'; PL_ROUNDS = '6' }
        Themes   = 'all'   # each theme has its own Home page, each had the timer
        Sizes    = 'none'
        Dev      = $true   # a release build never reads NIXIE_HARNESS_LEAKS
        Minutes  = 12
        Fails173 = 'revert-run on wip/1141-fix 001a1766 (a Debug build of it, Drive-in, 2026-12-10): Home pages alive 7 after 6 click rounds (private bytes 351 to 621 MB), Settings pages 6 after 6 rounds (621 to 919 MB)'
    }
    # 1.23: every play kept its player page (the controls' heartbeat timer held them). No job played anything while it counted.
    @{
        Id       = 'page-leak-player'
        Class    = 4
        Owner    = 'leak1141'
        What     = 'On a native Silo server: a film played from Home''s Continue watching entry and left by the Back key 6 times (after one play that is not counted), then Settings and Home: the app''s live pages after a full collection hold at most 1 player page and at most 1 player view model (each play no longer keeps its page, its controls and their view models); then (1.23.1) an episode played to its credits 6 times, the Up next prompt counting down (Drive-in: under its marquee board, which must stand each time), each left by the Back key, then Settings and Home: no player page and no player view model is left'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\4-page-leak.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; NIXIE_HARNESS_LEAKS = '1'; PL_ROUNDS = '6'; PL_PARTS = 'player'; PL_COUNTDOWN = '6' }
        Themes   = 'all'   # one player page in every theme, each with its own Home entry and its own dress (1.23.1: Editorial and Cinematic too)
        Sizes    = 'none'
        Dev      = $true   # a release build never reads NIXIE_HARNESS_LEAKS
        Minutes  = 14
        Fails173 = 'this check on wip/123-social 2649fb94, before the fix (a Debug build of it, the fake Silo, 2026-12-23): player pages alive 7 after 6 plays in Drive-in (private bytes 556 to 846 MB, threads 148 to 241, handles 5595 to 9231) and 7 in Classic (579 to 837 MB)'
    }
    # 1.23.1: Editorial kept every library page left with a row parked (its lines' template selector kept the rows' template).
    # The clicks part never parks a row, so it passed; this job opens a title and scrolls to the library's end, in every theme.
    @{
        Id       = 'page-leak-library'
        Class    = 4
        Owner    = 'leak1141'
        What     = 'Movies, a film''s page (Editorial: its details in place, then Full details) and Home 6 times, then Movies, the library scrolled to its end and Home 6 times: after each set the app''s live pages after a full collection hold at most 2 library pages (a library page left with a row pushed out of its grid is let go)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-page-leak.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_HARNESS_LEAKS = '1'; PL_ROUNDS = '6'; PL_PARTS = 'library' }
        Themes   = 'all'   # each theme has its own library page; Editorial's and Cinematic's draw their own grids
        Sizes    = 'none'
        Dev      = $true   # a release build never reads NIXIE_HARNESS_LEAKS
        Minutes  = 8
        Fails173 = 'this check on rel/1.23.0 69998b8a, before the fix (a Debug build of it, Editorial, 2026-12-23): library pages alive 6 after the 6 title rounds (private bytes 319 to 613 MB) and 12 after the 6 end rounds (613 to 926 MB)'
    }
) }
