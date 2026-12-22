# The basics gate (Nixie 1.21, Mini player size). Against the fake server only. The scripts are ui-harness\offscreen\then-minisize.ps1.
@{ Checks = @(
    @{
        Id = 'mini-size'; Class = 6; Owner = 'minisize121'
        What = 'The mini player opens at the size Settings or the last drag says; T and the bar''s size button step Small, Medium, Large and the last custom size with every bar button inside, 32 px or more and apart (the seek slider and the time only where they fit); Ctrl+Plus, Ctrl+Minus and Ctrl+wheel step by tenths between 240 epx and half the screen; a scripted drag keeps 16:9 with its frame times read; resizing while playing or paused changes neither; Esc restores the big window exactly; the size is kept and P opens at it again, at the same screen edge and on the monitor it was left on'
        Kind = 'then'; Then = 'tools\gate\checks\6-minisize121.ps1'; Steps = 'season,play'; Settings = @()
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'new in 1.21: the base build has no size button or T key, so the first size check fails'
    }
    @{
        Id = 'mini-out'; Class = 6; Owner = 'minisize121'
        What = 'What the mini player hides never takes a key: I opens no stats there, stats open in full are closed on the way in, and at the episode''s credits one press of a gamepad''s B or Esc leaves it with the next episode''s countdown still running in the full window, where Esc stops it; a snapped and a maximized window come back exactly as they were'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-121-mini-out.ps1'; Steps = 'season,play'; Settings = @()
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'new in 1.21: on 1.20.1 the first Esc or B stopped the countdown unseen, stats opened unseen, and a snapped window came back at its size from before the snap'
    }
) }
