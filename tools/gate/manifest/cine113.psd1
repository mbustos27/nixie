# The basics gate (Nixie 1.13), cine's checks: Cinematic's keys and layout from the Cinematic hunt (sg1122, Part 2's Feel #1, #5
# and #7; F1, F2 and F7). The pattern: tools\gate\README.md. The top bar's Down is shared, so its part runs in every theme; the
# rest are Cinematic's own (the hero, the item and library stages, Home's rows, the 1,400 px template swap, the library skeleton).
@{ Checks = @(
    @{
        Id       = 'cine-keys'
        Class    = 4
        Owner    = 'cine113'
        What     = 'straight after sign-in, keyboard Down on the top bar''s tab reaches the page, on screen, and in a window narrow enough to fold the tabs, Down on the sections button too, no menu (every theme); Cinematic: keyboard Right from the hero''s Play reaches its next button and Left comes back; Down from a season page''s Play leaves it and Up comes back to Play; Right from the library stage''s Play reaches More info; Down along Home''s rows leaves the row after the keyboard''s drawn; the keyboard''s card kept, on screen, through resizes across 1,400 px on Home and in a library; two libraries opened in a row with their answers held put their placeholders where the cells land (1920 x 1080 and 1280 x 720)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-cine113.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ FAKESERVER_REAL_SHAPE = '1' }
        Themes   = 'all'
        Sizes    = 'none'   # it sizes the window itself
        Dev      = $false
        Minutes  = 15
        Fails173 = '1.12.5, the base of 1.13 (2026-12-09): Cinematic 8 of 18, every part failing but one size of the skeleton: Down on the Home tab, Right from the hero''s and the library stage''s Play and Down from a season page''s Play leave the keyboard where it was; the row after the keyboard''s has no card drawn; at 1280 x 720 nothing has the keyboard and back at 1920 x 1080 another card has it, off screen (Home and a library); the placeholders 25, 11 and 9 px off the cells. Classic 6 of 7 (Down on the Home tab)'
    }
) }
