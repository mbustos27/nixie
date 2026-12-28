# The basics gate (Nixie 1.23.10, the Libraries review's Majors 1 to 3): a library page on a native Silo sign-in. A library Silo refuses
# says so in a refusal's words (never "connection"); a pause Silo asks for part way is waited out; one longer than the reader waits stops
# the read, said in the count, with "Load the rest" in the toolbar, which goes on from where it stopped by the keyboard and by the mouse
# until every title is in; Sort offers neither Date played nor Play count. Against the fake server's silo-native profile only (never a real
# server). The job's script is checks\4-lib12310.ps1. One toolbar serves every theme's library page; Classic and Editorial are the two
# whose count is drawn in different places. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'lib12310'; Class = 4; Owner = 'lib12310'
        What = 'on a native Silo library of 40,000 shows: refused (403), the page says it couldn''t load the library in a refusal''s words, never "connection"; Try again by Enter once Silo answers shows it; a 15 s pause Silo asks for part way is waited out with no "didn''t load" and no request before it is over; a 125 s pause stops the read: the count says the rest didn''t load and "Load the rest" shows whole beside Sort; by Enter and then by a click it reads on (the keyboard on Sort after it), no request before Silo''s pause is over, until the count says 40,000 shows; Sort''s menu has neither Date played nor Play count'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\gate\checks\4-lib12310.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_BIG_SHOWS = '40000' }
        Themes = @('Classic', 'Editorial'); Sizes = 'none'; Dev = $true; Minutes = 15
        Fails173 = 'not revert-run on an older build as a whole (Libraries12310Tests is the revert check: 21 of its 25 fail with the fixes off). By the code of 1.23.9 (12e6f019): the refused library says "Check this PC''s connection"; the 15 s pause stops the read 3 s after the 429 ("the rest didn''t load"); there is no "Load the rest" button; Sort''s menu offers Date played and Play count'
    }
) }
