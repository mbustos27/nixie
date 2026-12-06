# The basics gate (devlogs, 2026-12-06): Settings > About > Detailed logs and the detailed log, class 7 (settings). A gate
# run has a data folder, so its log is detailed in any build, release package included; NIXIE_LOG_LEVEL on the PC decides
# instead (the check reads it and expects what the app shows then). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'devlogs'; Class = 7; Owner = 'devlogs'
        What = 'Settings > About shows the Detailed logs switch on screen, named for Narrator, with its words ("Keeps a fuller log on this PC to help track down problems. Nothing is sent anywhere.") and why a test copy logs in full either way; off by default, turned on it reads on and is saved, turned off again it reads off and is saved off, the page kept (with NIXIE_LOG_LEVEL set: shows its choice, not changeable); the app log has its [run] line (version, level and why, Windows, display, themes; no folder, server or user), Debug lines ending with their class and thread, the server''s requests by path only (no query, token, header or address) and the Settings page shown; the backend, when it ran, at DEBUG'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-devlogs.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = 'all'; Sizes = 'none'; Minutes = 10
        Fails173 = 'main before devlogs (ab053a64): no Detailed logs switch, no [run] line and no Debug line (Serilog at Information): the switch, header and Debug checks fail'
    }
) }
