# The basics gate (Nixie 1.14.5, BH-1123-m2, wip/1145-minors): Esc and a gamepad's B on the player's loading screen and on a failed
# start's screen are that screen's Cancel or Go back. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'start-keys'
        Class    = 6
        Owner    = 'minors1145'
        What     = 'then-1145-startkeys.ps1: on a film the silo profile answers 4 s late with no version that can play, from the film''s page each time: B on the loading screen is its Cancel, Esc there too, then B on the error screen is its Go back, Esc there too; each back on the film''s page within 6 s with nothing of the player over it, the app''s log naming the button'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-1145-startkeys.ps1'
        Steps    = 'movie'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo'; FAKESERVER_SILO = '{"playback": "nocompat", "playback_delay_ms": 4000}' }
        Themes   = 'all'
        Sizes    = 'none'
        Minutes  = 8
        # needs a build with libmpv beside it (run-gate -LibmpvDir): with mpv's own window the loading screen is covered
        Fails173 = 'with the fix taken out (wip/1145-minors 67af2273, VideoPlayerPage''s B condition and StartScreenUp back), Classic: B on the loading screen, B and Esc on the error screen each left the player up, the film''s page not back and no [input] line (3 rows fail); Esc on the loading screen went back as before'
    }
) }
