namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23 (found by the full checks, settings123 in Cinematic at 1280x800): Tab from the Volume step box to the switch under it left
/// the switch under the window's edge. A number box sets its caret as the keyboard leaves it, its text box then asks the page to scroll
/// the caret into view, and that request, coming just after the page scrolled to the switch, pulled the page back. A race: it failed in
/// three of five full runs. In Settings a text box without the keyboard moves nothing (Controls\CaretScroll).
/// </summary>
public sealed class SettingsCaretScrollTests
{
	[Fact]
	public void ATextBoxWithoutTheKeyboard_MovesNothing_AndOneWithIt_Does()
	{
		Assert.True(FluentFin.Controls.CaretScroll.Stops(isTextBox: true, hasKeyboard: false));
		Assert.False(FluentFin.Controls.CaretScroll.Stops(isTextBox: true, hasKeyboard: true)); // typing still follows the caret
		Assert.False(FluentFin.Controls.CaretScroll.Stops(isTextBox: false, hasKeyboard: false)); // a switch, a card the find brings up
	}

	[Fact]
	public void TheSettingsPage_StopsThem_ForEverythingInItsScroller_AndTheGateRunsEveryTheme()
	{
		var page = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views", "SettingsPage.xaml.cs"));
		Assert.Contains("Controls.CaretScroll.Attach(SettingsColumn);", page);
		var xaml = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views", "SettingsPage.xaml")).Replace("\r\n", "\n");
		Assert.Matches(@"<ScrollViewer>\s*(<!--.*?-->\s*)*<Grid\s+x:Name=""SettingsColumn""", System.Text.RegularExpressions.Regex.Replace(xaml, @"\s+", " "));

		var rule = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", "CaretScroll.cs"));
		Assert.Contains("root.BringIntoViewRequested += OnRequested;", rule);
		Assert.Contains("e.Handled = true;", rule);
		Assert.Contains("FocusManager.GetFocusedElement(root), box)", rule);

		// it failed in one theme only, and the gate ran two: all four now
		var gate = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "..", "tools", "gate", "manifest", "settings123.psd1"));
		Assert.Contains("Themes = @('Classic', 'Editorial', 'Cinematic', 'DriveIn')", gate);
	}
}