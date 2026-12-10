# The basics gate (Nixie 1.13, the start stream): an episode starts before its series' episodes are read, and a Next pressed
# before they come still plays the next episode. Against the fake server only (its Jellyfin profile), the play's read of the
# series answered 15 s late (a latency rule the check sets once the season page is open; the season page's own reads name
# their season). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'quick-start'; Class = 6; Owner = 'start113'
        What = 'Play on an episode: it plays while the series'' episodes are still being read (its Playing report before that read is answered); Next is on and named "Next episode" meanwhile; Shift+N pressed then plays the next episode once the rest comes, the server hearing E1 stopped once and E2 playing from the backend only; Shift+P plays E1 again; the Next button is named after E2'
        Kind = 'then'; Then = 'tools\gate\checks\6-quick-start.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ QUICK_LIST_MS = '15000' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 10
        Fails173 = 'revert-run on 1.12.5 (de8acc54, Classic): the play waits for the series read, so the episode''s Playing report comes after it is answered (the start case fails) and Next is already named after E2 (the rest-still-coming case fails)'
    }
) }
