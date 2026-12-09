using System.Text.RegularExpressions;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear): one word per thing and menu lines that say their result. The Journal is "Journal" everywhere a viewer reads it
/// (it said "Diary" on its page, its menu entry, its export and its messages); the entries whose name can't say what they do carry it
/// in their tooltip and Narrator's help text (a fact, never advice).
/// </summary>
public sealed partial class ClearWordsTests
{
	private static readonly UserDto Viewer = new() { Policy = new UserPolicy { IsAdministrator = false } };

	private static BaseItemDto Item(BaseItemDto_Type type, long? position = null) => new()
	{
		Id = Guid.NewGuid(),
		Name = "Bridge of Avalon",
		Type = type,
		SeriesId = Guid.NewGuid(),
		UserData = new UserItemDataDto { PlaybackPositionTicks = position },
	};

	private static ItemMenuEntry Entry(ItemMenuCommand command, BaseItemDto dto, bool inContinueWatching = false, bool? notInterested = null) =>
		ItemMenu.For(dto, Viewer, includePlay: true, canEditSegments: false, inContinueWatching: inContinueWatching, notInterested: notInterested)
			.SelectMany(x => x).Single(x => x.Command == command);

	[Fact]
	public void RemoveAndReset_SayTheyForgetWhereYouStopped()
	{
		var remove = Entry(ItemMenuCommand.RemoveFromContinueWatching, Item(BaseItemDto_Type.Episode, 100), inContinueWatching: true);
		Assert.Equal(("Remove from Continue watching", "Forgets where you stopped, so it leaves the row. Undo puts it back."), (remove.Text, remove.Detail));

		var reset = Entry(ItemMenuCommand.ResetWatchProgress, Item(BaseItemDto_Type.Movie, 100));
		Assert.Equal(("Reset watch progress", "Forgets where you stopped, so it plays from the start."), (reset.Text, reset.Detail));
	}

	[Fact]
	public void NotInterested_SaysWhereTheTitleIsLeftOut_AndWhereItStays()
	{
		var mark = Entry(ItemMenuCommand.NotInterested, Item(BaseItemDto_Type.Movie), notInterested: false);
		Assert.Equal("Not interested", mark.Text);
		Assert.Equal("Leaves it out of Silo's suggestions and Made by Nixie. Search and the libraries still show it.", mark.Detail);

		var clear = Entry(ItemMenuCommand.ShowInSuggestions, Item(BaseItemDto_Type.Series), notInterested: true);
		Assert.Equal(("Show in suggestions again", "Lets it back into Silo's suggestions and Made by Nixie."), (clear.Text, clear.Detail));

		// Silo's words on Silo's entries: never Jellyfin's name
		Assert.DoesNotContain("Jellyfin", mark.Detail + clear.Detail, StringComparison.Ordinal);
	}

	[Fact]
	public void EveryDetail_IsAFact_NotAdvice()
	{
		foreach (var detail in new[] { ItemMenu.NotInterestedDetail, ItemMenu.ShowAgainDetail, ItemMenu.RemoveDetail, ItemMenu.ResetDetail })
		{
			Assert.DoesNotMatch(Advice(), detail);
			Assert.EndsWith(".", detail, StringComparison.Ordinal);
		}
	}

	[GeneratedRegex(@"\b(you should|try|make sure|remember|don't forget|tip)\b", RegexOptions.IgnoreCase)]
	private static partial Regex Advice();

	[Theory]
	[InlineData(false, false, false, "Made on this PC from the server's libraries.")]
	[InlineData(true, false, false, "Made on this PC from the server's libraries, with TMDb's franchise names.")]
	[InlineData(true, true, false, "Made on this PC from the server's libraries, with TMDb's franchise names and Wikidata's awards and genres.")]
	[InlineData(true, true, true, "Made on this PC from the server's libraries, with TMDb's franchise names, Wikidata's awards and genres and trending lists.")]
	[InlineData(false, true, true, "Made on this PC from the server's libraries, with Wikidata's awards and genres and trending lists.")]
	public void MadeByNixie_SaysWhatItIsMadeFrom_AndWhyAPickMovesOn(bool tmdb, bool wikidata, bool trending, string start)
	{
		var line = global::FluentFin.Core.ViewModels.CollectionsViewModel.MadeByNixieSource(tmdb, wikidata, trending);
		Assert.Equal(start + " Picks move on with the week and what you watch; one pinned with Favorite stays in Saved.", line);
		Assert.DoesNotContain("Jellyfin", line, StringComparison.Ordinal); // Silo's page too
		Assert.DoesNotContain("your server", line, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void TheCollectionsPage_DrawsTheLine_AndSavedSaysWhatItKeeps()
	{
		Assert.Equal("Kept on this PC: Nixie collections pinned with Favorite, and filters saved from a library.", global::FluentFin.Core.ViewModels.CollectionsViewModel.SavedSource);
		var page = ClearPaths.Text("FluentFin", "Views", "CollectionsPage.xaml");
		Assert.Contains("Text=\"{x:Bind Source, Mode=OneWay}\"", page, StringComparison.Ordinal);
		Assert.Contains("Visibility=\"{x:Bind HasSource, Mode=OneWay}\"", page, StringComparison.Ordinal);
	}

	[Fact]
	public void SaveAsPlaylist_SaysThePlaylistIsYoursAlone_OnHoverAndToNarrator()
	{
		Assert.Equal("Save as a playlist of your own on the server. Only you can see it.", global::FluentFin.Core.ViewModels.CollectionViewModel.PlaylistTip);
		// and it is: the playlist is made private (IsPublic false), as the words say
		Assert.Contains("IsPublic = false,", ClearPaths.Text("FluentFin.Core", "Services", "JellyfinClient_Index.cs"), StringComparison.Ordinal);
		var page = ClearPaths.Text("FluentFin", "Views", "CollectionPage.xaml");
		Assert.Contains("AutomationProperties.HelpText=\"{x:Bind ViewModel.SaveTip, Mode=OneWay}\"", page, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(global::FluentFin.Core.Journal.RatedItemKind.Movie, true, false, "Kept on Silo.")]
	[InlineData(global::FluentFin.Core.Journal.RatedItemKind.Series, true, true, "Kept on Silo.")]
	[InlineData(global::FluentFin.Core.Journal.RatedItemKind.Season, true, false, "Kept on this PC: Silo keeps ratings of films and shows only.")]
	[InlineData(global::FluentFin.Core.Journal.RatedItemKind.Episode, true, true, "Kept on this PC: Silo keeps ratings of films and shows only.")]
	[InlineData(global::FluentFin.Core.Journal.RatedItemKind.Episode, false, false, "Kept on this PC, in the Journal.")]
	[InlineData(global::FluentFin.Core.Journal.RatedItemKind.Series, false, true, "Kept on this PC, in the Journal, and sent to the server.")]
	public void TheStars_SayWhereTheRatingIsKept(global::FluentFin.Core.Journal.RatedItemKind kind, bool onSilo, bool sent, string expected)
	{
		var words = global::FluentFin.Core.Journal.JournalRatingViewModel.KeptWhereFor(kind, onSilo, sent);
		Assert.Equal(expected, words);
		Assert.DoesNotContain(onSilo ? "Jellyfin" : "Silo", words, StringComparison.Ordinal);

		// on hover over the pill, and after the stars' name for Narrator
		var panel = ClearPaths.Text("FluentFin.Plugins", "Journal", "Controls", "JournalRatingPanel.cs");
		Assert.Contains("ToolTipService.SetToolTip(this, kept.Length > 0 ? kept : null);", panel, StringComparison.Ordinal);
		Assert.Contains("AutomationProperties.SetHelpText(_stars, kept);", panel, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(2, 2, "Best Picture winners, from Wikidata, by year")]
	[InlineData(10, 5, "Best Picture winners, from Wikidata, by year")]
	[InlineData(10, 4, "Best Picture winners, from Wikidata, by year; the server has 4 of the 10 titles Wikidata lists")]
	public void AShortAward_SaysWhyItIsShort(int listed, int here, string why)
	{
		var award = new global::FluentFin.Core.Outside.OutsideList("award-best-picture", global::FluentFin.Core.Outside.OutsideSourceId.Wikidata,
			global::FluentFin.Core.Outside.OutsideListKind.Award, "Best Picture winners", "Best Picture winners, from Wikidata, by year",
			[.. Enumerable.Range(0, listed).Select(i => new global::FluentFin.Core.Outside.OutsideListItem(new global::FluentFin.Core.Outside.OutsideRef(Tmdb: $"t{i}", Kind: global::FluentFin.Core.SmartCollections.IndexKind.Movie)))]);
		Assert.Equal(why, global::FluentFin.Core.SmartCollections.Builders.AwardBuilder.WhyOf(award, here));
	}

	[Fact]
	public void EverySettingsSwitch_HasOneSentenceUnderIt()
	{
		// the templated ones: Home's rows, the kinds and the library filters (the kinds and filters said only their names)
		var collections = new global::FluentFin.Core.SmartCollections.CollectionsSettingsViewModel(new global::FluentFin.Core.Tests.Outside.MemoryStore());
		Assert.All(collections.HomeRows.Concat(collections.Kinds).Concat(collections.LibraryFilters), s =>
		{
			Assert.False(string.IsNullOrWhiteSpace(s.Description), s.Name);
			Assert.EndsWith(".", s.Description, StringComparison.Ordinal);
			Assert.DoesNotMatch(Advice(), s.Description);
		});

		// every card or expander with a switch in Settings says what it does, the templated ones by their Description
		var xaml = System.Xml.Linq.XDocument.Parse(ClearPaths.Text("FluentFin", "Views", "SettingsPage.xaml"));
		var cards = xaml.Descendants().Where(e => e.Name.LocalName is "SettingsCard" or "SettingsExpander" && e.Elements().Any(c => c.Name.LocalName == "ToggleSwitch")).ToList();
		Assert.NotEmpty(cards);
		Assert.All(cards, c => Assert.False(string.IsNullOrWhiteSpace((string?)c.Attribute("Description")), (string?)c.Attribute("Header")));

		// and the Journal's own switch
		Assert.Contains("x:Name=\"AutoLogNote\"", ClearPaths.Text("FluentFin.Plugins", "Journal", "Views", "DiaryPage.xaml"), StringComparison.Ordinal);
	}

	[Fact]
	public void TheJournal_IsCalledJournal_WhereverAViewerReadsIt()
	{
		var plugin = ClearPaths.Text("FluentFin.Plugins", "Journal", "JournalPlugin.cs");
		Assert.Contains("Name = \"Journal\"", plugin, StringComparison.Ordinal);

		var page = ClearPaths.Text("FluentFin.Plugins", "Journal", "Views", "DiaryPage.xaml");
		Assert.Contains("Text=\"Journal\" />", page, StringComparison.Ordinal);
		Assert.Contains("Text=\"Journal as CSV…\" />", page, StringComparison.Ordinal);

		// nothing a viewer reads says Diary: XAML Text/Name/ToolTip/Header values and C# string literals outside logs and comments
		foreach (var file in new[]
		{
			Path.Combine("FluentFin.Plugins", "Journal", "Views", "DiaryPage.xaml"),
			Path.Combine("FluentFin.Plugins", "Journal", "Views", "DiaryPage.xaml.cs"),
			Path.Combine("FluentFin.Plugins", "Journal", "JournalPlugin.cs"),
			Path.Combine("FluentFin.Core", "Journal", "DiaryViewModel.cs"),
		})
		{
			var lines = ClearPaths.Text(file).Split('\n')
				.Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !l.TrimStart().StartsWith("///", StringComparison.Ordinal)
					&& !l.Contains("logger.Log", StringComparison.Ordinal) && !l.Contains("x:Class", StringComparison.Ordinal) && !l.Contains("x:DataType", StringComparison.Ordinal));
			Assert.DoesNotContain(lines, l => VisibleDiary().IsMatch(l));
		}
	}

	// "Diary" or "diary" inside a quoted string (a type name such as DiaryEntryViewModel or views:DiaryPage is not a word)
	[GeneratedRegex("\"[^\"]*\\b[Dd]iary\\b[^\"]*\"")]
	private static partial Regex VisibleDiary();
}
