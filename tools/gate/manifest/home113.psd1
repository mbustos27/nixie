# The basics gate (Nixie 1.13), the home stream's checks (D1: Home's rows). The pattern: tools\gate\README.md. Home's New films and
# New shows, the lead row and the hero's reason, and New films' See all are laid out by each theme, so every check runs in all four.
@{ Checks = @(
    @{
        Id       = 'home113'
        Class    = 4
        Owner    = 'home113'
        What     = 'Home shows one New films row (Movies and Documentaries) and one New shows row (Shows and Anime), no New in row of a film or show library, each drawn once and apart; the best Made by Nixie row made from what the user watched, when there is one, right under the resume rows and above New films, the hero saying why its first slide is there; New films'' See all by the keyboard (Enter) opens every new film (more than the row''s 20, also on a visit that read nothing again), the row not asked again and the rest read newest first (1.14.1, BH-1141-m2), and the Back key is Home again'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-home113.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ HM_INPUT = 'keyboard' }
        Themes   = 'all'
        Sizes    = 'none'   # it sizes the window itself (1920 x 1080)
        Dev      = $false
        Minutes  = 8
        Fails173 = 'the base (wip/113-cine, 1.12.x Home), Classic: 0 of 5 (New in Movies, Shows, Documentaries and Anime drawn, no New films or New shows; the lead row under the New in rows; no pick line on any of the 5 slides; no See all New films)'
    }
    @{
        Id       = 'home113-pad'
        Class    = 4
        Owner    = 'home113'
        What     = 'New films'' See all by the gamepad (A) opens every new film, the row not asked again and the rest read newest first (1.14.1, BH-1141-m2), and B is Home again with New films there, nothing else opened'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-home113.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ HM_INPUT = 'gamepad'; HM_PARTS = 'seeall' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 6
        Fails173 = 'the base (wip/113-cine): no New films row, so no See all New films to press (as home113''s seeall)'
    }
    # New films failing as a whole (every film library's read failing: Movies f6762f75, Documentaries 4443d2c9, library.py
    # _id("view", <name>)): its line and Try again in its place, as a library's own row's (small1123's home-row-retry); a press
    # reads both libraries again. Dev: a click is the dev build's pointer hook.
    @{
        Id       = 'home113-retry'
        Class    = 4
        Owner    = 'home113'
        What     = 'New films failing as a whole (both film libraries'' reads failing) keeps its place: its title, "Nixie couldn''t load this row just now." and Try again (Narrator: "Try again: New films"); Try again clicked while the server still fails: both libraries asked once, the line again, still Home; once it answers, Down from the row above stops at Try again and Enter: the line gone, the row''s cards under its title, still Home'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-home-row-retry.ps1'
        Steps    = 'wait:1'
        Env      = @{ GATE_RETRY_FIRST = 'mouse'; GATE_RETRY_KEYS = 'arrows'; GATE_RETRY_ROW = 'New films'; GATE_RETRY_LIBRARY = 'Movies'; GATE_RETRY_LIBRARY_ID = '(f6762f75|4443d2c9)'; GATE_RETRY_READS = '2' }
        RunArgs  = @{ LatencyRule = '/Items/Latest\?.*parentid=(f6762f75|4443d2c9)=status:500' }
        Themes   = @('Classic', 'Editorial')
        Sizes    = 'none'
        Dev      = $true
        Minutes  = 5
        Fails173 = 'the base (wip/113-cine): no New films row to fail as a whole (each library''s own New in row instead)'
    }
) }
