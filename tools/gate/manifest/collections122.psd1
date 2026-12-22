# The basics gate (Nixie 1.22): franchises on a Silo whose box sets are off. Against the fake server's silo-native profile only, with 25,000 titles.
@{ Checks = @(
    @{
        Id = 'collections122'; Class = 4; Owner = 'collections122'
        What = 'with the server''s box sets off, Collections shows franchises made from the titles and a Next in for one that was begun, and a franchise opens with its films; Home''s first cards come after a restart'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-122-collections.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_box_sets":"off"}'; FAKESERVER_BIG_LIBRARY = '25000'; FAKESERVER_COLLECTIONS = '1' }
        Themes = @('Classic', 'Cinematic'); Sizes = 'none'; Minutes = 8
        Fails173 = 'not revert-run; before 1.22 such a server has no franchise and no Next in'
    }
) }
