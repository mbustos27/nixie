# The basics gate (Nixie 1.12.2, stream sess): switching between a Jellyfin sign-in and a native Silo one. The owner's 1.12.0 log showed
# the Jellyfin websocket redialling the old server after a Jellyfin sign-in, Sign out, then a native Silo sign-in; the Silo checks
# (silo111.psd1) start from a fresh native sign-in and never switch. Against the run's fake Jellyfin and a second fake with the
# silo-native profile (checks\1-signin-switch.ps1 starts it), never a real server and never the local Silo QA server. Its own file, so no
# other stream writes it.
@{ Checks = @(
    @{
        Id = 'sess-switch'; Class = 1; Owner = 'sess1122'
        What = 'Signed in to a Jellyfin server (its websocket open), Sign out, then a Silo server''s own address signed in natively by password: Home, Silo''s events socket open, and in the minute after the sign-out no Jellyfin socket dial to the old server (none after the native sign-in, none 1 s after the Logout) and none open; a restart with the saved native session opens Home signed in with no dial; Sign out of Silo, the Jellyfin server''s row, Quick Connect: Home on it, its websocket open again, and Silo''s events socket closed'
        Kind = 'then'; Then = 'tools\gate\checks\1-signin-switch.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = @('DriveIn'); Sizes = 'none'; Minutes = 8
        Fails173 = 'revert-run on the 1.12.1 package (sg1121-art\dist): after the sign-out its socket dials the old server again and again (1 s, 1.5 s, 2.25 s... apart), refused 403, through the native sign-in and on; the dial checks fail'
    }
) }
