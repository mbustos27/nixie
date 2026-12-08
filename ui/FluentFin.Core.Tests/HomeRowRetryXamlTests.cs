using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (QOL pass 2, item 20): a Home "New in" row that fails alone shows, in every theme, its title, the line and Try
/// again (RowRetryLine) in place of its cards, which show only once read (HasCards). Read from the XAML; the behaviour is
/// HomeViewModelTests' (the line, Try again once at a time, the cards).
/// </summary>
public sealed class HomeRowRetryXamlTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	public static TheoryData<string, string, string> Themes => new()
	{
		{ "FluentFin/Views/HomePage.xaml", "ShelfRow", "TextBlock" },
		{ "FluentFin/Themes/DriveIn/Views/DriveInHomePage.xaml", "ShelfRow", "MarqueeSign" },
		{ "FluentFin/Themes/Editorial/Views/EditorialHomePage.xaml", "EditorialShelf", "TextBlock" },
		{ "FluentFin/Themes/Cinematic/Views/CinematicHomePage.xaml", "ShelfRow", "TextBlock" },
	};

	[Theory]
	[MemberData(nameof(Themes))]
	public void EveryThemesNewInRow_ShowsItsCardsOnlyOnceRead_AndItsLineWithTryAgainWhenItFailed(string page, string cards, string title)
	{
		var template = NewInTemplate(page);
		var grid = template.Elements().Single();

		// the cards: named for the line's keyboard hand-on, shown only once read and not failed
		var shelf = grid.Elements().Single(e => e.Name.LocalName == cards);
		Assert.Equal("NewRow", (string?)shelf.Attribute(Xaml + "Name"));
		Assert.Equal("{x:Bind HasCards, Mode=OneWay}", (string?)shelf.Attribute("Visibility"));

		// the failed line: its title in the theme's own heading, then the line, for this row, handing the keyboard on to its cards
		var failed = grid.Elements().Single(e => (string?)e.Attribute("Visibility") == "{x:Bind IsFailed, Mode=OneWay}");
		var heading = failed.Descendants().First(e => e.Name.LocalName == title);
		Assert.Equal("{x:Bind Title}", (string?)heading.Attribute("Text"));
		var line = failed.Descendants().Single(e => e.Name.LocalName == "RowRetryLine");
		Assert.Equal("{x:Bind}", (string?)line.Attribute("Row"));
		Assert.Equal("{Binding ElementName=NewRow}", (string?)line.Attribute("FocusTarget"));

		// the placeholder stays the loading state's alone
		Assert.Single(grid.Elements(), e => (string?)e.Attribute("Visibility") == "{x:Bind IsLoading, Mode=OneWay}");
	}

	[Fact]
	public void TheLine_SaysWhatNixieCouldntDo_AndTryAgainIsNamedForItsRow_NeverDisabledWhileItAsks()
	{
		var doc = Load("FluentFin/Controls/RowRetryLine.xaml");
		var text = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "LineTextBlock");
		var button = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "TryAgainButton");

		Assert.StartsWith("{x:Bind Row.LineText, Mode=OneWay", (string?)text.Attribute("Text"), StringComparison.Ordinal);
		Assert.Equal("Try again", (string?)button.Attribute("Content"));
		Assert.StartsWith("{x:Bind Row.TryAgainName, Mode=OneWay", (string?)button.Attribute("AutomationProperties.Name"), StringComparison.Ordinal);
		Assert.Equal("{x:Bind Row.TryAgainCommand, Mode=OneWay}", (string?)button.Attribute("Command"));
		Assert.Equal("{StaticResource NixieCompactButtonStyle}", (string?)button.Attribute("Style")); // the neutral pill, not the accent
		Assert.Null(button.Attribute("IsEnabled"));

		// the words: what Nixie couldn't do, and the way out beside them (rule 11); no server advice
		Assert.Equal("Nixie couldn't load this row just now.", ViewModels.NamedQueryResult.FailedText);
		Assert.DoesNotContain("server", ViewModels.NamedQueryResult.FailedText, StringComparison.OrdinalIgnoreCase);

		// the keyboard that pressed Try again goes on to the row's first card once it comes (read at the press: the line can be
		// collapsed first); a mouse press leaves the focus alone. The gate's home-row-retry found two more (2026-12-08): as the
		// line collapsed WinUI put the keyboard on the next row's See all, which the old check took for the user's choice (only
		// leaving while the row still fails is), and Editorial's shelf's first stop is its See all (the ShelfRow inside it holds the cards)
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin/Controls/RowRetryLine.xaml.cs"));
		Assert.Contains("_pressedByKeyboard = TryAgainButton.FocusState is FocusState.Keyboard;", code, StringComparison.Ordinal);
		Assert.Contains("TryAgainButton.LostFocus += (_, _) => _movedAway |= Row is { IsFailed: true };", code, StringComparison.Ordinal);
		Assert.Contains("var pressed = _pressedByKeyboard && !_movedAway;", code, StringComparison.Ordinal);
		Assert.DoesNotContain("focused is null or ScrollViewer or Page", code, StringComparison.Ordinal);
		Assert.Contains("FocusTarget as ShelfRow ?? FocusTarget?.FindDescendant<ShelfRow>()", code, StringComparison.Ordinal);
		Assert.Contains("return shelf.FocusItem(_ => true, FocusState.Keyboard);", code, StringComparison.Ordinal);

		// Up and Down (keys, the gamepad's D-pad) stop at the line between rows, from a row and from Try again
		var shelf = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin/Controls/ShelfRow.xaml.cs"));
		Assert.Contains("var lines = RowRetryLine.ShownOn(page).ToList();", shelf, StringComparison.Ordinal);
		Assert.Contains("switch (NextStop(down, TopOf(this, root), root, PageScroller, this))", shelf, StringComparison.Ordinal);
		Assert.Contains("TryAgainButton.KeyDown += TryAgainButton_KeyDown;", code, StringComparison.Ordinal);
	}

	private static XElement NewInTemplate(string page) =>
		Load(page).Descendants().Single(e => e.Name.LocalName == "DataTemplate" && ((string?)e.Attribute(Xaml + "DataType")) == "vm:NamedQueryResult");

	private static XDocument Load(string path) => XDocument.Load(Path.Combine(RepoRoot, path));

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
