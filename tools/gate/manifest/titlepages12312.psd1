# The basics gate (Nixie 1.23.12, the title pages' hunt): what a film's, an episode's and a show's page offers after a play or a mark, when
# part of it couldn't be loaded, and in a narrow window. The job's script is checks\5-titlepages12312.ps1. Its own file, so no other
# stream writes it.
@{ Checks = @(
    @{
        Id = 'titlepages12312'; Class = 5; Owner = 'titlepages12312'
        What = 'on a native Silo sign-in: a film with a resume point marked watched offers Play alone; a film and an episode stopped part way offer Resume and Play from start within 10 s, with no refresh; a show whose seasons the server refuses says so with Try again, which keeps the keyboard when refused again and hands it to an episode once it answers; a show that couldn''t be loaded shows no Play and the keyboard is on Try again, then on Play once it loads; at 900 wide Classic''s episode rows keep their menu button and Editorial its Cast & crew link, and at 1280 Drive-in''s "Starring" stays beside the board'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\gate\checks\5-titlepages12312.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_REAL_SHAPE = '1'; FAKESERVER_LONG_EPISODE = '1' }
        Themes = 'all'; Sizes = 'none'; Minutes = 12
        Fails173 = 'run on the code before the fixes (532f12eb) during 1.23.12: Classic, Drive-in and Editorial 10 of 18 each: Resume stays after the mark and Play has no Resume after a stop (film and episode), no words or Try again for the refused seasons, Play drawn and focused on the show that couldn''t be loaded, and each theme''s narrow window. Cinematic has no run on that code.'
    }
) }
