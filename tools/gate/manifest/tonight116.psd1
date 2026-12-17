# The basics gate (Nixie 1.16, Collections' Tonight's pick): Play (keyboard and mouse), Details and Another, each with its way back,
# and the page's and the pick's speed on a real-sized library (design rules 1 to 3). Against the fake server's silo-native profile
# only (never a real server). One Collections page serves every theme and the pick's code doesn't depend on the theme, so Classic.
# The job's script is checks\4-tonight116.ps1.
@{ Checks = @(
    @{
        Id = 'tonight116'; Class = 4; Owner = 'tonight116'
        What = 'Collections'' Tonight''s pick: the keyboard arrives on Play; Another (Tab, Tab, Enter) changes the pick at once with no library read; Details opens the pick''s page and Back returns to the same pick; Play by keyboard and by mouse opens the player and the backend starts native playback of that title, Back leaving to Collections; the page and the pick are made in stated times on a 25,000-title library'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\4-tonight116.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_BIG_LIBRARY = '25000' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'not revert-run on an older build: before 1.16 the page has no Tonight''s pick (no Play, Details for or Another pick button), so the first check fails'
    }
) }
