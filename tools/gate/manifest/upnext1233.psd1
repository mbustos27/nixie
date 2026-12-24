# The basics gate (Nixie 1.23.3): Home's Up next on a Silo profile whose next episodes are in Silo's Continue Watching row (its Next Up
# mode "combined": no Next Up row listed). Against the fake server's silo-native profile only. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'silo-upnext'; Class = 4; Owner = 'upnext1233'
        What = 'On a native Silo Home whose next episodes come in Silo''s Continue Watching row: Up next shows them (Drive-in''s sign lists four and its link counts them all, never "Nothing up next"; Classic and Cinematic have an Up next row; Editorial''s UP NEXT lines hold a next episode), Continue watching keeps the titles under way, and the log''s Next up line says where its cards came from.'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-1233-silo-upnext.ps1'; Steps = 'wait:3'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes = 'all'; Sizes = 'none'; Minutes = 6
        Fails173 = 'not revert-run off-screen; before 1.23.3 the Next up line reads "not listed (Silo shows next episodes in Continue watching, or has none); 0 shown" and Drive-in''s sign says "Nothing up next" (the unit tests'' revert check: 23 fail)'
    }
) }
