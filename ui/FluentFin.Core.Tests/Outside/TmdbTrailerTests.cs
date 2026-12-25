using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Web;
using FluentFin.Core.Outside;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests.Outside;

/// <summary>
/// 1.10 trailer (B11, the owner's "Yes, add it" of 2026-11-29): when the server gives no trailer, the Trailer button asks
/// TMDb for one by the title's TMDb id, only on the press. Which titles can be asked, the requests, which video plays
/// (YouTube, a Trailer before a Teaser, official first, the app's language then English then the title's original language
/// then none), the answer kept per title, the switch (and the switch turned off mid-request), the keys (Nixie's first), and
/// every refusal in Nixie's words.
/// </summary>
public sealed class TmdbTrailerTests
{
	private const string Token = TrendingFake.Token;
	private const string AppToken = TrendingFake.AppToken;

	// ---------- the fixtures: TMDb's answers as the live probe of 2026-12-01 read them (trimmed; public data)

	/// <summary>The Matrix (603) with include_video_language=de,en: TMDb's order (newest first), two German trailers not marked official.</summary>
	private const string Matrix = """
		{"id":603,"results":[
		{"iso_639_1":"en","iso_3166_1":"US","name":"How KEANU REEVES prepared for THE MATRIX","key":"w-efbYj1YHA","site":"YouTube","size":1080,"type":"Featurette","official":true,"published_at":"2026-07-10T19:00:28.000Z","id":"a1"},
		{"iso_639_1":"en","iso_3166_1":"US","name":"Official 25th Anniversary Trailer #3","key":"FVI84Dfx2-I","site":"YouTube","size":2160,"type":"Trailer","official":true,"published_at":"2024-09-17T17:49:33.000Z","id":"a2"},
		{"iso_639_1":"en","iso_3166_1":"US","name":"25th Anniversary Spot","key":"H5Xwfk1Tugw","site":"YouTube","size":2160,"type":"Teaser","official":true,"published_at":"2024-08-13T15:00:21.000Z","id":"a3"},
		{"iso_639_1":"en","iso_3166_1":"US","name":"25th Anniversary Official Trailer","key":"d0XTFAMmhrE","site":"YouTube","size":1080,"type":"Trailer","official":true,"published_at":"2024-04-26T11:43:36.000Z","id":"a4"},
		{"iso_639_1":"de","iso_3166_1":"DE","name":"Matrix ≣ 1999 ≣ Trailer ≣ Remastered ≣ German | Deutsch","key":"jfBKXFsmwMA","site":"YouTube","size":1080,"type":"Trailer","official":false,"published_at":"2023-04-01T12:40:38.000Z","id":"a5"},
		{"iso_639_1":"de","iso_3166_1":"DE","name":"Matrix - Trailer Deutsch HD","key":"ETvkaFGs6d4","site":"YouTube","size":1080,"type":"Trailer","official":false,"published_at":"2017-05-27T09:48:46.000Z","id":"a6"}
		]}
		""";

	/// <summary>Big Buck Bunny (10378): a clip, a YouTube trailer, and the official trailer on Vimeo (which Nixie can't play).</summary>
	private const string BigBuckBunny = """
		{"id":10378,"results":[
		{"iso_639_1":"en","iso_3166_1":"US","name":"Big Buck Bunny 60fps 4K - Official Blender Foundation Short Film","key":"aqz-KE-bpKQ","site":"YouTube","size":2160,"type":"Clip","official":false,"published_at":"2014-11-10T14:05:55.000Z","id":"b1"},
		{"iso_639_1":"en","iso_3166_1":"US","name":"Big Buck Bunny trailer","key":"yUQM7H4Swgw","site":"YouTube","size":720,"type":"Trailer","official":false,"published_at":"2009-12-04T18:59:25.000Z","id":"b2"},
		{"iso_639_1":"en","iso_3166_1":"US","name":"Big Buck Bunny - Official Trailer","key":"798022","site":"Vimeo","size":1080,"type":"Trailer","official":false,"published_at":"2008-03-18T12:26:22.000Z","id":"b3"}
		]}
		""";

	private static readonly TmdbLanguage English = TmdbLanguage.English;
	private static readonly TmdbLanguage German = new("de", "DE");

	private static TmdbVideos Videos(string json) => TmdbTrailers.Read(json);

	private static JsonObject V(string key, string type, string lang, bool official, string site = "YouTube", string region = "") =>
		new() { ["iso_639_1"] = lang.Length == 0 ? null : lang, ["iso_3166_1"] = region, ["name"] = $"{type} {key}", ["key"] = key, ["site"] = site, ["type"] = type, ["official"] = official };

	private static string Answer(params JsonObject[] videos) => new JsonObject { ["id"] = 1, ["results"] = new JsonArray(videos) }.ToJsonString();

	private static TmdbVideo? First(string json, TmdbLanguage language) => TmdbTrailers.PickFirst(Videos(json), language);

	// ---------- which video plays

	[Fact]
	public void TheRealAnswers_PlayWhatTheServerWouldListFirst()
	{
		// The Matrix: the newest official Trailer (also Jellyfin's and Silo's first RemoteTrailer for it); a Featurette never
		Assert.Equal("FVI84Dfx2-I", First(Matrix, English)!.VideoId);
		// Big Buck Bunny: its YouTube trailer, not the official one on Vimeo, not the YouTube clip
		Assert.Equal("yUQM7H4Swgw", First(BigBuckBunny, English)!.VideoId);
		// in German: the German trailer first, though TMDb doesn't mark it official and an official English one is newer
		var german = First(Matrix, German)!;
		Assert.Equal(("jfBKXFsmwMA", "de", "Trailer"), (german.VideoId, german.Language, german.Type));
	}

	[Fact]
	public void YouTubeOnly_ATrailerBeforeATeaser_OfficialFirst_InTMDbsOrder()
	{
		Assert.Equal("BBBBBBBBBBB", First(Answer(V("AAAAAAAAAAA", "Teaser", "en", true), V("BBBBBBBBBBB", "Trailer", "en", false)), English)!.VideoId);
		Assert.Equal("BBBBBBBBBBB", First(Answer(V("AAAAAAAAAAA", "Trailer", "en", false), V("BBBBBBBBBBB", "Trailer", "en", true)), English)!.VideoId);
		Assert.Equal("AAAAAAAAAAA", First(Answer(V("AAAAAAAAAAA", "Trailer", "en", true), V("BBBBBBBBBBB", "Trailer", "en", true)), English)!.VideoId);
		Assert.Equal("BBBBBBBBBBB", First(Answer(V("AAAAAAAAAAA", "Teaser", "en", false), V("BBBBBBBBBBB", "Teaser", "en", true), V("CCCCCCCCCCC", "Clip", "en", true)), English)!.VideoId);
		// another site's trailer, a key that isn't a YouTube id, a clip, a featurette: nothing
		Assert.Null(First(Answer(V("AAAAAAAAAAA", "Trailer", "en", true, "Vimeo"), V("short", "Trailer", "en", true), V("\"><script>x", "Trailer", "en", true),
			V("dQw4w9WgXc'", "Trailer", "en", true), V("CCCCCCCCCCC", "Clip", "en", true), V("DDDDDDDDDDD", "Featurette", "en", true)), English));
		Assert.Equal("AAAAAAAAAAA", First(Answer(V("AAAAAAAAAAA", "trailer", "en", true, "youtube")), English)!.VideoId);
		Assert.Null(First("{\"id\":1,\"results\":[]}", English));
	}

	[Fact]
	public void TheAppsLanguageAndRegion_ThenEnglish_ThenTheOriginal_ThenNoLanguage()
	{
		var both = Answer(V("ENGLISHTRLR", "Trailer", "en", true), V("GERMANTEASE", "Teaser", "de", false));
		Assert.Equal("GERMANTEASE", First(both, German)!.VideoId);  // the language is the first rule
		Assert.Equal("ENGLISHTRLR", First(Answer(V("ENGLISHTRLR", "Trailer", "en", true), V("FRENCHTRLR1", "Trailer", "fr", true)), German)!.VideoId);
		Assert.Null(First(Answer(V("FRENCHTRLR1", "Trailer", "fr", true)), English));
		// pt-BR: a Brazilian trailer before Portugal's, even an official one
		var brazil = new TmdbLanguage("pt", "BR");
		Assert.Equal("BRAZILTRLR1", First(Answer(V("PORTUGALTR1", "Trailer", "pt", true, region: "PT"), V("BRAZILTRLR1", "Trailer", "pt", false, region: "BR")), brazil)!.VideoId);
		// no language: only as the last fallback
		var bare = Videos(Answer(V("NOLANGUAGE1", "Trailer", "", true)));
		Assert.Null(TmdbTrailers.PickFirst(bare, English));
		Assert.Equal("NOLANGUAGE1", TmdbTrailers.PickNoLanguage(bare)!.VideoId);
		Assert.Equal("NOLANGUAGE1", TmdbTrailers.PickNoLanguage(Videos(Answer(V("NOLANGUAGE1", "Trailer", "xx", true))))!.VideoId);
		// the original language is worth a second request only when it is neither the app's nor English
		Assert.Equal("ja", TmdbTrailers.OriginalToAsk(new TmdbVideos("ja", []), English));
		Assert.Null(TmdbTrailers.OriginalToAsk(new TmdbVideos("en", []), English));
		Assert.Null(TmdbTrailers.OriginalToAsk(new TmdbVideos("de", []), German));
		Assert.Null(TmdbTrailers.OriginalToAsk(new TmdbVideos(null, []), English));
		Assert.Null(TmdbTrailers.OriginalToAsk(new TmdbVideos("../x", []), English));
	}

	[Fact]
	public void TheDetailsAnswer_GivesTheOriginalLanguage_AndAnAnswerThatIsntAList_IsUnreadable()
	{
		var details = TmdbTrailers.Read("""{"id":129,"original_language":"ja","title":"x","videos":{"results":[{"iso_639_1":"en","key":"AAAAAAAAAAA","site":"YouTube","type":"Trailer","official":true}]}}""");
		Assert.Equal(("ja", 1), (details.OriginalLanguage, details.Videos.Count));
		Assert.Throws<ListUnreadable>(() => TmdbTrailers.Read("<html>Bad gateway</html>"));
		Assert.Throws<ListUnreadable>(() => TmdbTrailers.Read("{\"status_code\":34}"));
		Assert.Throws<ListUnreadable>(() => TmdbTrailers.Read("[]"));
	}

	// ---------- which titles, and the requests

	private static BaseItemDto Item(BaseItemDto_Type type, string? tmdb, params string[] remote) => new()
	{
		Id = Guid.NewGuid(),
		Name = "Heat",
		Type = type,
		RemoteTrailers = [.. remote.Select(u => new MediaUrl { Url = u })],
		ProviderIds = tmdb is null ? null : new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = tmdb } },
	};

	[Fact]
	public void OnlyFilmsAndShows_WithATmdbIdOfDigits_CanBeAsked()
	{
		Assert.Equal(new TmdbTitle(TmdbMedia.Movie, 603), TmdbTrailers.TitleOf(Item(BaseItemDto_Type.Movie, "603")));
		Assert.Equal(new TmdbTitle(TmdbMedia.Tv, 6357), TmdbTrailers.TitleOf(Item(BaseItemDto_Type.Series, " 6357 ")));
		var lower = Item(BaseItemDto_Type.Movie, null);
		lower.ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["tmdb"] = "603" } };
		Assert.Equal(new TmdbTitle(TmdbMedia.Movie, 603), TmdbTrailers.TitleOf(lower));

		foreach (var type in new[] { BaseItemDto_Type.Episode, BaseItemDto_Type.Season, BaseItemDto_Type.BoxSet, BaseItemDto_Type.Person, BaseItemDto_Type.Trailer, BaseItemDto_Type.MusicVideo })
		{
			Assert.Null(TmdbTrailers.TitleOf(Item(type, "603")));
		}

		foreach (var bad in new[] { "", "abc", "-603", "0", "6O3", "603/videos", "12345678901", "603?x=1" })
		{
			Assert.Null(TmdbTrailers.TitleOf(Item(BaseItemDto_Type.Movie, bad)));
		}

		Assert.Null(TmdbTrailers.TitleOf(Item(BaseItemDto_Type.Movie, null)));
		Assert.Null(TmdbTrailers.TitleOf(null));
	}

	[Fact]
	public void TheRequests_AreTheTitleWithItsVideos_ThenItsOriginalLanguage_AndNothingElse()
	{
		Assert.Equal("/3/movie/603?append_to_response=videos&include_video_language=en,null", TmdbTrailers.DetailsPathAndQuery(new TmdbTitle(TmdbMedia.Movie, 603), English));
		Assert.Equal("/3/tv/6357?append_to_response=videos&include_video_language=de,en,null", TmdbTrailers.DetailsPathAndQuery(new TmdbTitle(TmdbMedia.Tv, 6357), German));
		Assert.Equal("/3/movie/129/videos?include_video_language=ja", TmdbTrailers.VideosPathAndQuery(new TmdbTitle(TmdbMedia.Movie, 129), "ja"));
	}

	[Theory]
	[InlineData("de-DE", "de", "DE")]
	[InlineData("en-GB", "en", "GB")]
	[InlineData("pt-BR", "pt", "BR")]
	[InlineData("pt-PT", "pt", "PT")]
	[InlineData("nb-NO", "no", "NO")]
	[InlineData("nn-NO", "no", "NO")]
	[InlineData("de", "de", null)]
	public void TheAppsLanguage_AsTMDbNamesIt(string culture, string code, string? region) =>
		Assert.Equal(new TmdbLanguage(code, region), TmdbTrailers.Language(CultureInfo.GetCultureInfo(culture)));

	[Fact]
	public void NoCulture_IsEnglish()
	{
		Assert.Equal(English, TmdbTrailers.Language(CultureInfo.InvariantCulture));
		Assert.Equal(English, TmdbTrailers.Language(null));
		Assert.Equal("pt-BR", new TmdbLanguage("pt", "BR").ToString());
	}

	// ---------- the button: the server's own first; a TMDb-only button only while the lookup is offered; nothing asked to draw it

	[Fact]
	public void TheServersTrailers_StayFirst_TMDbOnlyWhenItGivesNone()
	{
		var listed = Item(BaseItemDto_Type.Movie, "603", "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
		Assert.True(Trailers.ShowsButton(listed, () => false));
		Assert.Null(Trailers.LookupFor(listed, Trailers.Choose(listed)));

		var local = Item(BaseItemDto_Type.Movie, "603");
		local.LocalTrailerCount = 1;
		Assert.Null(Trailers.LookupFor(local, Trailers.Choose(local)));
		Assert.Equal(new TmdbTitle(TmdbMedia.Movie, 603), Trailers.LookupFor(local, Trailers.WithoutLocal(Trailers.Choose(local))));

		var vimeo = Item(BaseItemDto_Type.Movie, "603", "https://vimeo.com/76979871");
		Assert.Null(Trailers.LookupFor(vimeo, Trailers.Choose(vimeo)));

		var none = Item(BaseItemDto_Type.Movie, "603");
		Assert.True(Trailers.ShowsButton(none, () => true));
		Assert.Equal(new TmdbTitle(TmdbMedia.Movie, 603), Trailers.LookupFor(none, Trailers.Choose(none)));
		Assert.False(Trailers.ShowsButton(Item(BaseItemDto_Type.Episode, "62085"), () => true));
		Assert.False(Trailers.ShowsButton(Item(BaseItemDto_Type.Movie, null), () => true));
		Assert.False(Trailers.ShowsButton(null, () => true));

		var record = Item(BaseItemDto_Type.Movie, "603");
		Assert.False(Trailers.TrailersUnknown(record));
		record.RemoteTrailers = null;
		Assert.True(Trailers.TrailersUnknown(record));
	}

	[Fact]
	public void ATMDbOnlyButton_Hides_WhenTheSwitchIsOff_OrThereIsNoKey()
	{
		var none = Item(BaseItemDto_Type.Movie, "603");
		using var rig = new Rig();
		Assert.True(rig.Lookup.Offered);
		Assert.True(Trailers.ShowsButton(none, () => rig.Lookup.Offered));

		rig.Lookup.SetOn(false);
		Assert.False(rig.Lookup.Offered);
		Assert.False(Trailers.ShowsButton(none, () => rig.Lookup.Offered));
		// a trailer the server lists shows whatever the switch says
		Assert.True(Trailers.ShowsButton(Item(BaseItemDto_Type.Movie, "603", "https://youtu.be/dQw4w9WgXcQ"), () => rig.Lookup.Offered));

		using var keyless = new Rig(appToken: null);
		Assert.False(keyless.Lookup.Offered);
		Assert.Null(keyless.UserToken.Save(Token));
		Assert.True(keyless.Lookup.Offered); // a token the user kept is a key
	}

	[Fact]
	public void TheSwitchsDescription_SaysOnByDefault_OnlyWhileItIsOn()
	{
		using var rig = new Rig();
		var card = new TrailerLookupSettingsViewModel(rig.Lookup);
		var said = new List<string?>();
		card.PropertyChanged += (_, e) => said.Add(e.PropertyName);
		Assert.EndsWith("On by default.", card.Description, StringComparison.Ordinal);

		card.IsOn = false;
		Assert.DoesNotContain("On by default", card.Description, StringComparison.Ordinal);
		Assert.Contains(nameof(TrailerLookupSettingsViewModel.Description), said);
		card.IsOn = true;
		Assert.EndsWith("On by default.", card.Description, StringComparison.Ordinal);
	}

	[Fact]
	public void AfterTheLookup_ATrailerPlays_AnythingElseIsNixiesMessage_NeverClaimingTheServerListsNone()
	{
		var found = TrailerLookupResult.Found(new TmdbVideo("FVI84Dfx2-I", "Trailer", "Trailer", "en", true));
		Assert.Equal(new TrailerStep(TrailerStepKind.Theater, "FVI84Dfx2-I"), Trailers.AfterLookup(found, theaterUp: true));
		Assert.Equal((TrailerStepKind.Dialog, Trailers.WatchOnYouTube), (Trailers.AfterLookup(found, false).Kind, Trailers.AfterLookup(found, false).Message!.LinkText));

		var english = Trailers.AfterLookup(TrailerLookupResult.NoneFound(["en"]), theaterUp: true);
		Assert.Equal("No trailer found. Nixie got no trailer from the server, and TMDb has none in English.", english.Message!.AutomationText);
		Assert.False(english.Message.HasLink);
		Assert.Equal("No trailer found. Nixie got no trailer from the server, and TMDb has none in German, English or Japanese.",
			Trailers.AfterLookup(TrailerLookupResult.NoneFound(["de", "en", "ja"]), true).Message!.AutomationText);
		Assert.Equal("No trailer found. Nixie got no trailer from the server, and TMDb doesn't have this title.", Trailers.AfterLookup(TrailerLookupResult.NotOnTmdb, true).Message!.AutomationText);
		Assert.Equal("No trailer found. Nixie got no trailer from the server and didn't ask TMDb: Look up trailers on TMDb is off in Settings, under Playback.",
			Trailers.AfterLookup(TrailerLookupResult.Off, true).Message!.AutomationText);
		Assert.Equal("Couldn't look up a trailer. Nixie couldn't reach TMDb. Check this PC's internet connection, then try again.",
			Trailers.AfterLookup(TrailerLookupResult.Failed(TmdbTrailerLookup.Words.Failed), true).Message!.AutomationText);
		Assert.Equal(TrailerStepKind.Message, Trailers.AfterLookup(TrailerLookupResult.Found(new TmdbVideo("../../x", "", "Trailer", "en", true)), true).Kind);

		// the server may list a trailer it couldn't give, or not have answered: no message says it lists none
		var all = new[] { Trailers.Looking, Trailers.NotOnTmdb, Trailers.LookupOff, Trailers.LookupNoKey, Trailers.NoneFound("in English") };
		Assert.All(all, m => Assert.DoesNotContain("lists none", m.AutomationText, StringComparison.Ordinal));
		Assert.True(Trailers.Looking.Busy);
		Assert.Equal("Looking for a trailer. Nixie got no trailer from the server, so it's asking TMDb.", Trailers.Looking.AutomationText);
	}

	// ---------- the theatre's ticket: TMDb's answer takes the screen only while the same opening is up

	[Fact]
	public void TheTheatresTicket_HoldsOnlyWhileTheSameOpeningIsUp()
	{
		var back = new List<object>();
		var state = new TrailerWindowState(back.Add);
		var button = new object();

		Assert.True(state.TryOpen("Heat", button, playerOpen: false));
		var looking = state.Ticket;
		Assert.True(state.Holds(looking));

		Assert.True(state.Close());
		Assert.False(state.Holds(looking)); // closed: the late answer shows nowhere
		Assert.Equal([button], back);

		Assert.True(state.TryOpen("Heat", button, playerOpen: false));
		Assert.False(state.Holds(looking)); // opened again: the first press's answer is not this opening's
		Assert.True(state.Holds(state.Ticket));

		var now = state.Ticket;
		Assert.False(state.TryOpen("Heat", button, playerOpen: true)); // the player open: no opening, the ticket stays
		Assert.Equal(now, state.Ticket);
	}

	// ---------- the lookup itself

	/// <summary>
	/// A strict TMDb for the lookup's two requests: the title with its videos appended (<c>/3/{kind}/{id}?append_to_response=
	/// videos</c>, its original language) and its videos alone (<c>/videos</c>), each in the languages <c>include_video_language</c>
	/// names; the Bearer only (401 otherwise, or with api_key); TMDb's own 404 (status_code 34) for a title it doesn't have.
	/// </summary>
	private sealed class Rig : IDisposable
	{
		private readonly object _gate = new();

		public Rig(string? appToken = AppToken, TestClock? clock = null, OutsideRouting? routing = null, OutsideSourceInfo? info = null, TmdbLanguage? language = null)
		{
			Clock = clock ?? new TestClock(OutsideKit.Noon);
			Handler = new FuncHandler(async (request, cancellation) =>
			{
				lock (_gate)
				{
					Asked.Add(request);
				}

				if (Gate is { } gate)
				{
					await gate.Task.WaitAsync(cancellation);
				}

				OnAsked?.Invoke(request);
				var auth = request.Headers.Authorization;
				if (request.RequestUri!.Query.Contains("api_key", StringComparison.OrdinalIgnoreCase) || auth?.Scheme != "Bearer" || auth.Parameter is not (Token or AppToken) || auth.Parameter == RefuseToken)
				{
					return OutsideKit.Answer(HttpStatusCode.Unauthorized, "{\"status_code\":7,\"status_message\":\"Invalid API key: You must be granted a valid key.\",\"success\":false}");
				}

				var path = request.RequestUri.AbsolutePath.Replace("/__harness/outside/api.themoviedb.org", "", StringComparison.Ordinal);
				if (Override?.Invoke(path) is { } overridden)
				{
					return overridden;
				}

				var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
				var languages = (query["include_video_language"] ?? "en").Split(',');
				var videosOnly = path.EndsWith("/videos", StringComparison.Ordinal);
				var key = videosOnly ? path[..^"/videos".Length] : path;
				if (!Titles.TryGetValue(key, out var title))
				{
					return OutsideKit.Answer(HttpStatusCode.NotFound, "{\"success\":false,\"status_code\":34,\"status_message\":\"The resource you requested could not be found.\"}");
				}

				var results = new JsonArray([.. title.Videos.Where(v => languages.Contains((string?)v["iso_639_1"] ?? "null")).Select(v => (JsonNode)v.DeepClone())]);
				var body = videosOnly || query["append_to_response"] != "videos"
					? new JsonObject { ["id"] = 1, ["results"] = results }
					: new JsonObject { ["id"] = 1, ["original_language"] = title.Original, ["videos"] = new JsonObject { ["results"] = results } };
				return OutsideKit.Answer(HttpStatusCode.OK, body.ToJsonString());
			});
			Settings = new MemoryStore();
			UserToken = TestTokens.For(Settings);
			var source = TmdbTrailerLookup.CreateSource(new HttpClient(Handler), routing ?? OutsideRouting.Real, "1.10.0", Clock.Func, info);
			Lookup = new TmdbTrailerLookup(source, Settings, UserToken, appToken, () => language ?? English, Clock.Func);
			Lookup.Noted += line =>
			{
				lock (_gate)
				{
					Notes.Add(line);
				}
			};
			Titles["/3/movie/603"] = ("en", Results(Matrix));
			Titles["/3/movie/10378"] = ("en", Results(BigBuckBunny));
			Titles["/3/tv/6357"] = ("en", [V("G11AhAIf18A", "Trailer", "en", false)]);
			Titles["/3/movie/1"] = ("en", [V("CCCCCCCCCCC", "Clip", "en", true)]);
			Titles["/3/movie/9876543"] = ("en", [V("UNIQUEVIDEO", "Trailer", "en", true)]);
			Titles["/3/movie/129"] = ("ja", [V("ENGLISHCLIP", "Clip", "en", true), V("JAPANESETRL", "Trailer", "ja", true), V("NOLANGUAGE1", "Trailer", "", true)]);
			Titles["/3/movie/130"] = ("ja", [V("NOLANGUAGE1", "Trailer", "", true)]);
		}

		private static List<JsonObject> Results(string json) => [.. JsonNode.Parse(json)!["results"]!.AsArray().Select(x => x!.AsObject().DeepClone().AsObject())];

		public TestClock Clock { get; }

		public FuncHandler Handler { get; }

		public MemoryStore Settings { get; }

		public TmdbToken UserToken { get; }

		public TmdbTrailerLookup Lookup { get; }

		public List<HttpRequestMessage> Asked { get; } = [];

		public List<string> Notes { get; } = [];

		/// <summary>TMDb's titles by path ("/3/movie/603"): the original language and the videos in every language.</summary>
		public Dictionary<string, (string Original, List<JsonObject> Videos)> Titles { get; } = [];

		/// <summary>An answer in place of TMDb's for a path ("/3/movie/603": the title's first request), else null.</summary>
		public Func<string, HttpResponseMessage?>? Override { get; set; }

		/// <summary>Holds every answer until set (a request on its way).</summary>
		public TaskCompletionSource? Gate { get; set; }

		/// <summary>Called with each request after the gate (a test turns the switch off and on mid-request).</summary>
		public Action<HttpRequestMessage>? OnAsked { get; set; }

		/// <summary>A token the fake refuses (Nixie's own, revoked).</summary>
		public string? RefuseToken { get; set; }

		public void Dispose() => Gate?.TrySetResult();
	}

	private static readonly TmdbTitle TheMatrix = new(TmdbMedia.Movie, 603);

	[Fact]
	public async Task OnePress_SendsOneRequest_NixiesKeyOnlyInTheHeader_AndPlaysTMDbsTrailer()
	{
		using var rig = new Rig();
		Assert.True(SettingKeys.LookUpTmdbTrailers.Default.Value); // on by default: the press is the ask
		var unique = new TmdbTitle(TmdbMedia.Movie, 9876543);

		var result = await rig.Lookup.FindAsync(unique);

		Assert.Equal(("UNIQUEVIDEO", TrailerLookupOutcome.Found), (result.Video!.VideoId, result.Outcome));
		var request = Assert.Single(rig.Asked);
		Assert.Equal("https://api.themoviedb.org/3/movie/9876543?append_to_response=videos&include_video_language=en,null", request.RequestUri!.AbsoluteUri);
		Assert.Equal("Bearer " + AppToken, request.Headers.Authorization!.ToString());
		Assert.Equal("application/json", request.Headers.Accept.Single().MediaType);
		Assert.StartsWith("Nixie/1.10.0 (https://github.com/mbustos27/nixie)", request.Headers.UserAgent.ToString(), StringComparison.Ordinal);
		Assert.DoesNotContain(AppToken, request.RequestUri.OriginalString, StringComparison.Ordinal);
		// the log names the kind and the answer, never the TMDb id, the video's id or a token
		Assert.Contains(rig.Notes, n => n.StartsWith("[trailer] TMDb asked for a film's trailer (en): ", StringComparison.Ordinal) && n.EndsWith("found a Trailer (official, en)", StringComparison.Ordinal));
		Assert.All(rig.Notes, n => Assert.False(n.Contains("9876543", StringComparison.Ordinal) || n.Contains("UNIQUEVIDEO", StringComparison.Ordinal) || n.Contains(AppToken, StringComparison.Ordinal), n));
	}

	[Fact]
	public async Task TheSourcesOwnLogLines_NeverReachTheAppsLog()
	{
		using var rig = new Rig();
		var sourceLines = new List<string>();
		rig.Lookup.Source.Noted += sourceLines.Add;

		await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 9876543));

		// the source's line names the request's path (the id): the lookup's lines, the only ones the app logs, never pass it on
		Assert.Contains(sourceLines, l => l.Contains("9876543", StringComparison.Ordinal));
		Assert.DoesNotContain(rig.Notes, n => n.StartsWith("[outside]", StringComparison.Ordinal) || sourceLines.Contains(n));
		var app = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "App.xaml.cs"));
		var registration = app[app.IndexOf("// 1.10 trailer (B11)", StringComparison.Ordinal)..app.IndexOf("// end 1.10 trailer", StringComparison.Ordinal)];
		Assert.Contains("lookup.Noted += ", registration, StringComparison.Ordinal);
		Assert.DoesNotContain("Source.Noted", registration, StringComparison.Ordinal);
	}

	[Fact]
	public async Task NixiesKeyGoesFirst_TheUsersOwnTokenOnlyWhenNixiesCantBeUsed()
	{
		// both kept: Nixie's key
		using var both = new Rig();
		Assert.Null(both.UserToken.Save(Token));
		await both.Lookup.FindAsync(TheMatrix);
		Assert.Equal("Bearer " + AppToken, both.Asked.Single().Headers.Authorization!.ToString());

		// no key in this build: the user's
		using var keyless = new Rig(appToken: null);
		Assert.Null(keyless.UserToken.Save(Token));
		Assert.Equal("G11AhAIf18A", (await keyless.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Tv, 6357))).Video!.VideoId);
		Assert.Equal("Bearer " + Token, keyless.Asked.Single().Headers.Authorization!.ToString());

		// Nixie's key refused: the user's, in the same press, and from then on
		using var refused = new Rig { RefuseToken = AppToken };
		Assert.Null(refused.UserToken.Save(Token));
		Assert.Equal(TrailerLookupOutcome.Found, (await refused.Lookup.FindAsync(TheMatrix)).Outcome);
		Assert.Equal(["Bearer " + AppToken, "Bearer " + Token], refused.Asked.Select(r => r.Headers.Authorization!.ToString()));
		await refused.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Tv, 6357));
		Assert.Equal("Bearer " + Token, refused.Asked[^1].Headers.Authorization!.ToString());
	}

	[Fact]
	public async Task TheAnswer_IsKeptPerTitle_ASecondPressAsksNothing_UntilADayHasPassed()
	{
		using var rig = new Rig();
		await rig.Lookup.FindAsync(TheMatrix);
		var again = rig.Lookup.FindAsync(TheMatrix);

		Assert.True(again.IsCompletedSuccessfully); // at once: no "Looking" for an answer kept
		Assert.Equal("FVI84Dfx2-I", (await again).Video!.VideoId);
		Assert.Single(rig.Asked);

		Assert.Equal(TrailerLookupOutcome.NoneFound, (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 1))).Outcome);
		Assert.Equal(TrailerLookupOutcome.NoneFound, (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 1))).Outcome);
		Assert.Equal(2, rig.Asked.Count);
		await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Tv, 603)); // the same id as a show is another title
		Assert.Equal(3, rig.Asked.Count);

		rig.Clock.Now += TmdbTrailerLookup.KeepFor;
		await rig.Lookup.FindAsync(TheMatrix);
		Assert.Equal(4, rig.Asked.Count);
	}

	[Fact]
	public async Task TwoPressesWhileTMDbIsAsked_SendOneRequest()
	{
		using var rig = new Rig { Gate = new TaskCompletionSource() };
		var first = rig.Lookup.FindAsync(TheMatrix);
		var second = rig.Lookup.FindAsync(TheMatrix);
		Assert.False(first.IsCompleted);

		rig.Gate.SetResult();
		Assert.Equal((await first).Video, (await second).Video);
		Assert.Single(rig.Asked);
	}

	[Fact]
	public async Task TheOriginalLanguage_ThenNoLanguage_AndNoneIsSaidHonestly()
	{
		using var rig = new Rig();
		// Spirited Away's shape: only an English clip, a Japanese trailer, one with no language: the Japanese one, a second request
		var spirited = await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 129));
		Assert.Equal(("JAPANESETRL", "ja"), (spirited.Video!.VideoId, spirited.Video.Language));
		Assert.Equal(["/3/movie/129?append_to_response=videos&include_video_language=en,null", "/3/movie/129/videos?include_video_language=ja"],
			rig.Asked.Select(r => r.RequestUri!.PathAndQuery));

		// nothing in English or Japanese: the one with no language
		Assert.Equal("NOLANGUAGE1", (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 130))).Video!.VideoId);

		// nothing at all: none, in the languages looked in
		var none = await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 1));
		Assert.Equal(("in English", "none found in English"), (none.SearchedWords, none.Describe()));
		rig.Titles["/3/movie/131"] = ("ja", [V("ENGLISHCLIP", "Clip", "en", true)]);
		Assert.Equal("in English or Japanese", (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, 131))).SearchedWords);
	}

	[Fact]
	public async Task TheSwitchOff_SendsNothing_AndForgetsWhatWasKept()
	{
		using var rig = new Rig();
		await rig.Lookup.FindAsync(TheMatrix);
		Assert.Equal(1, rig.Lookup.KeptCount);

		var changed = 0;
		rig.Lookup.Changed += () => changed++;
		var settings = new TrailerLookupSettingsViewModel(rig.Lookup);
		settings.IsOn = false;

		Assert.False(rig.Lookup.IsOn);
		Assert.False(rig.Settings.ReadSetting(SettingKeys.LookUpTmdbTrailers.Name, true));
		Assert.Equal(1, changed);
		Assert.Equal(0, rig.Lookup.KeptCount);
		Assert.Equal(TrailerLookupOutcome.Off, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
		Assert.Single(rig.Asked);

		settings.IsOn = true;
		Assert.Equal(TrailerLookupOutcome.Found, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
		Assert.Equal(2, rig.Asked.Count);
	}

	[Fact]
	public async Task TheSwitchTurnedOff_WhileTMDbIsAsked_StopsIt_AndItsAnswerIsNeitherShownNorKept()
	{
		using var rig = new Rig { Gate = new TaskCompletionSource() };
		var press = rig.Lookup.FindAsync(TheMatrix);
		await WaitFor(() => rig.Asked.Count == 1);

		rig.Lookup.SetOn(false);
		var result = await press.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(TrailerLookupOutcome.Off, result.Outcome);
		Assert.Equal(0, rig.Lookup.KeptCount);
	}

	[Fact]
	public async Task TheSwitchOffAndOnAgain_WhileTMDbIsAsked_NeverClaimsItIsOff()
	{
		using var rig = new Rig();
		rig.OnAsked = _ =>
		{
			rig.OnAsked = null;
			rig.Lookup.SetOn(false);
			rig.Lookup.SetOn(true); // on again before the answer is read
		};

		var result = await rig.Lookup.FindAsync(TheMatrix).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal((TrailerLookupOutcome.Failed, TmdbTrailerLookup.Words.Stopped), (result.Outcome, result.Problem));
		Assert.DoesNotContain("is off", Trailers.AfterLookup(result, true).Message!.AutomationText, StringComparison.Ordinal);
		Assert.Equal(0, rig.Lookup.KeptCount);
	}

	[Fact]
	public async Task NoKey_AsksNothing_AndSaysSo()
	{
		using var rig = new Rig(appToken: null);
		Assert.Equal(TrailerLookupOutcome.NoKey, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
		Assert.Empty(rig.Asked);
		Assert.Contains("no TMDb key of its own", new TrailerLookupSettingsViewModel(rig.Lookup).Description, StringComparison.Ordinal);
		using var malformed = new Rig(appToken: "abc");
		Assert.Equal(TrailerLookupOutcome.NoKey, (await malformed.Lookup.FindAsync(TheMatrix)).Outcome);
	}

	[Fact]
	public async Task NixiesKeyRefused_WithNoTokenOfTheUsers_IsSaidPlainly_AndNotSentAgainThisRun()
	{
		using var rig = new Rig { RefuseToken = AppToken };
		var result = await rig.Lookup.FindAsync(TheMatrix);

		Assert.Equal((TrailerLookupOutcome.Failed, TmdbTrailerLookup.Words.AppKeyRefused), (result.Outcome, result.Problem));
		Assert.True(rig.Lookup.AppTokenRefused);
		Assert.False(rig.Lookup.Offered); // the TMDb-only button hides from now on
		Assert.Equal(TrailerLookupOutcome.NoKey, (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Tv, 6357))).Outcome);
		Assert.Single(rig.Asked);
		Assert.Equal(0, rig.Lookup.KeptCount);
	}

	[Fact]
	public async Task TMDbsOwn404_IsATitleItDoesntHave_NotAFailure_EvenFourInARow()
	{
		using var rig = new Rig();
		foreach (var id in new long[] { 999_999_991, 999_999_992, 999_999_993, 999_999_994 })
		{
			Assert.Equal(TrailerLookupOutcome.NotOnTmdb, (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Movie, id))).Outcome);
		}

		Assert.Null(rig.Lookup.Source.PausedUntil);
		Assert.Null(rig.Lookup.Source.LastFailedAt);
		Assert.Equal(4, rig.Lookup.KeptCount); // TMDb's own answer: kept
		Assert.Equal(TrailerLookupOutcome.Found, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
	}

	[Fact]
	public async Task AnyOther404_IsAFailure_NotKept_AndCounted()
	{
		using var rig = new Rig { Override = path => path == "/3/movie/603" ? OutsideKit.Answer(HttpStatusCode.NotFound, "<html>404 Not Found (nginx)</html>") : null };
		var proxy = await rig.Lookup.FindAsync(TheMatrix);

		Assert.Equal((TrailerLookupOutcome.Failed, "TMDb couldn't give its trailers (error 404). Try again later."), (proxy.Outcome, proxy.Problem));
		Assert.Equal(0, rig.Lookup.KeptCount);
		Assert.NotNull(rig.Lookup.Source.LastFailedAt);
		rig.Override = path => path == "/3/movie/603" ? OutsideKit.Answer(HttpStatusCode.NotFound, "{\"success\":false,\"status_code\":6,\"status_message\":\"Invalid id\"}") : null;
		Assert.Equal(TrailerLookupOutcome.Failed, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
	}

	[Fact]
	public async Task ARunOfFailedPresses_PausesThirtySeconds_NeverTheListsFifteenMinutes()
	{
		using var rig = new Rig { Override = path => OutsideKit.Answer(HttpStatusCode.BadGateway, "<html>Bad gateway</html>") };
		for (var i = 0; i < 3; i++)
		{
			Assert.Equal("TMDb is having trouble right now. Try again later.", (await rig.Lookup.FindAsync(TheMatrix)).Problem);
		}

		Assert.Equal(OutsideKit.Noon + TimeSpan.FromSeconds(30), rig.Lookup.Source.PausedUntil);
		Assert.Equal("Nixie is waiting before it asks TMDb again. Try again in a few seconds.", (await rig.Lookup.FindAsync(TheMatrix)).Problem);
		Assert.Equal(3, rig.Asked.Count);

		rig.Clock.Now += TimeSpan.FromSeconds(31);
		rig.Override = null;
		Assert.Equal(TrailerLookupOutcome.Found, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
		Assert.Equal(TimeSpan.FromMinutes(15), OutsideSources.ErrorPause); // the lists keep theirs
	}

	[Fact]
	public async Task TMDbsRefusals_AreNixiesWords_AndAFailureIsNotKept()
	{
		using var rig = new Rig();
		rig.Override = _ => OutsideKit.Answer((HttpStatusCode)429, "{\"status_code\":25}", r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(300)));
		Assert.Equal("TMDb asked Nixie to slow down. Try again in 5 minutes.", (await rig.Lookup.FindAsync(TheMatrix)).Problem);
		var asked = rig.Asked.Count;
		Assert.Equal("Nixie is waiting before it asks TMDb again. Try again in 5 minutes.", (await rig.Lookup.FindAsync(new TmdbTitle(TmdbMedia.Tv, 6357))).Problem);
		Assert.Equal(asked, rig.Asked.Count);
		rig.Clock.Now += TimeSpan.FromMinutes(6);

		rig.Override = _ => OutsideKit.Answer(HttpStatusCode.OK, "<html>not json</html>");
		Assert.Equal(TmdbTrailerLookup.Words.Unreadable, (await rig.Lookup.FindAsync(TheMatrix)).Problem);
		Assert.Equal(0, rig.Lookup.KeptCount);
	}

	[Fact]
	public async Task TMDbSilent_IsAFailure_InNixiesWords()
	{
		using var rig = new Rig(info: TmdbTrailerLookup.Info with { Timeout = TimeSpan.FromMilliseconds(200) }) { Gate = new TaskCompletionSource() };
		var result = await rig.Lookup.FindAsync(TheMatrix).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal((TrailerLookupOutcome.Failed, TmdbTrailerLookup.Words.TimedOut), (result.Outcome, result.Problem));
		Assert.Equal(TimeSpan.FromSeconds(10), TmdbTrailerLookup.Info.Timeout);
	}

	[Fact]
	public async Task AHarnessRun_AsksTheFake_NeverTMDb()
	{
		using var rig = new Rig(routing: OutsideRouting.Harness(new Uri("http://127.0.0.1:5123/")));
		Assert.Equal(TrailerLookupOutcome.Found, (await rig.Lookup.FindAsync(TheMatrix)).Outcome);
		Assert.Equal("http://127.0.0.1:5123/__harness/outside/api.themoviedb.org/3/movie/603?append_to_response=videos&include_video_language=en,null", rig.Asked.Single().RequestUri!.AbsoluteUri);
	}

	[Fact]
	public async Task TheAppsLanguage_IsAskedForFirst()
	{
		using var rig = new Rig(language: German);
		Assert.Equal("jfBKXFsmwMA", (await rig.Lookup.FindAsync(TheMatrix)).Video!.VideoId);
		Assert.Equal("?append_to_response=videos&include_video_language=de,en,null", rig.Asked.Single().RequestUri!.Query);
	}

	[Fact]
	public async Task DrawingTenThousandButtons_AsksTMDbNothing_ThePressAsksOnce()
	{
		using var rig = new Rig();
		var items = Enumerable.Range(1, 10_000).Select(i => Item(i % 2 == 0 ? BaseItemDto_Type.Movie : BaseItemDto_Type.Series, i.ToString(CultureInfo.InvariantCulture))).ToList();

		Assert.All(items, i => Assert.True(Trailers.ShowsButton(i, () => rig.Lookup.Offered)));
		Assert.Equal(0, rig.Handler.Calls);

		await rig.Lookup.FindAsync(Trailers.LookupFor(items[1], Trailers.Choose(items[1]))!);
		Assert.Equal(1, rig.Handler.Calls);
	}

	[Fact]
	public void TheSettingsCard_SaysWhatIsSent_AndWhen()
	{
		using var rig = new Rig();
		var card = new TrailerLookupSettingsViewModel(rig.Lookup);

		Assert.Equal("Look up trailers on TMDb", card.Header);
		Assert.StartsWith("Sent, only when you press Trailer on a film or show the server gives no trailer for: the title's TMDb ID", card.WhatIsSent, StringComparison.Ordinal);
		Assert.Contains("your own token only if this copy of Nixie has no key or TMDb refused it", card.WhatIsSent, StringComparison.Ordinal);
		Assert.Contains("only in the request's Authorization header", card.WhatIsSent, StringComparison.Ordinal);
		Assert.Contains("Not sent: the server you use, your account, or anything else from your libraries.", card.WhatIsSent, StringComparison.Ordinal);
		Assert.DoesNotContain("your server", card.WhatIsSent + card.Description, StringComparison.OrdinalIgnoreCase);
		Assert.Equal(new Uri("https://www.themoviedb.org/"), card.Link.Uri);
	}

	[Fact]
	public void TheSettingsSwitch_SitsUnderPlayback_NamedAsItsCard_WithWhatIsSent()
	{
		System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var page = System.Xml.Linq.XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Views", "SettingsPage.xaml"));
		var all = page.Descendants().ToList();
		var expander = all.Single(e => (string?)e.Attribute(x + "Name") == "TrailerLookupExpander");
		var intros = all.Single(e => (string?)e.Attribute(x + "Name") == "IntrosOnlineExpander");
		// Nixie 1.23 (settings pass): the intro lookup went under Playback's "Skipping" heading with the other skip settings; the trailer
		// lookup stays among Playback's own cards (it was the intro lookup's neighbour), and still not under Look up lists online
		var playback = expander.Parent!;
		Assert.Equal("Playback", (string?)playback.Elements().First().Attribute("Text"));
		Assert.Same(playback, intros.Parent!.Parent);
		Assert.Equal("SkippingGroup", (string?)intros.Parent.Attribute(x + "Name"));
		Assert.DoesNotContain(expander.Ancestors(), a => (string?)a.Attribute(x + "Name") == "OutsideListsSection");

		Assert.Equal("{x:Bind TrailerLookup.Header}", (string?)expander.Attribute("Header"));
		Assert.Equal("{x:Bind TrailerLookup.Description, Mode=OneWay}", (string?)expander.Attribute("Description"));
		var toggle = expander.Descendants().Single(e => e.Name.LocalName == "ToggleSwitch");
		Assert.Equal("{x:Bind TrailerLookup.Header}", (string?)toggle.Attribute("AutomationProperties.Name"));
		Assert.Equal("{x:Bind TrailerLookup.IsOn, Mode=TwoWay}", (string?)toggle.Attribute("IsOn"));
		var sent = expander.Descendants().Single(e => e.Name.LocalName == "SettingsCard" && (string?)e.Attribute("Header") == "What is sent");
		Assert.Equal("{x:Bind TrailerLookup.WhatIsSent}", (string?)sent.Attribute("Description"));
		Assert.Equal("What is sent to TMDb for trailers", TrailerLookupSettingsViewModel.WhatIsSentName);
		Assert.Equal("{x:Bind TrailerLookup.LinkName}", (string?)sent.Descendants().Single(e => e.Name.LocalName == "HyperlinkButton").Attribute("AutomationProperties.Name"));
	}

	[Fact]
	public void PrivacyAndReadme_NameTheTrailerLookup()
	{
		var root = Path.GetDirectoryName(HomeAndLibraryXamlTests.RepoRoot)!;
		var policy = File.ReadAllText(Path.Combine(root, "PRIVACY.md")).Replace("\r\n", "\n");
		var readme = File.ReadAllText(Path.Combine(root, "README.md")).Replace("\r\n", "\n");

		Assert.Contains("**TMDb, for trailers the server doesn't list**", policy, StringComparison.Ordinal);
		Assert.Contains("**Settings → Playback → Look up trailers on TMDb**", policy, StringComparison.Ordinal);
		Assert.Contains("the title's TMDb ID", policy, StringComparison.Ordinal);
		Assert.Contains("your own token only if this copy of Nixie has no key or TMDb refused", policy.Replace("\n  ", " "), StringComparison.Ordinal);
		Assert.Contains("to TMDB to find a trailer the server doesn't list", readme, StringComparison.Ordinal);
		// the review (1.10): README's absolute promise is gone; its one exception, the Trailer press, is named
		Assert.DoesNotContain("Online lookups stay off until you turn them on.", readme, StringComparison.Ordinal);
		Assert.Contains("Online lookups stay off until you turn them on, except\n  Trailer: pressing it on a title the server has no trailer for asks TMDb", readme, StringComparison.Ordinal);
	}

	private static async Task WaitFor(Func<bool> condition)
	{
		// 1.23.6: a deadline of 30 s, over as soon as it holds (it gave up after 200 naps, about 2 s)
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !condition() && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}
}
