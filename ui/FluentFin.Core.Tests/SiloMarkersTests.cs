using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B3): Silo's own markers. The mapping to the skip model (intro, credits, recap, preview; a cleared one is none), the
/// file id from the layer's stand-in path, the read (once per file, kept, shared, budgeted, bounded: a late one isn't used), who may
/// write (the contract's marker_edit, or an admin on the primary profile, as the QA server answered), the offer's rules (asked only
/// where Silo has no marker of that part, a profile that may write, credits Silo would take), and the save (never over Silo's own,
/// stops at a refusal). The answers are shaped as the local Silo QA server gave them (2026-12-01).
/// </summary>
public sealed class SiloMarkersTests
{
	private const string Key = "silo-key";
	private const string Series = "abababababababababababababababab";
	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private readonly List<(string Method, string Path, string? Body)> _calls = [];
	private readonly Dictionary<string, string> _answers = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Func<SiloException>> _refusals = new(StringComparer.Ordinal);
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private bool _silo = true;
	private string? _profile = "prof-main";
	private TimeSpan _delay = TimeSpan.Zero;
	private DateTimeOffset _now = new(2026, 12, 1, 22, 0, 0, TimeSpan.Zero);

	private SiloMarkers Markers() => new(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
	{
		Has = key => _silo && key == Key,
		ProfileOf = _ => _profile,
		BudgetOf = _ => _budget,
		Now = () => _now,
		Get = async (key, path, ct) =>
		{
			lock (_calls)
			{
				_calls.Add(("GET", path, null));
			}

			if (_delay > TimeSpan.Zero)
			{
				await Task.Delay(_delay, ct);
			}

			if (_refusals.TryGetValue("GET " + path, out var refuse))
			{
				throw refuse();
			}

			return JsonDocument.Parse(_answers.TryGetValue(path, out var json) ? json : Empty(path));
		},
		Put = (key, path, body, ct) =>
		{
			var text = JsonSerializer.Serialize(body);
			lock (_calls)
			{
				_calls.Add(("PUT", path, text));
			}

			if (_refusals.TryGetValue("PUT " + path, out var refuse))
			{
				_refusals.Remove("PUT " + path); // once (a 429 asked again goes through)
				throw refuse();
			}

			// Silo answers the file's markers as they now are
			var kind = JsonNode.Parse(text)!.AsObject().Single();
			var now = JsonNode.Parse(_answers.TryGetValue(path, out var json) ? json : Empty(path))!.AsObject();
			now[kind.Key] = new JsonObject { ["start_seconds"] = kind.Value!["start_seconds"]!.GetValue<double>(), ["end_seconds"] = kind.Value!["end_seconds"]!.GetValue<double>(), ["source"] = "manual" };
			_answers[path] = now.ToJsonString();
			return Task.FromResult(JsonDocument.Parse(now.ToJsonString()));
		},
	};

	private static string Empty(string path) =>
		$$"""{"file_id":"{{path.Split('/')[^1]}}","intro":{},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""";

	private static string FilePath(string file) => "/api/v2/markers/files/" + file;

	private void Answer(string file, string json) => _answers[FilePath(file)] = json;

	private int Count(string method, string path) => _calls.Count(x => x.Method == method && x.Path == path);

	// -- the mapping ------------------------------------------------------------------------------------------------------

	[Fact]
	public void TheFourKinds_MapToTheSkipModel_InTimeOrder_WithWhoSetThem()
	{
		using var doc = JsonDocument.Parse("""
			{"file_id":"15",
			 "intro":{"start_seconds":5,"end_seconds":35,"source":"manual","confidence":1,"algorithm":"manual:v1"},
			 "credits":{"start_seconds":40,"end_seconds":58,"source":"detected","confidence":0.9},
			 "recap":{"start_seconds":0,"end_seconds":4.5,"source":"theintrodb","provider":"theintrodb"},
			 "preview":{"source":"manual","confidence":1,"algorithm":"manual:v1"},
			 "marker_segments":[]}
			""");

		var markers = SiloMarkers.Map(doc.RootElement, null);

		Assert.Equal([
			new SiloMarker("Recap", 0, Ticks(4.5), "found"),
			new SiloMarker("Intro", Ticks(5), Ticks(35), "manual"),
			new SiloMarker("Outro", Ticks(40), Ticks(58), "found"),
		], markers);
	}

	[Fact]
	public void ClearedOrAbsentKinds_AreNoMarker_ButAClearIsSilosSay_AsTheQaServerAnswersThem()
	{
		// what all 11 episodes of the QA server answered (no detection), and what a clear leaves (a manual entry with no times)
		using var none = JsonDocument.Parse("""{"file_id":"9","intro":{},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
		using var cleared = JsonDocument.Parse("""
			{"file_id":"15","intro":{"source":"manual","confidence":1,"algorithm":"manual:v1","detected_at":"2026-12-01T22:25:09.064Z"},
			 "credits":{"source":"manual"},"recap":{"source":"manual"},"preview":{"source":"manual"},"marker_segments":[]}
			""");

		Assert.Empty(SiloMarkers.Map(none.RootElement, Ticks(60)));
		Assert.Empty(SiloMarkers.Map(cleared.RootElement, Ticks(60)));
		Assert.Empty(SiloMarkers.Map(JsonDocument.Parse("[]").RootElement, null));
		// the review's Major 3: no marker to skip, but a clear is someone's decision on Silo: Silo has its say on all four
		var read = SiloFileMarkers.Read("15", cleared.RootElement, Ticks(60));
		Assert.All(new[] { SiloMarkers.Intro, SiloMarkers.Credits, SiloMarkers.Recap, SiloMarkers.Preview }, kind => Assert.True(read.Has(kind), kind));
		Assert.All(new[] { SiloMarkers.Intro, SiloMarkers.Credits }, kind => Assert.False(SiloFileMarkers.Read("9", none.RootElement, Ticks(60)).Has(kind), kind));
	}

	[Fact]
	public void CreditsWithNoEnd_RunToTheEnd_AndAnIntroWithNoStart_FromZero_AndTheOccurrencesFillAGap()
	{
		using var doc = JsonDocument.Parse("""
			{"file_id":"1","intro":{"end_seconds":30},"credits":{"start_seconds":1300},"recap":{},"preview":{"start_seconds":1380},
			 "marker_segments":[{"kind":"recap","start_seconds":0,"end_seconds":12}]}
			""");

		var withRuntime = SiloMarkers.Map(doc.RootElement, Ticks(1400));
		Assert.Equal([
			new SiloMarker("Recap", 0, Ticks(12), "found"),
			new SiloMarker("Intro", 0, Ticks(30), "found"),
			new SiloMarker("Outro", Ticks(1300), Ticks(1400), "found"),
			new SiloMarker("Preview", Ticks(1380), Ticks(1400), "found"),
		], withRuntime.OrderBy(x => x.StartTicks).ThenBy(x => x.EndTicks));
		// with no known length, credits and a preview with no end are left out (never a guess)
		Assert.DoesNotContain(SiloMarkers.Map(doc.RootElement, null), x => x.Type is "Outro" or "Preview");
	}

	[Theory]
	[InlineData("/silo/15.mkv", "15")]
	[InlineData("/silo/0300000000000000000000000000000f.mkv", "0300000000000000000000000000000f")]
	[InlineData("/silo/42", "42")]
	[InlineData("/media/shows/x.mkv", null)]
	[InlineData("/silo/../etc.mkv", null)]
	[InlineData("/silo/a b.mkv", null)]
	[InlineData("", null)]
	[InlineData(null, null)]
	public void TheFileId_IsInTheLayersStandInPath(string? path, string? id) => Assert.Equal(id, SiloMarkers.FileIdOf(path));

	[Fact]
	public void TheSegmentsSourceNote_SaysSilo_AndWhetherByHand()
	{
		Assert.Equal("marked on Silo", new BridgeSegment("Intro", 1, 2, "ask", "silo", By: "manual").SourceNote);
		Assert.Equal("from Silo", new BridgeSegment("Intro", 1, 2, "ask", "silo", By: "found").SourceNote);
		Assert.Equal("from Silo", new BridgeSegment("Intro", 1, 2, "ask", "silo").SourceNote);
		var e = new BridgeEvent(Bridge.Events.Segments, JsonNode.Parse("""
			{"itemId":"x","segments":[{"type":"Intro","startTicks":1,"endTicks":2,"action":"ask","source":"silo","by":"manual"}],"current":0}
			"""));
		Assert.Equal("manual", e.DataAs<BridgeSegments>()!.Segments![0].By);
	}

	[Fact]
	public void SetMarkers_IsTheContractsShape_OnePerType()
	{
		var args = BridgeCommands.SetMarkers("EEEEEEEE-EEEE-EEEE-EEEE-EEEEEEEEEEEE", "0300000000000000000000000000000f",
			[new SiloMarker("Intro", 10, 20, "manual"), new SiloMarker("Intro", 11, 21, "found"), new SiloMarker("Outro", 30, 40, "found")]);

		Assert.Equal("""{"itemId":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","mediaSourceId":"0300000000000000000000000000000f","markers":[{"type":"Intro","startTicks":10,"endTicks":20,"by":"manual"},{"type":"Outro","startTicks":30,"endTicks":40,"by":"found"}]}""",
			args.ToJsonString());
		Assert.Equal("""{"itemId":"e1","mediaSourceId":"v","markers":[]}""", BridgeCommands.SetMarkers("e1", "v", []).ToJsonString());
	}

	// -- the read ----------------------------------------------------------------------------------------------------------

	[Fact]
	public async Task AFileIsReadOnce_ThenKept_AndReadsAtOnceShareOne()
	{
		Answer("15", """{"file_id":"15","intro":{"start_seconds":5,"end_seconds":35,"source":"manual"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
		var markers = Markers();
		_delay = TimeSpan.FromMilliseconds(50);

		var both = await Task.WhenAll(markers.ReadAsync(Key, "15"), markers.ReadAsync(Key, "15"));
		var again = await markers.ReadAsync(Key, "15");

		Assert.Equal(1, Count("GET", FilePath("15")));
		Assert.All(both.Append(again), x => Assert.Equal([new SiloMarker("Intro", Ticks(5), Ticks(35), "manual")], x!.Markers));
		Assert.Same(again, markers.Cached(Key, "15"));

		// kept for six hours, then asked again
		_now += SiloMarkers.KeepFor;
		await markers.ReadAsync(Key, "15");
		Assert.Equal(2, Count("GET", FilePath("15")));
	}

	[Fact]
	public async Task AReadThatFails_IsNotKept_AndTheNextPlayAsksAgain_ButAnUnknownFileIsNone()
	{
		var markers = Markers();
		_refusals["GET " + FilePath("15")] = () => new SiloException(SiloFailure.Unreachable);
		Assert.Null(await markers.ReadAsync(Key, "15"));
		_refusals.Clear();
		Assert.NotNull(await markers.ReadAsync(Key, "15"));
		Assert.Equal(2, Count("GET", FilePath("15")));

		_refusals["GET " + FilePath("99")] = () => new SiloException(SiloFailure.Other, 404, code: "not_found");
		var gone = await markers.ReadAsync(Key, "99");
		Assert.NotNull(gone);
		Assert.Empty(gone.Markers);
		await markers.ReadAsync(Key, "99");
		Assert.Equal(1, Count("GET", FilePath("99")));
	}

	[Fact]
	public async Task ALateRead_IsNotUsed_AndNeverWaitedOnPastItsLimit()
	{
		var markers = Markers();
		markers.ReadLimit = TimeSpan.FromMilliseconds(100);
		_delay = TimeSpan.FromSeconds(30);
		var watch = System.Diagnostics.Stopwatch.StartNew();

		var read = await markers.ReadAsync(Key, "15");

		Assert.Null(read);
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
		Assert.Null(markers.Cached(Key, "15"));
	}

	[Fact]
	public async Task TheBudget_SpentOrHeldPastTheLimit_AsksNothing_AndNoSessionAsksNothing()
	{
		var markers = Markers();
		_budget.HoldFor(TimeSpan.FromMinutes(5)); // a 429 on either side asked for a pause longer than a play waits
		Assert.Null(await markers.ReadAsync(Key, "15"));

		var spent = SiloBudget.Fresh();
		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			spent.Count();
		}

		markers.BudgetOf = _ => spent;
		Assert.Null(await markers.ReadAsync(Key, "16"));

		_silo = false;
		markers.BudgetOf = _ => SiloBudget.Fresh();
		Assert.Null(await markers.ReadAsync(Key, "17"));
		Assert.Empty(_calls);
	}

	// -- who may write ------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData("user", "[\"marker_edit\"]", "prof-main", true)] // the permission, on any profile
	[InlineData("user", "[]", "prof-main", false)] // qa-user: 403 on the QA server
	[InlineData("admin", "[]", "prof-main", true)] // qa-admin on its primary profile: 200
	[InlineData("admin", "[]", "prof-second", false)] // qa-admin on its second profile: 403
	public async Task WhoMayWrite_IsTheContractsRule(string role, string permissions, string profile, bool may)
	{
		_answers["/api/v2/account/me"] = $$"""{"id":"1","username":"x","role":"{{role}}","permissions":{{permissions}}}""";
		_answers["/api/v2/profiles"] = """{"items":[{"id":"prof-main","is_primary":true},{"id":"prof-second","is_primary":false}]}""";
		_profile = profile;
		var markers = Markers();

		Assert.Equal(may, await markers.MayWriteAsync(Key));
		Assert.Equal(may, await markers.MayWriteAsync(Key));
		Assert.Equal(1, Count("GET", "/api/v2/account/me")); // asked once a session

		markers.Forget(); // a session change asks again
		await markers.MayWriteAsync(Key);
		Assert.Equal(2, Count("GET", "/api/v2/account/me"));
	}

	[Fact]
	public async Task WhoMayWrite_UnknownIsNo()
	{
		_refusals["GET /api/v2/account/me"] = () => new SiloException(SiloFailure.Unreachable);
		Assert.False(await Markers().MayWriteAsync(Key));
		_silo = false;
		Assert.False(await Markers().MayWriteAsync(Key));
	}

	// -- the offer ------------------------------------------------------------------------------------------------------------

	private static readonly Guid Season = Guid.Parse("5ea50000-0000-0000-0000-000000000002");

	private static BridgeSkipSuggestion Suggestion(string anchor = "start", double start = 3, double end = 42) =>
		new("c0123456789ab", "e1", Series, "Shadows", anchor, Ticks(start), Ticks(end));

	private void MayWrite(bool may = true) =>
		_answers["/api/v2/account/me"] = $$"""{"role":"user","permissions":{{(may ? "[\"marker_edit\"]" : "[]")}}}""";

	private static SiloFileMarkers None(long? ticks = null) => new("15", [], ticks ?? Ticks(1400));

	[Fact]
	public async Task AnIntroSiloLacks_IsOffered_ForTheSeason_InPlainWords()
	{
		MayWrite();
		var offer = await Markers().OfferAsync(Key, Suggestion(), None(), Season, 2);

		Assert.NotNull(offer);
		Assert.Equal((SiloMarkers.Intro, "start", 3d, 42d, Guid.Parse(Series), Season), (offer.Kind, offer.Anchor, offer.StartS, offer.EndS, offer.SeriesId, offer.SeasonId));
		Assert.Equal("Save this skip to Silo for season 2?", offer.Question);
		Assert.Equal("0:03–0:42 as the intro of each episode", offer.Detail);
		Assert.Equal("It applies for everyone on this server.", SiloSkipOffer.ForEveryone);
		Assert.Equal("Save this skip to Silo for this season?", (offer with { Season = null }).Question);
		Assert.DoesNotContain("your server", offer.Question + offer.Detail + SiloSkipOffer.ForEveryone, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task CreditsNearTheEnd_AreOfferedFromTheEnd()
	{
		MayWrite();
		var offer = await Markers().OfferAsync(Key, Suggestion("end", 1310, 1400), None(), Season, 1);

		Assert.NotNull(offer);
		Assert.Equal((SiloMarkers.Credits, 90d, 0d), (offer.Kind, offer.StartS, offer.EndS));
	}

	[Fact]
	public async Task NoOffer_WhereSiloHasItsSay_OrItIsntKnown_OrNoSeason_OrTheProfileMayNot_OrSiloWouldRefuseIt()
	{
		MayWrite();
		var markers = Markers();
		var intro = new SiloFileMarkers("15", [new SiloMarker("Intro", Ticks(5), Ticks(35), "found")], Ticks(1400));
		Assert.Null(await markers.OfferAsync(Key, Suggestion(), intro, Season)); // Silo first: it has an intro
		Assert.NotNull(await markers.OfferAsync(Key, Suggestion("end", 1310, 1400), intro, Season)); // but not the credits
		// the review's Major 3: an intro cleared by hand on Silo (a manual entry, no times) is Silo's say too
		var cleared = new SiloFileMarkers("15", [], Ticks(1400), [SiloMarkers.Intro]);
		Assert.Null(await markers.OfferAsync(Key, Suggestion(), cleared, Season));
		Assert.Null(await markers.OfferAsync(Key, Suggestion(), null, Season)); // not read (late, failed): never guess
		Assert.Null(await markers.OfferAsync(Key, Suggestion(), None(), null)); // no season known: nothing to save for
		Assert.Null(await markers.OfferAsync(Key, Suggestion(), None(), Guid.Empty));
		Assert.Null(await markers.OfferAsync(Key, Suggestion("end", 1390, 1400), None(), Season)); // credits under 0:15
		Assert.Null(await markers.OfferAsync(Key, Suggestion("end", 1310, 1400), new SiloFileMarkers("15", [], null), Season)); // no length known
		Assert.Null(await markers.OfferAsync(Key, Suggestion("middle"), None(), Season)); // not a part Silo marks
		Assert.Null(await markers.OfferAsync(Key, Suggestion() with { SeriesId = null }, None(), Season));

		MayWrite(false);
		Assert.Null(await Markers().OfferAsync(Key, Suggestion(), None(), Season));

		MayWrite();
		_silo = false;
		Assert.Null(await Markers().OfferAsync(Key, Suggestion(), None(), Season));
	}

	// -- the save ----------------------------------------------------------------------------------------------------------------

	private static SiloSkipOffer Offer(string kind = SiloMarkers.Intro, string anchor = "start", double start = 3, double end = 42) =>
		new(Key, Guid.Parse(Series), "Shadows", kind, anchor, start, end, "", Season, 2);

	private static Guid Ep(string n) => Guid.Parse($"e{n.PadLeft(7, '0')}-0000-0000-0000-000000000000");

	// each file its own episode, unless named "<episode>.<version>"
	private Func<Guid, Guid, CancellationToken, Task<IReadOnlyList<SiloEpisodeFile>?>> Episodes(params (string File, double Seconds)[] files) =>
		(series, season, _) =>
		{
			_listed.Add((series, season));
			return Task.FromResult<IReadOnlyList<SiloEpisodeFile>?>([.. files.Select(x => new SiloEpisodeFile(x.File, Ticks(x.Seconds), Ep(x.File.Split('.')[0])))]);
		};

	private readonly List<(Guid Series, Guid Season)> _listed = [];

	[Fact]
	public async Task TheSave_WritesEachEpisodeOfTheSeasonSiloLacks_NeverOverSilosOwn_NorOverAClear()
	{
		MayWrite();
		Answer("2", """{"file_id":"2","intro":{"start_seconds":4,"end_seconds":40,"source":"detected"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
		// the review's Major 3: cleared by hand on Silo (a manual entry with no times): never written over
		Answer("4", """{"file_id":"4","intro":{"source":"manual","confidence":1,"algorithm":"manual:v1"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
		var markers = Markers();
		var before = _budget.ThisHour;

		var result = await markers.SaveAsync(Offer(), Episodes(("1", 1400), ("2", 1400), ("3", 1300), ("4", 1400)));

		Assert.Equal((2, 2, 0, 4, SiloSaveStop.None), (result.Saved, result.Had, result.Unfit, result.Total, result.Stop));
		Assert.Equal([(Guid.Parse(Series), Season)], _listed); // the season playing only
		Assert.Equal(0, Count("PUT", FilePath("2")));
		Assert.Equal(0, Count("PUT", FilePath("4")));
		Assert.Equal("""{"intro":{"start_seconds":3,"end_seconds":42}}""", _calls.Single(x => x.Method == "PUT" && x.Path == FilePath("1")).Body);
		Assert.Equal("Saved to Silo for 2 episodes", result.Words);
		Assert.True(markers.Cached(Key, "3")!.Has(SiloMarkers.Intro)); // what was written is known at once
		Assert.Equal(before + 1, _budget.ThisHour); // the layer's read of the season counts in the budget (the stand-in's own reads don't)
	}

	[Fact]
	public async Task TheSave_CountsEpisodes_NotFiles()
	{
		MayWrite();
		Answer("2.b", """{"file_id":"2.b","intro":{"start_seconds":4,"end_seconds":40,"source":"detected"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
		var result = await Markers().SaveAsync(Offer(), Episodes(("1.a", 1400), ("1.b", 1500), ("2.a", 1400), ("2.b", 1400)));

		Assert.Equal((2, 0, 2), (result.Saved, result.Had, result.Total)); // episode 2: one version written, so saved
		Assert.Equal("Saved to Silo for 2 episodes", result.Words);
	}

	[Fact]
	public async Task TheCredits_ArePlacedFromEachEpisodesOwnEnd_AndOnesSiloWouldRefuseArePassed()
	{
		MayWrite();
		var result = await Markers().SaveAsync(Offer(SiloMarkers.Credits, "end", 90, 0), Episodes(("1", 1400), ("2", 1250), ("3", 80)));

		Assert.Equal("""{"credits":{"start_seconds":1310,"end_seconds":1400}}""", _calls.Single(x => x.Path == FilePath("1") && x.Method == "PUT").Body);
		Assert.Equal("""{"credits":{"start_seconds":1160,"end_seconds":1250}}""", _calls.Single(x => x.Path == FilePath("2") && x.Method == "PUT").Body);
		Assert.Equal((2, 1), (result.Saved, result.Unfit)); // an 80 s file: the credits wouldn't fit
	}

	[Fact]
	public async Task ARefusal_StopsTheSave_SaysHowManyFirst_AndTheOfferIsntMadeAgain()
	{
		MayWrite();
		var markers = Markers();
		Assert.True(await markers.MayWriteAsync(Key));
		_refusals["PUT " + FilePath("2")] = () => new SiloException(SiloFailure.Other, 403, code: "permission_denied");

		var result = await markers.SaveAsync(Offer(), Episodes(("1", 1400), ("2", 1400), ("3", 1400)));

		Assert.Equal((1, SiloSaveStop.Refused), (result.Saved, result.Stop));
		Assert.Equal(0, Count("GET", FilePath("3")));
		Assert.Equal("Saved to Silo for 1 episode, then Silo didn't let this profile save more. It's still skipped on this PC.", result.Words);
		Assert.False(await markers.MayWriteAsync(Key));
	}

	[Fact]
	public async Task AShortPause_IsWaitedOnce_AndTheFileReadAgainBeforeItIsWritten()
	{
		MayWrite();
		_refusals["PUT " + FilePath("1")] = () => new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(1));
		var markers = Markers();
		var result = await markers.SaveAsync(Offer(), Episodes(("1", 1400)));

		Assert.Equal((1, SiloSaveStop.None), (result.Saved, result.Stop));
		Assert.Equal(["GET", "PUT", "GET", "PUT"], _calls.Where(x => x.Path == FilePath("1")).Select(x => x.Method));
	}

	[Fact]
	public async Task AShortPause_AfterWhichSiloHasThePart_WritesNothing()
	{
		MayWrite();
		var markers = Markers();
		markers.Put = (key, path, body, ct) =>
		{
			_calls.Add(("PUT", path, null));
			// the 429's pause: meanwhile someone marked the intro on Silo
			Answer("1", """{"file_id":"1","intro":{"start_seconds":4,"end_seconds":40,"source":"manual"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
			throw new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(1));
		};

		var result = await markers.SaveAsync(Offer(), Episodes(("1", 1400)));

		Assert.Equal((0, 1, SiloSaveStop.None), (result.Saved, result.Had, result.Stop));
		Assert.Equal(1, Count("PUT", FilePath("1")));
	}

	[Fact]
	public async Task ALongPause_StopsTheSave_AsBusy_And422IsPassed()
	{
		MayWrite();
		_refusals["PUT " + FilePath("1")] = () => new SiloException(SiloFailure.Busy, 429, TimeSpan.FromMinutes(15));
		var result = await Markers().SaveAsync(Offer(), Episodes(("1", 1400), ("2", 1400)));
		Assert.Equal((0, SiloSaveStop.Busy), (result.Saved, result.Stop));
		Assert.Equal(0, Count("GET", FilePath("2")));
		Assert.Equal("Couldn't save to Silo just now. It's still skipped on this PC.", result.Words);

		_refusals["PUT " + FilePath("5")] = () => new SiloException(SiloFailure.Other, 422, code: "validation_failed");
		result = await Markers().SaveAsync(Offer(), Episodes(("5", 1400), ("6", 1400)));
		Assert.Equal((1, 1, SiloSaveStop.None), (result.Saved, result.Unfit, result.Stop));
	}

	[Fact]
	public async Task TheSaveStops_WhenTheBudgetIsSpent_OrTheEpisodesCantBeListed_OrThePlayerIsLeft()
	{
		MayWrite();
		var spent = SiloBudget.Fresh();
		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			spent.Count();
		}

		var markers = Markers();
		markers.BudgetOf = _ => spent;
		var result = await markers.SaveAsync(Offer(), Episodes(("1", 1400)));
		Assert.Equal((0, SiloSaveStop.Busy), (result.Saved, result.Stop));
		Assert.DoesNotContain(_calls, x => x.Method == "PUT");

		result = await Markers().SaveAsync(Offer(), (_, _, _) => Task.FromResult<IReadOnlyList<SiloEpisodeFile>?>(null));
		Assert.Equal(SiloSaveStop.Failed, result.Stop);

		using var left = new CancellationTokenSource();
		left.Cancel();
		result = await Markers().SaveAsync(Offer(), Episodes(("7", 1400)), left.Token);
		Assert.Equal((0, SiloSaveStop.Failed), (result.Saved, result.Stop));
		Assert.Equal(0, Count("PUT", FilePath("7")));
	}

	[Fact]
	public async Task ASeasonPastTheCap_IsSavedForItsFirstEpisodes_AndTheToastSaysSo()
	{
		MayWrite();
		var files = Enumerable.Range(1, SiloMarkers.SaveMost + 5).Select(i => (i.ToString(System.Globalization.CultureInfo.InvariantCulture), 1400d)).ToArray();
		var result = await Markers().SaveAsync(Offer(), Episodes(files));

		Assert.Equal((SiloMarkers.SaveMost, true), (result.Saved, result.Capped));
		Assert.Equal($"Saved to Silo for the first {SiloMarkers.SaveMost} episodes of this season (at most {SiloMarkers.SaveMost} at a time)", result.Words);
		Assert.Equal(0, Count("GET", FilePath((SiloMarkers.SaveMost + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))));
	}

	[Fact]
	public void ASavesFiles_AreTheSeasonsOwnEpisodesOnly_EachVersionOnce()
	{
		var season2 = Guid.NewGuid();
		BaseItemDto Episode(Guid? season, int number, params (string? Path, long? Ticks)[] versions) => new()
		{
			Id = Guid.NewGuid(),
			SeasonId = season,
			IndexNumber = number,
			RunTimeTicks = Ticks(1400),
			MediaSources = [.. versions.Select(v => new MediaSourceInfo { Path = v.Path, RunTimeTicks = v.Ticks })],
		};

		var episodes = new[]
		{
			Episode(Guid.NewGuid(), 1, ("/silo/11.mkv", null)), // another season's
			Episode(season2, 1, ("/silo/21.mkv", Ticks(1300)), ("/silo/21b.mkv", null)),
			Episode(season2, 2, ("/media/x.mkv", null)),
			Episode(null, 0, ("/silo/s1.mkv", null)), // a special the server places in the season
			Episode(season2, 3, ("/silo/23.mkv", null), ("/silo/23.mkv", null)),
		};

		var files = SiloMarkers.Files(episodes, season2);

		Assert.Equal(["21", "21b", "23"], files.Select(x => x.FileId));
		Assert.Equal(Ticks(1300), files[0].RunTimeTicks); // the version's own length
		Assert.Equal(Ticks(1400), files[1].RunTimeTicks); // else the episode's
		Assert.Equal(files[0].EpisodeId, files[1].EpisodeId); // two versions, one episode
	}

	[Fact]
	public void TheWords_SayWhatHappened()
	{
		Assert.Equal("Saved to Silo for 1 episode", new SiloSaveResult(SiloMarkers.Intro, 1, 0, 0, 1, SiloSaveStop.None).Words);
		Assert.Equal("Silo already has an intro for every episode", new SiloSaveResult(SiloMarkers.Intro, 0, 4, 0, 4, SiloSaveStop.None).Words);
		Assert.Equal("Silo already has the credits for every episode", new SiloSaveResult(SiloMarkers.Credits, 0, 4, 0, 4, SiloSaveStop.None).Words);
		Assert.Equal("Saved to Silo for 3 of 12 episodes, then Silo stopped answering. It's still skipped on this PC.",
			new SiloSaveResult(SiloMarkers.Intro, 3, 0, 0, 12, SiloSaveStop.Busy).Words);
		Assert.Equal("Silo didn't let this profile save skips. It's still skipped on this PC.", new SiloSaveResult(SiloMarkers.Intro, 0, 0, 0, 3, SiloSaveStop.Refused).Words);
		Assert.Equal("Silo didn't take this skip for these episodes. It's still skipped on this PC.", new SiloSaveResult(SiloMarkers.Intro, 0, 0, 2, 2, SiloSaveStop.None).Words);
		Assert.All(new[] { SiloSaveStop.None, SiloSaveStop.Busy, SiloSaveStop.Failed, SiloSaveStop.Refused },
			stop => Assert.DoesNotContain("your server", new SiloSaveResult(SiloMarkers.Intro, 0, 0, 0, 0, stop).Words, StringComparison.OrdinalIgnoreCase));
	}

	// -- through the kept session (the real SiloSessions and SiloApi, a stand-in Silo) -------------------------------------------

	private sealed class StandIn : HttpMessageHandler
	{
		public readonly List<(string Method, string Path, string? Bearer, string? Profile, string Body)> Requests = [];
		public string Live = "access-1";

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			var bearer = request.Headers.Authorization?.Parameter;
			Requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, bearer, request.Headers.TryGetValues("X-Profile-Id", out var p) ? p.Single() : null, body));
			static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
			if (request.RequestUri.AbsolutePath == "/api/v2/auth/refresh")
			{
				Live = "access-2";
				return Json(HttpStatusCode.OK, """{"access_token":"access-2","refresh_token":"refresh-2","expires_in":900}""");
			}

			if (bearer != Live)
			{
				return Json(HttpStatusCode.Unauthorized, """{"type":"https://siloserver.org/docs/api/v2/problems/token_refresh_required","status":401}""");
			}

			return request.Method == HttpMethod.Put
				? Json(HttpStatusCode.OK, """{"file_id":"15","intro":{"start_seconds":3,"end_seconds":42,"source":"manual"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""")
				: Json(HttpStatusCode.OK, """{"file_id":"15","intro":{},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""");
		}
	}

	[Fact]
	public async Task ThroughTheKeptSession_TheProfileAndBearerGo_AndAWrite401IsRefreshedAndAskedOnce()
	{
		var silo = new StandIn();
		var sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		var layer = "http://silo.test:8296";
		var user = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000110");
		await sessions.KeepAsync(layer, user, new SiloKept { SiloUrl = "http://silo.test:8290", AccessToken = "access-1", RefreshToken = "refresh-1", ProfileId = "prof-main" }, null, remember: false);
		var key = HomeCache.FileKey(layer, user);
		var markers = new SiloMarkers(sessions);

		var read = await markers.ReadAsync(key, "15");
		Assert.NotNull(read);
		Assert.Equal(("GET", "/api/v2/markers/files/15", "access-1", "prof-main"), (silo.Requests[0].Method, silo.Requests[0].Path, silo.Requests[0].Bearer, silo.Requests[0].Profile));

		silo.Live = "access-x"; // Silo wants a refresh: the write's 401 was not carried out
		using var written = await sessions.PutAsync(key, "/api/v2/markers/files/15", new Dictionary<string, object> { ["intro"] = new Dictionary<string, double> { ["start_seconds"] = 3, ["end_seconds"] = 42 } });
		var puts = silo.Requests.Where(x => x.Method == "PUT").ToList();
		Assert.Equal(2, puts.Count);
		Assert.Equal(("access-2", "prof-main", """{"intro":{"start_seconds":3,"end_seconds":42}}"""), (puts[1].Bearer, puts[1].Profile, puts[1].Body));
		Assert.Equal("prof-main", sessions.ProfileIdOf(key));
		Assert.Null(sessions.ProfileIdOf("another"));
	}
}

/// <summary>
/// Nixie 1.10 (silo, B3): the player page's feed of Silo's markers: once per item and version (a quality restart asks nothing), the
/// version's file from the layer's path, handed to the backend as <c>set_markers</c>; nothing for a server that isn't Silo, a file with
/// no markers, or a backend that doesn't know the command; a slow read never holds the state handling up.
/// </summary>
public sealed class SiloMarkerFeedTests
{
	private const string Key = "silo-key";
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string Source = "0300000000000000000000000000000f";
	private readonly List<(string Command, JsonObject Args)> _sent = [];
	private readonly List<Guid> _itemReads = [];
	private int _markerReads;
	private bool _silo = true;
	private string _answer = """{"file_id":"15","intro":{"start_seconds":5,"end_seconds":35,"source":"manual"},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""";
	private TaskCompletionSource? _hold;
	private Exception? _refuse;
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private static readonly Guid SeasonId = Guid.Parse("5ea50000-0000-0000-0000-000000000001");

	private SiloMarkerFeed Feed()
	{
		var markers = new SiloMarkers(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
		{
			Has = key => _silo && key == Key,
			BudgetOf = _ => _budget,
			Get = (_, _, _) =>
			{
				Interlocked.Increment(ref _markerReads);
				return Task.FromResult(JsonDocument.Parse(_answer));
			},
		};
		return new SiloMarkerFeed(markers, Key, async id =>
		{
			_itemReads.Add(id);
			if (_hold is { } hold)
			{
				await hold.Task;
			}

			return new BaseItemDto
			{
				Id = id,
				SeasonId = SeasonId,
				ParentIndexNumber = 2,
				RunTimeTicks = TimeSpan.FromSeconds(1400).Ticks,
				MediaSources = [new MediaSourceInfo { Id = "03000000000000000000000000000010", Path = "/silo/16.mkv" }, new MediaSourceInfo { Id = Source, Path = "/silo/15.mkv" }],
			};
		}, (command, args) =>
		{
			if (_refuse is { } refuse)
			{
				throw refuse;
			}

			_sent.Add((command, args));
			return Task.CompletedTask;
		}, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
	}

	private static BridgeState State(string? item = Item, string? source = Source, string state = Bridge.States.Playing) =>
		new() { State = state, ItemId = item, MediaSourceId = source };

	[Fact]
	public async Task AnItemsVersion_IsReadOnce_AndHandedToTheBackend()
	{
		var feed = Feed();

		feed.OnState(State(state: Bridge.States.Opening));
		await feed.Pending;
		feed.OnState(State());
		feed.OnState(State(source: Source.ToUpperInvariant())); // the same version (a quality restart keeps it)
		await feed.Pending;

		Assert.Single(_itemReads);
		Assert.Equal(1, _markerReads);
		var (command, args) = Assert.Single(_sent);
		Assert.Equal(Bridge.Commands.SetMarkers, command);
		Assert.Equal($$"""{"itemId":"{{Item}}","mediaSourceId":"{{Source}}","markers":[{"type":"Intro","startTicks":{{TimeSpan.FromSeconds(5).Ticks}},"endTicks":{{TimeSpan.FromSeconds(35).Ticks}},"by":"manual"}]}""", args.ToJsonString());
		Assert.True(feed.MarkersOf(Item)!.Has(SiloMarkers.Intro));
		Assert.Equal("15", feed.MarkersOf(Item.ToUpperInvariant())!.FileId); // the version playing, not the first
		Assert.Equal((2, SeasonId), feed.SeasonOf(Item));
		Assert.Equal(1, _budget.ThisHour); // the layer's read of the item counts in the one budget (the stand-in's native reads don't)
	}

	[Fact]
	public async Task NotSilo_OrNoVersion_SendNothing_ButNoMarkersAreSaidToo()
	{
		_silo = false;
		var feed = Feed();
		feed.OnState(State());
		await feed.Pending;
		feed.OnState(State(source: null));
		feed.OnState(State(item: null));
		Assert.Empty(_sent);
		Assert.Equal(0, _markerReads);

		_silo = true;
		_answer = """{"file_id":"15","intro":{},"credits":{},"recap":{},"preview":{},"marker_segments":[]}""";
		feed = Feed();
		feed.OnState(State());
		await feed.Pending;
		// the review's Major 1: none is Silo's whole say for this version too (it takes back Silo segments an earlier set gave)
		var (command, args) = Assert.Single(_sent);
		Assert.Equal($$"""{"itemId":"{{Item}}","mediaSourceId":"{{Source}}","markers":[]}""", args.ToJsonString());
		Assert.NotNull(feed.MarkersOf(Item)); // known (none): no offer will guess
	}

	[Fact]
	public async Task ASlowRead_NeverHoldsTheStateUp_AndTheNextItemReadsItsOwn()
	{
		_hold = new TaskCompletionSource();
		var feed = Feed();
		var watch = System.Diagnostics.Stopwatch.StartNew();

		feed.OnState(State());
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
		Assert.Empty(_sent);

		_hold.SetResult();
		await feed.Pending;
		Assert.Single(_sent);

		feed.OnState(State(item: "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2"));
		await feed.Pending;
		Assert.Equal(2, _sent.Count);
	}

	[Fact]
	public async Task ABackendThatDoesntKnowTheCommand_IsSentNoMore()
	{
		_refuse = new BridgeCommandException(Bridge.Commands.SetMarkers, "unknown_cmd", null);
		var feed = Feed();
		feed.OnState(State());
		await feed.Pending;
		_refuse = null;
		feed.OnState(State(item: "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2"));
		await feed.Pending;

		Assert.Empty(_sent);
		Assert.Single(_itemReads);
	}
}
