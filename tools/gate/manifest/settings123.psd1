# The basics gate (Nixie 1.23, the Settings pass). Against the fake server only. The script is ui-harness\offscreen\then-123-settings.ps1.
@{ Checks = @(
    @{
        Id = 'settings123'; Class = 7; Owner = 'settings123'
        What = 'Settings as a person goes through it: every group has its title; Find a setting finds a switch that is a row of a list (Spotlight) and opens that list, and Esc shuts it and shows everything again; "credits" shows only the skip settings that say it; "friend inbox", "direct link" and "friend status" each bring their card on screen (Friend status''s switch is on the Friends page: the words open the Friend inbox card, which says so); a list the find opened and the person shut stays shut at the next key, and one they opened again stays open after Esc; a seeded skip rule''s show and a seeded sign-in''s name each bring their own row''s button on screen, and nothing typed starts the mpv backend (the person opening Skip rules does, once); "sign-ins" and "remove server" open the saved server''s card; with the window sized to 1280x800 (the walk fails at any other size), Tab goes from the Find box to the page''s end with a name at every stop, Home''s switches after Appearance, Playback as quality, the volume step, Skipping, In the player, and Advanced just above About, every stop in view and whole; the same at 900x600, also with every list open; SyncPlay''s button works on a Jellyfin sign-in'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-123-settings.ps1'; Steps = 'wait:1'; Settings = @()
        Themes = @('Classic', 'Editorial', 'Cinematic', 'DriveIn'); Sizes = 'none'; Dev = $false; Minutes = 10
        Fails173 = 'new in 1.23: the base build has no Home group, and "spotlight" in Find a setting says No settings match'
    }
    @{
        Id = 'settings123-silo'; Class = 7; Owner = 'settings123'
        What = 'On a native Silo sign-in, Settings > Other devices: SyncPlay''s button is off and its card says it is not available on Silo and names Watch together; the Silo profile card shows'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\ui-harness\offscreen\then-123-settings.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; SP_PARTS = 'groups' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $false; Minutes = 6
        Fails173 = 'new in 1.23: on 1.22.0 the button is on and the group list it opens is always empty'
    }
) }
