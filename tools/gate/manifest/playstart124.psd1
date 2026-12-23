# The basics gate (Nixie 1.23.1, play start): pressing Play on Home no longer stops the window answering (tools\gate\checks\6-play-start.ps1).
# A log of a real evening: every Play from a Home page left the window not answering for 1.5 to 2.3 s (the backend's process made on
# the UI thread, libmpv loaded and probed there). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'play-start'
        Class    = 6
        Owner    = 'playstart124'
        What     = 'Play from Home on a native Silo server: Home arriving starts no backend (the focus Drive-in gives its Play included) and probes libmpv off the UI thread; the keyboard moved to Play by the person starts the backend ahead, and with no Play it is ended after a minute, no process left; a cold Play starts the film with the window answering all the way (no answer slower than 250 ms, no [freeze] line); the pointer on Play starts it ahead; Play pressed twice is one play'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\6-play-start.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_LOG_LEVEL = 'debug'; PS124_CASE = 'full' }
        Themes   = 'all'   # each theme has its own Home page and its own Play control
        Sizes    = 'none'
        Dev      = $true   # the pointer on Play is the dev build's hook
        Minutes  = 14
        Fails173 = 'the same job on the build before the fix (2649fb94, a Debug build, the fake Silo, 2026-12-23) fails the window-answers check: the window took 1.3 to 1.6 s to answer during a cold Play, with a [freeze] line; that build has none of the started-ahead lines either, so those checks fail on it too'
    }
    @{
        Id       = 'play-start-cold'
        Class    = 6
        Owner    = 'playstart124'
        What     = 'A cold Play by the keyboard a few seconds after Home arrives, nothing before it: the film starts, the window answers all the way, Back leaves with one stop. The before-and-after measurement (the same steps on any build)'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\6-play-start.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_LOG_LEVEL = 'debug'; PS124_CASE = 'cold' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true
        Minutes  = 6
        Fails173 = 'the same job on the build before the fix fails the window-answers check (1.3 to 1.6 s)'
    }
    @{
        Id       = 'play-start-now'
        Class    = 6
        Owner    = 'playstart124'
        What     = 'Play pressed the moment Home shows it, while libmpv may still be being probed: the film starts, no [freeze] line; the player page waits for the probe off the UI thread (the detail says whether it had to)'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\6-play-start.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_LOG_LEVEL = 'debug'; PS124_CASE = 'now' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true
        Minutes  = 6
        Fails173 = 'not revert-run in the harness (the press lands in the probe only on a cold disk); the unit test is the revert check'
    }
    @{
        Id       = 'play-start-back'
        Class    = 6
        Owner    = 'playstart124'
        What     = 'The Back key 300 ms after a cold Play from Home (the backend''s start under way): Home again, the window answering, every start Silo heard stopped, and (1.23.1) the keyboard back on the control Play was pressed on, put there by the app; the same with Back 120 ms after a second Play (before the player page has taken the keyboard); then Play plays and Back leaves with one stop'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\6-play-start.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_LOG_LEVEL = 'debug'; PS124_CASE = 'back' }
        Themes   = 'all'   # 1.23.1: each theme's Home has its own Play control, and the keyboard goes back to it
        Sizes    = 'none'
        Dev      = $true
        Minutes  = 10
        Fails173 = 'the keyboard check on the build before the fix (491dcef1, a Debug build, the fake Silo, 2026-12-23): 5 of 5 runs in Drive-in left the keyboard in the top bar''s Search box, not on the screen''s Play; with only the first half of the fix (ReturnFocus, the search box still hidden late) 3 of 8. In Classic and Cinematic, with those two in and the rows'' late Unloaded not yet ignored, the keyboard went to the first See all: 3 of 3 runs in Classic, 1 of 1 in Cinematic. The other checks of the case are not revert-run (the way out of a start, new with the start moved off the UI thread)'
    }
    @{
        Id       = 'home-card-back'
        Class    = 6
        Owner    = 'playstart124'
        What     = 'The mouse first on Home (1.23.1): the page moved down with no key, a poster of a lower row clicked, Back from its page: the keyboard on that card and Home as far down as it was (the keyboard had stayed on Home''s Play, which then took it back and the page jumped). Then, where Home has a Play button: a row''s card used with the keyboard, Up to Play, Enter, Back from the player: the keyboard on Play'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\6-play-start.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_LOG_LEVEL = 'debug'; PS124_CASE = 'card' }
        # 1.23.2: Cinematic too. Not Editorial: the dev build's pointer hook finds no control to open in an Editorial row's card
        # (its press goes to the poster's image and nothing above it has an Invoke), so the click opens nothing there
        Themes   = @('Classic', 'DriveIn', 'Cinematic')
        Sizes    = 'none'
        Dev      = $true   # the click is the dev build's pointer hook
        Minutes  = 8
        Fails173 = 'with ReturnFocus''s two fixes edited out (a Debug build, the fake Silo, 2026-12-23), Drive-in 14 of 17: after Back from the film''s page the keyboard was on the screen''s Play and the page at its top (0% down, from 55%); and in the second part a card took the keyboard from Play. Classic passes either way (its Home has no control of its own to go back to): there it holds what was already so'
    }
    @{
        Id       = 'trim-window'
        Class    = 6
        Owner    = 'playstart124'
        What     = 'Over the memory limit, moving between Home and a library for two and a half minutes: a tidy-up runs, each one the light kind (a background collection, off the window''s thread), and the window answers within 250 ms around each; then nobody there for a minute: the full tidy-up runs, off the window''s thread (tools\gate\checks\6-trim-window.ps1)'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo111-add.ps1'
        Then     = 'tools\gate\checks\6-trim-window.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_LOG_LEVEL = 'debug'; NIXIE_MEMORY_BUDGET_MB = '128'; NIXIE_TRIM_IDLE_SECONDS = '0' }
        Themes   = @('Classic', 'DriveIn')
        Sizes    = 'none'
        Dev      = $true   # NIXIE_MEMORY_BUDGET_MB is read by a dev build only
        Minutes  = 10
        Fails173 = 'the same job on the build before the fix fails the light-kind check: its tidy-ups are full collections on the window''s thread'
    }
) }
