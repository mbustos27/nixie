# The basics gate (Nixie 1.13), foryou's checks: D2, the For you view in Movies and Shows. The pattern: tools\gate\README.md. Four
# themes: each draws the strip's entry (Cinematic its sections), the rows in the grid's place and the grid's way back its own way.
@{ Checks = @(
    @{
        Id       = 'foryou'
        Class    = 4
        Owner    = 'foryou113'
        What     = 'Movies'' strip has For you right after All; clicked, the Genres tiles and New in Movies'' posters on screen, one row under the other, with Nixie''s rows after them (Because you watched, Franchises), the grid, its A to Z and its Sort gone and For you alone lit; the keyboard on For you: Down reaches the first row and Right moves along it; a genre tile opens that genre''s page (its titles, Movies lit) and Back comes back to the rows; R keeps them; Home and back keeps them; Shows opens at All and offers For you; For you clicked again shows the grid, All lit'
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
) }
