# The basics gate (Nixie 1.15, the still stream): "Still watching?". Against the fake server only. The dev build reads the lowered
# limits of NIXIE_STILL_LIMITS ("episodes,quietSeconds,promptSeconds"); a release package never does.
@{ Checks = @(
    @{
        Id = 'still-watching'; Class = 6; Owner = 'still115'
        What = 'With limits of 2 episodes and an 8 s prompt: S1 E1 played shows the Next countdown and never the question; S1 E2 starts by itself and at its end the question (Continue, Stop) takes the Next pill''s place with the video held on its last picture and the keyboard on Continue; a gamepad''s A plays S1 E3 at once; a key during S1 E2 means no question at its end; with no answer the player ends after the 8 s and S1 E3''s page is up with Play focused'
        Kind = 'then'; Then = 'tools\gate\checks\6-still-watching.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_STILL_LIMITS = '2,3600,8'; G4_PARTS = 'continue,press,click,playclick,seekclick,spacebars,escpill,unanswered' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 30
        Fails173 = 'new in 1.15 (the still stream): the base build (25f2b276) has no question: S1 E2 ends into S1 E3 by itself'
    }
    @{
        Id = 'still-esc'; Class = 6; Owner = 'still115'
        What = 'While "Still watching?" asks, Esc is its Stop (the bug hunt''s M1): the player is gone and the next episode''s page is up'
        Kind = 'then'; Then = 'tools\gate\checks\6-still-watching.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_STILL_LIMITS = '2,3600,8'; G4_PARTS = 'esc' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'new in 1.15 (the still stream): the base build has no question'
    }
    @{
        Id = 'still-padb'; Class = 6; Owner = 'still115'
        What = 'While "Still watching?" asks, a gamepad''s B is its Stop (the bug hunt''s M1): the player is gone and the next episode''s page is up'
        Kind = 'then'; Then = 'tools\gate\checks\6-still-watching.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_STILL_LIMITS = '2,3600,8'; G4_PARTS = 'padb' }
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'new in 1.15 (the still stream): the base build has no question'
    }
) }
