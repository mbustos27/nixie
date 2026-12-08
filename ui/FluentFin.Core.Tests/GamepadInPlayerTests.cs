using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M3): a gamepad alone in the player. B did not leave full screen and could not leave the player
/// (WinUI hands B to the page as Esc, which its Esc accelerator never answered); now B steps back one thing per press, the way Esc
/// does, and then leaves the player as its Back button does.
/// </summary>
public sealed class GamepadInPlayerTests
{
	[Theory]
	// full screen first, whatever else: as Esc
	[InlineData(true, false, false, PlayerEscape.PadAction.LeaveFullScreen)]
	[InlineData(true, true, true, PlayerEscape.PadAction.LeaveFullScreen)]
	[InlineData(true, false, true, PlayerEscape.PadAction.LeaveFullScreen)]
	// in a window, the keyboard on the bars: off them, back onto the player (never out of it from there)
	[InlineData(false, true, true, PlayerEscape.PadAction.LeaveControls)]
	[InlineData(false, true, false, PlayerEscape.PadAction.LeaveControls)]
	// the bars hidden: they show (a viewer who can't see the way out isn't sent out)
	[InlineData(false, false, false, PlayerEscape.PadAction.ShowControls)]
	// the bars shown, the keyboard on the player: out of the player, as its Back button
	[InlineData(false, false, true, PlayerEscape.PadAction.LeavePlayer)]
	public void B_steps_back_one_thing_per_press_then_leaves_the_player(bool fullScreen, bool onControls, bool controlsShown, PlayerEscape.PadAction action) =>
		Assert.Equal(action, PlayerEscape.ForPad(fullScreen, onControls, controlsShown));

	/// <summary>
	/// The page's B, in its order: the Skip pill with the keyboard on it hides (the buttons stream's rule, kept), then an open panel,
	/// menu or "Skip this every episode?" (ClosePanels, as Esc), then <see cref="PlayerEscape.ForPad"/>; a held B's repeats do nothing;
	/// and B on the loading screen is not this (its Cancel has it).
	/// </summary>
	[Fact]
	public void The_page_decides_B_after_the_skip_pill_and_the_panels()
	{
		var page = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Views", "VideoPlayerPage.xaml.cs"));
		var preview = page[page.IndexOf("private void OnRootPreviewKeyDown", StringComparison.Ordinal)..page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)];
		var b = preview.IndexOf("e.OriginalKey == VirtualKey.GamepadB && ViewModel.IsMpv && !ViewModel.IsMpvStarting", StringComparison.Ordinal);
		Assert.True(b > preview.IndexOf("_escapeRepeat = ", StringComparison.Ordinal), "after a held key's repeats");
		Assert.Contains("OnGamepadB();", preview[b..]);

		var onB = page[page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)..page.IndexOf("private async void OnEscape", StringComparison.Ordinal)];
		var hide = onB.IndexOf("MpvControlsView.HideSkipFromKeyboard()", StringComparison.Ordinal);
		var panels = onB.IndexOf("ClosePanels()", StringComparison.Ordinal);
		var pad = onB.IndexOf("PlayerEscape.ForPad(_mpvFullScreen, MpvControlsView.KeyboardOnControls", StringComparison.Ordinal);
		Assert.True(hide > 0 && panels > hide && pad > panels, $"hide {hide}, panels {panels}, the pad's rule {pad}");
		Assert.Contains("SetMpvFullScreen(false)", onB);
		Assert.Contains("MpvControlsView.KeyboardToPlayer()", onB);
		Assert.Contains("GoBack?.Invoke()", onB);
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
