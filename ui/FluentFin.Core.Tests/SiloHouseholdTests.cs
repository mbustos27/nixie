using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (silo routes): what plays on the signed-in account's devices, as Silo's contract says (listHouseholdSessions). Read only. A
/// profile Silo doesn't serve it to (expected: any but the account's primary one; not seen live) is a normal outcome, never an error.
/// Canned answers from the contract's schema, with made-up titles and names.
/// </summary>
public sealed class SiloHouseholdTests
{
	private const string Path = "/api/v2/profiles/household/sessions";

	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloHouseholdTests() => _client = new SiloClient(_log) { HomeSessionForTests = _silo };

	// PlaybackSession with every member of the contract (an episode on another device), and one with what Nixie reads at its "unknown" values
	private const string Sessions = """
		{"items": [
			{"id": "ps-1", "media_item_id": "episode-tvdb-900001-2-5", "media_file_id": "file-42", "requested_media_file_id": "file-42", "media_title": "The Long Tide", "media_type": "episode",
			 "series_title": "Harbor Lights", "season_number": 2, "episode_number": 5, "position_seconds": 1284.5, "file_duration": 2710, "is_paused": true,
			 "started_at": "2026-12-21T19:00:00.000Z", "updated_at": "2026-12-21T19:21:30.000Z", "profile_id": "p-kid", "profile_name": "Robin", "user_id": "acct-1", "username": "household-login",
			 "client_label": "Silo TV 3.2", "client_label_full": "Silo TV 3.2 (881)", "client_name": "Silo TV", "client_version": "3.2", "client_build": "881", "client_channel": "stable",
			 "client_ip": "192.0.2.44", "client_user_agent": "SiloTV/3.2 secret-agent", "has_playback_control": true, "is_jellyfin_client": false,
			 "poster_url": "/api/v2/artwork/abc?sig=poster-secret", "effective_play_method": "direct", "play_method": "direct", "audio_decision": "copy", "video_decision": "copy",
			 "audio_track_index": 0, "node_display_name": "", "reporting_node": "node-1", "requested_video_codec": "", "requested_video_resolution": "",
			 "routing_egress": "", "routing_egress_node_id": null, "routing_egress_node_name": "", "routing_execution": "", "routing_execution_node_id": null, "routing_execution_node_name": "",
			 "routing_workload": "", "source_audio_channels": 6, "source_audio_codec": "eac3", "source_audio_language": "en", "source_audio_layout": "5.1", "source_audio_title": "",
			 "source_bitrate_kbps": 8200, "source_container": "mkv", "source_video_codec": "hevc", "source_video_resolution": "1080p", "stream_bitrate_kbps": 8200,
			 "target_audio_channels": null, "target_audio_codec": "", "target_bitrate_kbps": null, "target_resolution": "", "target_video_codec": "", "tone_map_mode": "",
			 "transcode_audio": false, "transcode_hw_accel": "", "a_member_of_a_later_build": 1},
			{"id": "ps-2", "media_item_id": "", "media_file_id": "file-43", "media_title": "", "media_type": "", "series_title": "", "season_number": null, "episode_number": null,
			 "position_seconds": 0, "file_duration": null, "is_paused": false, "profile_id": null, "profile_name": "", "client_label": "", "client_name": "",
			 "has_playback_control": false, "poster_url": "", "effective_play_method": "", "is_jellyfin_client": true}],
		 "page": {"has_more": false}}
		""";

	[Fact]
	public async Task TheSessions_AreRead_WithWhatContinueHereNeeds()
	{
		_silo.Answer = (_, _, _) => new(200, Sessions);

		var read = await _client.HouseholdSessionsAsync();

		Assert.True(read.Ok);
		Assert.Equal(["GET " + Path], _silo.Paths);
		var playing = read.Value!.Items[0];
		Assert.Equal(("ps-1", "episode-tvdb-900001-2-5", "file-42", "episode", 2L, 5L, 1284.5, 2710L, true, "p-kid", true),
			(playing.Id, playing.MediaItemId, playing.MediaFileId, playing.MediaType, playing.SeasonNumber, playing.EpisodeNumber, playing.PositionSeconds, playing.FileDurationSeconds,
				playing.IsPaused, playing.ProfileId, playing.HasPlaybackControl));
		Assert.Equal(("The Long Tide", "Harbor Lights", "Robin", "Silo TV 3.2", "Silo TV", "direct"),
			(playing.MediaTitle, playing.SeriesTitle, playing.ProfileName, playing.ClientLabel, playing.ClientName, playing.EffectivePlayMethod));
		Assert.Equal(new DateTimeOffset(2026, 12, 21, 19, 21, 30, TimeSpan.Zero), playing.UpdatedAt);
		var unknown = read.Value.Items[1];
		Assert.Equal(("", (long?)null, (long?)null, (string?)null, (DateTimeOffset?)null, true), (unknown.MediaItemId, unknown.SeasonNumber, unknown.FileDurationSeconds, unknown.ProfileId, unknown.UpdatedAt, unknown.IsJellyfinClient));
		Assert.Null(read.Value.Page!.Next);
	}

	[Fact]
	public async Task NothingPlaying_IsAnEmptyList_NotAFailure()
	{
		_silo.Answer = (_, _, _) => new(200, """{"items": []}""");

		var read = await _client.HouseholdSessionsAsync();

		Assert.True(read.Ok);
		Assert.Empty(read.Value!.Items);
		Assert.Null(read.Value.Page);
	}

	[Fact]
	public async Task AProfileSiloDoesNotServeItTo_IsANormalOutcome_TheRowHidesItself()
	{
		_silo.Answer = (_, _, _) => new(403, SiloRouteKit.Problem("permission_denied", 403));

		var read = await _client.HouseholdSessionsAsync();

		Assert.Equal((SiloRouteOutcome.NotAllowed, 403, "permission_denied", true), (read.Outcome, read.Status, read.Code, read.Hide));
		Assert.Single(_silo.Sent); // not asked again
		Assert.DoesNotContain(_log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning); // said at the log's normal level
		Assert.Contains(_log.Entries, x => x.Message.Contains("the household's sessions: NotAllowed (403 permission_denied)", StringComparison.Ordinal));
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusal_IsToldApart_AServerWithoutTheRouteHidesTheRow(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(status, retryAfter);

		SiloRouteKit.AssertRefused(await _client.HouseholdSessionsAsync(), status, retryAfter, outcome);
	}

	[Fact]
	public async Task WhileTheAccountIsPaused_ItIsNotAsked()
	{
		_silo.Budget.HoldFor(TimeSpan.FromSeconds(3)); // a row a page can do without waits for nothing
		_silo.Answer = (_, _, _) => new(200, Sessions);

		var read = await _client.HouseholdSessionsAsync();

		Assert.Equal(SiloRouteOutcome.Busy, read.Outcome);
		Assert.NotNull(read.RetryAfter);
		Assert.Empty(_silo.Sent);
	}

	[Theory]
	[InlineData("""{"items": {}}""")]
	[InlineData("""{"items": [{"id": "ps-1", "is_paused": "no"}]}""")]
	public async Task AnAnswerThatIsNotTheContracts_IsMalformed(string answer)
	{
		_silo.Answer = (_, _, _) => new(200, answer);

		Assert.Equal(SiloRouteOutcome.Malformed, (await _client.HouseholdSessionsAsync()).Outcome);
	}

	[Fact]
	public async Task NoSignIn_AsksNothing_AndNothingOfASessionIsLoggedOrKeptThatNothingShows()
	{
		var signedOut = new SiloClient(_log);
		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.HouseholdSessionsAsync()).Outcome);
		Assert.Null(SiloHousehold.Of(signedOut));
		Assert.Same(_client, SiloHousehold.Of(_client));

		_silo.Answer = (_, _, _) => new(200, Sessions);
		var read = await _client.HouseholdSessionsAsync();

		SiloRouteKit.AssertNothingOf(_log, "Harbor", "Long Tide", "Robin", "192.0.2.44", "secret-agent", "household-login", "poster-secret", "ps-1");
		Assert.DoesNotContain("Robin", $"{read} {read.Value} {read.Value!.Items[0]}", StringComparison.Ordinal);
		// the address, the user agent and the login name are not read at all
		Assert.DoesNotContain(SiloSpecOperation.MembersOf<SiloHouseholdSession>(), x => x is "client_ip" or "client_user_agent" or "username" or "user_id");
	}

	// ---- the contract, when Silo's document is on this PC

	[Fact]
	public void Contract_TheSessions_AreAGetAnyProfileMaySend_AndEveryMemberReadIsTheContracts()
	{
		if (SiloSpec.Find("GET", Path) is not { } operation)
		{
			return; // the document isn't here (CI): nothing to check
		}

		Assert.Empty(operation.Names("query"));
		Assert.Empty(operation.Names("header", requiredOnly: true)); // X-Profile-Id is optional here
		Assert.Contains("403", operation.Statuses);
		Assert.Equal("profile_scoped", operation.Class);
		var answer = operation.Answer();
		SiloSpecOperation.AssertMatches<SiloHouseholdSessions>(answer);
		SiloSpecOperation.AssertMatches<SiloHouseholdSession>(operation.Member(answer, "items"));
		SiloSpecOperation.AssertMatches<SiloPage>(operation.Member(answer, "page"));
	}
}
