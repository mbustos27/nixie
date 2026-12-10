# The basics gate (Nixie 1.13, the clear stream): what a viewer reads. Home's once-only hints and the Collections page's trending
# offer each close by their X and do only that (still the same page, nothing turned on), Turn off turns both keyless lookups off,
# and none comes back; the line under Made by Nixie says where it is made. A harness run has no hints or offers (prepare.ps1's
# HintsDone): this check asks for them, and turns the keyless lookups on, which a dev build sends to the fake server (Dev). The
# hint and the offer are drawn in every theme's shell and Collections page: every theme.
@{
    Checks = @(
        @{
            Id       = 'clear113-hints'
            Class    = 4
            Owner    = 'clear113'
            What     = 'the first Home says Getting around with an X that only closes it; the next Home says franchise names and awards are on, with Turn off (both lookups off) and an X; the Collections page says under Made by Nixie where it is made, and offers the trending rows (Trakt, TMDb) under it, whole in view once the keyboard reaches it, with an X that turns nothing on; none comes back; the account menu''s Journal opens a page with no Diary on it'
            Kind     = 'then'
            Then     = 'tools\ui-harness\offscreen\then-113-clear.ps1'
            Steps    = 'home'
            Settings = @('HintsDone=false', 'QueuedHints=["home-tour","outside-on"]', 'HintsStarted=true', 'LookUpTmdbExports=true', 'LookUpWikidata=true')
            Env      = @{ FAKESERVER_COLLECTIONS = '1' }
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 8
            Fails173 = 'new in 1.13 (the clear stream): no build before it has the hints, the offer or the line'
        }
        @{
            # pass 2's "empty rows that say why": every theme's Home draws the line in its own place (HomeViewModel.Watching.cs)
            Id       = 'clear113-empty-rows'
            Class    = 4
            Owner    = 'clear113'
            What     = 'with Continue watching and Up next empty on the server (its rules) and R, Home says in one line in their place why they are not there, drawn whole inside the window and read whole by Narrator, with no failure said; the rules off and R again, the line goes'
            Kind     = 'then'
            Then     = 'tools\ui-harness\offscreen\then-113-empty.ps1'
            Steps    = 'home'
            Themes   = 'all'
            Sizes    = 'none'
            Minutes  = 10
            Fails173 = 'new in 1.13 (the clear stream): no build before it has the line'
        }
        @{
            # pass 2's "an X and don't show again on every notice kind": every theme's Home draws the notice (HomeNoticeSlot)
            Id       = 'clear113-notice-kind'
            Class    = 4
            Owner    = 'clear113'
            What     = 'a title removed from Continue watching: its notice has Undo, Don''t show these again and its X, whole and apart; the button turns that kind off and does only that (the notice says so and where it comes back, no Undo, still Home, nothing sent); the next removal is done with no notice, and Ctrl+Z still undoes it (1.14.1, BH-1141-m1: the title and its resume point back); Settings > Appearance says what is off and Show them again brings it back on Home'
            Kind     = 'then'
            Then     = 'tools\ui-harness\offscreen\then-113-notice.ps1'
            Steps    = 'home'
            Themes   = 'all'
            Sizes    = 'none'
            Minutes  = 10
            Fails173 = 'new in 1.13 (the clear stream): no build before it has the button'
        }
        @{
            # pass 2's "an offline banner over cached content": every theme's Home draws the banner (LoadStateView)
            Id       = 'clear113-offline'
            Class    = 4
            Owner    = 'clear113'
            What     = 'with no answer for Continue watching and Up next (the server''s rules: 511, the connection) and R, Home shows its saved page under a banner that says the server can''t be reached and that Home shows what was saved on this PC, with Try again drawn inside the window and no other failure said; the rules off and Try again, the banner goes; 1.14.1 (BH-1141-M1): Back to a stale kept Home with no answer says the same in the same words, and Back once the server answers again (after R''s banner) takes the bar away, no empty bar with only Try again left'
            Kind     = 'then'
            Then     = 'tools\ui-harness\offscreen\then-113-offline.ps1'
            Steps    = 'home'
            Themes   = 'all'
            Sizes    = 'none'
            Minutes  = 10
            Fails173 = 'new in 1.13 (the clear stream): no build before it has the banner'
        }
    )
}
