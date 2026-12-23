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
) }
