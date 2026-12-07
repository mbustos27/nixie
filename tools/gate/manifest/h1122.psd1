# The basics gate (Nixie 1.12.2 hotfix): a paused show on Silo never plays again by itself. Silo ends a play session that stays
# paused too long (410 playback_session_paused_timeout); 1.12.1 opened a new session at once and played on, unwatched (the owner's
# and a friend's bug, 6 Dec). Against the fake server's silo-native profile with a 20 s paused timeout (never a real server).
@{ Checks = @(
    @{
        Id = 'h1122-paused'; Class = 6; Owner = 'h1122'
        What = 'A film paused past Silo''s paused timeout (20 s here): 30 s after Silo ends its session the player is still paused on the same frame, with no new session and nothing more sent for the ended one; Play opens one new session from the spot and the film plays; leaving sends one stop, none for the ended session; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_paused_timeout": 20}'; GATE_SILO111 = 'paused' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run (a hotfix night): on 1.12.1 Silo''s end restarts the film at once and it plays on, so "30 s after" fails (not paused, a second start); the unit revert checks cover it (backend PausedEndTest: 7 of 8 fail on 1.12.1''s bridge.py)'
    }
) }
