# The basics gate (Nixie 1.23.1, the owner: "really work on the up next on drive in"): Up next in the player. In Drive-in a marquee stands
# over the shared Next prompt near an episode's end (UP NEXT, what plays next, the seconds in nixie tubes); the prompt, its buttons and
# its keys stay the shared player's, and no other theme has a board. Against the fake server only (its Jellyfin profile and its Silo
# profile); never a real server nor the local Silo QA server. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'upnext124'; Class = 6; Owner = 'upnext124'
        What = 'Near the end of an episode, the keyboard first (no pointer yet): the Next prompt counts down, named with the next episode; in Drive-in the Up next board stands over it with the same episode and the same seconds in tubes, inside the window, over the buttons and clear of them and of the seek bar; paused, its count holds and says so; in Classic there is no board and the prompt is as it was. Esc stops the countdown and the board stays without tubes; a second Esc leaves the player where it is. Then a gamepad''s B, a click on Watch credits (12 s on the same episode still plays), the mini player (neither prompt nor board; back in full both again) and a click on the prompt (the next episode plays, nothing left over it). The season''s last episode names S2 E1; at 1280 x 800 and 2560 x 1392 the board is inside the window; through the four layout themes and back the board stands in Drive-in only; the show''s last episode shows no prompt and no board through its credits. Then what a show''s Play names (one rule): with S1 E3 part watched and E1, E2 never marked, the season''s and the series'' page say Resume S1 E3, mark E3 Up next and no other, Drive-in shows E3''s minutes left beside Play, and Play starts E3 at its point; E1 to E3 watched: Play S1 E4 with no time left; E6 watched too: Play S1 E7; all watched: Play from the start with nothing marked; none: Play S1 E1. A next episode with a really long name (S1 E6) at 1920 x 1080, 1280 x 800 and 2560 x 1392: the board holds it in two lines inside the window and is larger in the large player; Drive-in''s UP NEXT board on Home stands inside the window at the three sizes and is larger at 2560'
        Kind = 'then'; Then = 'tools\gate\checks\6-upnext124.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ FAKESERVER_LONG_EPISODE = '1' }
        Themes = @('DriveIn', 'Classic'); Sizes = 'none'; Dev = $true; Minutes = 20
        Fails173 = 'new in 1.23.1: on the base build (2649fb94) Drive-in has no Up next board: the prompt is two small buttons with the next episode named only in a tooltip'
    }
    @{
        Id = 'upnext124-silo'; Class = 6; Owner = 'upnext124'
        What = 'As upnext124, on a Silo server (the fake''s Silo profile), in Drive-in'
        Kind = 'then'; Then = 'tools\gate\checks\6-upnext124.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo'; FAKESERVER_LONG_EPISODE = '1' }
        Themes = @('DriveIn'); Sizes = 'none'; Dev = $true; Minutes = 20
        Fails173 = 'new in 1.23.1: as upnext124'
    }
    @{
        Id = 'upnext124-silonative'; Class = 6; Owner = 'upnext124'
        What = 'What a show''s Play names on a native Silo (the fake''s silo-native profile), in Drive-in: the series part of upnext124. Silo''s episode rows carry no dates, so with two episodes in progress the one Silo names for the series (play_content_id) is the one Play names and marks: E2 then E5 in progress says Resume S1 E5; E2 played again says Resume S1 E2'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\6-upnext124.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; G4_PARTS = 'series' }
        Themes = @('DriveIn'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'new in 1.23.1; not run on a build before it: with the rule before the review the same shape fails in ItemPlayRuleTests (two in progress resolved to the first of them in order)'
    }
) }
