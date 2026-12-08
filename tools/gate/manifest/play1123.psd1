# The basics gate (Nixie 1.12.3, the play stream): subtitles on or off kept between restarts (the owner: "save subtitles on/off
# between program restarts"), per profile, and a show's own choice. Against the fake server only.
@{ Checks = @(
    @{
        Id = 'kept-subtitles'; Class = 6; Owner = 'play1123'
        What = 'An episode starts with subtitles off; C turns them on (English); Nixie closed and started again: the film plays with English subtitles (mpv''s track, the menu''s mark, the backend''s "applied" line); C turns them off; closed and started again: the film plays with subtitles off and they stay off, and the episode plays with English (its show''s own choice)'
        Kind = 'then'; Then = 'tools\gate\checks\6-kept-subtitles.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = '1.12.2: a choice lasts only until Nixie closes: after the restart the film plays with no subtitles (the kept-on and show checks fail; the kept-off one passes, off being the fake profile''s own)'
    }
) }
