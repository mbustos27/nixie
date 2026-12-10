# The basics gate (Nixie 1.13), foryou's checks: D2, the For you view in Movies and Shows. The pattern: tools\gate\README.md. Four
# themes: each draws the strip's entry (Cinematic its sections), the rows in the grid's place and the grid's way back its own way.
@{ Checks = @(
    @{
        Id       = 'foryou'
        Class    = 4
        Owner    = 'foryou113'
        What     = 'Movies'' strip has For you right after All; clicked, the Genres tiles and New in Movies'' posters on screen, one row under the other, with Nixie''s rows after them (Because you watched, Franchises), the grid, its A to Z and its Sort gone and For you alone lit; the keyboard on For you: Down reaches the first row and Right moves along it, Enter on a Genres tile opens its page with the keyboard on its first title (Right the next) and the Back key comes back to that tile; a gamepad the same (D-pad Down, Right and Up, A, B; 1.14); a genre tile opens that genre''s page (its titles, Movies lit) and Back comes back to the rows; R keeps them; Home and back keeps them; Shows opens at All and offers For you; For you clicked again shows the grid, All lit'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-foryou113.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ FAKESERVER_REAL_SHAPE = '1' }
        Themes   = 'all'
        Sizes    = 'none'   # it sizes the window itself
        Dev      = $false
        Minutes  = 15
        Fails173 = '1.13''s base (wip/113-cine, 06c2c3ab): no For you on the strip, so every part fails from the first'
    }
    @{
        # 1.14 (the review's Major 1): a genre tile at real scale, its page made from the library index on this PC
        Id       = 'foryou-big'
        Class    = 4
        Owner    = 'foryou113'
        What     = 'At real scale (the Archive''s 152,800 films; 190,500 titles in the library index, read first): the Archive''s For you, then its Western tile: the genre''s first titles drawn within 5 s of the tile''s Invoke (UI Automation''s own takes about 2.5 s) and every title of it in within 10 s, from the library index on this PC, with no page of the Archive read from the server for it'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-foryou113.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ FAKESERVER_BIG_LIBRARY = '152800'; FAKESERVER_BIG_SHOWS = '37700'; FY_PARTS = 'big' }
        Themes   = @('Classic')
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 25
        Fails173 = 'before the fix (a21d4de1 with wip/113-qol merged, 12-09): the Western tile''s page read all 156 pages of the Archive from the server and kept the genre''s titles: every title in after 156.6 s (after it: 2.9 s, none read)'
    }
) }
