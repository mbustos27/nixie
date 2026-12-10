using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (D1): Home's lead row and the hero's top pick in all four themes, and the switch for a "New in" row for each library,
/// as the XAML and code-behind lay them out (Home113Tests has the rows' data; the basics gate's home113 checks what is drawn).
/// </summary>
public sealed class Home113XamlTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	public static TheoryData<string, string> Themes => new()
	{
		{ "Classic", "FluentFin/Views/HomePage.xaml" },
		{ "Cinematic", "FluentFin/Themes/Cinematic/Views/CinematicHomePage.xaml" },
		{ "DriveIn", "FluentFin/Themes/DriveIn/Views/DriveInHomePage.xaml" },
		{ "Editorial", "FluentFin/Themes/Editorial/Views/EditorialHomePage.xaml" },
	};

	private static string Read(string path) => File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, path));

	private static IReadOnlyList<XElement> Bound(XDocument page, string list) =>
		[.. page.Descendants().Where(e => ((string?)e.Attribute("ItemsSource"))?.StartsWith("{x:Bind ViewModel." + list, StringComparison.Ordinal) == true)];

	[Theory]
	[MemberData(nameof(Themes))]
	public void TheLeadRow_IsRightAfterTheResumeRows_BeforeTheNewRows_DrawnAsTheOtherNixieRowsAre(string theme, string path)
	{
		var page = XDocument.Parse(Read(path), LoadOptions.SetLineInfo);
		var all = page.Descendants().ToList();
		var lead = Assert.Single(Bound(page, "LeadNixieRows"));
		var later = Assert.Single(Bound(page, "LaterNixieRows"));
		var recent = Assert.Single(Bound(page, "RecentItems"));
		Assert.Empty(Bound(page, "NixieRows")); // every Nixie row is the lead's or the later rows'

		// in the page's order: the resume rows (Up next's See all), the lead row, the "New" rows, the later Nixie rows
		var nextUp = all.FindIndex(e => (string?)e.Attribute("SeeAll") is "NextUpSeeAll" or "UpNextSeeAll" || (string?)e.Attribute(Xaml + "Name") == "UpNextPanel");
		Assert.True(nextUp >= 0, theme);
		Assert.True(nextUp < all.IndexOf(lead), $"{theme}: Up next before the lead row");
		Assert.True(all.IndexOf(lead) < all.IndexOf(recent), $"{theme}: the lead row before New films and New shows");
		Assert.True(all.IndexOf(recent) < all.IndexOf(later), $"{theme}: the other Nixie rows after them");
		Assert.Equal("False", (string?)lead.Attribute("IsTabStop"));

		// the same row as the others: its template's rows, See all and Narrator's names alike
		static string Template(XElement list) => string.Concat(list.Descendants().Where(e => e.Name.LocalName == "DataTemplate").Take(1).Select(t => t.ToString(SaveOptions.DisableFormatting)));
		Assert.Equal(Template(later), Template(lead));
		Assert.Contains("NixieSeeAll", Template(lead), StringComparison.Ordinal);
	}

	[Fact]
	public void EveryHero_SaysWhyItsTopPickIsThere()
	{
		// Classic: a line over the title, shown for the pick only, Narrator hearing "Made by Nixie · <row>"
		var classic = XDocument.Parse(Read("FluentFin/Controls/HomeHero.xaml"));
		var line = classic.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "PickLine");
		Assert.Equal("Collapsed", (string?)line.Attribute("Visibility"));
		Assert.Contains(line.Descendants(), e => (string?)e.Attribute("Text") == "MADE BY NIXIE");
		var code = Read("FluentFin/Controls/HomeHero.xaml.cs");
		Assert.Contains("PickLine.Visibility = slide.IsPick ? Visibility.Visible : Visibility.Collapsed;", code, StringComparison.Ordinal);
		Assert.Contains("AutomationProperties.SetName(PickReason, slide.IsPick ? HeroSlides.PickLine(slide.Reason!) : \"\");", code, StringComparison.Ordinal);

		// the other themes: their kicker says it
		Assert.Contains("slide.IsPick ? HeroSlides.PickLine(slide.Reason!) : CinematicLabels.Kicker(dto, slide.IsResume)", Read("FluentFin/Themes/Cinematic/Controls/CinematicHero.xaml.cs"), StringComparison.Ordinal);
		Assert.Contains("slide.IsPick ? HeroSlides.PickLine(slide.Reason!).ToUpper(", Read("FluentFin/Themes/DriveIn/Controls/OutdoorScreen.xaml.cs"), StringComparison.Ordinal);
		var editorial = Read("FluentFin/Themes/Editorial/Views/EditorialHomePage.xaml.cs");
		Assert.Contains("pick is not null ? HeroSlides.PickLine(pick.Reason!) : EditorialHome.Kicker(", editorial, StringComparison.Ordinal);
		Assert.Contains("ViewModel.Hero.FirstOrDefault(x => x.IsPick && x.Dto.Id == dto.Id)", editorial, StringComparison.Ordinal);
	}

	[Fact]
	public void Settings_HasTheSwitchForANewInRowForEachLibrary_NamedForNarrator()
	{
		var settings = XDocument.Parse(Read("FluentFin/Views/SettingsPage.xaml"));
		var card = settings.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "NewInEachLibraryCard");
		Assert.Equal("A New in row for each library", (string?)card.Attribute("Header"));
		var toggle = card.Descendants().Single(e => e.Name.LocalName == "ToggleSwitch");
		Assert.Equal("A New in row for each library", (string?)toggle.Attribute("AutomationProperties.Name"));
		Assert.Equal("{x:Bind ViewModel.NewInEachLibrary, Mode=TwoWay}", (string?)toggle.Attribute("IsOn"));
		Assert.Contains("Only on this PC.", ViewModels.SettingsViewModel.NewInEachLibraryText, StringComparison.Ordinal);
		Assert.DoesNotContain("your server", ViewModels.SettingsViewModel.NewInEachLibraryText, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void SeeAll_OfEveryThemesNewRows_GoesThroughHomesOneWay()
	{
		// a merged row's See all opens every card it read; a library's its page (Home113Tests), in every theme alike
		Assert.Contains("internal static async void OpenRecentSeeAll(HomeViewModel viewModel, object sender)", Read("FluentFin/Views/HomePage.xaml.cs"), StringComparison.Ordinal);
		foreach (var path in new[] { "FluentFin/Themes/Cinematic/Views/CinematicHomePage.xaml.cs", "FluentFin/Themes/DriveIn/Views/DriveInHomePage.xaml.cs", "FluentFin/Themes/Editorial/Views/EditorialHomePage.xaml.cs" })
		{
			Assert.Contains("private void RecentSeeAll(object sender, EventArgs e) => FluentFin.Views.HomePage.OpenRecentSeeAll(ViewModel, sender);", Read(path), StringComparison.Ordinal);
		}
	}
}
