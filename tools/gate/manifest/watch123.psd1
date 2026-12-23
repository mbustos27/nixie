# The basics gate (Nixie 1.23, one-click watch invites): with the inbox off the screen says what one-click needs and has the switch, and the older ways are
# whole under "Connect another way"; a friend's row opens the screen with that friend picked; Invite and the friend's Join are all it takes, through the
# relay's room; a friend's invite is a card with Join and Not now and is never joined by itself; Not now and Leave tell the other side; the player has
# the chip and Leave. A relay on this PC and a friend played by a Core test (needs Node, npm ci in tools\friend-inbox, and the Core tests built).
@{
    Checks = @(
        @{
            Id       = 'watch123'
            Class    = 4
            Owner    = 'watch123'
            What     = 'Watch together in one click: Invite and the friend''s Join are all it takes, through the relay''s room; a friend''s invite is a card with Join and Not now and is never joined by itself; Not now and Leave tell the other side at once; the player has the chip and Leave; the older ways are whole under Connect another way; a Join that joins nothing leaves the card with the keyboard on Join, and its going later moves no keyboard; the friend inbox turned off with an invite out takes the invite back, so the friend''s card goes at once; after 10 more openings the screens and their view models are let go (at most 1 alive)'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchflow\run.ps1'
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 5
            Fails173 = 'new in 1.23 (one-click invites): no build before it has Invite, the card or the chip'
        }
        @{
            Id       = 'watch123-direct'
            Class    = 4
            Owner    = 'watch123'
            What     = 'The same with this Nixie''s Direct link on: a direct link between the two PCs says so; a friend whose Direct link is off is followed into the relay''s room with nothing pressed'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchflow\run.ps1'
            Env      = @{ NIXIE_WATCH_DIRECT = '1' }
            Themes   = @('Classic')
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 6
            Fails173 = 'new in 1.23 (one-click invites)'
        }
    )
}
