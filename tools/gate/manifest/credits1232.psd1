# The basics gate (Nixie 1.23.2): an episode resumed or moved into its marked credits does not move on to the next one by itself
# (tools\gate\checks\6-credits-land.ps1). Against the fake server only (its Jellyfin profile and its native Silo profile); never a
# real server nor the local Silo QA server. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'credits-land'; Class = 6; Owner = 'credits1232'
        What = 'An episode moved with the keyboard to 28 s before its end, inside its marked credits and more than ten seconds into them, while it plays: the same episode still shows, the Next prompt counts a full countdown from there with Watch credits beside it (Drive-in: under its Up next board, whose tubes count the same seconds; any other theme: no board), four seconds on it has counted down, and then the next episode starts by itself. Then the same episode left 28 s before its end and played again from the season''s page: the same. Then credits that end 25 s before the episode does: no count in them or in the scene after them, one in the last ten seconds, and then the next episode'
        Kind = 'then'; Then = 'tools\gate\checks\6-credits-land.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'the same job on a build with the fix edited out (a Debug build, the fake Jellyfin, 2026-12-23), Classic: 15 of 21. After the move into the credits, and after the resume, the next episode was on screen at once, with no prompt and no countdown'
    }
    @{
        Id = 'credits-land-silo'; Class = 6; Owner = 'credits1232'
        What = 'As credits-land, on a native Silo server (the fake''s silo-native profile), where the credits are Silo''s own marker, and the file''s Credits chapter until that marker is in'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\6-credits-land.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'the same job on a build with the fix edited out (a Debug build, the fake native Silo, 2026-12-23), Drive-in: 16 of 24. After the move into the credits, and after the resume, the next episode was on screen at once, with no prompt, no countdown and no board'
    }
) }
