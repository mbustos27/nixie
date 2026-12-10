using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (D2): For you in every theme's library page, read from the XAML (what it does at run time is the gate's foryou113 row): its
/// rows in the grid's place, the theme's poster card for them (a bare card: the shared row gives its root the keyboard), and the grid, its
/// placeholders and its A to Z's placeholder gone under For you. The strip's For you is the shared presets model's (LibraryForYouTests).
/// </summary>
public sealed class LibraryForYouXamlTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	public static TheoryData<string> Pages { get; } = new()
	{
		"FluentFin/Views/LibraryPage.xaml",
		"FluentFin/Themes/DriveIn/Views/DriveInLibraryPage.xaml",
		"FluentFin/Themes/Cinematic/Views/CinematicLibraryPage.xaml",
		"FluentFin/Themes/Editorial/Views/EditorialLibraryPage.xaml",
	};

	private static XDocument Load(string relative) => XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, relative));

	private static XElement Named(XDocument doc, string name) => doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == name);

	[Theory]
	[MemberData(nameof(Pages))]
	public void EveryThemesLibrary_HasForYousRows_InTheGridsPlace_WithItsPosterCard(string page)
	{
		var doc = Load(page);
		var view = Assert.Single(doc.Descendants(), e => e.Name.LocalName == "LibraryForYouView");
		Assert.Equal("ForYou", (string?)view.Attribute(Xaml + "Name"));
		Assert.Equal("{x:Bind ViewModel}", (string?)view.Attribute("ViewModel"));
		Assert.Equal("{StaticResource ForYouCard}", (string?)view.Attribute("CardTemplate"));

		// the card's root is the card (the row focuses its root: an ItemContainer, as the grid's, would take no keyboard)
		var card = doc.Descendants().Single(e => e.Name.LocalName == "DataTemplate" && (string?)e.Attribute(Xaml + "Key") == "ForYouCard");
		var root = Assert.Single(card.Elements());
		Assert.Equal("BaseItemDtoCard", root.Name.LocalName);
		Assert.Contains("ImageType.Primary", (string?)root.Attribute("ImageSource")); // the index has posters (a still waits for the grid's records)
		Assert.NotNull(root.Attribute("Width"));
		Assert.NotNull(root.Attribute("Height"));

		// the grid and its placeholders go under For you
		Assert.Equal("{x:Bind lc:LibraryForYouView.GridVisibility(ViewModel.IsForYou), Mode=OneWay}", (string?)Named(doc, "GridScroller").Attribute("Visibility"));
		Assert.Equal("{x:Bind lc:LibraryForYouView.SkeletonVisibility(ViewModel.IsLoading, ViewModel.IsForYou), Mode=OneWay}", (string?)Named(doc, "LetterPlaceholder").Attribute("Visibility"));
		Assert.DoesNotContain(doc.Descendants(), e => (string?)e.Attribute("Visibility") == "{x:Bind ViewModel.IsLoading, Mode=OneWay}");
	}

	[Fact]
	public void TheSharedLibraryControls_HideUnderForYou()
	{
		string Code(string file) => File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, file));

		Assert.Contains("IsForYou: false } ? Visibility.Visible", Code("FluentFin/Controls/AppliedFilterRow.xaml.cs"));
		Assert.Contains("ViewModel is { NoMatches: true, IsForYou: false }", Code("FluentFin/Controls/LibraryNoMatchesView.xaml.cs"));
		Assert.Contains("ViewModel is { IsForYou: true } ? LetterRowMode.None", Code("FluentFin/Controls/LetterBar.xaml.cs"));
		var bar = Named(Load("FluentFin/Controls/LibraryToolbar.xaml"), "Bar");
		Assert.StartsWith("{x:Bind local:LibraryForYouView.GridVisibility(ViewModel.IsForYou)", (string?)bar.Attribute("Visibility"));
		// a wheel at the rows' end scrolls nothing hidden behind them
		Assert.Contains("if (_scroller.Visibility != Visibility.Visible)", Code("FluentFin/Controls/CardGrid.cs"));
	}

	[Fact]
	public void ForYousTiles_AreButtonsAtTheCardsRadius_NamedForNarrator()
	{
		var doc = Load("FluentFin/Controls/LibraryForYouView.xaml");
		var tile = doc.Descendants().Single(e => e.Name.LocalName == "DataTemplate" && (string?)e.Attribute(Xaml + "Key") == "TileTemplate");
		var button = Assert.Single(tile.Elements());
		Assert.Equal("Button", button.Name.LocalName);
		Assert.Equal("8", (string?)button.Attribute("CornerRadius")); // no capsule
		Assert.Equal("{x:Bind AutomationName}", (string?)button.Attribute("AutomationProperties.Name"));
		Assert.Equal("Tile_Click", (string?)button.Attribute("Click"));
		Assert.Equal("Show every title", (string?)Named(doc, "ShowAllButton").Attribute("Content")); // the line's way to the grid
	}

	[Fact]
	public void KeyboardDown_FromTheStrip_GoesIntoForYousRows()
	{
		// the strip keeps its arrows to itself (XY within it): under For you, Down from it (the presets' or Cinematic's sections) is the
		// rows' (the gate's foryou keys part: Drive-in's Down stayed on For you before it)
		// 1.14 (the review: the keyboard and the gamepad in every theme): a gamepad's D-pad and left stick Down too
		var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Controls/LibraryForYouView.xaml.cs"));
		Assert.Contains("page.AddHandler(KeyDownEvent, _pageKeyDown, false)", code);
		Assert.Contains("e.Key is not (VirtualKey.Down or VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown)", code);
		Assert.Contains("node is LibraryPresetStrip or Themes.Cinematic.Controls.CinematicTabStrip", code);
		Assert.Contains("e.Handled = first.FocusNearest(centerX, root)", code);
	}

	[Fact]
	public void ARowsReadThatFailed_HasTryAgain_BesideShowEveryTitle_AndDownFromTheStripReachesIt()
	{
		// 1.14 (the review's Minor 5): the line says why the read failed, with Try again (the neutral button, never the accent: Play's)
		var doc = Load("FluentFin/Controls/LibraryForYouView.xaml");
		var tryAgain = Named(doc, "TryAgainButton");
		Assert.Equal("Try again", (string?)tryAgain.Attribute("Content"));
		Assert.Equal("ForYouTryAgain", (string?)tryAgain.Attributes().Single(a => a.Name.LocalName == "AutomationProperties.AutomationId"));
		Assert.Equal("{StaticResource NixieButtonStyle}", (string?)tryAgain.Attribute("Style"));
		Assert.Equal("Collapsed", (string?)tryAgain.Attribute("Visibility"));
		Assert.Same(Named(doc, "ShowAllButton").Parent, tryAgain.Parent); // side by side, in the line under the words
		Assert.True(Named(doc, "Message").Descendants().Contains(tryAgain));

		var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Controls/LibraryForYouView.xaml.cs"));
		Assert.Contains("TryAgainButton.Visibility = vm.CanRetryForYou ? Visibility.Visible : Visibility.Collapsed;", code);
		Assert.Contains("_watched?.RetryForYou();", code);
		Assert.Contains("(TryAgainButton.Visibility == Visibility.Visible ? TryAgainButton : ShowAllButton).Focus(FocusState.Keyboard)", code);
	}
}
