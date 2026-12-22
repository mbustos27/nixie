# The basics gate (Nixie 1.21, what's new): Shuffle, the release calendar and Home's "On your other devices", on the fake server only.
# tools\ui-harness\offscreen\then-121-whatsnew.ps1. All four themes: the row, the card and the calendar are drawn in each.
@{ Checks = @(
    @{
        Id = 'whatsnew121'; Class = 3; Owner = 'whatsnew121'
        What = 'A play on another device comes to Home by itself and Continue here starts it there, Back on its card; the calendar opens with its lines under its title, says when it could not be read, and Back from a title is on the line opened; a library and a show Shuffle, a failed one says so with the keyboard still on Shuffle'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-121-whatsnew.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ FAKESERVER_WHATSNEW = '1' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'new in 1.21: no build before it has the calendar, Shuffle or the row'
    }
) }
