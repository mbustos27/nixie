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
	/// Nixie 1.14.5 (BH-1123-m2): on the loading screen (a start under way) or a failed start's screen, B is the screen's Cancel or Go
	/// back before anything else, as Esc is there (<see cref="PlayerEscape.For"/>'s CancelStart). B did nothing on either.
	/// </summary>
	[Theory]
	[InlineData(false, false, false, false)]
	[InlineData(true, false, false, false)]
	[InlineData(false, true, true, false)]
	[InlineData(false, false, true, true)]
	public void B_on_the_loading_screen_or_its_error_is_its_cancel_or_go_back(bool fullScreen, bool onControls, bool controlsShown, bool countingDown)
	{
		Assert.Equal(PlayerEscape.PadAction.CancelStart, PlayerEscape.ForPad(fullScreen, onControls, controlsShown, countingDown, startScreen: true));
		// (and Esc there: the same button)
		Assert.Equal(PlayerEscape.Action.CancelStart, PlayerEscape.For(fullScreen, starting: true, countingDown));
	}

	/// <summary>
	/// The page's B, in its order: the Skip pill with the keyboard on it hides (the buttons stream's rule, kept), then an open panel,
	/// menu or "Skip this every episode?" (ClosePanels, as Esc), then <see cref="PlayerEscape.ForPad"/>; a held B's repeats do nothing.
	/// Nixie 1.14.5 (BH-1123-m2): B on the loading screen, under way or failed, goes through it too (its CancelStart: the screen's
	/// Cancel or Go back, by the same command as Esc), whichever controls were chosen; until then nothing had B there.
	/// </summary>
	[Fact]
	public void The_page_decides_B_after_the_skip_pill_and_the_panels()
	{
		var page = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Views", "VideoPlayerPage.xaml.cs"));
		var preview = page[page.IndexOf("private void OnRootPreviewKeyDown", StringComparison.Ordinal)..page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)];
		var b = preview.IndexOf("e.OriginalKey == VirtualKey.GamepadB && ViewModel.IsMpv && !_navigatedFrom", StringComparison.Ordinal);
		Assert.Contains("&& (StartScreenUp() || (!ViewModel.IsMpvStarting && ViewModel.UsesFluentFinControls))", preview[b..]);
		// the review of wip/1145-minors, Minor 4: the screen's own rule (a crash's and a mid-play error's Go back too), and Esc, as B,
		// leaves the Skip pill and the panels under it alone
		Assert.Contains("private bool StartScreenUp() => ViewModel.IsMpvStartScreenVisible;", page);
		var esc = page[page.IndexOf("private async void OnEscape", StringComparison.Ordinal)..];
		esc = esc[..esc.IndexOf("\n\t}", StringComparison.Ordinal)];
		var escStart = esc.IndexOf("var startScreen = StartScreenUp();", StringComparison.Ordinal);
		Assert.True(escStart > 0 && escStart < esc.IndexOf("HideSkipFromKeyboard()", StringComparison.Ordinal), "the screen read first");
		Assert.Contains("if (!startScreen && ViewModel.UsesFluentFinControls && MpvControlsView.HideSkipFromKeyboard())", esc);
		Assert.Contains("if (!startScreen && ViewModel.MpvControls?.ClosePanels() == true)", esc);
		var cancel = page[page.IndexOf("private void CancelStartFromKey(", StringComparison.Ordinal)..];
		Assert.Contains("ViewModel.LeaveMpvCommand.Execute(null);", cancel[..cancel.IndexOf("\n\t}", StringComparison.Ordinal)]);
		Assert.True(b > preview.IndexOf("_escapeRepeat = ", StringComparison.Ordinal), "after a held key's repeats");
		Assert.Contains("OnGamepadB();", preview[b..]);

		var onB = page[page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)..page.IndexOf("private async void OnEscape", StringComparison.Ordinal)];
		var hide = onB.IndexOf("MpvControlsView.HideSkipFromKeyboard()", StringComparison.Ordinal);
		var panels = onB.IndexOf("ClosePanels()", StringComparison.Ordinal);
		var pad = onB.IndexOf("PlayerEscape.ForPad(_mpvFullScreen || _miniOn, MpvControlsView.KeyboardOnControls", StringComparison.Ordinal);
		Assert.True(hide > 0 && panels > hide && pad > panels, $"hide {hide}, panels {panels}, the pad's rule {pad}");
		Assert.Contains("CancelStartFromKey(\"B\");", onB[onB.IndexOf("case PlayerEscape.PadAction.CancelStart:", StringComparison.Ordinal)..]);
		Assert.Contains("SetMpvFullScreen(false)", onB);
		Assert.Contains("MpvControlsView.KeyboardToPlayer()", onB);
		Assert.Contains("GoBack?.Invoke()", onB);
	}

	/// <summary>
	/// The review of wip/1122-window (Major): the page took B at the window's root before anything open saw it, so with F1's sheet
	/// open over the player B ended full screen, or left the player and stopped the video with the sheet still up. A dialog, menu or
	/// flyout open (not a tooltip, not the undo notice: the window's own B reads them so) has B first.
	/// </summary>
	[Fact]
	public void B_is_an_open_dialogs_or_menus_first()
	{
		var page = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Views", "VideoPlayerPage.xaml.cs"));
		var preview = page[page.IndexOf("private void OnRootPreviewKeyDown", StringComparison.Ordinal)..page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)];
		var b = preview.IndexOf("e.OriginalKey == VirtualKey.GamepadB", StringComparison.Ordinal);
		var call = preview.IndexOf("OnGamepadB();", StringComparison.Ordinal);
		var standDown = preview.IndexOf("!(XamlRoot is { } xamlRoot && FluentFin.Controls.MpvPlayerKeys.HasOpenPopup(xamlRoot))", StringComparison.Ordinal);
		Assert.True(b > 0 && standDown > b && standDown < call, $"B {b}, the open popup's rule {standDown}, OnGamepadB {call}: the rule is in the branch's condition");

		var keys = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerKeys.cs"));
		Assert.Contains("public static bool HasOpenPopup(XamlRoot root) => Services.ArrivalFocus.OpenPopups(root) > 0;", keys);
		var arrival = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Services", "ArrivalFocus.cs"));
		Assert.Contains("Count(p => CountsAsMenu(p.IsOpen, p.Child, p.Tag))", arrival);
		Assert.Contains("isOpen && child is not ToolTip && !Equals(tag, Controls.UndoToast.NoticeTag)", arrival);
	}

	/// <summary>
	/// The review of wip/1122-window: B took the keyboard off the bars and left them up, so the next B (the bars shown, the keyboard on
	/// the player) left the player and stopped the video. The bars go with the keyboard, and the next B shows them before one leaves.
	/// </summary>
	[Fact]
	public void B_off_the_bars_hides_them_so_the_next_B_shows_them_rather_than_leaving()
	{
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask, () => DateTimeOffset.UnixEpoch);
		vm.NotifyActivity();
		vm.KeyboardInControls = true;
		Assert.Equal(PlayerEscape.PadAction.LeaveControls, PlayerEscape.ForPad(false, onControls: true, vm.ControlsVisible));

		vm.HideControls();
		vm.KeyboardInControls = false;
		Assert.False(vm.ControlsVisible);
		Assert.True(vm.CursorHidden);
		Assert.Equal(PlayerEscape.PadAction.ShowControls, PlayerEscape.ForPad(false, onControls: false, vm.ControlsVisible));
		vm.NotifyActivity();
		Assert.Equal(PlayerEscape.PadAction.LeavePlayer, PlayerEscape.ForPad(false, onControls: false, vm.ControlsVisible));

		var page = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Views", "VideoPlayerPage.xaml.cs"));
		var onB = page[page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)..page.IndexOf("private async void OnEscape", StringComparison.Ordinal)];
		var leave = onB[onB.IndexOf("case PlayerEscape.PadAction.LeaveControls:", StringComparison.Ordinal)..onB.IndexOf("case PlayerEscape.PadAction.ShowControls:", StringComparison.Ordinal)];
		Assert.Contains("MpvControlsView.KeyboardToPlayer();", leave);
		Assert.Contains("ViewModel.MpvControls?.HideControls();", leave);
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
