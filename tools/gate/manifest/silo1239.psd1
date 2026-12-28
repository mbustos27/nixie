# The basics gate (Nixie 1.23.9, the shipped-feature review's Majors 2 and 3): on a native Silo sign-in, the server's collections that
# couldn't be read are said so on Collections (a warning with Try again, never "No collections yet"), and a Silo collection's page offers
# neither Watched nor Favorite. Against the fake server's silo-native profile only (never a real server), which answers
# GET /api/v2/collections/server 403 from the start (the LatencyRule). The job's script is checks\4-silo1239.ps1. One Collections page and
# one Collection page serve every theme; Classic and Cinematic are the two the heading's place differs in. Its own file, so no other
# stream writes it.
@{ Checks = @(
    @{
        Id = 'silo1239'; Class = 4; Owner = 'silo1239'
        What = 'with Silo refusing its collections (403), Collections shows a warning under its heading that they couldn''t be loaded, in a refusal''s words (never "connection", never "No collections yet"), whole under the top bar before and after the keyboard goes onto the page; Try again by Enter while it still refuses: one read, the warning again; once Silo answers, Try again by a click: the warning gone and the server''s collections shown, still Collections; a server collection''s page offers neither Watched nor Favorite and sends no mark'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\gate\checks\4-silo1239.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        RunArgs = @{ LatencyRule = '^/api/v2/collections/server=status:403' }
        Themes = @('Classic', 'Cinematic'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'run on 1.23.8''s code (0ae6cf3a) during 1.23.10: Classic 11 of 14, Cinematic 11 of 14: there is no warning (not drawn, no Try again), so its words and its place under the heading fail too, and the run stops there. The collection page''s buttons are not reached on that code, so their check has no run on it.'
    }
) }
