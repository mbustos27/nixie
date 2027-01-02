# The basics gate (Nixie 1.26.1): a show watched again and a short play on Jellyfin. The job's script is checks\5-again1261.ps1. Its own
# file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'again1261'; Class = 5; Owner = 'again1261'
        What = 'On Jellyfin: the page of a partly watched show whose first two episodes were watched again names the third on Play, and plays it; an episode played for over half a minute and left under the server''s share of the title keeps its place, and the show''s Play resumes it; so does one the window was closed over'
        Kind = 'then'; Then = 'tools\gate\checks\5-again1261.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ }
        Themes = 'all'; Sizes = 'none'; Minutes = 5
        Fails173 = 'new in 1.26.1: before it Play named the first episode never watched, and the place was gone'
    }
) }
