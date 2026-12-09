# The basics gate (Nixie 1.12.4 hotfix): one gesture is exactly one play or pause. A 1.12.3 user's clicks to pause or play
# "did nothing": three pairs of toggle_pause back to back (56 to 344 ms apart, no full screen, no absolute pause or play), a
# double click whose second press landed on Play/Pause playing or pausing a second time. Keys, a gamepad's A, clicks and double
# clicks, each counted where it lands (the backend's log, mpv's pause, the screen, the app's "[player] ... asked by" line).
@{ Checks = @(
    @{
        Id = 'player-pause-once'; Class = 6; Owner = 'h1124'
        What = 'Each gesture is exactly one play or pause, sent, done by mpv, on the screen and in the log: Space, Enter and a gamepad''s A on Play/Pause (tapped and held), Space and A on the player, a click on Play/Pause and on the video, a double click on Play/Pause and one whose second press lands on it as the bars come; two presses further apart than a double click are two'
        Kind = 'then'; Then = 'tools\gate\checks\6-pause.ps1'; Steps = 'season,play'
        Themes = @('Classic', 'Editorial'); Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'fails on 1.12.3 (0e0e1207): no "[player] ... asked by" lines at all, and a double click on Play/Pause sends two toggle_pause (the revert build: both double-click cases send two)'
    }
) }
