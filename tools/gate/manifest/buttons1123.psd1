# The basics gate, Nixie 1.12.3's buttons checks (wip/1122-buttons). Class 6: the player's round buttons alike, and the Skip pill's X.
# The owner (2026-12-06, with a shot of the bar): "make these consistent make it the first one", and "skip intro button needs an x to
# get rid of it". The pattern: tools\gate\README.md.
@{ Checks = @(
    @{
        Id       = 'player-buttons'
        Class    = 6
        Owner    = 'buttons'
        What     = 'the bars'' round buttons are Previous''s: the same circle, each icon''s ink Previous''s size (within 1.5 DIP) and its line Previous''s width (at most 25 % over), Back 10 and Forward 10 one icon turned and each named; measured on a shot of the bar on the second episode (Previous on), paused, with a strip of the buttons side by side for the eye'
        Kind     = 'then'
        Then     = 'tools\gate\checks\6-player-buttons.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @('ShowPlaybackStatsButton=true')
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true   # the pointer hook's move (the pointer on the video, no hover) and the click that puts the keyboard on the player
        Minutes  = 8
        Fails173 = '1.12.2 (b51e5944), run 2026-12-08 in Classic: Forward 10 (E72C with an 8 px SemiBold "10") 20 x 20 against Previous''s 18 x 18, and not Back 10''s (ED3C, a half arrow over big digits) turned; Tracks, Quality and Chapters 20 wide, Back 16, Full screen 16; the speed''s SemiBold "1x" line 2.02 against 1.55'
    },
    @{
        Id       = 'skip-hide'
        Class    = 6
        Owner    = 'buttons'
        What     = 'the Skip pill''s X: a click (in its 44 target, outside its 32 circle), Enter on it, Esc or a gamepad''s B on the pill, or A on the X (the D-pad''s Up from the player puts the keyboard on the pill, Right on the X, Down back) hide the pill for the rest of its segment and skip nothing (the time, the play state, full screen and the player stay; no skip_segment); a seek back, and out and back in, keep it hidden; S still skips; the next episode''s intro shows its pill; Tab reaches the pill then the X ("Hide Skip intro"); Esc with the keyboard on the player leaves the pill. Every prompt by the same rule: near the end the D-pad''s Up reaches Next (not the volume), Left Keep watching, Down back, A on Keep watching stops the countdown and on Next plays the next episode. B: in a window with the bars hidden it shows them; with the bars up and the keyboard on the player it leaves the player (1.14.5)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\6-skip-hide.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true   # the pointer hook's click on the X
        Minutes  = 16
        Fails173 = '1.12.2 (b51e5944): the pill has no X (SkipHideButton not found: no pill shows with its X), and Esc or B on the pill leaves full screen or only shows the bars, the pill staying'
    }
) }
