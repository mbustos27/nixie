# The basics gate (Nixie 1.21, Silo, your way): Settings > Playback's connection-speed check and the Silo profile's settings, on the fake
# server's silo-native profile only (never a real server). All four themes: the cards are drawn in each. checks\7-playback121.ps1.
@{ Checks = @(
    @{
        Id = 'playback121'; Class = 7; Owner = 'playback121'
        What = 'Settings > Playback: Check speed shows a rate and a suggested quality and changes nothing until Use away, which sets that one; on Silo each setting says where its value comes from, a change stays on this PC with no write, Use profile''s takes it back, Save to Silo profile writes that one setting, and says so when a value set on Silo for this device beats it; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\7-playback121.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'not revert-run on an older build: before 1.21 Settings has no Check speed button and no Silo profile card, so the first checks fail'
    }
) }
