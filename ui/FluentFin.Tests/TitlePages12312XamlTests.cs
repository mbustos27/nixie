using System.Xml.Linq;
using FluentFin.Themes.DriveIn.Controls;

namespace FluentFin.Tests;

/// <summary>Nixie 1.23.12, the title pages' hunt: what a narrow window cut off, and what a show's page says when its seasons were refused.</summary>
public sealed class TitlePages12312XamlTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static XDocument Load(params string[] path) => XDocument.Load(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. path]));

	private static string? Name(XElement e) => (string?)e.Attribute(X + "Name");

	[Theory]
	[InlineData(1280, 768)]
	[InlineData(1100, 660)]
	[InlineData(1399, 839)]
	[InlineData(1400, 820)]
	[InlineData(1920, 820)]
	[InlineData(2560, 820)]
	public void DriveInsCredits_StayBesideTheBoard(double width, double board)
	{
		var margin = ItemStage.MarginFor(width);
		var credits = ItemStage.CreditsWidth(width, board, margin);
		// the plate ends at the right margin and the board begins at the left one: the two never meet
		Assert.True(margin + board + credits + margin <= width, $"{credits} at {width}");
		Assert.InRange(credits, 0, 548);
	}

	[Fact]
	public void DriveInsCredits_ShowAt1280_AndTakeTheirFullWidthInAWideWindow()
	{
		Assert.InRange(ItemStage.CreditsWidth(1280, 768, ItemStage.MarginFor(1280)), 296, 520);
		Assert.Equal(548, ItemStage.CreditsWidth(1920, 820, ItemStage.MarginFor(1920)));
		Assert.Equal(0, ItemStage.CreditsWidth(900, 560, ItemStage.MarginFor(900)));
	}

	[Fact]
	public void ClassicsEpisodeRow_GivesALongTitleWhatTheMenuLeaves()
	{
		var line = Load("Controls", "EpisodeRow.xaml").Descendants().Single(e => Name(e) == "MoreButton").Parent!;
		Assert.Equal("LeadPanel", line.Name.LocalName);
		Assert.Equal(["TitleLink", "UpNextBadge", "RuntimeText", "MoreButton"], line.Elements().Select(Name));
	}

	[Fact]
	public void EditorialsPeopleLine_GivesTheNamesWhatTheLinkLeaves()
	{
		var line = Load("Themes", "Editorial", "Controls", "EditorialItemHeader.xaml").Descendants().Single(e => Name(e) == "CastLink").Parent!;
		Assert.Equal("LeadPanel", line.Name.LocalName);
		Assert.Equal(["PeopleText", "CastLink"], line.Elements().Select(Name));
	}

	[Theory]
	[InlineData("Views", "SeriesPage.xaml")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicSeriesPage.xaml")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInSeriesPage.xaml")]
	[InlineData("Themes", "Editorial", "Views", "EditorialSeriesPage.xaml")]
	public void EveryThemesShow_LinksToASeason_OnlyWhileOneIsShown(params string[] path)
	{
		var link = Load(path).Descendants().Single(e => ((string?)e.Attribute("Content"))?.Contains("SeasonDetailsText", StringComparison.Ordinal) == true);
		Assert.Equal("{x:Bind ViewModel.HasSelectedSeason, Mode=OneWay}", (string?)link.Attribute("Visibility"));
	}

	[Theory]
	[InlineData("SeriesPage.xaml")]
	[InlineData("SeasonPage.xaml")]
	public void ClassicsSeasonButtons_KeepTheUnderlinesRoom_OnEveryOne(string page)
	{
		var underline = Load("Views", page).Descendants().Single(e => ((string?)e.Attribute("Opacity"))?.Contains("Drawn(IsCurrent)", StringComparison.Ordinal) == true);
		Assert.Null(underline.Attribute("Visibility"));
	}

	/// <summary>Try again on the seasons goes once they are in: the keyboard on it goes to an episode, in every theme (the gate checks it on screen).</summary>
	[Theory]
	[InlineData("Views", "SeriesPage.xaml")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicSeriesPage.xaml")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInSeriesPage.xaml")]
	[InlineData("Themes", "Editorial", "Views", "EditorialSeriesPage.xaml")]
	public void EveryThemesShow_HandsTryAgainsKeyboardOn(params string[] path)
	{
		var retry = Load(path).Descendants().Single(e => (string?)e.Attribute("Command") == "{x:Bind ViewModel.RetrySeasonCommand}");
		Assert.Equal("EpisodesRetryButton", (string?)retry.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")));
		Assert.Contains("RetryFocus.Keep(this, ViewModel, EpisodesRetryButton, ", File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. path]) + ".cs"), StringComparison.Ordinal);
	}

	/// <summary>A page that failed as a whole gives Try again the keyboard, as it arrives and after another refusal (the gate checks it on screen).</summary>
	[Fact]
	public void ATitlePagesArrival_KnowsItsTryAgain()
	{
		var place = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views", "ItemPagePlace.cs"));
		Assert.Contains("var primary = problem ?? _primary?.Invoke();", place, StringComparison.Ordinal);
		Assert.Contains("retry.Click += (_, _) => FocusPrimaryWhenDrawn(Environment.TickCount64);", place, StringComparison.Ordinal);
		// a watch only ever stops itself: the old one's last tick stopped the one Try again had just started (seen once, in Cinematic)
		var watch = place[place.IndexOf("private void FocusPrimaryWhenDrawn(", StringComparison.Ordinal)..place.IndexOf("public void Left(", StringComparison.Ordinal)];
		Assert.Contains("!ReferenceEquals(_timer, timer)", watch, StringComparison.Ordinal);
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(watch, @"_timer\?\.Stop"));
	}

	[Theory]
	[InlineData("EditorialMoviePage.xaml")]
	[InlineData("EditorialEpisodePage.xaml")]
	public void EditorialsTimeLeft_IsThePagesOwn_SoAMarkClearsIt(string page) =>
		Assert.Contains("PlayNote=\"{x:Bind ViewModel.PlayNote, Mode=OneWay}\"", File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Views", page)), StringComparison.Ordinal);
}
