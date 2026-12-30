# The basics gate (Nixie 1.23.11, the Home rows hunt's M1 and M2): Home's rows on a native Silo sign-in. The keyboard stays on the same
# title when a slow answer changes the row it is in, and a read that failed is still said on the next visit (never shown as an empty
# row), then asked again after its wait. Against the fake server's silo-native profile only (never a real server). The job's script is
# checks\4-home12311.ps1. 1.23.12: Editorial too, and parts 6 to 8. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'home12311'; Class = 4; Owner = 'home12311'
        What = 'on a native Silo Home at 1920 x 1080: with the keyboard on Continue watching''s second card, a slow answer that changes nothing keeps it there, and one that adds a card at the front keeps it on the same title (Right then goes one card on); after Silo refuses Home''s rows, Home says "Some of Home couldn''t be loaded" over the saved cards; a visit after the 15 s wait asks again and, refused again, says so again; once Silo answers, Home opened again at once still says so (no request before its 30 s wait, never "Nothing to continue or up next"), and after the wait asks again and shows the rows with no warning; Back to a Home with the warning asks again once its wait is over; a favorite made on a film''s page costs one read of Home after Back, not a second at the next visit; and Back to a Home left while its refresh was on its way shows the row as it is now, with the keyboard on its title'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\gate\checks\4-home12311.ps1'; Steps = 'wait:3'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes = 'all'; Sizes = 'none'; Minutes = 12
        Fails173 = 'not revert-run on an older build as a whole (HomeRows12311Tests is the revert check). On 1.23.10 (c0e0dc88) the hunt''s draft of part 2 failed in all three themes (the keyboard on another title after the answer), and its draft of parts 3 to 5 showed no warning on the second visit'
    }
) }
