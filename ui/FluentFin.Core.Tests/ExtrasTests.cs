using System.Net;
using System.Text.Json;
using FluentFin.Core.Outside;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, extras): TVmaze, AniList and MDBList. Fakes only: no live call here.
public sealed class ExtrasTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

	private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
	{
		public List<string> Requests { get; } = [];
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
		{
			Requests.Add(request.RequestUri!.ToString());
			return Task.FromResult(answer(request));
		}
	}

	private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(body) };

	private const string Schedule = """
	[{"season":3,"number":4,"airstamp":"2026-12-21T20:00:00+00:00","_embedded":{"show":{"name":"Soon","externals":{"imdb":"tt1","thetvdb":11}}}},
	 {"season":1,"number":1,"airstamp":"2026-12-22T20:00:00+00:00","_embedded":{"show":{"name":"Soon","externals":{"imdb":"tt1","thetvdb":11}}}},
	 {"season":1,"number":2,"airstamp":"2026-12-20T13:00:00+00:00","_embedded":{"show":{"name":"Earlier","externals":{"imdb":null,"thetvdb":22}}}},
	 {"season":1,"number":1,"airstamp":"2027-02-01T20:00:00+00:00","_embedded":{"show":{"name":"Far","externals":{"imdb":"tt9"}}}},
	 {"season":1,"number":1,"airstamp":"2026-12-19T20:00:00+00:00","_embedded":{"show":{"name":"Past","externals":{"imdb":"tt8"}}}},
	 {"airstamp":"2026-12-23T20:00:00+00:00","_embedded":{"show":{"name":"NoIds","externals":{}}}},
	 {"nonsense":true}]
	""";

	[Fact]
	public void TvMaze_KeepsTheNextWeek_OncePerShow_SoonestFirst_AndSkipsWhatItCannotMatch()
	{
		var titles = ExtraParsers.TvMaze(Schedule, Now);
		Assert.Equal(["Earlier", "Soon"], titles.Select(t => t.Title));
		Assert.Equal("22", titles[0].Ref.Tvdb);
		Assert.Equal("tt1", titles[1].Ref.Imdb);
		Assert.StartsWith("S1 E2 · ", titles[0].Detail);
		Assert.Empty(ExtraParsers.TvMaze("not json", Now));
		Assert.Empty(ExtraParsers.TvMaze("{}", Now));
		Assert.Empty(ExtraParsers.TvMaze(null, Now));
	}

	[Fact]
	public void AniList_AndTheIdMap_GiveTitlesWithIds_AndDropWhatHasNone()
	{
		var trending = ExtraParsers.AniList("""{"data":{"Page":{"media":[{"id":1,"title":{"romaji":"Uno","english":null}},{"id":2,"title":{"romaji":"Dos","english":"Two"}},{"id":3,"title":{"romaji":"Tres"}},{"title":{"romaji":"no id"}}]}}}""");
		Assert.Equal([("1", "Uno"), ("2", "Two"), ("3", "Tres")], trending);
		var map = """{"1":{"tvdb_id":111,"imdb_id":"tt11","tmdb_show_id":501},"2":{"tmdb_movie_id":777},"3":{"tvdb_id":null,"imdb_id":null}}""";
		var titles = ExtraParsers.AnimeWithIds(trending, map);
		Assert.Equal(["Uno", "Two"], titles.Select(t => t.Title));
		Assert.Equal(("501", "tt11", "111"), (titles[0].Ref.Tmdb, titles[0].Ref.Imdb, titles[0].Ref.Tvdb));
		Assert.Equal(FluentFin.Core.SmartCollections.IndexKind.Movie, titles[1].Ref.Kind);
		Assert.Empty(ExtraParsers.AniList("<html>"));
		Assert.Empty(ExtraParsers.AniList("[]")); // a list where an object was expected is not a crash
		Assert.Empty(ExtraParsers.AnimeWithIds(trending, "[]"));
	}

	[Fact]
	public void MdbList_ReadsMoviesAndShows_ByTheirIds()
	{
		var titles = ExtraParsers.MdbList("""{"movies":[{"title":"A","imdb_id":"tt1","release_year":2001}],"shows":[{"title":"B","tvdb_id":5},{"title":"C"}]}""");
		Assert.Equal(["A", "B"], titles.Select(t => t.Title));
		Assert.Equal("2001", titles[0].Detail);
		Assert.Empty(ExtraParsers.MdbList("[]"));
	}

	[Fact]
	public async Task AnOffSite_IsNeverContacted_AndKeepsNothing()
	{
		var fake = new Fake(_ => Json("[]"));
		var sources = new ExtraSources(() => new HttpClient(fake), _ => false, () => "k", () => "l", "1.19.0");
		foreach (var s in Enum.GetValues<ExtraSource>())
		{
			Assert.Null(await sources.LoadAsync(s));
		}

		Assert.Empty(fake.Requests);
	}

	[Fact]
	public async Task TvMaze_IsReadOnceADay_AndAFailureKeepsTheCopyAndWaitsAnHour()
	{
		var calls = 0;
		var time = new FakeTime(Now);
		var fake = new Fake(_ => ++calls == 1 ? Json(Schedule) : Json("oops", HttpStatusCode.ServiceUnavailable));
		var sources = new ExtraSources(() => new HttpClient(fake), _ => true, () => null, () => null, "1.19.0", time);
		var first = await sources.LoadAsync(ExtraSource.TvMaze);
		Assert.Equal(2, first!.Titles.Count);
		await sources.LoadAsync(ExtraSource.TvMaze);
		Assert.Equal(1, calls); // fresh: no second request
		time.Now = Now.AddHours(25);
		var again = await sources.LoadAsync(ExtraSource.TvMaze);
		Assert.Equal(2, calls);
		Assert.Same(first, again); // the failure keeps the copy
		Assert.Contains("didn't give a list (503)", sources.Problem[ExtraSource.TvMaze]);
		time.Now = Now.AddHours(25.5);
		await sources.LoadAsync(ExtraSource.TvMaze);
		Assert.Equal(2, calls); // an hour's wait after a failure
	}

	[Fact]
	public async Task MdbList_NeedsItsKeyAndList_SendsTheKeyOnlyToMdbList_AndTheKeyIsNeverInAMessage()
	{
		var fake = new Fake(r => r.RequestUri!.Host == "api.mdblist.com" && r.RequestUri.Query.Contains("apikey=SECRET") ? Json("""{"movies":[{"title":"A","imdb_id":"tt1"}]}""") : Json("no", HttpStatusCode.Forbidden));
		var none = new ExtraSources(() => new HttpClient(fake), _ => true, () => null, () => null, "1.19.0");
		Assert.Null(await none.LoadAsync(ExtraSource.MdbList));
		Assert.Equal(ExtraText.MdbListNeedsKey, none.Problem[ExtraSource.MdbList]);
		Assert.Empty(fake.Requests);

		var sources = new ExtraSources(() => new HttpClient(fake), _ => true, () => "SECRET", () => "someone/best-of", "1.19.0");
		var list = await sources.LoadAsync(ExtraSource.MdbList);
		Assert.Single(list!.Titles);
		Assert.All(fake.Requests, r => Assert.StartsWith("https://api.mdblist.com/lists/someone/best-of/items", r));

		var bad = new ExtraSources(() => new HttpClient(fake), _ => true, () => "WRONG", () => "someone/x", "1.19.0");
		Assert.Null(await bad.LoadAsync(ExtraSource.MdbList));
		Assert.Equal("MDBList refused the key. Check the key in Settings.", bad.Problem[ExtraSource.MdbList]);
		Assert.DoesNotContain("WRONG", bad.Problem[ExtraSource.MdbList]);
	}

	[Fact]
	public void TheKeyIsStrippedFromAnyText_ThatMightHoldAnAddress()
	{
		Assert.Equal("GET https://api.mdblist.com/lists/x/items?limit=100&apikey=*** failed", ExtraRedaction.Redact("GET https://api.mdblist.com/lists/x/items?limit=100&apikey=SECRET123 failed"));
		Assert.Equal("api_key=***&x=1", ExtraRedaction.Redact("api_key=abc&x=1"));
		Assert.Equal("", ExtraRedaction.Redact(null));
	}

	[Fact]
	public async Task ASwitchTurnedOffWhileTheSiteIsAsked_KeepsNothing()
	{
		var on = true;
		var fake = new Fake(_ => { on = false; return Json(Schedule); });
		var sources = new ExtraSources(() => new HttpClient(fake), _ => on, () => null, () => null, "1.19.0");
		Assert.Null(await sources.LoadAsync(ExtraSource.TvMaze));
		Assert.Null(sources.Kept(ExtraSource.TvMaze));
	}

	[Fact]
	public async Task AniList_AsksOneFixedQuestion_AndTheMapOnce()
	{
		var fake = new Fake(r => r.RequestUri!.Host == "graphql.anilist.co"
			? Json("""{"data":{"Page":{"media":[{"id":1,"title":{"english":"Uno"}}]}}}""")
			: Json("""{"1":{"tvdb_id":111}}"""));
		var sources = new ExtraSources(() => new HttpClient(fake), _ => true, () => null, () => null, "1.19.0");
		var list = await sources.LoadAsync(ExtraSource.AniList);
		Assert.Equal(["Uno"], list!.Titles.Select(t => t.Title));
		Assert.Equal(2, fake.Requests.Count);
		Assert.DoesNotContain(fake.Requests, r => r.Contains("apikey", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void EachSettingLine_SaysWhatItContacts_FromThisPC_AndThatItIsOff()
	{
		foreach (var s in Enum.GetValues<ExtraSource>())
		{
			var line = ExtraText.Line(s);
			Assert.Contains("from this PC", line);
			Assert.Contains("Off by default", line);
			Assert.DoesNotContain("your server", line, StringComparison.OrdinalIgnoreCase);
		}
	}

	private sealed class FakeTime(DateTimeOffset start) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = start;
		public override DateTimeOffset GetUtcNow() => Now;
	}
}

public sealed class ExtrasSettingsTests
{
	private sealed class Store : FluentFin.Core.Contracts.Services.ILocalSettingsService
	{
		private readonly Dictionary<string, System.Text.Json.Nodes.JsonNode?> _v = [];
		public System.Text.Json.Nodes.JsonNode? ReadSettingRaw(string key) => _v.GetValueOrDefault(key);
		public T ReadSetting<T>(string key, T defaultValue) => _v.TryGetValue(key, out var n) && n is not null ? System.Text.Json.JsonSerializer.Deserialize<T>(n)! : defaultValue;
		public void SaveSetting<T>(string key, T value) => _v[key] = System.Text.Json.JsonSerializer.SerializeToNode(value);
		public void RemoveSetting(string key) => _v.Remove(key);
		public byte[] GetEntropyBytes() => [1, 2, 3, 4];
	}

	[WindowsFact(NeedsWindows.Dpapi)]
	public void EverySwitchIsOffByDefault_AndTheMdbListKeyIsKeptEncrypted_AndNeverShownAgain()
	{
		var store = new Store();
		var vm = new ExtrasSettingsViewModel(store);
		Assert.False(vm.TvMaze || vm.AniList || vm.MdbList);
		Assert.False(vm.HasKey);
		var changed = new List<ExtraSource>();
		vm.SwitchChanged += changed.Add;
		vm.AniList = true;
		vm.AniList = true;
		Assert.Equal([ExtraSource.AniList], changed);

		vm.KeyEntry = "Abc123_key-9";
		vm.SaveKeyCommand.Execute(null);
		Assert.Equal("", vm.KeyEntry); // the box is empty after a save
		Assert.True(vm.HasKey);
		Assert.Equal("Abc123_key-9", vm.ReadKey());
		Assert.DoesNotContain("Abc123", store.ReadSettingRaw("MdbListKey")!.ToJsonString()); // the file holds ciphertext
		vm.RemoveKeyCommand.Execute(null);
		Assert.False(vm.HasKey);
		vm.KeyEntry = "has spaces and ?apikey=";
		vm.SaveKeyCommand.Execute(null);
		Assert.Equal("That doesn't look like an MDBList key.", vm.KeyMessage);
		Assert.False(vm.HasKey);
	}
}

public sealed class ExtraRowTests
{
	private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) { Calls++; return Task.FromResult(answer(request)); }
	}

	private static FluentFin.Core.SmartCollections.IndexSnapshot Library(params FluentFin.Core.SmartCollections.IndexEntry[] entries) =>
		new([], entries, new Dictionary<Guid, FluentFin.Core.SmartCollections.SeriesPlays>(), HasPeople: false, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)) { Key = "k" };

	[Fact]
	public async Task TheRowShowsTheFirstListThatHasATitleTheLibraryHas_ByIds_AndNothingIsAskedWhileEverySwitchIsOff()
	{
		var shows = new FluentFin.Core.SmartCollections.IndexEntry { Id = Guid.NewGuid(), Name = "Local name", Kind = FluentFin.Core.SmartCollections.IndexKind.Series, Tvdb = "111" };
		var fake = new Fake(r => r.RequestUri!.Host == "graphql.anilist.co"
			? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"Page":{"media":[{"id":1,"title":{"english":"Uno"}},{"id":2,"title":{"english":"Dos"}}]}}}""") }
			: new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"1":{"tvdb_id":111,"tmdb_show_id":5},"2":{"tvdb_id":222}}""") });
		var off = new ExtraSources(() => new HttpClient(fake), _ => false, () => null, () => null, "1.19.0");
		var (h0, none) = await FluentFin.Core.ViewModels.HomeViewModel.ExtraCardsAsync(off, Library(shows), default);
		Assert.Empty(none);
		Assert.Equal(0, fake.Calls);

		var on = new ExtraSources(() => new HttpClient(fake), s => s == ExtraSource.AniList, () => null, () => null, "1.19.0");
		var (header, cards) = await FluentFin.Core.ViewModels.HomeViewModel.ExtraCardsAsync(on, Library(shows), default);
		Assert.Equal("Trending anime (AniList)", header);
		Assert.Equal(shows.Id, Assert.Single(cards).Dto.Id);
		Assert.Empty((await FluentFin.Core.ViewModels.HomeViewModel.ExtraCardsAsync(null, Library(shows), default)).Cards);
	}

	[Fact]
	public void TvMaze_ABigSeasonNumberOrAWrongTyped_Field_DoesNotLoseTheList()
	{
		var json = """
		[{"season":99999999999,"number":4,"airstamp":"2026-12-21T20:00:00+00:00","_embedded":{"show":{"name":"Big","externals":{"imdb":"tt5"}}}},
		 {"season":1,"number":1,"airstamp":5,"_embedded":{"show":{"name":"Typed","externals":{"imdb":"tt6"}}}},
		 {"season":1.5,"number":2,"airstamp":"2026-12-22T20:00:00+00:00","_embedded":{"show":{"name":"Frac","externals":{"imdb":"tt7"}}}}]
		""";
		var titles = ExtraParsers.TvMaze(json, new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
		Assert.Equal(["Big", "Frac"], titles.Select(t => t.Title).OrderBy(x => x));
		Assert.All(titles, t => Assert.DoesNotContain("E4", t.Detail)); // no code is made of a number that doesn't fit
	}

	[Fact]
	public async Task AnAnswerWithNoLength_IsReadOnlyUpToTheCap_ThenRefusedInWords()
	{
		var saved = ExtraSources.MaxBytes;
		ExtraSources.MaxBytes = 2048;
		try
		{
			var fake = new Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(new byte[10_000])) });
			var sources = new ExtraSources(() => new HttpClient(fake), _ => true, () => null, () => null, "1.19.0");
			Assert.Null(await sources.LoadAsync(ExtraSource.TvMaze));
			Assert.Contains("too big to read", sources.Problem[ExtraSource.TvMaze]);
		}
		finally
		{
			ExtraSources.MaxBytes = saved;
		}
	}
}
