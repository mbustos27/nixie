# The basics gate (Nixie 1.22): posters that don't come. Against the fake server only, in the four themes (each draws its own card).
@{ Checks = @(
    @{
        Id = 'pictures122'; Class = 8; Owner = 'pictures122'
        What = 'every picture refused while Movies opens: each card says its title in the poster''s place; the server answers again: each draws its poster with the page left alone, but the one whose file is gone, which keeps its name; the log counts the page''s blank cards and names none'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-122-pictures.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @(); Env = @{ FAKESERVER_NO_BLURHASH = '1' }
        Themes = @('Classic', 'Cinematic', 'DriveIn', 'Editorial'); Sizes = 'none'; Minutes = 5
        Fails173 = 'not revert-run; 1.21.1 never asks for a failed picture again, and its card is an empty box'
    }
    @{
        Id = 'pictures122-blur'; Class = 8; Owner = 'pictures122'
        What = 'every picture refused, and the server sent blurred previews: each card shows its preview, with its title over it'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-122-pictures.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @(); Env = @{ PC_BLUR = '1' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 5
        Fails173 = 'not revert-run; 1.21.1 shows the preview with no name on it'
    }
) }
