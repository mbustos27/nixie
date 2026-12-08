# The basics gate (Nixie 1.12.2, the rows stream): the simulated 2560 x 1440 monitor (the owner: "just simulate 2k"). A gate entry
# that needs the 2560 monitor's size asks run-offscreen.ps1 for its work area (its Env's NIXIE_HARNESS_MONITOR = '2560x1392', which
# -Monitor reads; NIXIE_HARNESS_WORKAREA in the app; 1.12.3: the real monitor otherwise, as the simulation was on for every run), so
# rows, rows190 and this check run at "max" with the client area 2560 x 1392 with the monitors on or off (the window 2576 x 1408 maximised on the
# real 2560 monitor, 2576 x 1400 as the simulated maximise, a normal window with no top border); this check fails when
# the window didn't get it. Dev: a release package never carries the hook (verify-package.ps1 checks app\Nixie.dll for it).
@{ Checks = @(
    @{
        Id       = 'monitor2k'
        Class    = 4
        Owner    = 'monitor2k'
        What     = 'the window opens maximised as on the 2560 x 1440 monitor (client 2560 x 1392) whatever the PC''s displays are, Home laid out across it (its See all links at the right), maximised on any smaller monitor that is on: the same size; restored to 1280 x 720 that size, maximised again the 2560 one'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-monitor2k.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_HARNESS_MONITOR = '2560x1392' }
        Themes   = @('Classic')   # the window's size is the same in every theme
        Sizes    = 'none'
        Dev      = $true
        Minutes  = 6
        Fails173 = '1.12.1 (no hook): with the monitors off it opens at 1936 x 1048; with them on, maximised on a 1920 x 1080 monitor 1936 x 1048 (the checks naming each)'
    }
) }
