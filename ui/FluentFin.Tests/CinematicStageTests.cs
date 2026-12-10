using FluentFin.Core.ViewModels;
using FluentFin.Themes.Cinematic.Controls;
using FluentFin.Themes.Cinematic.Views;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.3.1 (the UX review's C-B1): Cinematic's library stage previews, and its Play plays, the title the user is on: the
/// still the pointer rests on, else the one the keyboard is on, else the first in view after a sort, a filter or a scroll;
/// never a title the grid no longer shows.
/// </summary>
public sealed class CinematicStageTests
{
	private static List<BaseItemViewModel> Items(params string[] names) =>
		[.. names.Select(n => BaseItemViewModel.FromDto(new BaseItemDto { Id = Guid.NewGuid(), Name = n, Type = BaseItemDto_Type.Movie }))];

	[Fact]
	public void ThePointer_ThenTheKeyboard_ThenTheFirstInView()
	{
		var items = Items("A Quiet Harbor", "Bright Lines", "Copper Shadow", "Delta");

		Assert.Equal("Copper Shadow", CinematicLibraryPage.StageTarget(items, hovered: items[2].Id, focused: items[1].Id, firstVisible: 0)!.Name);
		Assert.Equal("Bright Lines", CinematicLibraryPage.StageTarget(items, hovered: null, focused: items[1].Id, firstVisible: 0)!.Name);
		// scrolled: the first title in view, not the first of the list
		Assert.Equal("Delta", CinematicLibraryPage.StageTarget(items, hovered: null, focused: null, firstVisible: 3)!.Name);
		Assert.Equal("A Quiet Harbor", CinematicLibraryPage.StageTarget(items, hovered: null, focused: null, firstVisible: -1)!.Name);
	}

	[Fact]
	public void TheKeyboardOnTheStagesOwnPlay_KeepsItsTitle()
	{
		var items = Items("A", "B", "C");

		Assert.Equal("B", CinematicLibraryPage.StageTarget(items, null, null, firstVisible: 0, kept: items[1].Id)!.Name);
	}

	[Fact]
	public void AfterASortOrAFilter_ATitleNoLongerShown_IsNeverOffered()
	{
		var before = Items("A Quiet Harbor", "Bright Lines");
		var filtered = Items("Copper Shadow");

		// the still the keyboard was on, and the title the stage kept, were filtered out: the first shown takes the stage
		Assert.Equal("Copper Shadow", CinematicLibraryPage.StageTarget(filtered, hovered: before[0].Id, focused: before[1].Id, firstVisible: 0, kept: before[0].Id)!.Name);
		// nothing matches: no title, so no Play
		Assert.Null(CinematicLibraryPage.StageTarget([], null, null, 0));
	}

	// Nixie 1.4.0 (the bug hunt's M5): a wheel scroll under a resting pointer (or past the focused still) moves the stage on to
	// what is in view: the pointer's and the keyboard's titles count only while they are in view
	[Fact]
	public void APointerOrAFocusScrolledOutOfView_GivesTheFirstInView()
	{
		var items = Items("A Quiet Harbor", "Bright Lines", "Copper Shadow", "Delta", "Echo", "Foxtrot");

		Assert.Equal("Delta", CinematicLibraryPage.StageTarget(items, hovered: items[0].Id, focused: null, firstVisible: 3, lastVisible: 5)!.Name);
		Assert.Equal("Delta", CinematicLibraryPage.StageTarget(items, hovered: null, focused: items[1].Id, firstVisible: 3, lastVisible: 5)!.Name);
		Assert.Equal("Echo", CinematicLibraryPage.StageTarget(items, hovered: items[0].Id, focused: items[4].Id, firstVisible: 3, lastVisible: 5)!.Name);
		Assert.Equal("Foxtrot", CinematicLibraryPage.StageTarget(items, hovered: items[5].Id, focused: items[4].Id, firstVisible: 3, lastVisible: 5)!.Name);
		// the stage's own buttons have the keyboard: the title it shows stays (it is the stage's)
		Assert.Equal("Bright Lines", CinematicLibraryPage.StageTarget(items, null, null, firstVisible: 3, kept: items[1].Id, lastVisible: 5)!.Name);
	}

	[Fact]
	public void TheWheel_ForgetsThePointersTitle()
	{
		var page = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Cinematic", "Views", "CinematicLibraryPage.xaml.cs"));

		Assert.Contains("if (Math.Abs(GridScroller.VerticalOffset - _hoveredAt) >= 1)", page);
		Assert.Contains("StageTarget(items, _hovered, FocusedInGrid(), first, kept, last < 0 ? int.MaxValue : last)", page);
	}

	[Fact]
	public void ThePage_RefreshesTheStage_OnEveryChange_AndNotOnlyOnTheFirst()
	{
		var page = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Cinematic", "Views", "CinematicLibraryPage.xaml.cs"));

		Assert.DoesNotContain("Stage.Current is null &&", page);
		// Nixie 1.7.4: on every change while the page is shown (WhileLoaded: Back hands a kept view model to a new page)
		Assert.Contains("NotifyCollectionChangedEventHandler itemsChanged = (_, _) => QueueStage();", page);
		Assert.Contains("WhileLoaded.Hold(this, () => items.CollectionChanged += itemsChanged, () => items.CollectionChanged -= itemsChanged);", page);
		var scrolled = page.Replace("\r\n", "\n");
		var onScroll = scrolled[scrolled.IndexOf("GridScroller.ViewChanged += (_, _) =>", StringComparison.Ordinal)..];
		Assert.Contains("QueueStage();", onScroll[..onScroll.IndexOf("};", StringComparison.Ordinal)]);
		Assert.Contains("PointerEnteredEvent", page);
		Assert.Contains("Stage.ShowNothing();", page);
		// Nixie 1.4.0: the letter in view is marked by the shared A to Z from the tile (LetterTile.IsCurrent), never a recycled button
		Assert.DoesNotContain("MarkLetter(", page);
		Assert.Contains("new LibraryGridHost(this, ViewModel, GridScroller, GridRepeater, _grid, Letters)", page);
	}

	[Theory]
	[InlineData(false, 180)]
	[InlineData(true, 168)]
	public void TheStage_IsNeverShorterThanItsWords_On_A1280x720Window(bool narrow, double words)
	{
		// Nixie 1.12.2 (the Cinematic hunt's F5): at 1280 x 720 (a 1080p laptop at 150 %) 1.4.0's third of the page made the stage's row
		// about 226 px for words that need 316: the presets and the A to Z sat over the lower half of Play and More info
		var top = 72 + (narrow ? 44 : 52); // the title's y (PageGrid) and the name's room, as Layout has them
		Assert.Equal(top + words + 12, CinematicLibraryPage.StageRowHeight(band: false, top, words));
		Assert.Equal(96, CinematicLibraryPage.StageRowHeight(band: true, top, words)); // scrolled: the band
		Assert.Equal(top + 12, CinematicLibraryPage.StageRowHeight(band: false, top, 0)); // a library with no titles: no words

		var page = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Cinematic", "Views", "CinematicLibraryPage.xaml.cs"));
		Assert.Contains("var stageRow = StageRowHeight(_band, top, words);", page);
		Assert.DoesNotContain("height * 0.34", page);
	}

	private static string StageSource() =>
		File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPreviewStage.xaml.cs")).Replace("\r\n", "\n");

	private static string Body(string source, string start)
	{
		var at = source.IndexOf(start, StringComparison.Ordinal);
		Assert.True(at >= 0, start);
		var end = source.IndexOf("\n\t}\n", at, StringComparison.Ordinal);
		return source[at..end];
	}

	/// <summary>
	/// Nixie 1.13 (cine, the Cinematic hunt's Feel #2): every step in a library kept the top of the page moving for about a second
	/// (a 200 ms wait, then the words' fade and the backdrop's after its load); held keys showed none of the titles passed. Now
	/// the words follow the keyboard at once (no fade while steps come fast, at most every 90 ms), and only the picture waits for
	/// the focus to rest, then cross-fades in 300 ms.
	/// </summary>
	[Fact]
	public void TheStagesWords_FollowTheKeyboard_AndOnlyItsPicture_WaitsForRest()
	{
		Assert.False(StagePace.Fast(now: 10_000, lastStep: 0)); // the first step
		Assert.True(StagePace.Fast(now: 10_120, lastStep: 10_000)); // a held key, a quick walk
		Assert.False(StagePace.Fast(now: 10_400, lastStep: 10_000)); // a step after a rest
		Assert.Equal(TimeSpan.Zero, StagePace.WordsWait(now: 10_000, wordsAt: 0));
		Assert.Equal(TimeSpan.Zero, StagePace.WordsWait(now: 10_090, wordsAt: 10_000));
		Assert.Equal(TimeSpan.FromMilliseconds(57), StagePace.WordsWait(now: 10_033, wordsAt: 10_000)); // the next auto-repeat
		Assert.Equal(TimeSpan.FromMilliseconds(180), StagePace.WordsFade(motion: true));
		Assert.Equal(TimeSpan.Zero, StagePace.WordsFade(motion: false));
		Assert.Equal(TimeSpan.FromMilliseconds(300), StagePace.ArtFade(motion: true));
		Assert.Equal(TimeSpan.FromMilliseconds(200), CinematicPreviewStage.Settle);

		var stage = StageSource();
		// a step: the words now (or the next 90 ms), the picture only on the settle timer's tick
		var show = Body(stage, "public void Show(BaseItemDto? dto)");
		Assert.Contains("ApplyWords(dto, fade: !fast);", show);
		Assert.DoesNotContain("ApplyArt(dto, animate: true)", show);
		Assert.Contains("_settle.Start();", show);
		var settled = Body(stage, "public CinematicPreviewStage()");
		Assert.Contains("ApplyArt(_pendingArt, animate: true);", settled);
		Assert.DoesNotContain("ApplyWords(_pending", settled[..settled.IndexOf("_wordsLater.Tick", StringComparison.Ordinal)]);
	}

	/// <summary>
	/// Nixie 1.13 (cine, the hunt's F7): the library's grid jumped 11 to 32 px as it loaded (its placeholders stood at the words'
	/// height of the last title shown), and with every title the stage showed: a title on one line or two, a logo, a badge or none
	/// gave the words another height, and a title shown put back the kicker and overview the library's layout takes away. Now the
	/// title is held to one line in a room as tall as the logo's, the facts' line is one height, and the library's layout keeps the
	/// kicker and the overview out.
	/// </summary>
	[Fact]
	public void TheStagesWords_AreOneHeight_WhateverTheTitle()
	{
		Assert.Equal(76, StagePace.TitleRoom(56, 76)); // wide: the logo's room (one line of the Condensed face is 57)
		Assert.Equal(64, StagePace.TitleRoom(48, 64)); // narrow (49)
		Assert.Equal(57, StagePace.TitleRoom(56, 40)); // a smaller logo: the line's room

		var stage = StageSource();
		var layout = Body(stage, "public void SetLayout(bool narrow, double top)");
		Assert.Contains("TitleArt.Lines = 1;", layout);
		Assert.Contains("TitleArt.Height = StagePace.TitleRoom(TitleArt.Size, TitleArt.LogoMaxHeight);", layout);
		Assert.True(layout.IndexOf("TitleArt.LogoMaxHeight =", StringComparison.Ordinal) < layout.IndexOf("TitleArt.Height =", StringComparison.Ordinal));
		var xaml = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Cinematic", "Controls", "CinematicPreviewStage.xaml"));
		// the facts' line: at least 22 with a badge or none, and taller with Windows' text size (the review's Minor: a fixed 22 cut
		// the facts at 125 % and up), as its badges (a fixed 21 cut theirs)
		Assert.Matches(@"<StackPanel\s+MinHeight=""22""\s+Margin=""0,16,0,0""\s+Orientation=""Horizontal""\s+Spacing=""14"">\s+<TextBlock\s+x:Name=""MetaText""", xaml);
		Assert.DoesNotMatch(@"<StackPanel\s+Height=""\d+""\s+Margin=""0,16,0,0""", xaml);
		var badges = Body(stage, "private void ApplyWords(BaseItemDto dto, bool fade)");
		Assert.Contains("MinHeight = 21,", badges);
		Assert.DoesNotMatch(@"(?<!Min)Height = \d+,", badges);
		var art = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Cinematic", "Controls", "CinematicTitleArt.cs"));
		Assert.Contains("_text.MaxLines = Lines;", art);
		Assert.Contains("lines <= Lines && !tooWide", art);
		var words = Body(stage, "private void ApplyWords(BaseItemDto dto, bool fade)");
		Assert.Contains("KickerText.Visibility = !_compact &&", words);
		Assert.Contains("OverviewText.Visibility = !_compact &&", words);
	}

	/// <summary>
	/// Nixie 1.13 (cine, the review's Minor): the library page is cached, so leaving it while the stage's picture faded in left the
	/// fade unfinished: <c>_artFade</c> stayed set, the settle waits for no fade to run, and the stage's picture never changed again.
	/// The fades now end, at their end, as the stage leaves the window; a picture that opens after that comes in at once; and the
	/// title the keyboard rested on as the page was left gets its picture when the page is back.
	/// </summary>
	[Fact]
	public void LeavingTheLibraryMidFade_NeverStopsTheStagesPicture()
	{
		var stage = System.Text.RegularExpressions.Regex.Replace(StageSource(), @"//[^\n]*", ""); // the code, not its comments
		var at = stage.IndexOf("Unloaded += (_, _) =>", StringComparison.Ordinal);
		Assert.True(at >= 0);
		var unloaded = stage[at..stage.IndexOf("\n\t\t};\n", at, StringComparison.Ordinal)];
		Assert.Contains("EndFades();", unloaded);

		var end = Body(stage, "private void EndFades()");
		// the fade's own end, done here: the field cleared (the settle and the next picture wait on it), the picture left showing
		Assert.Contains("_artFade = null;", end);
		Assert.Contains("art.Stop();", end);
		Assert.Contains("BackdropBottom.Source = BackdropTop.Source;", end);
		Assert.True(end.IndexOf("_artFade = null;", StringComparison.Ordinal) < end.IndexOf("art.Stop();", StringComparison.Ordinal));
		Assert.Contains("Words.Opacity = 1;", end);

		var settle = stage.IndexOf("_settle.Tick += (_, _) =>", StringComparison.Ordinal);
		Assert.Contains("if (_artFade is null)", stage[settle..stage.IndexOf("\n\t\t};\n", settle, StringComparison.Ordinal)]);
		Assert.Contains("_artFade = Fade(BackdropTop, IsLoaded ? fade : TimeSpan.Zero, () =>", Body(stage, "private void ApplyArt(BaseItemDto? dto, bool animate)"));
		var loaded = stage.IndexOf("Loaded += (_, _) =>", StringComparison.Ordinal);
		Assert.Contains("if (_pendingArt is not null)", stage[loaded..stage.IndexOf("\n\t\t};\n", loaded, StringComparison.Ordinal)]);
	}
}
