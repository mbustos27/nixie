# The basics gate: the Friends page in each of its states, with a picture of each at 1920 and in a narrow window. A relay on this PC and five friends
# played by a Core test (needs Node, npm ci in tools\friend-inbox, and the Core tests built).
@{
    Checks = @(
        @{
            Id       = 'friends124'
            Class    = 4
            Owner    = 'friends124'
            What     = 'Friends is a tab that counts what waits; one switch, by keyboard, both ways, and an update turns nothing on; a new friend''s card asks what they see and shares nothing until it is answered; Online, Watching (film and episode) and Away show as they change; Nothing and off take it back at the friend''s end; suggestions have Play, or say the title isn''t in this library; five cards don''t overlap and nothing is past the window''s edge'
            Kind     = 'script'
            Script   = 'tools\ui-harness\friends\run.ps1'
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 8
            Fails173 = 'new after 1.23.11 (Friends, people first): no build before it has the tab, the one switch or the question on the card'
        }
    )
}
