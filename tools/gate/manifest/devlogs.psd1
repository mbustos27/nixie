# The basics gate (devlogs, 2026-12-06): Settings > About > Detailed logs and the detailed log, class 7 (settings). A gate
# run has a data folder, so its log is detailed in any build, release package included. NIXIE_LOG_LEVEL decides instead when
# a job has it; the gate leaves the PC's own out of every job (the owner's is set for the user), so the check runs both ways
# on purpose (the review's Minor): 'devlogs' without it (the switch's steps) and 'devlogs-env' with it (the switch shows its
# choice and can't be changed). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'devlogs'; Class = 7; Owner = 'devlogs'
        What = 'Settings > About shows the Detailed logs switch on screen, named for Narrator, with its words ("Keeps a fuller log on this PC to help track down problems. Nothing is sent anywhere.") and why this copy logs in full either way; off by default, turned on it reads on and is saved, turned off again it reads off and is saved off, the page kept; the app log has its [run] line (version, level and why, Windows, display, themes; no folder, server or user), Debug lines ending with their class and thread, the server''s requests by path only (no query, token, header or address) and the Settings page shown; the backend, when it ran, at DEBUG'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-devlogs.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = 'all'; Sizes = 'none'; Minutes = 10
        Fails173 = 'main before devlogs (ab053a64): no Detailed logs switch, no [run] line and no Debug line (Serilog at Information): the switch, header and Debug checks fail'
    },
    @{
        Id = 'devlogs-env'; Class = 7; Owner = 'devlogs'
        What = 'With NIXIE_LOG_LEVEL=debug, as the owner''s PC has it: Settings > About shows the Detailed logs switch on, with its words and "Set on this PC by NIXIE_LOG_LEVEL.", and it can''t be changed; the app log has its [run] line (level debug, set by NIXIE_LOG_LEVEL), Debug lines ending with their class and thread, the server''s requests by path only; the backend, when it ran, at DEBUG'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-devlogs.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_LOG_LEVEL = 'debug' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'main before devlogs (ab053a64): no Detailed logs switch and no Debug line (NIXIE_LOG_LEVEL not read): the switch, header and Debug checks fail'
    }
) }
