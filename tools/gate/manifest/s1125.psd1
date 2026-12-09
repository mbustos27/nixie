# The basics gate (Nixie 1.12.5 small fixes): "Restart to update" during a film. The restart closed the window with
# Window.Close(), which skips the window's own clean close (AppWindow.Closing never comes for it): the server never got the
# film's Stopped report, and its place was lost. The film plays while Restart to update downloads its installer again (it had
# gone), and the restart goes on under it.
@{ Checks = @(
    @{
        Id = 'update-restart-playing'; Class = 7; Owner = 's1125'
        What = 'Restart to update during a film (its installer downloaded again first, the film started meanwhile): Nixie closes cleanly with the handoff written, the server gets the backend''s Stopped report where the film was, and opened again, the film''s page offers Resume there'
        Kind = 'then'; Then = 'tools\gate\checks\7-update-restart-playing.ps1'; Steps = 'home'
        Settings = @('CheckForUpdates=true')
        Env = @{ NIXIE_UPDATE_INSTALLED = '1'; FAKESERVER_RELEASE = '9.0.0'; FAKESERVER_RELEASE_KBPS = '40000' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'fails on 1.12.4 (de04aee8), 13/17: Nixie crashes on its way out (exit 0xC000027B, TitleBarControl.Relayout in a teardown not marked as closing), 0 Stopped reports reach the server, the app''s log has no "[close] the reports and the backend: done", and the film''s page offers Resume at the last progress report (0:50), not where it stopped (fixed build: 17/17, Stopped at 52 s, Resume at 0:52)'
    }
) }
