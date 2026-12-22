using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Search;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.21.1 (R1): a search that failed said "No results. Check the spelling". The runner called a search failed only when every
/// kind failed, and on Silo two of the six kinds answered an empty success without asking anything (home videos always;
/// collections when the server's search details couldn't be read), so with the network down every search read as "nothing
/// matched". On Jellyfin a failed Movies read dropped the films with no word. Here the runner runs over the real
/// <see cref="SiloClient"/> (not a mock whose every kind answers null, which no client does).
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SearchFailed1211Tests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-search-failed-" + Guid.NewGuid().ToString("N"));
	private readonly FakeSiloCatalog _fake = new();
	private readonly SiloClient _client = new();

	public SearchFailed1211Tests()
	{
		_fake.Route("/api/v2/catalog/search/capabilities", "search-capabilities")
			.Route("/api/v2/catalog/people", "people-search")
			.Route("/api/v2/catalog/box-sets", (_, _) => JsonDocument.Parse("""{"items":[]}"""))
			.Route("/api/v2/catalog", "search-q");
	}

	public void Dispose()
	{
		_client.EndCatalog();
		TestFolder.Delete(_folder);
	}

	private void Begin(Func<string, CancellationToken, Task<JsonDocument>> read) =>
		_client.BeginCatalog(read, SiloBudget.Fresh(), new SiloIds(_folder, "qa-server"), usePictures: false);

	private static Task<JsonDocument> Down(string path, CancellationToken token) => throw new SiloException(SiloFailure.Unreachable);

	[Fact]
	public async Task OnSilo_WithEveryRequestFailing_TheSearchFailed_AndThePageSaysSo()
	{
		Begin(Down);

		Assert.Null(await SearchRunner.Run(_client, "amelie"));

		var page = new SearchResultsViewModel(_client);
		await page.OnNavigatedTo("amelie");
		Assert.True(page.Results.IsFailed, $"the page said “{page.Results.Title}”");
		Assert.DoesNotContain("No results", page.Results.Title, StringComparison.Ordinal);
		Assert.Empty(page.CardGroups);
	}

	[Fact]
	public async Task OnSilo_AKindItHasNoSearchFor_WasNotAsked_SoItIsNoSearchThatWorked()
	{
		Begin(_fake.Read);
		var videos = await _client.Search("amelie", [BaseItemKind.Video, BaseItemKind.MusicVideo]);
		Assert.IsType<NotSearched>(videos);
		Assert.Empty(videos.Items!);
		Assert.DoesNotContain(_fake.Asked, x => x.Contains("q=", StringComparison.Ordinal));

		// the search details couldn't be read: box sets aren't asked (nobody knows the server has them), and that is no success
		_fake.Route("/api/v2/catalog/search/capabilities", (_, _) => throw new SiloException(SiloFailure.Unreachable));
		_client.EndCatalog();
		Begin(_fake.Read);
		Assert.IsType<NotSearched>(await _client.Search("amelie", [BaseItemKind.BoxSet]));
		Assert.IsNotType<NotSearched>(await _client.Search("amelie", [BaseItemKind.Movie])); // asked, and answered
	}

	[Fact]
	public async Task OnSilo_WithOneKindFailing_TheResultsNameIt()
	{
		Begin((path, token) => path.Contains("type=episode", StringComparison.Ordinal) ? Down(path, token) : _fake.Read(path, token));

		var results = await SearchRunner.Run(_client, "amelie");

		Assert.NotNull(results);
		Assert.True(results.Count > 0);
		Assert.Equal([SearchKind.Episodes], results.Failed.Select(k => k.Kind));
		Assert.Equal("Episodes couldn't be searched", results.FailedNote);
	}

	/// <summary>What the person sees: the results that came, the kind that didn't, and Try again, which clears it once the read works.</summary>
	[Fact]
	public async Task ThePage_ShowsWhatCame_SaysWhatCouldNotBeSearched_AndTryAgainClearsIt()
	{
		var down = true;
		Begin((path, token) => down && path.Contains("type=episode", StringComparison.Ordinal) ? Down(path, token) : _fake.Read(path, token));
		var page = new SearchResultsViewModel(_client);

		await page.OnNavigatedTo("amelie");

		Assert.True(page.Results.IsLoaded);
		Assert.True(page.TopResult is not null || page.CardGroups.Count > 0);
		Assert.True(page.HasSearchNote);
		Assert.Equal("Episodes couldn't be searched", page.SearchNote);
		Assert.StartsWith("The rest is shown. ", page.SearchNoteHelp, StringComparison.Ordinal);
		Assert.Contains("Try again", page.SearchNoteHelp, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("your server", page.SearchNoteHelp, StringComparison.OrdinalIgnoreCase);
		Assert.True(page.Results.RetryCommand.CanExecute(null));

		down = false;
		await page.Results.RetryCommand.ExecuteAsync(null);
		Assert.True(page.Results.IsLoaded);
		Assert.False(page.HasSearchNote);
		Assert.Equal("", page.SearchNote);

		// and the bar is on the page: shown only with a note, its button the search again
		var xaml = ClearPaths.Text("FluentFin", "Views", "SearchResultsPage.xaml");
		var bar = xaml[xaml.IndexOf("x:Name=\"SearchNoteBar\"", StringComparison.Ordinal)..];
		bar = bar[..bar.IndexOf("</InfoBar>", StringComparison.Ordinal)];
		Assert.Contains("Title=\"{x:Bind ViewModel.SearchNote, Mode=OneWay}\"", bar, StringComparison.Ordinal);
		Assert.Contains("Visibility=\"{x:Bind c:Converters.BooleanToVisibility(ViewModel.HasSearchNote), Mode=OneWay}\"", bar, StringComparison.Ordinal);
		Assert.Contains("Command=\"{x:Bind ViewModel.Results.RetryCommand}\"", bar, StringComparison.Ordinal);
		Assert.Contains("Content=\"Try again\"", bar, StringComparison.Ordinal);
	}

	[Fact]
	public async Task OnSilo_EveryKindRead_NamesNothing_AndSearchSwitchedOff_IsNoResultsNotAFailure()
	{
		Begin(_fake.Read);
		var results = await SearchRunner.Run(_client, "amelie");
		Assert.NotNull(results);
		Assert.Empty(results.Failed);
		Assert.Null(results.FailedNote);

		// search off on the server: nothing is asked for titles, and the page says no results (not "check the connection")
		_fake.Route("/api/v2/catalog/search/capabilities", (_, _) => JsonDocument.Parse("""{"revision":"1","state":"disabled","allowed":true}"""))
			.Route("/api/v2/catalog/people", (_, _) => JsonDocument.Parse("""{"items":[]}"""));
		_client.EndCatalog();
		Begin(_fake.Read);
		var off = await SearchRunner.Run(_client, "amelie");
		Assert.NotNull(off);
		Assert.Equal(0, off.Count);
	}

	// ---- Jellyfin's shape: each kind its own request, null on a failure

	private static BaseItemDtoQueryResult Found(params BaseItemDto[] items) => new() { Items = [.. items], TotalRecordCount = items.Length };

	private static Mock<IJellyfinClient> Jellyfin(BaseItemKind failing, params BaseItemDto[] items)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.Search(It.IsAny<string>(), It.IsAny<IReadOnlyList<BaseItemKind>>(), It.IsAny<int>()))
			.ReturnsAsync((string _, IReadOnlyList<BaseItemKind> kinds, int _) => kinds.Contains(failing)
				? null
				: Found([.. items.Where(i => SearchKinds.All.Any(k => k.ServerKinds.SequenceEqual(kinds) && i.Type is { } type && k.Types.Contains(type)))]));
		client.Setup(x => x.SearchPeople(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(Found());
		client.Setup(x => x.SearchHints(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(new SearchHintResult { SearchHints = [] });
		return client;
	}

	[Fact]
	public async Task OnJellyfin_AFailedMoviesRead_IsNamed_AndWithNothingElseFound_TheSearchFailed()
	{
		var show = new BaseItemDto { Id = Guid.NewGuid(), Name = "Heat Wave", Type = BaseItemDto_Type.Series };
		var some = await SearchRunner.Run(Jellyfin(BaseItemKind.Movie, show).Object, "heat");
		Assert.NotNull(some);
		Assert.Equal(1, some.Count);
		Assert.Equal("Movies couldn't be searched", some.FailedNote);

		// nothing else matched: "No results. Check the spelling" would be wrong (the films were never read)
		var client = Jellyfin(BaseItemKind.Movie);
		Assert.Null(await SearchRunner.Run(client.Object, "heat"));
		var page = new SearchResultsViewModel(client.Object);
		await page.OnNavigatedTo("heat");
		Assert.True(page.Results.IsFailed, $"the page said “{page.Results.Title}”");

		// and a search every kind answered with nothing is still "No results"
		var none = Jellyfin(BaseItemKind.Person);
		Assert.Equal(0, (await SearchRunner.Run(none.Object, "zzz"))?.Count);
	}

	/// <summary>
	/// The review of R1: only People failing (its request is its own, /Persons) turned a misspelled film title into "Couldn't
	/// search". The titles were read and matched nothing: that is "No results", with what couldn't be searched said beside it.
	/// </summary>
	[Fact]
	public async Task OnlyPeopleFailing_AMisspelledTitleIsStillNoResults_WithPeopleNamed()
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.Search(It.IsAny<string>(), It.IsAny<IReadOnlyList<BaseItemKind>>(), It.IsAny<int>())).ReturnsAsync(Found());
		client.Setup(x => x.SearchPeople(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync((BaseItemDtoQueryResult?)null);
		client.Setup(x => x.SearchHints(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync((SearchHintResult?)null);

		var results = await SearchRunner.Run(client.Object, "heaat");
		Assert.NotNull(results);
		Assert.Equal(0, results.Count);
		Assert.Equal([SearchKind.People], results.Failed.Select(k => k.Kind));

		var page = new SearchResultsViewModel(client.Object);
		await page.OnNavigatedTo("heaat");
		Assert.True(page.Results.IsEmpty, $"the page said “{page.Results.Title}”");
		Assert.Equal("No results for “heaat”", page.Results.Title);
		Assert.Equal("Check the spelling, or try fewer words. People couldn't be searched.", page.Results.Message);
		Assert.False(page.HasSearchNote); // (the bar sits above results; with none, the message says it)

		// each of the kinds a title is found by, unread with nothing found, is still a failed search
		foreach (var kind in (BaseItemKind[])[BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode])
		{
			Assert.Null(await SearchRunner.Run(Jellyfin(kind).Object, "heaat"));
		}

		// and collections unread with nothing found: no results, named
		var sets = await SearchRunner.Run(Jellyfin(BaseItemKind.BoxSet).Object, "heaat");
		Assert.Equal("Collections couldn't be searched", sets?.FailedNote);
	}

	/// <summary>
	/// R4: a show found only through its episode is fetched by one more read. When that read failed the show was left out with
	/// no word; the episode still shows, and the note names Shows.
	/// </summary>
	[Fact]
	public async Task AShowReadForItsEpisode_ThatFails_IsNamed_AndTheEpisodeStillShows()
	{
		var showId = Guid.NewGuid();
		var episode = new BaseItemDto { Id = Guid.NewGuid(), Name = "Heat Wave", Type = BaseItemDto_Type.Episode, SeriesId = showId, SeriesName = "Summer" };
		var client = Jellyfin(BaseItemKind.Trailer, episode);
		client.Setup(x => x.GetItem(showId)).ThrowsAsync(new HttpRequestException("the read failed"));

		var results = await SearchRunner.Run(client.Object, "heat wave");

		Assert.NotNull(results);
		Assert.True(results.Count > 0);
		Assert.Equal([SearchKind.Shows], results.Failed.Select(k => k.Kind));
		Assert.Equal("Shows couldn't be searched", results.FailedNote);

		// the clients answer null for a read that failed: the same
		client.Setup(x => x.GetItem(showId)).ReturnsAsync((BaseItemDto?)null);
		Assert.Equal([SearchKind.Shows], (await SearchRunner.Run(client.Object, "heat wave"))!.Failed.Select(k => k.Kind));

		// read: the show is there, nothing is named
		client.Setup(x => x.GetItem(showId)).ReturnsAsync(new BaseItemDto { Id = showId, Name = "Summer", Type = BaseItemDto_Type.Series });
		Assert.Empty((await SearchRunner.Run(client.Object, "heat wave"))!.Failed);
	}

	[Fact]
	public void TheNote_NamesTheKindsInTheFixedOrder()
	{
		RankedResults With(params SearchKind[] kinds) => RankedResults.Empty("q") with { Failed = [.. kinds.Select(SearchKinds.Of)] };
		Assert.Null(With().FailedNote);
		Assert.Equal("Movies couldn't be searched", With(SearchKind.Movies).FailedNote);
		Assert.Equal("Shows and movies couldn't be searched", With(SearchKind.Shows, SearchKind.Movies).FailedNote);
		Assert.Equal("Shows, movies and people couldn't be searched", With(SearchKind.Shows, SearchKind.Movies, SearchKind.People).FailedNote);
	}
}
