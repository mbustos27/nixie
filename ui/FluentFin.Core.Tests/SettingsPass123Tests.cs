using System.Xml.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23 (the settings pass): Home's switches in a group of their own, everything about skipping under one heading, Advanced back
/// above About, one name for the app, SyncPlay off with its reason on a Silo sign-in, and Find a setting reading the rows an expander
/// makes from a list. Read from the XAML as SettingsAndRailXamlTests does.
/// </summary>
public sealed class SettingsPass123Tests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
	private static readonly XNamespace Toolkit = "using:CommunityToolkit.WinUI.Controls";

	private static readonly string[] Pages =
	[
		"FluentFin/Views/SettingsPage.xaml",
		"FluentFin/Controls/PlayerHabitsSettingsPanel.xaml",
		"FluentFin/Controls/PlayerQualitySettingsPanel.xaml",
		"FluentFin/Controls/MemoryLimitSettingsPanel.xaml",
		"FluentFin/Controls/UpdateSettingsPanel.xaml",
	];

	// ---- finding things

	[Fact]
	public void HomesSwitches_AreInAGroupOfTheirOwn_AfterAppearance()
	{
		var titles = AccountMenuXamlTests.Groups().Select(Title).ToList();
		Assert.Equal(titles.IndexOf("Appearance") + 1, titles.IndexOf("Home"));

		// Letter keys on Home was under About, the other three under Appearance
		Assert.Equal(["{x:Bind ContinueWatching.Header}", "Include shows I'm rewatching", "A New in row for each library", "Letter keys on Home"], Headers(Group("Home")));
		Assert.DoesNotContain("Letter keys on Home", Headers(Group("About")));
		Assert.Equal(["Glass", "{x:Bind Notices.Header}"], Headers(Group("Appearance")));
	}

	[Fact]
	public void Advanced_IsJustAboveAbout_AfterMemoryAndUpdates()
	{
		var settings = Load(Pages[0]);
		var order = settings.Descendants()
			.Where(e => e.Name.LocalName == "UpdateSettingsPanel" || (e.Name == Presentation + "TextBlock" && (string?)e.Attribute("AutomationProperties.HeadingLevel") == "Level2"))
			.Select(e => e.Name.LocalName == "UpdateSettingsPanel" ? "Updates" : (string?)e.Attribute("Text"))
			.ToList();

		Assert.Equal(["Integrations", "Memory", "Updates", "Advanced", "About"], order[^5..]);
	}

	[Fact]
	public void Playback_PutsQualityFirst_ThenWhatStandsAlone_SkippingUnderOneHeading_AndInThePlayerLast()
	{
		var playback = Group("Playback");
		var parts = playback.Elements().Where(e => e.Name != Presentation + "TextBlock")
			.Select(e => (string?)e.Attribute(Xaml + "Name") ?? (string?)e.Attribute("Header")).ToList();

		Assert.Equal(
			["Player", "Player controls", "PlayerQualityGroup", "MiniSizeCard", "FramePreviewsCard", "StillWatchingCard", "TrailerLookupExpander", "Volume step", "SkippingGroup", "PlayerHabitsGroup"],
			parts);

		var skipping = playback.Elements(Presentation + "StackPanel").Single(e => (string?)e.Attribute(Xaml + "Name") == "SkippingGroup");
		var heading = skipping.Elements(Presentation + "TextBlock").First();
		Assert.Equal(("Skipping", "Level3"), ((string?)heading.Attribute("Text"), (string?)heading.Attribute("AutomationProperties.HeadingLevel")));
		Assert.Equal(
			["Show Skip intro and Skip credits", "Look up intros online", "Ads and previews the server marks", "Learn skips from my seeks", "When a show has a skip rule", "Skip rules"],
			skipping.Elements().Where(e => e.Name.Namespace == Toolkit).Select(e => (string?)e.Attribute("Header")));
	}

	// ---- wording

	[Fact]
	public void NoSettingsText_SaysSeaglass_OrThisApp()
	{
		foreach (var page in Pages)
		{
			var texts = Load(page).Descendants()
				.SelectMany(e => e.Attributes().Where(a => a.Name.LocalName is "Description" or "Text" or "Header" or "Content" or "Title" or "PlaceholderText" or "AutomationProperties.Name"))
				.Select(a => a.Value)
				.ToList();

			Assert.DoesNotContain(texts, t => t.Contains("Seaglass", StringComparison.OrdinalIgnoreCase)); // the credits card said "Seaglass is not affiliated"
			Assert.DoesNotContain(texts, t => t.Contains("This app", StringComparison.OrdinalIgnoreCase));
			Assert.DoesNotContain(texts, t => t.Contains("your server", StringComparison.OrdinalIgnoreCase)); // design rule 11
		}
	}

	[Fact]
	public void EveryChoiceWithoutAnObviousWayBack_NamesItsDefault()
	{
		var page = Load(Pages[0]);
		string Description(string header) => (string?)page.Descendants(Toolkit + "SettingsCard").Single(c => (string?)c.Attribute("Header") == header).Attribute("Description") ?? "";

		Assert.Contains("Default: 5.", Description("Volume step"), StringComparison.Ordinal);
		Assert.Equal(5, SettingKeys.VolumeStep.Default.Value);
		Assert.Contains("Default: Show a Skip button.", Description("Ads and previews the server marks"), StringComparison.Ordinal);
		Assert.Equal("ask", SettingKeys.AdsAndPreviewsAction.Default.Value);
		Assert.Contains("Default: Show a Skip button.", Description("When a show has a skip rule"), StringComparison.Ordinal);
		Assert.Equal("ask", SettingKeys.SkipRuleAction.Default.Value);
		Assert.Contains($"Default: {PlayerHabits.DefaultHideSeconds} seconds.", PlayerHabitsSettings.HideAfterDescription, StringComparison.Ordinal);
		Assert.Contains("Applies to the next video you play.", Description("Player controls"), StringComparison.Ordinal);
	}

	// ---- looks and reach

	[Fact]
	public void EveryCaption_UsesTheGlassTextBrush_AndEveryLinkHasAName()
	{
		var page = Load(Pages[0]);

		Assert.DoesNotContain(page.Descendants(), e => ((string?)e.Attribute("Foreground"))?.Contains("TextFillColorSecondaryBrush", StringComparison.Ordinal) == true);
		Assert.All(page.Descendants(Presentation + "HyperlinkButton"), link => Assert.False(string.IsNullOrEmpty((string?)link.Attribute("AutomationProperties.Name")), (string?)link.Attribute("Content")));
	}

	[Fact]
	public void ASwitchInACard_HasTheCardsTitleAsItsNarratorName()
	{
		// "Airing this week (TVmaze)" had a switch Narrator called "Airing this week from TVmaze": one name per thing
		var page = Load(Pages[0]);
		var pairs = page.Descendants()
			.Where(e => e.Name.LocalName is "SettingsCard" or "SettingsExpander")
			.Select(card => (Header: (string?)card.Attribute("Header"), Switch: card.Elements(Presentation + "ToggleSwitch").FirstOrDefault()))
			.Where(p => p.Header is { } h && !h.StartsWith('{') && p.Switch is not null)
			.Where(p => p.Header != "Direct link (advanced)") // the Watch together stream's card (its switch says "Direct link")
			.Where(p => p.Header != "Your MDBList list") // its switch is "Your list from MDBList", the name a 1.20.2 gate script finds it by
			.Select(p => (p.Header, Name: (string?)p.Switch!.Attribute("AutomationProperties.Name")))
			.Where(p => p.Name is { } n && !n.StartsWith('{'))
			.ToList();

		Assert.True(pairs.Count >= 10, $"{pairs.Count} switches with a written name");
		Assert.All(pairs, p => Assert.Equal(p.Header, p.Name));
	}

	// ---- behavior: SyncPlay on a Silo sign-in

	[Fact]
	public void SyncPlay_OnASiloSignIn_IsOff_AndSaysWhatWorksInstead()
	{
		var vm = new SettingsViewModel(Mock.Of<ISettings>(), Mock.Of<FluentFin.Core.Mpv.IMpvBackend>(), Mock.Of<IJellyfinClient>(), null!)
		{
			CurrentUser = () => new UserDto { Policy = new UserPolicy { SyncPlayAccess = UserPolicy_SyncPlayAccess.CreateAndJoinGroups } },
		};

		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			Assert.False(vm.IsSyncPlayAvailable);
			Assert.Equal(SettingsViewModel.SyncPlayOnSilo, vm.SyncPlayDescription);
			Assert.Contains("Not available on Silo", vm.SyncPlayDescription, StringComparison.Ordinal);
			Assert.Contains("Watch together", vm.SyncPlayDescription, StringComparison.Ordinal);
			Assert.DoesNotContain("Jellyfin", vm.SyncPlayDescription, StringComparison.OrdinalIgnoreCase); // no word of Jellyfin on the Silo path
		}

		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			Assert.True(vm.IsSyncPlayAvailable);
			Assert.Contains("join a group or start one", vm.SyncPlayDescription, StringComparison.Ordinal);
		}
	}

	// the review's M1: a saved server's words before the page has made its card (the list makes them only once in view)
	[Fact]
	public void FindASetting_KnowsASavedServer_ByItsNameAddressAndSignIns()
	{
		var server = new SavedServer { DisplayName = "Den", PublicUrl = "http://den.example", Users = [new SavedUser { Username = "Alex" }, new SavedUser { Username = "Sam" }] };

		Assert.True(SettingsFind.Matches(SettingsFind.Words("sam"), SettingsFind.RowWords(server)));
		Assert.True(SettingsFind.Matches(SettingsFind.Words("den alex"), SettingsFind.RowWords(server)));
		Assert.False(SettingsFind.Matches(SettingsFind.Words("robin"), SettingsFind.RowWords(server)));

		// the second review's Minor: and by what every server's card says (its Remove card and the two buttons), which the page
		// makes only once the card is open: "sign-ins", "saved" and "remove server" found nothing
		Assert.All(new[] { "sign-ins", "saved", "remove server", "remove sign-in", "forgets" }, typed =>
			Assert.True(SettingsFind.Matches(SettingsFind.Words(typed), SettingsFind.RowWords(server)), typed));
		// those words are the page's own, each written in the card
		var page = File.ReadAllText(Path.Combine(RepoRoot, Pages[0]));
		Assert.All(SettingsFind.SavedServerCardWords, said => Assert.Contains($"=\"{said}\"", page, StringComparison.Ordinal));
		// (that the page's filter shows and opens the card by them is driven on screen: then-123-settings.ps1's rows part)
	}

	// ---- behavior: Find a setting reads the rows an expander makes from a list

	[Fact]
	public void FindASetting_ReadsTheRowsOfAListToo()
	{
		var on = true;
		var row = new SmartCollections.CollectionSwitch("Spotlight", "A director, actor or studio each week.", () => on, v => on = v);

		Assert.True(SettingsFind.Matches(SettingsFind.Words("spotlight"), SettingsFind.RowWords(row)));
		Assert.True(SettingsFind.Matches(SettingsFind.Words("studio week"), SettingsFind.RowWords(row)));
		Assert.True(SettingsFind.Matches(SettingsFind.Words("alex"), SettingsFind.RowWords(new SavedUser { Username = "Alex" })));
		Assert.True(SettingsFind.Matches(SettingsFind.Words("recap"), SettingsFind.RowWords(new Mpv.SkipRuleRow(Mpv.SkipRuleRowKind.Rule, "s", "r", "A show", "Recap, 0:30 to 1:10", "Forget"))));
		Assert.Null(SettingsFind.RowWords(new object()));
		Assert.Null(SettingsFind.RowWords(null));

		// (that the page's filter asks for them, and opens the list, is driven on screen: then-123-settings.ps1's find, hand and rows
		// parts; which lists open and shut is SettingsFindListsTests)
		Assert.True(Load(Pages[0]).Descendants(Toolkit + "SettingsExpander").Count(e => e.Attribute("ItemsSource") is not null) >= 5);
	}

	private static string? Title(XElement group) => (string?)group.Elements().First().Attribute("Text");

	private static XElement Group(string title) => AccountMenuXamlTests.Groups().Single(g => Title(g) == title);

	private static List<string?> Headers(XElement group) =>
		[.. group.Elements().Where(e => e.Name.Namespace == Toolkit).Select(e => (string?)e.Attribute("Header"))];

	private static XDocument Load(string repoRelativePath) => XDocument.Load(Path.Combine(RepoRoot, repoRelativePath));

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
