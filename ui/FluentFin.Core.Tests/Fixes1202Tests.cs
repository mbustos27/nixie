using System.Net;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>1.20.1's open Minors: a site's refusal shows on its card in Settings.</summary>
public sealed class ExtraRefusalShownTests
{
	private sealed class Site(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) { Calls++; return answer(request); }
	}

	private sealed class Store : FluentFin.Core.Contracts.Services.ILocalSettingsService
	{
		private readonly Dictionary<string, System.Text.Json.Nodes.JsonNode?> _v = [];
		public System.Text.Json.Nodes.JsonNode? ReadSettingRaw(string key) => _v.GetValueOrDefault(key);
		public T ReadSetting<T>(string key, T defaultValue) => _v.TryGetValue(key, out var n) && n is not null ? System.Text.Json.JsonSerializer.Deserialize<T>(n)! : defaultValue;
		public void SaveSetting<T>(string key, T value) => _v[key] = System.Text.Json.JsonSerializer.SerializeToNode(value);
		public void RemoveSetting(string key) => _v.Remove(key);
		public byte[] GetEntropyBytes() => [1, 2, 3, 4];
	}

	// as the app wires them: the reader asks the saved settings, the page has its own view model over the same ones
	private static (ExtrasSettingsViewModel Page, ExtraSources Sources) App(Site site, Func<string?>? key = null)
	{
		var store = new Store();
		var saved = new ExtrasSettingsViewModel(store);
		var sources = new ExtraSources(() => new HttpClient(site, false),
			s => s switch { ExtraSource.TvMaze => saved.TvMaze, ExtraSource.AniList => saved.AniList, _ => saved.MdbList }, key ?? (() => null), () => saved.MdbListList, "1.21.0");
		return (new ExtrasSettingsViewModel(store, sources), sources);
	}

	private static Task<HttpResponseMessage> Status(HttpStatusCode code) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent("<html>the site's own page</html>") });

	[Theory]
	[InlineData(HttpStatusCode.TooManyRequests, "TVmaze says to wait. Nixie tries again later.")]
	[InlineData(HttpStatusCode.ServiceUnavailable, "TVmaze didn't give a list (503). Nixie keeps what it had and tries again later.")]
	public async Task ARefusal_ShowsOnTheCard_WhereItWasTurnedOn_AndGoesWhenItIsTurnedOff(HttpStatusCode code, string words)
	{
		var (page, _) = App(new Site(_ => Status(code)));
		var said = new List<string?>();
		page.PropertyChanged += (_, e) => said.Add(e.PropertyName);
		Assert.Equal(ExtraText.Line(ExtraSource.TvMaze), page.TvMazeLine);

		page.TvMaze = true;
		await page.Asked;
		Assert.Equal($"{ExtraText.Line(ExtraSource.TvMaze)}\n{words}", page.TvMazeLine);
		Assert.Equal(words, page.TvMazeProblem); // Narrator, on the switch
		Assert.Contains(nameof(page.TvMazeLine), said);
		Assert.Contains(nameof(page.TvMazeProblem), said);
		Assert.DoesNotContain("html", page.TvMazeLine);
		Assert.Equal(ExtraText.Line(ExtraSource.AniList), page.AniListLine); // that site's card only

		page.TvMaze = false;
		await page.Asked;
		Assert.Equal(ExtraText.Line(ExtraSource.TvMaze), page.TvMazeLine);
		Assert.Equal("", page.TvMazeProblem);
	}

	[Fact]
	public async Task TurnedOffAndOn_AsksAgain_AndAGoodAnswerIsTheCopyHomeUses()
	{
		var good = false;
		var site = new Site(_ => good ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") }) : Status(HttpStatusCode.BadGateway));
		var (page, sources) = App(site);
		page.TvMaze = true;
		await page.Asked;
		Assert.NotEqual("", page.TvMazeProblem);
		good = true;
		page.TvMaze = false;
		await page.Asked;
		page.TvMaze = true;
		await page.Asked;
		Assert.Equal("", page.TvMazeProblem);
		Assert.Equal(2, site.Calls);
		Assert.NotNull(await sources.LoadAsync(ExtraSource.TvMaze)); // Home's own ask
		Assert.Equal(2, site.Calls);
	}

	[Fact]
	public async Task TurnedOffWhileTheSiteIsAsked_ItsRefusalIsNotKept()
	{
		var answer = new TaskCompletionSource<HttpResponseMessage>();
		var asked = new TaskCompletionSource();
		var (page, sources) = App(new Site(_ => { asked.TrySetResult(); return answer.Task; }));
		page.TvMaze = true;
		var first = page.Asked;
		await asked.Task;
		page.TvMaze = false;
		answer.SetResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
		await first;
		await page.Asked;
		Assert.Empty(sources.Problem);
	}

	[Fact]
	public async Task MdbList_WithoutAKey_SaysToAddItHere_AndAWrongListSaysSo()
	{
		string? key = null;
		var site = new Site(_ => Status(HttpStatusCode.NotFound));
		var (page, _) = App(site, () => key);
		page.MdbList = true;
		await page.Asked;
		Assert.Equal(ExtraText.MdbListNeedsKeyHere, page.MdbListProblem);
		Assert.Equal(0, site.Calls);

		key = "k";
		page.MdbListList = "someone/gone"; // a new list is asked at once
		await page.Asked;
		Assert.Equal("MDBList has no list with that name. Check the list in Settings.", page.MdbListProblem);

		page.MdbListList = "best of 2026";
		await page.Asked;
		Assert.Equal("Enter the list as user/list-name.", page.MdbListProblem);
		Assert.Equal(1, site.Calls);
	}

	[Theory]
	[InlineData("user/list-name", "user/list-name")]
	[InlineData(" https://mdblist.com/lists/user/list-name/ ", "user/list-name")]
	[InlineData("mdblist.com/lists/user/list-name", "user/list-name")]
	[InlineData("12345", "12345")] // a list's number: taken before 1.21 too
	[InlineData("list-name", null)]
	[InlineData("https://example.com/lists/user/list-name", null)]
	[InlineData("user/list/../x", null)]
	public void AnMdbList_IsUserAndName_OrItsPastedAddress(string entered, string? list) => Assert.Equal(list, ExtraText.MdbListOf(entered));
}

/// <summary>The Journal's sync line in a small window: it wraps in the room it has; in a horizontal stack its start was cut off.</summary>
public sealed class JournalSyncLineXamlTests
{
	[Fact]
	public void TheSyncLine_IsNotInAHorizontalStack_AndWraps()
	{
		var page = System.Xml.Linq.XDocument.Parse(ClearPaths.Text("FluentFin.Plugins", "Journal", "Views", "DiaryPage.xaml"));
		var line = page.Descendants().Single(e => ((string?)e.Attribute("Text"))?.Contains("ViewModel.StatusText") == true);
		Assert.DoesNotContain(line.Ancestors(), e => e.Name.LocalName == "StackPanel" && (string?)e.Attribute("Orientation") == "Horizontal");
		Assert.Equal("WrapWholeWords", (string?)line.Attribute("TextWrapping"));
	}
}

/// <summary>1.20.1's open Minors: "Suggest to a friend" on Jellyfin's cards, which come without the shared ids.</summary>
public sealed class SharedIdsTests
{
	private static BaseItemDto Card(BaseItemDto_Type type = BaseItemDto_Type.Movie) => new() { Id = Guid.NewGuid(), Name = "Heat", Type = type };

	private static bool Offered(BaseItemDto dto) => ItemMenu.For(dto, null, true, false, friends: true).SelectMany(g => g).Any(e => e.Command == ItemMenuCommand.SuggestToFriend);

	[Fact]
	public async Task ACardWithoutItsIds_HasSuggest_AndTheyAreReadOnce_WhenItIsChosen()
	{
		var card = Card();
		Assert.True(Offered(card));
		Assert.True(Offered(Card(BaseItemDto_Type.Series)));
		Assert.False(Offered(Card(BaseItemDto_Type.Episode)));

		var asked = new List<Guid>();
		Task<BaseItemDto?> Get(Guid id)
		{
			asked.Add(id);
			return Task.FromResult<BaseItemDto?>(new() { Id = id, ProviderIds = new() { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = "949" } } });
		}

		Assert.True(await SharedIds.ReadAsync(card, Get));
		Assert.Equal("949", Social.FriendSuggest.TitleOf(card)!.Tmdb);
		Assert.True(await SharedIds.ReadAsync(card, Get));
		Assert.Equal([card.Id!.Value], asked);
	}

	[Fact]
	public async Task AServerThatDoesntAnswer_IsSaidAfterAWait_NotWaitedForForever()
	{
		var never = new TaskCompletionSource<BaseItemDto?>();
		Assert.False(await SharedIds.ReadAsync(Card(), _ => never.Task, TimeSpan.FromMilliseconds(30)).WaitAsync(TimeSpan.FromSeconds(20)));
		Assert.Equal(TimeSpan.FromSeconds(10), SharedIds.Wait);
	}

	[Fact]
	public async Task ATitleWithNoIds_IsNotOfferedAgain_AndAServerThatDoesntAnswerIsSaid()
	{
		var card = Card();
		Assert.False(await SharedIds.ReadAsync(card, _ => Task.FromResult<BaseItemDto?>(null)));
		Assert.True(Offered(card)); // it can be tried again
		Assert.True(await SharedIds.ReadAsync(card, id => Task.FromResult<BaseItemDto?>(new() { Id = id })));
		Assert.False(Offered(card));
		Assert.False(Offered(new SmartCollections.IndexEntry { Id = Guid.NewGuid(), Name = "No ids", Kind = SmartCollections.IndexKind.Movie }.ToDto()));
	}
}
