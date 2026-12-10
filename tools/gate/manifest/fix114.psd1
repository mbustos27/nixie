# The basics gate (Nixie 1.14, the fixes of 1.13's known issues, wip/114-fix113): a Silo episode's quick start doesn't wait for Silo's
# kept audio of its show where there is nothing to choose, and the read of it begins with the play. Against the fake server's
# silo-native profile only (never a real server nor the local Silo QA server). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'silo-audio-start-one'; Class = 6; Owner = 'fix114'
        What = 'On a native Silo sign-in, Play on an episode whose file lists one audio track, with Silo''s audio-prefs answered 8 s late: Silo''s playback start is asked less than 2 s after the read of the show''s audio reached Silo (1.13: 3 s), and the video shows; nothing asked of Silo''s Jellyfin layer'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\6-silo-audio-start.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_audio_listed": 1}'; GATE_AUDIO_START = 'one' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'revert-run on 1.13.0 (63344386, Classic): the backend asks audio-prefs and waits its 3 s before the plan, so the start comes 3 s after the read'
    }
    @{
        Id = 'silo-audio-start-two'; Class = 6; Owner = 'fix114'
        What = 'On a native Silo sign-in, Play on an episode with two audio tracks whose show Silo keeps in Japanese, with audio-prefs answered 2.5 s late: the show''s audio is read once (the read begun as the play went out is the one the start waits for), Silo''s playback start asks for Japanese, the video shows; the time from Play to the start is in the log'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\6-silo-audio-start.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_AUDIO_START = 'two' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'guards the joined read (passes on 1.13.0 too: one read, Japanese): not a revert check; silo-audio-start-one is'
    }
    @{
        Id = 'quick-start-long'; Class = 6; Owner = 'fix114'
        What = 'quick-start (manifest\start113.psd1) with the series'' episodes read 25 s late, past the backend''s 20 s wait for them (a long show, BH-113 m2): Shift+N pressed early says "Loading the next episode" and plays the next episode once the rest comes; the server hears E1 stopped once and E2 playing, from the backend only'
        Kind = 'then'; Then = 'tools\gate\checks\6-quick-start.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ QUICK_LIST_MS = '25000'; GATE_ID = 'quick-start-long' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 10
        Fails173 = 'revert-run on 1.13.0 (63344386, Classic, its own backend): the press waits 20 s in the backend and does nothing; E2 never shows'
    }
) }
