# The basics gate (Nixie 1.13, the habits stream; the owner, 2026-12-06: "let's work on making ease of use features toggleable, such
# as double click to full screen"): the player with every switch of Settings > Playback's "In the player" turned off. Each habit
# off changes only its own: a click and a double click on the video, the wheel, the bars and the pointer, with the keys and buttons
# that do the same still working, and B as the way out of bars that stay. The habits on (the default) are the other player checks'
# (player-pause-once, keys-matrix's double clicks and overlay). Two themes on release builds, the other two nightly: the code is
# shared, and each theme only lays the bars out its own way.
@{ Checks = @(
    @{
        Id = 'player-habits-off'; Class = 6; Owner = 'habits113'
        What = 'every habit off in Settings: a click and a double click on the video change neither the play state nor full screen (nor does a double click whose second press lands on Play/Pause, come under it), the wheel leaves the volume, the bars stay up and drawn while playing (windowed and full screen) and the pointer stays; Play/Pause, F, Esc, Up and Down still work, and B hides the bars once the D-pad is on them'
        Kind = 'then'; Then = 'tools\gate\checks\6-habits.ps1'; Steps = 'season,play'
        Settings = @('PlayerDoubleClickFullScreen=false', 'PlayerClickPauses=false', 'MouseWheelVolume=false', 'PlayerHideControls=false', 'PlayerHideCursor=false')
        Themes = @('Classic', 'DriveIn'); Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'fails on de8acc54 (1.12.5, before the switches): the settings are not read, so a click pauses, a double click goes full screen, the wheel changes the volume and the bars hide after 3 s; it has no [player] habits line and no overlay-only pointer hook'
    }
    @{
        Id = 'player-habits-off-themes'; Class = 6; Owner = 'habits113'
        What = 'player-habits-off in Cinematic and Editorial'
        Kind = 'then'; Then = 'tools\gate\checks\6-habits.ps1'; Steps = 'season,play'
        Settings = @('PlayerDoubleClickFullScreen=false', 'PlayerClickPauses=false', 'MouseWheelVolume=false', 'PlayerHideControls=false', 'PlayerHideCursor=false')
        Themes = @('Cinematic', 'Editorial'); Sizes = 'none'; Dev = $true; Minutes = 12; Tier = 'nightly'
        Fails173 = 'as player-habits-off'
    }
) }
