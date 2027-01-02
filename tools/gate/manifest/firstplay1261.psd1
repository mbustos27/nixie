# The basics gate (Nixie 1.26.1): a run's first play, whose page is up a moment before the player's controls are (tools\gate\checks\6-first-play.ps1).
@{ Checks = @(
    @{
        Id = 'first-play'; Class = 6; Owner = 'firstplay1261'
        What = 'Each of three launches'' first Play from Home: Enter held from Play, and Space after a click on it, don''t call the start off (one play); Nixie''s own seek-bar frame shows on that first play; a fresh Enter on Cancel does call it off. A build with libmpv beside it'
        Kind = 'then'; Then = 'tools\gate\checks\6-first-play.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @('MakeFramePreviews=true')
        Env = @{ NIXIE_LOG_LEVEL = 'debug' }; Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'with the page''s two fixes out (a Debug build, the fake Jellyfin, 2027-01-02) the frame check fails: no picture on the first play. The Space check fails only with the wait stretched to a second: it is about 30 ms long once Cancel has the keyboard, so PlayerKeysContractTests is its revert check. Enter held passes either way (PressEcho)'
    }
) }
