using System.Reflection;
using System.Xml.Linq;
using FluentFin.Controls;
using FluentFin.Core.Services;
using Microsoft.UI.Xaml;

namespace FluentFin.Tests;

/// <summary>Tests that set <see cref="Watchlists.App"/> (a static): run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WatchlistUiSerial
{
	public const string Name = "Watchlists (static App, UI)";
}

/// <summary>
/// Nixie 1.12 (Silo extras, B6): where the watchlist shows, in every theme. Home's "Your watchlist" row in all four Home pages (shown only with
/// titles), the "On your watchlist" mark on every card kind (collapsed until the marks say so), the library's filter and sort, the title menu's
/// entries, and Discover's titles the library doesn't have on the Collection page. Its words never say "Jellyfin" or "your server".
/// </summary>
[Collection(WatchlistUiSerial.Name)]
public sealed class WatchlistUiTests : IDisposable
{
	public void Dispose() => Watchlists.App = null;

	private static string Source(string relative) => AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. relative.Split('/')]));

	private static XDocument Xaml(string relative) => XDocument.Load(Source(relative));

	private static XElement Named(XDocument doc, string name) =>
		doc.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));

	private static string? Attr(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

	public static TheoryData<string> HomePages => new()
	{
		"Views/HomePage.xaml",
		"Themes/DriveIn/Views/DriveInHomePage.xaml",
		"Themes/Cinematic/Views/CinematicHomePage.xaml",
		"Themes/Editorial/Views/EditorialHomePage.xaml",
	};

	[Theory]
	[MemberData(nameof(HomePages))]
	public void EveryHomePage_HasTheWatchlistRow_ShownOnlyWithTitles_NamedByTheViewModel(string page)
	{
		var row = Named(Xaml(page), "WatchlistRow");

		Assert.Equal("{x:Bind ViewModel.WatchlistItems, Mode=OneWay}", Attr(row, "ItemsSource"));
		Assert.Equal("{x:Bind ViewModel.HasWatchlistItems, Mode=OneWay}", Attr(row, "Visibility"));
		Assert.Contains("ViewModel.WatchlistTitle", string.Join(" ", row.DescendantsAndSelf().SelectMany(e => e.Attributes()).Select(a => a.Value)));
	}

	[Theory]
	[InlineData("Controls/BaseItemDtoCard.xaml")]
	[InlineData("Themes/Cinematic/Controls/CinematicStill.xaml")]
	[InlineData("Themes/Editorial/Controls/EditorialPoster.xaml")]
	public void EveryCardKind_HasTheMark_CollapsedUntilTheMarksSaySo(string card)
	{
		var badge = Named(Xaml(card), "WatchlistBadge");
		Assert.Equal("{StaticResource NixieWatchlistBadgeStyle}", Attr(badge, "Style"));
		Assert.Null(Attr(badge, "Visibility")); // the style's Collapsed, then WatchlistMark's
		var bound = Attr(badge, "WatchlistMark.ItemId") is not null
			|| File.ReadAllText(Source(card + ".cs")).Contains("WatchlistMark.SetItemId(WatchlistBadge", StringComparison.Ordinal);
		Assert.True(bound, $"{card}: its mark never follows its title");

		var style = Xaml("Styles/Glass.xaml").Descendants().Single(e => Attr(e, "Key") == "NixieWatchlistBadgeStyle");
		var setters = style.Elements().ToDictionary(e => Attr(e, "Property")!, e => Attr(e, "Value"));
		Assert.Equal(("Collapsed", "False", "Raw"), (setters["Visibility"], setters["IsHitTestVisible"], setters["AutomationProperties.AccessibilityView"]));
	}

	// the 1.12 bug hunt's q3: the library's list view (and Editorial's list form) showed no mark, though Narrator read it in the row's name
	[Fact]
	public void TheListViews_ShowTheMark_FollowingTheMarks()
	{
		var glyph = Named(Xaml("Controls/LibraryListRow.xaml"), "WatchlistGlyph");
		Assert.Equal("{x:Bind Model.Dto.Id, Mode=OneWay}", Attr(glyph, "WatchlistMark.ItemId"));
		Assert.Equal(("Collapsed", "Raw", 0xE728), (Attr(glyph, "Visibility"), Attr(glyph, "AutomationProperties.AccessibilityView"), (int)Attr(glyph, "Glyph")!.Single())); // the cards' glyph

		var words = Named(Xaml("Themes/Editorial/Controls/EditorialPoster.xaml"), "WatchlistText");
		Assert.Equal((WatchlistWords.MarkTip, "Collapsed"), (Attr(words, "Text"), Attr(words, "Visibility")));
		var code = File.ReadAllText(Source("Themes/Editorial/Controls/EditorialPoster.xaml.cs"));
		Assert.Contains("WatchlistMark.SetItemId(WatchlistText, ListForm ? dto?.Id : null);", code, StringComparison.Ordinal);
		Assert.Contains("WatchlistMark.SetItemId(WatchlistBadge, ListForm ? null : dto?.Id);", code, StringComparison.Ordinal);
	}

	[Fact]
	public void TheMark_ShowsOnlyForATitleKnownToBeOnTheWatchlist_OfTheSignInInUse()
	{
		var marks = new SiloWatchlistMarks();
		var silo = new SiloClient() { HomeSessionForTests = new NoSession(), WatchlistMarksForTests = marks };
		var id = Guid.NewGuid();

		Assert.Equal(Visibility.Collapsed, WatchlistMark.VisibilityOf(id)); // no sign-in
		Watchlists.App = silo;
		Assert.Equal(Visibility.Collapsed, WatchlistMark.VisibilityOf(id)); // not known
		marks.Seen(id, true);
		Assert.Equal(Visibility.Visible, WatchlistMark.VisibilityOf(id));
		marks.Seen(id, false);
		Assert.Equal(Visibility.Collapsed, WatchlistMark.VisibilityOf(id));
		Assert.Equal(Visibility.Collapsed, WatchlistMark.VisibilityOf(null));
		Assert.Equal(Visibility.Collapsed, WatchlistMark.VisibilityOf("not an id"));
	}

	[Fact]
	public void TheLibrarysFilterAndSort_AreOfferedOnASiloSignInOnly()
	{
		var box = Named(Xaml("Controls/LibraryToolbar.xaml"), "WatchlistBox");
		Assert.Equal("On your watchlist only", Attr(box, "Content"));
		Assert.Equal("{x:Bind ViewModel.Filter.Watchlist, Mode=TwoWay}", Attr(box, "IsChecked"));
		Assert.Equal("{x:Bind ViewModel.HasWatchlist, Mode=OneWay}", Attr(box, "Visibility"));
		// 1.12 merge: the Sort menu is the view model's keys (B4's "My rating" too), which have the watchlist's on a Silo sign-in (Core tests)
		Assert.Contains("foreach (var key in vm.SortKeys)", File.ReadAllText(Source("Controls/LibraryToolbar.xaml.cs")), StringComparison.Ordinal);
	}

	// the 1.12 review (Major): with the watchlist filter on, Save as collection's flyout says the titles shown go to Silo (Core: SiloWatchlistTests)
	[Fact]
	public void SaveAsCollection_SaysWhatItKeeps_AndSilosRefusal()
	{
		var code = File.ReadAllText(Source("Controls/AppliedFilterRow.xaml.cs"));
		Assert.Contains(": ViewModel?.SaveFilterWords ??", code, StringComparison.Ordinal);
		Assert.Contains("SaveMessage.Text = vm.SaveFilterFailure ??", code, StringComparison.Ordinal);
	}

	[Fact]
	public void TheTitleMenu_RunsEachWatchlistEntry_AsItsOwnCommand_WithTheWatchlistsGlyph()
	{
		var code = File.ReadAllText(Source("Converters/JellyfinFlyoutConverter.cs"));
		Assert.Contains("onWatchlist: Core.Services.Watchlists.MenuState(dto)", code, StringComparison.Ordinal);
		Assert.Contains("ItemMenuCommand.AddToWatchlist => (s_addToWatchlist, dto)", code, StringComparison.Ordinal);
		Assert.Contains("ItemMenuCommand.RemoveFromWatchlist => (s_removeFromWatchlist, dto)", code, StringComparison.Ordinal);
		Assert.Equal("", Converters.JellyfinFlyoutConverter.WatchlistGlyph);
	}

	[Fact]
	public void TheCollectionPage_ListsDiscoversOutsideTitles_EachWithANamedButton()
	{
		var doc = Xaml("Views/CollectionPage.xaml");
		var panel = Named(doc, "OutsideTitlesPanel");
		Assert.Equal("{x:Bind local:CollectionPage.Shown(ViewModel.OutsideTitlesTitle), Mode=OneWay}", Attr(panel, "Visibility"));
		// its line follows the server's rules (it says when an add also requests the title), set as the titles come
		Assert.Contains(panel.Descendants(), e => e.Name.LocalName == "TextBlock" && Attr(e, "Text") == "{x:Bind ViewModel.OutsideTitlesWhy, Mode=OneWay}");
		var list = Named(doc, "OutsideTitlesList");
		Assert.Equal("{x:Bind ViewModel.OutsideTitles, Mode=OneWay}", Attr(list, "ItemsSource"));
		Assert.Equal("Once", Attr(list, "TabFocusNavigation"));
		var button = list.Descendants().Single(e => e.Name.LocalName == "Button");
		Assert.Equal("{x:Bind ButtonName, Mode=OneWay}", Attr(button, "AutomationProperties.Name"));
		Assert.Equal("{x:Bind ToggleCommand}", Attr(button, "Command"));
		// the review's Major 1: under a title on the watchlist, what taking it off does to its request, shown only when there's one
		var note = Named(doc, "RequestNoteText");
		Assert.Equal("{x:Bind RequestNote, Mode=OneWay}", Attr(note, "Text"));
		Assert.Equal("{x:Bind local:CollectionPage.Shown(RequestNote), Mode=OneWay}", Attr(note, "Visibility"));
	}

	[Fact]
	public void TheUndoNotice_SaysTheOffersOwnWords_AfterAnUndo_NotASeasonsEpisodes()
	{
		var code = File.ReadAllText(Source("Controls/UndoToast.cs"));
		Assert.Contains("if (offer.AfterUndo(all) is { } said)", code, StringComparison.Ordinal);
		Assert.DoesNotContain("Some episodes could not be put back", code, StringComparison.Ordinal); // a season's words are the offer's default now
		var season = new Core.UndoOffer("Marked 8 episodes of Season 1 of Lost as watched.", () => Task.FromResult(true));
		Assert.Equal(("Undone.", "Some episodes could not be put back. Check your connection, then try again."), (season.AfterUndo(true), season.AfterUndo(false)));
	}

	[Fact]
	public void TheWatchlistsWords_NeverSayJellyfin_OrYourServer()
	{
		var words = typeof(WatchlistWords).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!)
			.Concat([WatchlistWords.Done("Heat", true), WatchlistWords.Done("Heat", false), WatchlistWords.NotTaken("Heat", true), WatchlistWords.OutsideAdded("Heat"), WatchlistWords.OutsideAdded("Heat", true),
				.. Enum.GetValues<WatchlistRequest>().SelectMany(r => new[] { WatchlistWords.RemoveName("Heat", r), WatchlistWords.RequestNote(r), WatchlistWords.OutsideRemoved("Heat", r) }),
				WatchlistWords.Withdrawn("Heat"), WatchlistWords.AlreadySent("Heat"), WatchlistWords.NotUndone("Heat"), WatchlistWords.RequestsOff("Couldn't add Heat"),
				WatchlistWords.NotForProfile("Couldn't add Heat"), .. new[] { (true, true, false), (true, false, false), (false, false, false), (true, true, true) }
					.Select(x => WatchlistWords.RulesChanged("Heat", new WatchlistTitleRules(x.Item1, x.Item2, x.Item3)))])
			.ToList();
		Assert.True(words.Count >= 10);
		Assert.All(words, w => Assert.DoesNotContain("jellyfin", w, StringComparison.OrdinalIgnoreCase));
		Assert.All(words, w => Assert.DoesNotContain("your server", w, StringComparison.OrdinalIgnoreCase));
	}

	private sealed class NoSession : ISiloHomeSession
	{
		public SiloBudget Budget { get; } = SiloBudget.Fresh();

		public Task<System.Text.Json.JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) =>
			throw new InvalidOperationException("nothing is sent");

		public Jellyfin.Sdk.Generated.Models.BaseItemDto? Item(System.Text.Json.JsonElement card, Guid? library) => null;

		public Jellyfin.Sdk.Generated.Models.BaseItemDto? Collection(System.Text.Json.JsonElement card) => null;

		public string? NativeId(Guid id, SiloIdKind kind) => null;

		public Task<IReadOnlyList<Jellyfin.Sdk.Generated.Models.BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Jellyfin.Sdk.Generated.Models.BaseItemDto>>([]);

		public void Saved()
		{
		}
	}
}
