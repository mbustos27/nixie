using FluentFin.Controls;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.2 (the rows stream): a row's cards where its layout puts them (1.12.0's B8, Cinematic's Up next after the gamepad's
/// Undo at 2576 wide), and where the keyboard goes when a row's last card leaves (1.12's Minor, Home's watchlist row).
/// </summary>
public sealed class Rows1122Tests
{
	private const double Width = 384;
	private const double Stride = 416; // the card and its margins (Up next's cards at 2576 wide)

	private static (int Index, double Left, double Width) Card(int index, double? left = null, double width = Width) =>
		(index, left ?? 16 + (index * Stride), width);

	[Fact]
	public void TheB8RunsCards_AfterTheUndo_DoNotHold()
	{
		// the B8 run's Up next after the hidden show came back at 12 (the app's log, 2026-12-05): 12 drawn in 13's place, 13 not
		// drawn, 12's own slot empty
		var cards = Enumerable.Range(4, 8).Select(i => Card(i)).Append(Card(12, 5424)).Concat(Enumerable.Range(14, 10).Select(i => Card(i)));
		Assert.False(RowPaging.PlacesHold(cards));
	}

	[Fact]
	public void TheSameRow_LaidOutRight_Holds() =>
		Assert.True(RowPaging.PlacesHold(Enumerable.Range(4, 20).Select(i => Card(i))));

	[Fact]
	public void ACardDrawnOverTheNext_DoesNotHold() =>
		Assert.False(RowPaging.PlacesHold([Card(4), Card(5), Card(6, 16 + (5 * Stride)), Card(7)]));

	// the review's Minor: the card that holds the keyboard, scrolled out of the row, is parked by ItemsRepeater about 10,000 px
	// left of the row (the reviewer's log: "0@-10390 3@1170 ...: laid out again"); it is no card out of its place
	[Fact]
	public void TheCardKeptForTheKeyboard_ParkedFarLeftOfTheRow_IsLeftOut_AndTheRowHolds() =>
		Assert.True(RowPaging.PlacesHold(new[] { Card(0, -10390) }.Concat(Enumerable.Range(3, 10).Select(i => Card(i)))));

	// MendPlaces lays a row out again only when PlacesHold fails: the reviewer's own row, a parked card and the cards drawn from
	// 1170 at Classic's pitch, gets no new layout on a change in place
	[Fact]
	public void TheReviewersRow_AParkedCardAndItsDrawnCards_IsNotLaidOutAgain()
	{
		var row = new[] { (0, -10390.0, 351.0) }.Concat(Enumerable.Range(3, 8).Select(i => (i, 1170.0 + ((i - 3) * 390.0), 351.0)));
		Assert.True(RowPaging.PlacesHold(row));
		var source = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", "ShelfRow.xaml.cs"));
		var at = source.IndexOf("private bool MendPlaces()", StringComparison.Ordinal);
		var holds = source.IndexOf("if (RowPaging.PlacesHold(drawn))", at, StringComparison.Ordinal);
		var again = source.IndexOf("Repeater.Layout = new StackLayout", at, StringComparison.Ordinal);
		Assert.True(at >= 0 && holds > at && again > holds, "MendPlaces lays the row out again only past PlacesHold");
	}

	// a parked card never hides a real hole: B8's run with the keyboard's card parked still fails
	[Fact]
	public void AParkedCard_BesideTheB8Run_StillDoesNotHold() =>
		Assert.False(RowPaging.PlacesHold(new[] { Card(2, -10000) }.Concat(Enumerable.Range(4, 8).Select(i => Card(i))).Append(Card(12, 5424)).Append(Card(14))));

	[Theory]
	[InlineData(-10390, true)]
	[InlineData(-10000, true)]
	[InlineData(-2, true)]
	[InlineData(0, false)] // a row's first card with no margin of its own
	[InlineData(-0.5, false)] // layout rounding
	[InlineData(16, false)]
	public void ACardLeftOfTheRow_IsParked(double left, bool parked) => Assert.Equal(parked, RowPaging.Parked(left));

	[Fact]
	public void AMissingCard_WhoseSpaceIsNotLeft_DoesNotHold() =>
		Assert.False(RowPaging.PlacesHold([Card(4), Card(5), Card(7, 16 + (6 * Stride)), Card(8, 16 + (7 * Stride))]));

	[Fact]
	public void CardsOfOtherWidths_TheSameSpaceApart_Hold()
	{
		// a row whose cards differ in width: each where the one before it ends, 32 apart
		var lefts = new[] { 16.0, 16 + 384 + 32, 16 + 384 + 32 + 200 + 32 };
		Assert.True(RowPaging.PlacesHold([(0, lefts[0], 384), (1, lefts[1], 200), (2, lefts[2], 384)]));
	}

	[Fact]
	public void CardsNotLaidOutYet_AreLeftOut_AndOneOrNoCardHolds()
	{
		Assert.True(RowPaging.PlacesHold([Card(4), Card(5), Card(6, 0, 0), Card(7)]));
		Assert.True(RowPaging.PlacesHold([Card(9)]));
		Assert.True(RowPaging.PlacesHold([]));
	}

	// the row's last card gone with the keyboard: the neighbouring row takes it from where HandOn would, and from the page (WinUI's
	// own fallback, the next row's See all: HandOn looks once, as soon as a menu or dialog is closed), never out of a dialog
	[Theory]
	[InlineData("Nowhere", true)]
	[InlineData("InRow", true)]
	[InlineData("Gone", true)]
	[InlineData("InMenu", true)]
	[InlineData("OnPage", true)]
	[InlineData("InDialog", false)]
	public void AnEmptiedRow_HandsTheKeyboardOn_FromItsFallback_NeverOutOfADialog(string where, bool takes) =>
		Assert.Equal(takes, RowMemory.EmptiedHandOnTakes(Enum.Parse<RowMemory.Place>(where)));

	// ---- the Cinematic hunt's F9: steps and snaps on whole cards ----------------------------------------------------------

	// Cinematic's posters: 300 wide, 12 px margins a side, so 324 apart (1.12.1's stride was the width alone, 300)
	[Fact]
	public void ARowsPitch_IsACardAndItsMargins()
	{
		Assert.Equal(324, RowPaging.Pitch([(0, 12, 300), (1, 336, 300)], margins: 24));
		Assert.Equal(324, RowPaging.Pitch([(5, 1632, 300)], margins: 24)); // one card drawn: its width and margins
		Assert.Equal(416, RowPaging.Pitch([(0, -10390, 384), (7, 2928, 384), (8, 3344, 384)], margins: 32)); // far along, card 0 parked
		Assert.Equal(0, RowPaging.Pitch([], margins: 24));
	}

	// the hunter's numbers: at 1920 the sixth poster (300 at 1632) goes to the second card's edge (324), not 112 (a third of the
	// first poster cut off); maximised, Up next going back to 1264 goes to 1248, not 1152 (80 px of the card before left showing)
	[Theory]
	[InlineData(0, 1820, 12 + (20 * 324), 1632, 300, 324, 324.0)]
	[InlineData(1456, 2476, 16 + (24 * 416), 1264, 384, 416, 1248.0)]
	[InlineData(324, 1820, 12 + (20 * 324), 1956, 300, 324, 648.0)] // Right again: one more card
	[InlineData(648, 1820, 12 + (20 * 324), 660, 300, 324, null)] // already in view: no move
	public void AStepAlongARow_LandsOnACardEdge(double current, double viewport, double extent, double left, double width, double pitch, double? expected) =>
		Assert.Equal(expected, RowPaging.ScrollToShow(current, viewport, extent, left, width, pitch));

	// every step right and back along a 20-poster row at 1920 leaves the row's left edge on a card's edge (or the row's end)
	[Fact]
	public void DPadRightAndBack_NeverLeaveACardCutAtTheLeftEdge()
	{
		const double viewport = 1820, pitch = 324, margin = 12, width = 300;
		var extent = 20 * pitch;
		var max = extent - viewport;
		var offset = 0.0;
		var steps = Enumerable.Range(1, 19).Concat(Enumerable.Range(0, 19).Reverse());
		foreach (var card in steps)
		{
			offset = RowPaging.ScrollToShow(offset, viewport, extent, margin + (card * pitch), width, pitch) ?? offset;
			Assert.True(Math.Abs(offset - max) < 0.5 || Math.Abs(Math.IEEERemainder(offset, pitch)) < 0.5, $"card {card}: the row at {offset}");
		}
	}

	// the hover arrows page by whole cards with the true pitch (1.12.1's 300 landed 1500: 108 px of a poster at the edge)
	[Fact]
	public void TheHoverArrows_PageToACardEdge() =>
		Assert.Equal(0, Math.IEEERemainder(RowPaging.Page(0, 1820, 20 * 324, 324, forward: true), 324), 3);

	// ---- the Cinematic hunt's F4: the keyboard on Home's hero ---------------------------------------------------------------

	// Up held from Home's last row: the hero (the page's first 1408 px) scrolled 2000 px out of view is brought back at once
	[Theory]
	[InlineData(-2000, 0, 1408, 1408, 5000, 0.0)] // scrolled away: back to the page's top
	[InlineData(-300, 0, 900, 1392, 5000, 0.0)] // partly out: whole
	[InlineData(0, 0, 900, 1392, 5000, null)] // already whole: no move
	[InlineData(-500, 200, 1600, 1392, 5000, 200.0)] // taller than the view: its top first
	public void TheHero_ShowsWhole_WhenTheKeyboardReachesIt(double top, double within, double height, double viewport, double scrollable, double? expected) =>
		Assert.Equal(expected, HeroKeys.OffsetToShow(top, within, height, viewport, scrollable));

	// every Home hero carries the keys (Classic's HomeHero, Cinematic's; 1.12.3, rows step 5: Drive-in's screen and sign,
	// Editorial's tile): shown whole, and Down to the row below (from the sign's last line: its lines go Down to each other
	// first; from Editorial's tile to the genres, which are not a row)
	[Theory]
	[InlineData("Controls/HomeHero.xaml.cs", "HeroKeys.Attach(this);")]
	[InlineData("Themes/Cinematic/Controls/CinematicHero.xaml.cs", "HeroKeys.Attach(this);")]
	[InlineData("Themes/DriveIn/Views/DriveInHomePage.xaml.cs", "HeroKeys.Attach(Screen);")]
	[InlineData("Themes/DriveIn/Views/DriveInHomePage.xaml.cs", "HeroKeys.Attach(Sign, HeroDown.WithinFirst);")]
	[InlineData("Themes/Editorial/Views/EditorialHomePage.xaml.cs", "HeroKeys.Attach(HeroTile, HeroDown.Nearest);")]
	public void EachHomeHero_HasTheHeroKeys(string path, string attach)
	{
		var source = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", path.Replace('/', Path.DirectorySeparatorChar)));
		Assert.Contains(attach, source, StringComparison.Ordinal);
		var keys = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", "HeroKeys.cs"));
		Assert.Contains("VirtualKey.Down or VirtualKey.GamepadDPadDown && e.OriginalSource is FrameworkElement from && Below(hero, from, down)", keys, StringComparison.Ordinal);
		Assert.Contains("HeroDown.WithinFirst when FocusManager.TryMoveFocus(FocusNavigationDirection.Down, new FindNextElementOptions { SearchRoot = hero }) => true,", keys, StringComparison.Ordinal);
		Assert.Contains("HeroDown.Nearest => CardGrid.MoveFocusOut(from, FocusNavigationDirection.Down, exclude: hero),", keys, StringComparison.Ordinal);
		Assert.Contains("_ => ShelfRow.FocusRowBelow(from),", keys, StringComparison.Ordinal);
		Assert.Contains("disableAnimation: true", keys, StringComparison.Ordinal);
	}

	// Editorial's tab strips (Home's genres, the Library's, the seasons): Up and Down leave a strip across for the page above and
	// below it, as the D-pad does (they only scrolled the page: Up held from Home's rows stopped on the genres)
	[Fact]
	public void EditorialsTabStrips_TakeUpAndDown_OffTheStrip()
	{
		var source = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Controls", "EditorialTabButton.cs"));
		Assert.Contains("if (horizontal && e.Key is VirtualKey.Up or VirtualKey.Down)", source, StringComparison.Ordinal);
		Assert.Contains("CardGrid.MoveFocusOut(tabs[at], e.Key == VirtualKey.Up ? FocusNavigationDirection.Up : FocusNavigationDirection.Down, exclude: this)", source, StringComparison.Ordinal);
		// the keys along the strip are still the strip's (a vertical strip's Up and Down step between its tabs)
		Assert.Equal(0, FluentFin.Themes.Editorial.Controls.EditorialTabList.KeyTarget(Windows.System.VirtualKey.Up, 1, [true, true, true], horizontal: false));
		Assert.Null(FluentFin.Themes.Editorial.Controls.EditorialTabList.KeyTarget(Windows.System.VirtualKey.Up, 1, [true, true, true], horizontal: true));
	}

	// Editorial's hero tile fits its words whenever they or its size change (EditorialHome.HeroFit, tested in Core)
	[Fact]
	public void EditorialsHero_FitsItsWords_SoItsButtonsShow()
	{
		var source = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs"));
		Assert.Contains("HeroTile.SizeChanged += (_, _) => FitHeroWords();", source, StringComparison.Ordinal);
		var show = source[source.IndexOf("private void ShowHero()", StringComparison.Ordinal)..];
		show = show[..show.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.True(show.IndexOf("FitHeroWords();", StringComparison.Ordinal) > show.IndexOf("HeroOverview.Visibility =", StringComparison.Ordinal), "ShowHero fits the words after it fills them");
		Assert.Contains("EditorialHome.HeroFit(", source, StringComparison.Ordinal);
		Assert.Contains("HeroWords.Measure(", source, StringComparison.Ordinal);
	}
}
