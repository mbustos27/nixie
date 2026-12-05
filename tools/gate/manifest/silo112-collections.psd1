# The basics gate (Nixie 1.12, "Silo extras", the bug hunt's m8): Collections in Silo's own order on a native Silo server, against the
# fake server's silo-native profile only (never a real server, never the local Silo QA server: that one has its opt-in live check,
# ui\FluentFin.Core.Tests\LiveSiloCollectionsTests.cs). Until 1.12's fix round the fake answered GET /api/v2/collections/server 404, so
# the order never ran here. The job's case is in checks\8-silo111-native.ps1 ('collections-order'); it ends with the zero-Jellyfin
# check, as every silo111 job. One Collections page serves every theme, and the order doesn't depend on the size. Its own file, so no
# other stream writes it.
@{ Checks = @(
    @{
        Id = 'silo112-collections'; Class = 4; Owner = 'silo112-collections'
        What = 'Collections'' row "The server''s collections" shows Silo''s collections in Silo''s own order: the server''s as collections/server lists them (the order its owner set, which on the fake isn''t the names''), then the profile''s own as collections lists them; collections/server read by the app and answered; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'collections-order' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 8
        Fails173 = 'not revert-run on an older build: before 1.12 Silo''s collections were sorted by name (SiloClient.GetBoxSets), which fails the order check (it names both orders)'
    }
) }
