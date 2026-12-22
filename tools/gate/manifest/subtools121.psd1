# The basics gate (Nixie 1.21, the player's Subtitle tools). Against the fake server only.
@{ Checks = @(
    @{
        Id = 'subtitle-tools'; Class = 6; Owner = 'subtools121'
        What = 'The Audio and subtitles menu opens Subtitle tools with the keyboard on "I hear it"; Space lists the track''s own lines, a picked one sets the delay and says so, Reset takes it back; the search lists the best match first; the panel stays clear of the controls; Esc closes it and the keyboard is the player''s again'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-121-subsync.ps1'; Steps = 'season,play'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ FAKESERVER_SUBTITLE_SEARCH = '1' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'new in 1.21: the menu has no Subtitle tools button'
    }
    @{
        Id = 'silo-subtitle-tools'; Class = 6; Owner = 'subtools121'
        What = 'On a native Silo sign-in the panel lists the lines of the track from Silo''s own subtitle address and a picked one sets the delay; the search says it is not available on Silo'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\ui-harness\offscreen\then-121-subsync.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'new in 1.21: the menu has no Subtitle tools button'
    }
) }
