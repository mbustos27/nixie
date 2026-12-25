# The basics gate (Nixie 1.23.6): what is drawn over what. The text-over-picture hunt's findings, each as the reader sees it, at
# 1920x1080 and 1100x900, on the fake server's overlap fixtures (a very long film title, a 14-season show whose episode under way is
# in season 12) with every picture white: the worst a picture can be for light words. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'overlap1236'; Class = 5; Owner = 'overlap1236'
        What = 'Over a white picture, at 1920 and 1100 wide: the hero''s and a long-titled film''s words keep their contrast to the end of every line (3:1 the title, 4.5:1 the rest); the top bar''s tabs (4.5:1) and the window''s buttons (3:1) keep theirs while a long show''s page and a film''s scroll under the bar; on a 14-season show the current season is on screen among the seasons with the keyboard still on Play, after a resize too, and a walk along the seasons with the keyboard is not pulled back; in Editorial the first episode is on the first screen; # and A to Z are all on screen in the library at 1100; See all opens with the keyboard on its first card, and Back goes Home.'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-1236-overlap.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_THEME = 'Dark'; FAKESERVER_ART = 'white'; FAKESERVER_OVERLAP = '1'; FAKESERVER_COLLECTIONS = '1'; FAKESERVER_REAL_SHAPE = '1'; FAKESERVER_LONG_EPISODE = '1' }
        Themes = 'all'; Sizes = 'none'; Minutes = 30
        Fails173 = 'run on the build before the fixes (639bc616), 1.23.5''s code: Classic fails the bar (tabs under 4.5:1 on a scrolled page) and See all (the keyboard on Back); Drive-in the hero''s words, the season, the letters and See all; Cinematic the words at 1100, the season, the window''s buttons and See all; Editorial the words at 1100 and the first episode'
    }
    @{
        Id = 'overlap1236-light'; Class = 5; Owner = 'overlap1236'
        What = 'In the light theme, Classic''s top bar keeps its tabs at 4.5:1 and the window''s buttons at 3:1 while a long show''s page and a film''s scroll under it (it kept the dark theme''s white words over the page''s light ground).'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-1236-overlap.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_THEME = 'Light'; FAKESERVER_ART = 'white'; FAKESERVER_OVERLAP = '1'; FAKESERVER_COLLECTIONS = '1'; FAKESERVER_REAL_SHAPE = '1'; FAKESERVER_LONG_EPISODE = '1'; OF_PARTS = 'bar' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 15
        Fails173 = 'run on the build before the fixes (639bc616): the tabs are 1.6 to 1.8:1 once the page scrolls'
    }
) }
