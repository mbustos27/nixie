using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (silo routes): Silo's subtitle search as its contract says (getSubtitleProviderStatus, searchSubtitles, downloadSubtitle).
/// Capability first; the search may be asked again, the download never. Canned answers from the contract's schemas, with made-up names;
/// nothing here was seen live.
/// </summary>
public sealed class SiloSubtitleSearchTests
{
	private const string StatusPath = "/api/v2/subtitles/providers/status";
	private const string SearchPath = "/api/v2/subtitles/search";
	private const string DownloadPath = "/api/v2/subtitles/download";

	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloSubtitleSearchTests() => _client = new SiloClient(_log) { HomeSessionForTests = _silo };

	private const string Status = """{"schema_version": 1, "enabled": true, "providers": ["subfinder"], "revision": "r3", "state": "available", "allowed": true, "later": [1]}""";

	// SubtitleSearchResults: one result with every member, one with the required ones only
	private const string Found = """
		{"results": [
			{"id": "sub-91", "provider": "subfinder", "language": "pt-BR", "release_name": "The.Paper.Lantern.2019.1080p", "format": "srt", "score": 0.93, "downloads": 1204,
			 "hearing_impaired": true, "upload_date": "2024-03-02T10:00:00.000Z", "a_member_of_a_later_build": "x"},
			{"id": "sub-92", "provider": "subfinder", "language": "en", "release_name": "", "format": "ass", "score": 0.5, "downloads": 0, "hearing_impaired": false}],
		 "warnings": ["subfinder: 1 result left out"], "took_ms": 420}
		""";

	// SubtitleDownloadResult
	private const string Stored = """
		{"subtitle": {"id": "st-7", "media_file_id": "file-42", "provider": "subfinder", "language": "pt-BR", "format": "srt", "release_name": "The.Paper.Lantern.2019.1080p",
		 "score": 0.93, "hearing_impaired": true, "created_at": "2026-12-21T20:00:00.000Z", "timing": {"offset_ms": -250, "scale": 1.0},
		 "sync": {"subtitle_id": "st-7", "id": "job-1", "status": "pending", "trigger": "auto", "confidence": null, "created_at": "2026-12-21T20:00:00.000Z", "finished_at": null}}}
		""";

	private void Answer(string status, Func<HttpMethod, string, string?, FakeHomeSession.Reply>? rest = null) =>
		_silo.Answer = (method, path, body) => path == StatusPath ? new(200, status) : rest?.Invoke(method, path, body) ?? new(404, SiloRouteKit.Problem("not_found", 404));

	private static SiloSubtitleFound Chosen => new() { Id = "sub-91", Provider = "subfinder", Language = "pt-BR", ReleaseName = "The.Paper.Lantern.2019.1080p", Format = "srt", Score = 0.93, Downloads = 1204, HearingImpaired = true };

	[Fact]
	public async Task ASearch_SendsTheContractsBody_AndReadsEveryResult()
	{
		Answer(Status, (_, _, _) => new(200, Found));

		var found = await _client.SearchSubtitlesAsync("file-42", [" pt-BR ", "en", "EN", ""]);

		Assert.True(found.Ok);
		Assert.Equal(("POST", SearchPath, """{"media_file_id":"file-42","languages":["pt-BR","en"]}"""), _silo.Sent[^1]);
		Assert.Equal(2, found.Value!.Results.Count);
		var first = found.Value.Results[0];
		Assert.Equal(("sub-91", "subfinder", "pt-BR", "srt", 0.93, 1204L, true), (first.Id, first.Provider, first.Language, first.Format, first.Score, first.Downloads, first.HearingImpaired));
		Assert.Equal(new DateTimeOffset(2024, 3, 2, 10, 0, 0, TimeSpan.Zero), first.UploadDate);
		Assert.Null(found.Value.Results[1].UploadDate); // optional, missing
		Assert.Equal(["subfinder: 1 result left out"], found.Value.Warnings);
	}

	[Fact]
	public async Task ASearchWithNothingToSearch_IsNeverSent()
	{
		Answer(Status, (_, _, _) => new(200, Found));

		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.SearchSubtitlesAsync("", ["en"])).Outcome);
		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.SearchSubtitlesAsync("file-42", [" "])).Outcome);
		Assert.Empty(_silo.Sent);
		await _client.SearchSubtitlesAsync("file-42", [.. Enumerable.Range(0, 150).Select(i => $"x-lang{i}")]);
		Assert.Equal(SiloClient.SubtitleLanguagesMost, System.Text.Json.Nodes.JsonNode.Parse(_silo.Sent[^1].Body!)!["languages"]!.AsArray().Count);
	}

	[Theory]
	[InlineData("""{"schema_version": 1, "enabled": false, "providers": [], "revision": "r", "state": "available", "allowed": true}""", SiloRouteOutcome.NotOnServer, "not_enabled")]
	[InlineData("""{"schema_version": 1, "enabled": true, "providers": [], "revision": "r", "state": "not_configured", "allowed": true}""", SiloRouteOutcome.NotOnServer, "not_configured")]
	[InlineData("""{"schema_version": 1, "enabled": true, "providers": [], "revision": "r", "state": "available", "allowed": false}""", SiloRouteOutcome.NotAllowed, "available")]
	[InlineData("""{}""", SiloRouteOutcome.NotOnServer, "")]
	public async Task AServerThatDoesNotSearch_OrAProfileThatMayNot_IsToldApart_AndNothingMoreIsAsked(string status, SiloRouteOutcome outcome, string code)
	{
		Answer(status, (_, _, _) => new(200, Found));

		var can = await _client.SubtitleProvidersAsync();
		var found = await _client.SearchSubtitlesAsync("file-42", ["en"]);
		var stored = await _client.DownloadSubtitleAsync("file-42", Chosen);

		Assert.Equal((outcome, code), (can.Outcome, can.Code));
		Assert.NotNull(can.Value);
		Assert.True(can.Hide && found.Hide && stored.Hide);
		Assert.Equal((outcome, outcome), (found.Outcome, stored.Outcome));
		Assert.Equal(["GET " + StatusPath], _silo.Paths); // read once, kept, nothing else sent
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusalOfTheStatus_IsToldApart(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(status, retryAfter);

		SiloRouteKit.AssertRefused(await _client.SubtitleProvidersAsync(), status, retryAfter, outcome);
		Assert.Equal(outcome, (await _client.SearchSubtitlesAsync("file-42", ["en"])).Outcome); // a search is the status's outcome, with no search sent
		Assert.DoesNotContain(_silo.Sent, x => x.Path == SearchPath);
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusalOfASearchAndADownload_IsToldApart_A404IsTheFiles(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		Answer(Status, (_, _, _) => SiloRouteKit.Refusal(status, retryAfter));
		var expected = status == 404 ? SiloRouteOutcome.NotFound : outcome; // the capability said the route is there

		var found = await _client.SearchSubtitlesAsync("file-42", ["en"]);
		_silo.Budget.Ticks = () => _silo.Clock + 86_400_000; // the pause is over
		var stored = await _client.DownloadSubtitleAsync("file-42", Chosen);

		SiloRouteKit.AssertRefused(found, status, retryAfter, expected);
		SiloRouteKit.AssertRefused(stored, status, retryAfter, expected);
		Assert.False(found.Hide && status == 404); // a file Silo doesn't have hides nothing
	}

	[Fact]
	public async Task ASearchIsAskedOnceMoreAfterAShortPause_ADownloadNever()
	{
		var asked = 0;
		Answer(Status, (_, path, _) => path == SearchPath && ++asked == 1 ? new(429, "{}", TimeSpan.FromSeconds(2)) : path == SearchPath ? new(200, Found) : new(503, "{}", TimeSpan.FromSeconds(1)));

		Assert.True((await _client.SearchSubtitlesAsync("file-42", ["en"])).Ok);
		Assert.Equal(2, _silo.Sent.Count(x => x.Path == SearchPath));

		var stored = await _client.DownloadSubtitleAsync("file-42", Chosen);
		Assert.Equal(SiloRouteOutcome.Busy, stored.Outcome);
		Assert.Single(_silo.Sent, x => x.Path == DownloadPath); // sent once: a retry can't recover an uncertain answer
	}

	[Fact]
	public async Task ADownload_SendsTheChosenResultBackAsItCame_AndReadsTheStoredSubtitle()
	{
		Answer(Status, (_, _, _) => new(200, Stored));

		var stored = await _client.DownloadSubtitleAsync("file-42", Chosen);

		Assert.True(stored.Ok);
		Assert.Equal(("POST", DownloadPath,
			"""{"media_file_id":"file-42","provider":"subfinder","subtitle_id":"sub-91","language":"pt-BR","release_name":"The.Paper.Lantern.2019.1080p","score":0.93,"hearing_impaired":true}"""),
			_silo.Sent[^1]);
		Assert.Equal(("st-7", "file-42", "pt-BR", -250L, 1.0), (stored.Value!.Id, stored.Value.MediaFileId, stored.Value.Language, stored.Value.Timing.OffsetMs, stored.Value.Timing.Scale));
		Assert.Equal(("pending", "auto", (double?)null, (DateTimeOffset?)null), (stored.Value.Sync!.Status, stored.Value.Sync.Trigger, stored.Value.Sync.Confidence, stored.Value.Sync.FinishedAt));
	}

	[Theory]
	[InlineData("""{}""")] // no subtitle
	[InlineData("""{"subtitle": {"media_file_id": "file-42"}}""")] // no id
	[InlineData("""{"subtitle": "st-7"}""")]
	public async Task ADownloadsAnswerThatIsNotTheContracts_IsMalformed(string answer)
	{
		Answer(Status, (_, _, _) => new(200, answer));

		Assert.Equal(SiloRouteOutcome.Malformed, (await _client.DownloadSubtitleAsync("file-42", Chosen)).Outcome);
	}

	[Fact]
	public async Task AChoiceOutsideTheContractsBounds_IsNeverSent()
	{
		Answer(Status, (_, _, _) => new(200, Stored));

		foreach (var odd in new[] { Chosen with { Id = "" }, Chosen with { Provider = "" }, Chosen with { Provider = new string('p', 129) }, Chosen with { Language = "Brazilian Portuguese" },
			Chosen with { ReleaseName = new string('r', 4097) }, Chosen with { Score = double.NaN }, Chosen with { Language = null! } })
		{
			Assert.Equal(SiloRouteOutcome.Invalid, (await _client.DownloadSubtitleAsync("file-42", odd)).Outcome);
		}

		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.DownloadSubtitleAsync(" ", Chosen)).Outcome);
		Assert.Empty(_silo.Sent);
	}

	[Fact]
	public async Task NoSignIn_AsksNothing_AndTheLogNamesNoFileOrRelease()
	{
		var signedOut = new SiloClient(_log);
		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.SearchSubtitlesAsync("file-42", ["en"])).Outcome);
		Assert.Null(SiloSubtitleSearches.Of(signedOut));
		Assert.Same(_client, SiloSubtitleSearches.Of(_client));

		Answer(Status, (_, path, _) => path == SearchPath ? new(200, Found) : SiloRouteKit.Refusal(500));
		var found = await _client.SearchSubtitlesAsync("file-42", ["pt-BR"]);
		await _client.DownloadSubtitleAsync("file-42", Chosen);

		Assert.Contains(_log.Entries, x => x.Message.Contains("a subtitle's download: ServerFault (500", StringComparison.Ordinal));
		SiloRouteKit.AssertNothingOf(_log, "Paper.Lantern", "file-42", "sub-91", "subfinder");
		Assert.DoesNotContain("Lantern", found.ToString(), StringComparison.Ordinal);
	}

	// ---- the contract, when Silo's document is on this PC

	[Fact]
	public void Contract_TheStatus()
	{
		if (SiloSpec.Find("GET", StatusPath) is not { } operation)
		{
			return; // the document isn't here (CI): nothing to check
		}

		SiloSpecOperation.AssertMatches<SiloSubtitleProviders>(operation.Answer());
		Assert.Empty(operation.Names("query", requiredOnly: true));
	}

	[Fact]
	public void Contract_ASearch_IsAPostOfTheFileAndItsLanguages_ThatMayBeAskedAgain()
	{
		if (SiloSpec.Find("POST", SearchPath) is not { } operation)
		{
			return;
		}

		SiloSpecOperation.AssertMatches<SiloSubtitleSearchBody>(operation.Body, sent: true);
		Assert.Equal(SiloClient.SubtitleLanguagesMost, operation.Body.GetProperty("properties").GetProperty("languages").GetProperty("maxItems").GetInt32());
		Assert.Equal("natural_idempotent", operation.RetrySafety);
		var answer = operation.Answer();
		SiloSpecOperation.AssertMatches<SiloSubtitleSearch>(answer);
		SiloSpecOperation.AssertMatches<SiloSubtitleFound>(operation.Member(answer, "results"));
		Assert.Empty(SiloSpecOperation.Required(operation.Member(answer, "results")).Except(SiloSpecOperation.MembersOf<SiloSubtitleFound>()));
	}

	[Fact]
	public void Contract_ADownload_IsAPostOfTheChosenResult_SentOnce()
	{
		if (SiloSpec.Find("POST", DownloadPath) is not { } operation)
		{
			return;
		}

		SiloSpecOperation.AssertMatches<SiloSubtitleDownloadBody>(operation.Body, sent: true);
		Assert.Equal("non_retryable", operation.RetrySafety);
		var stored = operation.Member(operation.Answer(), "subtitle");
		SiloSpecOperation.AssertMatches<SiloStoredSubtitle>(stored);
		Assert.Empty(SiloSpecOperation.Required(stored).Except(SiloSpecOperation.MembersOf<SiloStoredSubtitle>()));
		SiloSpecOperation.AssertMatches<SiloSubtitleTiming>(operation.Member(stored, "timing"));
		SiloSpecOperation.AssertMatches<SiloSubtitleSync>(operation.Member(stored, "sync"));
	}
}
