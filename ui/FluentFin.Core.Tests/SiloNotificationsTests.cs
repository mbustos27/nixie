using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (silo routes): the profile's notification inbox on Silo as its contract says (getNotificationCapabilities, syncNotifications,
/// listNotifications, getNotificationUnreadCount, markNotificationRead, markNotificationsRead, muteNotificationSeries,
/// unmuteNotificationSeries). Capability first. Canned answers from the contract's schemas, with made-up titles; the values of <c>type</c>
/// and the keys of <c>reason_flags</c> are in no contract, so the ones here are invented. Nothing here was seen live.
/// </summary>
public sealed class SiloNotificationsTests
{
	private const string CapabilitiesPath = "/api/v2/notifications/capabilities";

	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloNotificationsTests() => _client = new SiloClient(_log) { HomeSessionForTests = _silo };

	private static Guid Show(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	// NotificationCapabilities, every required member (the channels Nixie doesn't read among them)
	private static string Capabilities(string state = "available", bool allowed = true, bool inApp = true, bool mute = true) => $$"""
		{"allowed": {{(allowed ? "true" : "false")}}, "state": "{{state}}", "revision": "r5", "in_app": {"enabled": {{(inApp ? "true" : "false")}} },

		 "series": {"available": true, "mute": {{(mute ? "true" : "false")}}, "bulk_mute": true},
		 "android_push": {"available": false, "provider": "", "supported_modes": []}, "apple_push": {"available": false, "provider": "", "supported_modes": []},
		 "discord": {"available": false, "digest_hour": 9, "modes": []}, "email": {"available": false, "digest_hour": 9, "modes": []},
		 "plugin_destinations": {"available": false, "max_per_profile": 0}, "web_push": {"available": false}, "webhooks": {"available": false, "max_per_profile": 0, "supported_types": []} }
		""";

	// NotificationItem: one with every member, one with the required ones only
	private const string Items = """
		[{"id": "n-2", "type": "new_episode", "created_at": "2026-12-21T19:30:00.000Z", "read_at": null, "profile_id": "p-main", "reason_flags": {"following": true, "a_later_reason": [1]},
		  "series_id": "series-tvdb-900001", "series_title": "Harbor Lights", "episode_id": "episode-tvdb-900001-2-5", "season_number": 2, "episode_number": 5, "episode_title": "The Long Tide",
		  "library_id": "3", "poster_path": "/posters/abc.jpg", "poster_url": "/api/v2/artwork/abc?sig=poster-secret", "poster_thumbhash": "3OcRJYB4d3h/iIeHeEh3eIhw", "a_member_of_a_later_build": 1},
		 {"id": "n-1", "type": "a_type_of_a_later_build", "created_at": "2026-12-20T08:00:00.000Z", "read_at": "2026-12-20T09:00:00.000Z", "profile_id": "p-main", "reason_flags": {}}]
		""";

	private void Answer(Func<HttpMethod, string, string?, FakeHomeSession.Reply>? rest = null, string? capabilities = null) =>
		_silo.Answer = (method, path, body) => path == CapabilitiesPath ? new(200, capabilities ?? Capabilities()) : rest?.Invoke(method, path, body) ?? new(404, SiloRouteKit.Problem("not_found", 404));

	// ---- the capability

	[Theory]
	[InlineData("available", true, true, SiloRouteOutcome.Ok, null)]
	[InlineData("available", true, false, SiloRouteOutcome.NotOnServer, "no_inbox")]
	[InlineData("disabled", true, true, SiloRouteOutcome.NotOnServer, "disabled")]
	[InlineData("not_configured", true, true, SiloRouteOutcome.NotOnServer, "not_configured")]
	[InlineData("unsupported", true, true, SiloRouteOutcome.NotOnServer, "unsupported")]
	[InlineData("available", false, true, SiloRouteOutcome.NotAllowed, "available")]
	public async Task TheBellShows_OnlyWhereTheInboxIsOnAndThisProfilesToUse(string state, bool allowed, bool inApp, SiloRouteOutcome outcome, string? code)
	{
		Answer((_, path, _) => path.Contains("/sync", StringComparison.Ordinal) ? new(200, $$"""{"initial_snapshot": true, "items": {{Items}}, "sync_cursor": "c1", "unread_count": 1}""")
			: path.EndsWith("/unread-count", StringComparison.Ordinal) ? new(200, """{"count": 1}""")
			: new(204), Capabilities(state, allowed, inApp));

		var can = await _client.NotificationCapabilitiesAsync();
		var sync = await _client.SyncNotificationsAsync();
		var count = await _client.UnreadNotificationsAsync();
		var read = await _client.MarkNotificationReadAsync("n-2");

		Assert.Equal((outcome, code), (can.Outcome, can.Code));
		Assert.NotNull(can.Value);
		Assert.Equal(outcome != SiloRouteOutcome.Ok, can.Hide);
		Assert.Equal((outcome, outcome, outcome), (sync.Outcome, count.Outcome, read.Outcome));
		Assert.Equal(outcome == SiloRouteOutcome.Ok ? 4 : 1, _silo.Sent.Count); // the capability once; nothing more of a server without an inbox
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusalOfTheCapability_IsToldApart_AndIsEveryCallsOutcome(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(status, retryAfter);

		SiloRouteKit.AssertRefused(await _client.NotificationCapabilitiesAsync(), status, retryAfter, outcome);
		Assert.Equal(outcome, (await _client.ListNotificationsAsync()).Outcome);
		Assert.Equal(outcome, (await _client.MuteSeriesNotificationsAsync("series-tvdb-900001", true)).Outcome);
		Assert.All(_silo.Paths, x => Assert.Equal("GET " + CapabilitiesPath, x));
	}

	// ---- the inbox

	[Fact]
	public async Task ASync_ReadsThePage_ItsCursors_AndTheUnreadCount()
	{
		Answer((_, _, _) => new(200, $$"""{"initial_snapshot": false, "items": {{Items}}, "sync_cursor": "sync-2", "unread_count": 1, "page": {"has_more": true, "next_cursor": "page/2="}, "later": 1}"""));

		var sync = await _client.SyncNotificationsAsync("sync 1", limit: 500);

		Assert.True(sync.Ok);
		Assert.Equal("GET /api/v2/notifications/sync?limit=200&cursor=sync%201", _silo.Paths[^1]); // the contract's most, the cursor escaped
		Assert.Equal((false, "sync-2", 1L, "page/2="), (sync.Value!.InitialSnapshot, sync.Value.SyncCursor, sync.Value.UnreadCount, sync.Value.Page!.Next));
		var episode = sync.Value.Items[0];
		Assert.Equal(("n-2", "new_episode", true, "series-tvdb-900001", "episode-tvdb-900001-2-5", 2L, 5L, "3"),
			(episode.Id, episode.Type, episode.Unread, episode.SeriesId, episode.EpisodeId, episode.SeasonNumber, episode.EpisodeNumber, episode.LibraryId));
		Assert.Equal(new DateTimeOffset(2026, 12, 21, 19, 30, 0, TimeSpan.Zero), episode.CreatedAt);
		Assert.Equal(["following", "a_later_reason"], episode.ReasonFlags.Keys); // kept as sent: a key Nixie doesn't know is ignored by whoever reads them
		Assert.True(episode.ReasonFlags["following"].GetBoolean()); // readable after the answer is let go
		var other = sync.Value.Items[1];
		Assert.Equal(("a_type_of_a_later_build", false, (string?)null, (long?)null, 0), (other.Type, other.Unread, other.SeriesTitle, other.EpisodeNumber, other.ReasonFlags.Count));
	}

	[Fact]
	public async Task AFirstSync_NamesNoCursor_AndALastPageHasNoNext()
	{
		Answer((_, _, _) => new(200, """{"initial_snapshot": true, "items": [], "sync_cursor": "sync-1", "unread_count": 0}"""));

		var sync = await _client.SyncNotificationsAsync();

		Assert.Equal("GET /api/v2/notifications/sync?limit=50", _silo.Paths[^1]);
		Assert.Equal((true, 0, (SiloPage?)null), (sync.Value!.InitialSnapshot, sync.Value.Items.Count, sync.Value.Page));
		Assert.Null(new SiloPage { HasMore = false, NextCursor = "c" }.Next);
		Assert.Null(new SiloPage { HasMore = true }.Next);
	}

	[Fact]
	public async Task TheList_AsksForAllOrTheUnread_AndCarriesTheCutoffMarkAllReadSendsBack()
	{
		Answer((method, path, _) => method == HttpMethod.Get ? new(200, $$"""{"items": {{Items}}, "read_cutoff": "cut-77", "page": {"has_more": false} }""") : new(204));

		var list = await _client.ListNotificationsAsync(unreadOnly: true, limit: 0);
		await _client.ListNotificationsAsync(cursor: "c2");
		var marked = await _client.MarkNotificationsReadAsync(list.Value!.ReadCutoff);

		Assert.Equal(["GET /api/v2/notifications?limit=1&status=unread", "GET /api/v2/notifications?limit=50&cursor=c2"], _silo.Paths[1..3]);
		Assert.Equal(2, list.Value.Items.Count);
		Assert.True(marked.Ok);
		Assert.Equal(("POST", "/api/v2/notifications/read-all", """{"through":"cut-77"}"""), _silo.Sent[^1]);
		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.MarkNotificationsReadAsync(" ")).Outcome);
		Assert.Equal(4, _silo.Sent.Count); // no cutoff: nothing sent
	}

	[Fact]
	public async Task TheUnreadCount_IsTheBadgesNumber_AndAnAnswerWithoutOneIsMalformed()
	{
		Answer((_, _, _) => new(200, """{"count": 7, "later": true}"""));
		Assert.Equal((SiloRouteOutcome.Ok, 7L), ((await _client.UnreadNotificationsAsync()).Outcome, (await _client.UnreadNotificationsAsync()).Value));
		Assert.Equal("GET /api/v2/notifications/unread-count", _silo.Paths[^1]);

		foreach (var odd in new[] { """{}""", """{"count": -1}""", """{"count": "many"}""" })
		{
			Answer((_, _, _) => new(200, odd));
			Assert.Equal(SiloRouteOutcome.Malformed, (await _client.UnreadNotificationsAsync()).Outcome);
		}
	}

	[Fact]
	public async Task MarkingOneRead_IsAPostToItsId_AndOneTheInboxDoesNotHaveIsNotFound()
	{
		Answer((_, path, _) => path.Contains("n%2F2", StringComparison.Ordinal) ? new(204) : SiloRouteKit.Refusal(404));

		Assert.True((await _client.MarkNotificationReadAsync("n/2")).Ok);
		Assert.Equal(("POST", "/api/v2/notifications/n%2F2/read", (string?)null), _silo.Sent[^1]);
		var gone = await _client.MarkNotificationReadAsync("n-404");
		Assert.Equal((SiloRouteOutcome.NotFound, false), (gone.Outcome, gone.Hide)); // the bell stays
		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.MarkNotificationReadAsync("")).Outcome);
	}

	// ---- a show's mute

	[Fact]
	public async Task AMuteIsAPut_AnUnmuteADelete_ToTheShowsSiloId()
	{
		Answer((_, _, _) => new(204));

		Assert.True((await _client.MuteSeriesNotificationsAsync(Show("series-tvdb-900001"), muted: true)).Ok);
		Assert.True((await _client.MuteSeriesNotificationsAsync("series-tvdb-900001", muted: false)).Ok);

		Assert.Equal(["PUT /api/v2/notifications/series/series-tvdb-900001/mute", "DELETE /api/v2/notifications/series/series-tvdb-900001/mute"], _silo.Paths[1..]);
		Assert.All(_silo.Sent, x => Assert.Null(x.Body));
	}

	[Fact]
	public async Task AMute_WhereOneShowCantBeMuted_OrOfAShowWithNoSiloId_IsNeverSent()
	{
		Answer((_, _, _) => new(204), Capabilities(mute: false));

		var notOffered = await _client.MuteSeriesNotificationsAsync("series-tvdb-900001", true);
		var unknown = await _client.MuteSeriesNotificationsAsync(Guid.NewGuid(), true);

		Assert.Equal((SiloRouteOutcome.NotOnServer, "not_offered"), (notOffered.Outcome, notOffered.Code));
		Assert.Equal((SiloRouteOutcome.NotFound, "no_silo_id"), (unknown.Outcome, unknown.Code));
		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.MuteSeriesNotificationsAsync("", true)).Outcome);
		Assert.Equal(["GET " + CapabilitiesPath], _silo.Paths);
	}

	// ---- the refusals of each call

	public static TheoryData<string> Calls => new() { "sync", "list", "count", "read", "read-all", "mute", "unmute" };

	private Task<SiloRouteOutcome> Call(string call) => call switch
	{
		"sync" => Outcome(_client.SyncNotificationsAsync()),
		"list" => Outcome(_client.ListNotificationsAsync()),
		"count" => Outcome(_client.UnreadNotificationsAsync()),
		"read" => Outcome(_client.MarkNotificationReadAsync("n-2")),
		"read-all" => Outcome(_client.MarkNotificationsReadAsync("cut-77")),
		"mute" => Outcome(_client.MuteSeriesNotificationsAsync("series-tvdb-900001", true)),
		_ => Outcome(_client.MuteSeriesNotificationsAsync("series-tvdb-900001", false)),
	};

	private static async Task<SiloRouteOutcome> Outcome<T>(Task<SiloRouteResult<T>> call) => (await call).Outcome;

	[Theory]
	[MemberData(nameof(Calls))]
	public async Task EveryCall_TellsEveryRefusalApart(string call)
	{
		var named = call is "read" or "mute" or "unmute";
		foreach (var (status, retryAfter, outcome) in SiloRouteKit.Refusals.Select(x => ((int)x[0], (int?)x[1], (SiloRouteOutcome)x[2])))
		{
			_silo.Budget.Ticks = () => _silo.Clock + 86_400_000L * status; // an earlier pause is over
			Answer((_, _, _) => SiloRouteKit.Refusal(status, retryAfter));

			Assert.Equal(status == 404 && named ? SiloRouteOutcome.NotFound : outcome, await Call(call));
		}
	}

	[Theory]
	[MemberData(nameof(Calls))]
	public async Task EveryCall_IsAskedOnceMoreAfterAShortPause(string call)
	{
		var asked = 0;
		Answer((_, _, _) => ++asked == 1 ? new(429, "{}", TimeSpan.FromSeconds(2)) : new(200, call switch
		{
			"sync" => """{"initial_snapshot": true, "items": [], "sync_cursor": "c", "unread_count": 0}""",
			"list" => """{"items": [], "read_cutoff": "c"}""",
			"count" => """{"count": 0}""",
			_ => "{}",
		}));

		Assert.Equal(SiloRouteOutcome.Ok, await Call(call));
		Assert.Equal(3, _silo.Sent.Count); // the capability, the call, the call again: each is a read or natural_idempotent in the contract
	}

	[Fact]
	public async Task NoSignIn_AsksNothing_AndTheLogNamesNoTitleOrShow()
	{
		var signedOut = new SiloClient(_log);
		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.SyncNotificationsAsync()).Outcome);
		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.MuteSeriesNotificationsAsync(Show("series-tvdb-900001"), true)).Outcome);
		Assert.Null(SiloNotifications.Of(signedOut));
		Assert.Same(_client, SiloNotifications.Of(_client));

		Answer((method, path, _) => method == HttpMethod.Get ? new(200, $$"""{"initial_snapshot": true, "items": {{Items}}, "sync_cursor": "c1", "unread_count": 1}""") : SiloRouteKit.Refusal(500));
		var sync = await _client.SyncNotificationsAsync();
		await _client.MuteSeriesNotificationsAsync("series-tvdb-900001", true);
		await _client.MarkNotificationReadAsync("n-2");

		Assert.Contains(_log.Entries, x => x.Message.Contains("a show's notifications' mute: ServerFault (500", StringComparison.Ordinal));
		SiloRouteKit.AssertNothingOf(_log, "Harbor", "Long Tide", "series-tvdb", "n-2", "poster-secret", "p-main");
		Assert.DoesNotContain("Harbor", $"{sync} {sync.Value} {sync.Value!.Items[0]}", StringComparison.Ordinal);
	}

	// ---- the contract, when Silo's document is on this PC

	[Fact]
	public void Contract_TheCapabilities()
	{
		if (SiloSpec.Find("GET", CapabilitiesPath) is not { } operation)
		{
			return; // the document isn't here (CI): nothing to check
		}

		var answer = operation.Answer();
		SiloSpecOperation.AssertMatches<SiloNotificationCapabilities>(answer);
		SiloSpecOperation.AssertMatches<SiloNotificationInApp>(operation.Member(answer, "in_app"));
		SiloSpecOperation.AssertMatches<SiloNotificationSeries>(operation.Member(answer, "series"));
	}

	[Fact]
	public void Contract_TheSyncAndTheList_AreGetsWithALimitAndACursor()
	{
		if (SiloSpec.Find("GET", "/api/v2/notifications/sync") is not { } sync || SiloSpec.Find("GET", "/api/v2/notifications") is not { } list)
		{
			return;
		}

		Assert.Equal(["cursor", "limit"], sync.Names("query").Order(StringComparer.Ordinal));
		Assert.Equal(["cursor", "limit", "status"], list.Names("query").Order(StringComparer.Ordinal));
		Assert.Empty(sync.Names("query", requiredOnly: true));
		Assert.Equal(["all", "unread"], list.EnumOfQuery("status").Order(StringComparer.Ordinal));
		SiloSpecOperation.AssertMatches<SiloNotificationSync>(sync.Answer());
		Assert.Equal(SiloSpecOperation.Properties(sync.Answer()).Order(StringComparer.Ordinal), SiloSpecOperation.MembersOf<SiloNotificationSync>().Order(StringComparer.Ordinal));
		SiloSpecOperation.AssertMatches<SiloNotificationList>(list.Answer());
		var item = sync.Member(sync.Answer(), "items");
		SiloSpecOperation.AssertMatches<SiloNotification>(item);
		Assert.Equal(SiloSpecOperation.Properties(item).Order(StringComparer.Ordinal), SiloSpecOperation.MembersOf<SiloNotification>().Order(StringComparer.Ordinal)); // every member is read
		SiloSpecOperation.AssertMatches<SiloPage>(sync.Member(sync.Answer(), "page"));
	}

	[Fact]
	public void Contract_TheCountAndTheWrites()
	{
		if (SiloSpec.Find("GET", "/api/v2/notifications/unread-count") is not { } count || SiloSpec.Find("POST", "/api/v2/notifications/{id}/read") is not { } read
			|| SiloSpec.Find("POST", "/api/v2/notifications/read-all") is not { } readAll || SiloSpec.Find("PUT", "/api/v2/notifications/series/{series_id}/mute") is not { } mute
			|| SiloSpec.Find("DELETE", "/api/v2/notifications/series/{series_id}/mute") is not { } unmute)
		{
			return;
		}

		Assert.Equal(["count"], SiloSpecOperation.Required(count.Answer()));
		Assert.False(read.HasBody);
		Assert.Equal(["id"], read.Names("path"));
		SiloSpecOperation.AssertMatches<SiloNotificationReadAllBody>(readAll.Body, sent: true);
		Assert.False(mute.HasBody || unmute.HasBody);
		Assert.Equal(["series_id"], mute.Names("path"));
		foreach (var write in new[] { read, readAll, mute, unmute })
		{
			Assert.Equal("natural_idempotent", write.RetrySafety); // so each may be asked once more
			Assert.Contains("204", write.Statuses);
		}
	}
}
