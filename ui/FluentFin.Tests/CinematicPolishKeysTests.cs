using FluentFin.Controls;
using FluentFin.Themes.Cinematic.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.13 (cine, the Cinematic hunt's Feel #1 and F2): the keyboard's arrows on Cinematic's hero, item stage and library stage
/// go where the D-pad goes, and Down from the top bar's tabs goes to the page. Right from the hero's Play stayed on Play, Down from
/// an item page's Play only scrolled the page, and Down (or Up) on the Home tab straight after sign-in did nothing.
/// </summary>
public sealed class CinematicPolishKeysTests
{
	private static string Source(params string[] parts) =>
		File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	[Fact]
	public void TheStagesArrows_MoveAsTheDPad_AndLeaveTheGamepadAndModifiersAlone()
	{
		Assert.Equal(FocusNavigationDirection.Left, StageKeys.Direction(VirtualKey.Left, down: false));
		Assert.Equal(FocusNavigationDirection.Right, StageKeys.Direction(VirtualKey.Right, down: false));
		// Up on every stage (the review's Major: Down from an item page's Play to its season tab, and Up never came back to Play)
		Assert.Equal(FocusNavigationDirection.Up, StageKeys.Direction(VirtualKey.Up, down: false));
		Assert.Equal(FocusNavigationDirection.Up, StageKeys.Direction(VirtualKey.Up, down: true));
		// the hero's Down is HeroKeys' (the row below), the library stage's the page's (its sections); the item stage's is here
		Assert.Null(StageKeys.Direction(VirtualKey.Down, down: false));
		Assert.Equal(FocusNavigationDirection.Down, StageKeys.Direction(VirtualKey.Down, down: true));
		// the D-pad moves by itself (WinUI's XY), and the rest are not arrows
		foreach (var key in new[] { VirtualKey.GamepadDPadLeft, VirtualKey.GamepadDPadRight, VirtualKey.GamepadDPadUp, VirtualKey.GamepadDPadDown, VirtualKey.Tab, VirtualKey.Enter, VirtualKey.Home })
		{
			Assert.Null(StageKeys.Direction(key, down: true));
		}

		// along the stage stays on it (the hero's buttons and pager), and so does Up: the stage's top stays the page's, so Up held
		// from Home's rows ends on the hero (1.12.3, the gate's rows check), never past it into the top bar's search box; Down
		// searches the window (the rows, the episodes below)
		Assert.True(StageKeys.AlongTheStage(FocusNavigationDirection.Left));
		Assert.True(StageKeys.AlongTheStage(FocusNavigationDirection.Right));
		Assert.True(StageKeys.AlongTheStage(FocusNavigationDirection.Up));
		Assert.False(StageKeys.AlongTheStage(FocusNavigationDirection.Down));
	}

	[Theory]
	[InlineData("CinematicHero.xaml.cs", "StageKeys.Attach(this, down: false);")]
	[InlineData("CinematicItemStage.xaml.cs", "StageKeys.Attach(this, down: true);")]
	[InlineData("CinematicPreviewStage.xaml.cs", "StageKeys.Attach(this, down: false);")]
	public void EveryCinematicStage_HasTheArrows(string file, string attach)
	{
		Assert.Contains(attach, Source("Themes", "Cinematic", "Controls", file));
	}

	/// <summary>
	/// Nixie 1.13 (cine, the Cinematic hunt's F1): crossing 1,400 px gives Up next, the episode shelves and the library grid another
	/// template, which makes every card anew: the keyboard's card left with it (nothing had the keyboard at 1280 wide; back at full size
	/// another card had it, off screen). Every swap now notes the keyboard's card first and puts the keyboard back on it.
	/// </summary>
	[Theory]
	[InlineData("CinematicHomePage.xaml.cs", "UpNextRow.SwapTemplate(", "UpNextRow.ItemTemplate =")]
	[InlineData("CinematicSeasonPage.xaml.cs", "EpisodeShelf.SwapTemplate(", "EpisodeShelf.ItemTemplate =")]
	[InlineData("CinematicSeriesPage.xaml.cs", "EpisodeShelf.SwapTemplate(", "EpisodeShelf.ItemTemplate =")]
	public void AResize_KeepsTheKeyboardsCard_ThroughATemplateSwap(string page, string swap, string bare)
	{
		var source = Source("Themes", "Cinematic", "Views", page);
		Assert.Contains(swap, source);
		Assert.DoesNotContain(bare, source);

		var row = Source("Controls", "ShelfRow.xaml.cs");
		var body = row[row.IndexOf("internal void SwapTemplate(DataTemplate template)", StringComparison.Ordinal)..];
		body = body[..body.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		// the keyboard's card noted before the swap, and given the keyboard back after it, in the page's view
		Assert.True(body.IndexOf("var at = ", StringComparison.Ordinal) < body.IndexOf("ItemTemplate = template;", StringComparison.Ordinal));
		Assert.Contains("FocusIndex(at, state)", body);
		Assert.Contains("BringIntoPageView();", body);
	}

	[Fact]
	public void AResize_KeepsTheKeyboardsTitle_InTheLibraryGrid()
	{
		var page = Source("Themes", "Cinematic", "Views", "CinematicLibraryPage.xaml.cs");
		var body = page[page.IndexOf("private void ShowGrid(bool narrow, double side)", StringComparison.Ordinal)..];
		body = body[..body.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.True(body.IndexOf("_grid.IndexOfElement(focused)", StringComparison.Ordinal) < body.IndexOf("LayGrid(narrow, side);", StringComparison.Ordinal));
		Assert.Contains("_grid.FocusIndex(keyboardOn, state);", body);
		Assert.DoesNotContain("GridRepeater.ItemTemplate = template;", body); // the swap itself is LayGrid's, after the note
	}

	/// <summary>
	/// Nixie 1.13 (cine, the Cinematic hunt's Feel #5): Down on Cinematic's Home settled in 511 ms against Classic's 291. The row the
	/// keyboard went to was brought in by the smallest smooth scroll, so the row after it stayed wholly below the view, undrawn, and the
	/// next Down drew it as it slid in and faded its stills in after. Now a Home row is centred at once before its card takes the
	/// keyboard, even one already in view (the next row then peeks, and is drawn), as Down from the hero already brought a row in.
	/// </summary>
	[Fact]
	public void TheNextHomeRow_IsDrawnBeforeTheKeyboardComes()
	{
		var row = Source("Controls", "ShelfRow.xaml.cs");
		var move = row[row.IndexOf("internal static bool MoveVertical(", StringComparison.Ordinal)..];
		move = move[..move.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		var bring = move.IndexOf("if (row.KeysBringWhole)", StringComparison.Ordinal);
		Assert.True(bring >= 0);
		Assert.True(bring < move.IndexOf("row.BringIntoPageView(centre: true);", StringComparison.Ordinal));
		Assert.True(move.IndexOf("row.BringIntoPageView(centre: true);", StringComparison.Ordinal) < move.IndexOf("return row.FocusNearest(centerX, root);", StringComparison.Ordinal));

		var into = row[row.IndexOf("private void BringIntoPageView(bool centre = false)", StringComparison.Ordinal)..];
		into = into[..into.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.Contains("disableAnimation: true", into); // at once: the next row is drawn in the same pass
		// centred even when the row is wholly in view already (a row at the page's foot left the one after it undrawn)
		Assert.Contains("if (!centre && top >= 0 && top + ActualHeight <= page.ViewportHeight)", into);

		var home = Source("Themes", "Cinematic", "Views", "CinematicHomePage.xaml.cs");
		var loaded = home[home.IndexOf("private void RecentRow_Loaded(", StringComparison.Ordinal)..];
		loaded = loaded[..loaded.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.Contains("row.KeysBringWhole = true;", loaded);
		// only Cinematic's Home asks for it: every other row keeps its smooth, smallest scroll
		Assert.Contains("[GeneratedDependencyProperty(DefaultValue = false)]\n\tpublic partial bool KeysBringWhole", row);
	}

	[Fact]
	public void DownFromATab_GoesToThePage_WithTheKeyboardsBox_AndNoRecheckToUndoAnUp()
	{
		Assert.True(TabKeys.LeavesForThePage(VirtualKey.Down));
		Assert.False(TabKeys.LeavesForThePage(VirtualKey.Up)); // Up has nowhere above the bar to go
		Assert.False(TabKeys.LeavesForThePage(VirtualKey.GamepadDPadDown)); // WinUI's XY already takes the D-pad down
		Assert.Null(TabKeys.Next(VirtualKey.Down, 0, 5)); // not a tab move

		var strip = Source("Controls", "TopTabStrip.xaml.cs");
		var keys = strip[strip.IndexOf("private void OnTabsKeyDown(", StringComparison.Ordinal)..];
		keys = keys[..keys.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.True(keys.IndexOf("if (LeaveForThePage(e))", StringComparison.Ordinal) is >= 0 and var leave && leave < keys.IndexOf("TabKeys.Next", StringComparison.Ordinal));
		var leaves = strip[strip.IndexOf("private bool LeaveForThePage(KeyRoutedEventArgs e)", StringComparison.Ordinal)..];
		leaves = leaves[..leaves.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.Contains("TabKeys.LeavesForThePage(e.Key)", leaves);
		Assert.Contains("HandFocusToPage(FocusState.Keyboard, recheck: false);", leaves);
		Assert.Contains("?.Focus(state);", strip);
		Assert.Contains("if (recheck && !_rechecked)", strip);
	}

	/// <summary>
	/// Nixie 1.13 (cine, the review's Minor): a narrow window folds the bar's tabs into one sections button, and keyboard Down there
	/// did nothing, while Down from the tabs went to the page. The button leaves for the page the same way.
	/// </summary>
	[Fact]
	public void DownFromTheFoldedSectionsButton_GoesToThePageToo()
	{
		var strip = System.Text.RegularExpressions.Regex.Replace(Source("Controls", "TopTabStrip.xaml.cs"), @"//[^\n]*", ""); // the code, not its comments
		Assert.Contains("CompactButton.KeyDown += OnCompactKeyDown;", strip);
		Assert.Contains("private void OnCompactKeyDown(object sender, KeyRoutedEventArgs e) => LeaveForThePage(e);", strip);
		// the button's own keys are its menu's (Enter, Space): only Down leaves
		Assert.False(TabKeys.LeavesForThePage(VirtualKey.Enter));
		Assert.False(TabKeys.LeavesForThePage(VirtualKey.Space));
	}
}
