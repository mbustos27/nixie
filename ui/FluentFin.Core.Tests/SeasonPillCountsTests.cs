using System.Xml.Linq;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (qol #27, the QOL pass of 2026-12-07): each season's pill says how much of it is watched ("2 of 8 watched"), from the
/// series' episodes the page already keeps (no request more); Editorial's Seasons panel had it since 1.3.0. And qol #8: every season's
/// pill, tube, tab and line has the season's own menu, so a whole season is marked watched where the seasons are listed.
/// </summary>
public sealed class SeasonPillCountsTests
{
	private static BaseItemDto Season(int n, int? childCount = null, int? unplayed = null) => new()
	{
		Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, IndexNumber = n, Name = $"Season {n}", ChildCount = childCount,
		UserData = unplayed is null ? null : new UserItemDataDto { UnplayedItemCount = unplayed },
	};

	private static IEnumerable<BaseItemDto> Episodes(BaseItemDto season, int count, int watched) =>
		Enumerable.Range(1, count).Select(i => new BaseItemDto
		{
			Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeasonId = season.Id, IndexNumber = i,
			UserData = new UserItemDataDto { Played = i <= watched },
		});

	[Fact]
	public void EachPill_SaysHowMuchOfItsSeasonIsWatched_FromTheSeriesEpisodes()
	{
		var one = Season(1);
		var two = Season(2);
		var three = Season(3);
		List<BaseItemDto> episodes = [.. Episodes(one, 13, 13), .. Episodes(two, 24, 2), .. Episodes(three, 8, 0)];

		var pills = ItemSiblings.SeasonPills([three, one, two], two.Id!.Value, episodes);

		Assert.Equal(["13 of 13 watched", "2 of 24 watched", "0 of 8 watched"], pills.Select(p => p.Progress));
		Assert.Equal(["13 of 13", "2 of 24", "0 of 8"], pills.Select(p => p.ShortProgress));
		// Narrator and the tooltip say it too, after the season (and "current season")
		Assert.Equal("Season 2, current season, 2 of 24 watched", pills[1].AutomationName);
		Assert.Equal("Season 1: 13 of 13 watched", pills[0].ToolTip);
		Assert.Equal(1d, pills[0].Fraction);
	}

	// the review of the qol stream (Minor 5): "8 of 8 watched" with Mark as watched in its menu: the menu (ItemMenu: the record's
	// Played) says what the count says, on every theme's pill and Editorial's line; the server's season record is left as it came
	[Fact]
	public void APillsMenu_SaysWhatItsCountSays_TheSeasonListUntouched()
	{
		var one = Season(1);
		one.UserData = new UserItemDataDto { Played = false, UnplayedItemCount = 8 }; // the season list from before its episodes were marked
		var two = Season(2);
		two.UserData = new UserItemDataDto { Played = true, UnplayedItemCount = 0 }; // and from before one was unmarked
		var three = Season(3);
		three.UserData = new UserItemDataDto { Played = false };
		List<BaseItemDto> episodes = [.. Episodes(one, 8, 8), .. Episodes(two, 8, 7), .. Episodes(three, 8, 3)];

		var pills = ItemSiblings.SeasonPills([one, two, three], three.Id!.Value, episodes);
		var lines = ViewModels.EditorialSeries.Lines([one, two, three], episodes, three.Id, DateTimeOffset.UtcNow);

		foreach (var dtos in new[] { pills.Select(p => p.Dto).ToList(), lines.Select(l => l.Season).ToList() })
		{
			Assert.Equal([true, false, false], dtos.Select(d => d.UserData?.Played == true));
			Assert.Equal([0, 1], dtos.Take(2).Select(d => d.UserData!.UnplayedItemCount));
			Assert.Equal([one.Id, two.Id, three.Id], dtos.Select(d => d.Id));
			Assert.Equal(["Season 1", "Season 2", "Season 3"], dtos.Select(d => d.Name));
			Assert.Same(three, dtos[2]); // it agreed: the record itself
		}

		Assert.Equal([false, true], new[] { one, two }.Select(s => s.UserData!.Played == true)); // the server's records as they came
		Assert.Equal("8 of 8 watched", pills[0].Progress);
	}

	[Fact]
	public void WithoutTheEpisodes_TheSeasonsOwnCounts_ElseNothingIsSaid()
	{
		var counted = Season(1, childCount: 10, unplayed: 3);
		var unknown = Season(2);

		var pills = ItemSiblings.SeasonPills([counted, unknown], counted.Id!.Value);

		Assert.Equal("7 of 10 watched", pills[0].Progress);
		Assert.Equal(("", false, "Season 2"), (pills[1].Progress, pills[1].HasProgress, pills[1].AutomationName));
		Assert.Equal("Season 2", pills[1].ToolTip);
	}

	[Fact]
	public void PillsThatSayTheSame_AreNotMadeAgain()
	{
		var one = Season(1);
		var two = Season(2);
		List<BaseItemDto> episodes = [.. Episodes(one, 4, 1), .. Episodes(two, 4, 0)];
		var shown = ItemSiblings.SeasonPills([one, two], one.Id!.Value, episodes);

		Assert.True(ItemSiblings.SameShown(shown, ItemSiblings.SeasonPills([one, two], one.Id!.Value, episodes)));
		episodes[1].UserData!.Played = true; // a watched change patched the kept episodes
		Assert.False(ItemSiblings.SameShown(shown, ItemSiblings.SeasonPills([one, two], one.Id!.Value, episodes)));
		Assert.False(ItemSiblings.SameShown(shown, ItemSiblings.SeasonPills([one, two], two.Id!.Value, episodes)));
	}

	// ---- the pills in each theme carry the counts and the season's menu --------------------------------------------------------

	[Theory]
	[InlineData("Views/SeriesPage.xaml")]
	[InlineData("Views/SeasonPage.xaml")]
	public void ClassicsPills_ShowTheCount_AndHaveTheSeasonsMenu(string page)
	{
		var pill = PillButton(page);
		Assert.Equal("{x:Bind c:JellyfinFlyoutConverter.SeasonMenu(Dto)}", (string?)pill.Attribute("ContextFlyout"));
		Assert.Equal("{x:Bind ToolTip}", (string?)pill.Attribute(XName.Get("ToolTipService.ToolTip")));
		var count = Assert.Single(pill.Descendants(Presentation + "TextBlock"), t => (string?)t.Attribute("Text") == "{x:Bind Progress}");
		Assert.Equal("{x:Bind c:ItemRowConverters.Show(HasProgress)}", (string?)count.Attribute("Visibility"));
	}

	[Theory]
	[InlineData("Themes/DriveIn/Views/DriveInSeriesPage.xaml")]
	[InlineData("Themes/DriveIn/Views/DriveInSeasonPage.xaml")]
	public void DriveInsTubes_SayTheCountByTooltipAndName_AndHaveTheSeasonsMenu(string page)
	{
		var pill = PillButton(page);
		Assert.Equal("{x:Bind c:JellyfinFlyoutConverter.SeasonMenu(Dto)}", (string?)pill.Attribute("ContextFlyout"));
		Assert.Equal("{x:Bind ToolTip}", (string?)pill.Attribute(XName.Get("ToolTipService.ToolTip")));
		Assert.Equal("{x:Bind AutomationName}", (string?)pill.Attribute(XName.Get("AutomationProperties.Name")));
	}

	[Theory]
	[InlineData("Themes/Cinematic/Views/CinematicSeriesPage.xaml.cs")]
	[InlineData("Themes/Cinematic/Views/CinematicSeasonPage.xaml.cs")]
	public void CinematicsTabs_CarryTheCountAndTheSeasonsMenu(string page)
	{
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", page));
		Assert.Contains("new CinematicTab(p.Name, p.AutomationName, p.IsCurrent, p.Dto, p.ToolTip, FluentFin.Converters.JellyfinFlyoutConverter.SeasonMenu(p.Dto))", code);
		var strip = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Themes", "Cinematic", "Controls", "CinematicTabStrip.cs"));
		Assert.Contains("ContextFlyout = Tab.Menu;", strip);
		Assert.Contains("ToolTipService.SetToolTip(this, Tab.ToolTip);", strip);
	}

	[Fact]
	public void EditorialsSeasonLines_HaveTheSeasonsMenu()
	{
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml.cs"));
		Assert.Contains("tabs[i].ContextFlyout = FluentFin.Converters.JellyfinFlyoutConverter.SeasonMenu(lines[i].Season);", code);
	}

	[Fact]
	public void ALibrarysListRows_HaveTheCardsMenu_AndFollowTheWatchedState()
	{
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "LibraryListRow.xaml.cs"));
		Assert.Contains("ContextFlyout = Converters.JellyfinFlyoutConverter.CardMenu(newValue?.Dto);", code);
		Assert.Contains("Loaded += (_, _) => ItemUserData.Changed += OnUserDataChanged;", code);
		Assert.Contains("Unloaded += (_, _) => ItemUserData.Changed -= OnUserDataChanged;", code);
	}

	[Fact]
	public void TheSeasonsMenu_MarksTheWholeSeason_AndNoPlay()
	{
		var season = Season(2);
		season.UserData = new UserItemDataDto { Played = false };
		var groups = ItemMenu.For(season, user: null, includePlay: false, canEditSegments: false);
		var texts = groups.SelectMany(g => g).Select(e => e.Text).ToList();
		Assert.Contains("Mark as watched", texts);
		Assert.DoesNotContain("Play", texts);
		season.UserData.Played = true;
		Assert.Contains("Mark as unwatched", ItemMenu.For(season, null, false, false).SelectMany(g => g).Select(e => e.Text));
	}

	// the review of the qol stream (Major 1): a recount makes the pills anew. Classic's season page had an ItemsRepeater, which recycled
	// its buttons with their one-time bindings: a season marked kept its old count on screen ("0 of 13 watched" under "Marked 13
	// episodes", the gate's qol-menus). An ItemsControl, as the series page's since 1.4.1, and the pill with the keyboard keeps it
	[Theory]
	[InlineData("Views/SeasonPage.xaml", "SeasonPicker")]
	[InlineData("Views/SeriesPage.xaml", "SeasonPicker")]
	[InlineData("Themes/DriveIn/Views/DriveInSeasonPage.xaml", "SeasonTubes")]
	[InlineData("Themes/DriveIn/Views/DriveInSeriesPage.xaml", "SeasonTubes")]
	public void EachPillList_MakesNewButtonsForARecount_AndThePillWithTheKeyboardKeepsIt(string page, string name)
	{
		var doc = XDocument.Load(Path.Combine(RepoRoot, "FluentFin", page));
		var picker = doc.Descendants().Single(e => (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == name);
		Assert.Equal("ItemsControl", picker.Name.LocalName);
		Assert.Equal("{x:Bind ViewModel.SeasonPills, Mode=OneWay}", (string?)picker.Attribute("ItemsSource"));
		Assert.DoesNotContain(doc.Descendants(Presentation + "ItemsRepeater"), r => ((string?)r.Attribute("ItemsSource"))?.Contains("SeasonPills", StringComparison.Ordinal) == true);
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", page + ".cs"));
		Assert.Contains($"FluentFin.Controls.SeasonPillFocus.Keep(this, ViewModel, {name});", code, StringComparison.Ordinal);
		// the season that had the keyboard gets it back (the one marked), else the season shown
		var focus = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "SeasonPillFocus.cs"));
		Assert.Contains("var index = season is { } id ? pills.FindIndex(p => p.Dto.Id == id) : -1;", focus, StringComparison.Ordinal);
		Assert.Contains("(focused.DataContext as SeasonPill)?.Dto.Id", focus, StringComparison.Ordinal);
	}

	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

	private static XElement PillButton(string page)
	{
		var doc = XDocument.Load(Path.Combine(RepoRoot, "FluentFin", page));
		var template = doc.Descendants(Presentation + "DataTemplate").Single(t => (string?)t.Attribute(XName.Get("DataType", "http://schemas.microsoft.com/winfx/2006/xaml")) == "core:SeasonPill");
		return template.Elements(Presentation + "Button").Single();
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("ui folder not found");
	}
}
