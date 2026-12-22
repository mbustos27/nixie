# Friends' suggestions on a profile with an age limit, on the fake server only. tools\ui-harness\offscreen\then-122-suggest-age.ps1. Two themes: the page is
# one page every theme shares; what a theme changes is its colors.
@{ Checks = @(
    @{
        Id = 'suggest-age'; Class = 3; Owner = 'suggestage122'
        What = 'Signed in natively as a PG profile ("Kids") with three suggestions kept on this PC: Friends names the films rated PG or under, by the server''s names, says "Some suggestions are hidden." and names no film above PG, in a note either; with the profile''s limits refused (503) it names none, and the next visit after that does'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-122-suggest-age.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_profiles": "kids", "native_watchlist_seed": 2}'; SN_PROFILE = 'Kids' }
        Themes = @('Classic', 'Cinematic'); Sizes = 'none'; Dev = $true; Minutes = 10
        Fails173 = '1.21.1 and before name every suggested film, over the limit too'
    }
) }
