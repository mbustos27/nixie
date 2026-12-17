# The basics gate (Nixie 1.16, home fixes): H1, Watch tonight draws each show once on a native Silo Home (several episodes of one show come
# from the fake: FAKESERVER_WT_EPISODES=1), with the fake's posterless titles (FAKESERVER_POSTERLESS=60) in the More like row (read in the
# shot; UI Automation can't tell a poster from a blank tile). Against the fake server only. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'home-repeats-silo'; Class = 4; Owner = 'homefix116'
        What = 'On a native Silo Home, in every theme: Watch tonight draws each show once although Silo sends several episodes of it, and a More like row is drawn from the titles with a poster first (shot: home-repeats-*).'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\4-home-repeats.ps1'; Steps = 'wait:3'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; FAKESERVER_WT_EPISODES = '1'; FAKESERVER_POSTERLESS = '60' }
        Themes = 'all'; Sizes = 'none'; Dev = $false; Minutes = 10
        Fails173 = 'revert-run on the build without the fix (f1642347, Classic; 11 of 12 pass): Watch tonight draws two shows twice (Mirror of Lowtown, A Signal in Winter), four and two episodes as separate cards'
    }
) }
