using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;
using static FluentFin.Core.Tests.SiloPlaybackFake;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.25.3: a short play keeps its place on Silo (<see cref="SiloShortPlay"/>; Nixie TV's cases). The fake drops a spot under its share
/// of the title as the QA server does, and answers "success" for a write it dropped.
/// </summary>
public sealed class SiloShortPlayTests
{
	private DateTimeOffset _now = DateTimeOffset.Parse("2027-01-01T20:00:00Z", CultureInfo.InvariantCulture);
	private readonly SiloPlaybackFake _fake = new() { MinResume = 0.1 }; // 132 s
	private readonly CoreListLogger<SiloPlays> _log = new();
	private readonly List<string> _told = [];
	private readonly SiloPlays _plays;
	private Action? _whileWaiting;
	private TaskCompletionSource? _held;

	public SiloShortPlayTests()
	{
		_fake.Now = () => _now;
		var playback = new SiloPlayback(new SiloApiTransport(new SiloApi(new HttpClient(_fake), Base), "token", Profile))
		{
			Now = () => _now,
			Delay = (wait, _) =>
			{
				_now += wait;
				_whileWaiting?.Invoke();
				return _held?.Task ?? Task.CompletedTask;
			},
		};
		playback.Stopped += (_, e) =>
		{
			lock (_told)
			{
				_told.Add(e.ContentId);
			}
		};
		_plays = new SiloPlays(playback, "1.25.3", _log) { Now = () => _now, PlaceWait = TimeSpan.FromSeconds(30) };
	}

	private async Task<SiloPlaySession> OpenAsync(double start = 0) => (await _plays.PlayInfoAsync(Item, new SiloPlayOptions { StartSeconds = start })).Session!;

	private async Task WatchAsync(SiloPlaySession session, double from, double to)
	{
		for (var at = from; at < to;)
		{
			var step = Math.Min(10, to - at);
			_now += TimeSpan.FromSeconds(step);
			at += step;
			await _plays.ProgressAsync(session.SessionId, at, paused: false);
		}
	}

	private void Holds(double position, TimeSpan ago, bool completed = false) => _fake.Held = new(position, Length, completed, _now - ago);

	private List<string> Places => [.. _log.Entries.Select(x => x.Message).Where(x => x.StartsWith("[silo] the place: ", StringComparison.Ordinal)).Select(x => x["[silo] the place: ".Length..])];

	[Fact]
	public async Task AMinuteOfATitleSiloDrops_KeepsItsPlace_BeforeTheStopIsTold()
	{
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		await _plays.StopAsync(session.SessionId, 60);

		Assert.Equal(60, _fake.Held?.Position);
		var write = Assert.Single(_fake.Syncs);
		Assert.Equal(0, write["duration_ms"]!.GetValue<long>()); // no length: the limit isn't applied
		Assert.Equal("2027-01-01T20:01:00.000Z", write["updated_at"]!.GetValue<string>()); // the play's end
		Assert.False(write.ContainsKey("force_overwrite"));
		Assert.Equal([Content], _told); // once: the place was there when the rows read the title
		Assert.Equal(["written by Nixie"], Places);
	}

	[Fact]
	public async Task APlaceSiloKept_IsNotWrittenAgain()
	{
		var session = await OpenAsync();
		await WatchAsync(session, 0, 150);
		await _plays.StopAsync(session.SessionId, 150);
		Assert.Equal(150, _fake.Held?.Position);
		Assert.Empty(_fake.Syncs);
		Assert.Equal(["kept by Silo"], Places);
	}

	[Fact]
	public async Task AnOlderSpot_GivesWay_OneLeftEarlierInThisPlayToo()
	{
		Holds(400, TimeSpan.FromDays(1));
		var first = await OpenAsync();
		await WatchAsync(first, 0, 60);
		await _plays.StopAsync(first.SessionId, 60);
		Assert.Equal(60, _fake.Held?.Position);

		var second = await OpenAsync(300);
		await WatchAsync(second, 300, 320);
		await _plays.ProgressAsync(second.SessionId, 0, paused: false); // back to the start in the player
		Assert.Equal(320, _fake.Held?.Position);
		_now += TimeSpan.FromSeconds(20);
		await _plays.StopAsync(second.SessionId, 20);
		Assert.Equal(20, _fake.Held?.Position);
	}

	[Fact]
	public async Task ASpotOfAnotherDevice_DuringThePlay_Stays()
	{
		var session = await OpenAsync();
		await WatchAsync(session, 0, 40);
		Holds(300, TimeSpan.Zero);
		_now += TimeSpan.FromSeconds(10);
		await _plays.StopAsync(session.SessionId, 50);
		Assert.Equal(300, _fake.Held?.Position);
		Assert.Empty(_fake.Syncs);
		Assert.Equal(["not needed, Silo has something newer"], Places);
	}

	[Fact]
	public async Task AWatchedTitle_GetsItsSpot_AndStaysWatched()
	{
		Holds(0, TimeSpan.FromDays(1), completed: true);
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		await _plays.StopAsync(session.SessionId, 60);
		Assert.Equal((60, true), (_fake.Held!.Position, _fake.Held.Completed));
	}

	[Fact]
	public async Task UnderThirtySeconds_AsksNothing_AJumpAndAPauseDontCount()
	{
		var session = await OpenAsync();
		await WatchAsync(session, 0, 20);
		await _plays.ProgressAsync(session.SessionId, 90, paused: true);
		_now += TimeSpan.FromMinutes(1);
		await _plays.StopAsync(session.SessionId, 90);
		Assert.Null(_fake.Held);
		Assert.Empty(_fake.To("GET", "/api/v2/progress"));
		Assert.Equal(["not needed, 20 s watched"], Places);
	}

	[Theory]
	[InlineData("episode", 1220, 1255, "in the credits")] // from 1250
	[InlineData("trailer", 0, 60, "no film or episode")]
	public async Task InTheCredits_OrNoFilmOrEpisode_WritesNothing(string type, double from, double to, string why)
	{
		_fake.MinResume = 2; // Silo keeps nothing at all
		_fake.Type = type;
		var session = await OpenAsync(from);
		await WatchAsync(session, from, to);
		await _plays.StopAsync(session.SessionId, to);
		Assert.Empty(_fake.Syncs);
		Assert.Equal(["not needed, " + why], Places);
	}

	[Fact]
	public async Task AFailure_IsTriedOnceMore_ThenLeft_AndTheStopStands()
	{
		_fake.SyncFailures.Enqueue(HttpStatusCode.InternalServerError);
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		await _plays.StopAsync(session.SessionId, 60);
		await _plays.PlacesSettled;
		Assert.Equal(60, _fake.Held?.Position);

		_fake.Held = null;
		_fake.Syncs.Clear();
		_fake.HeldFailures.Enqueue(HttpStatusCode.InternalServerError);
		_fake.HeldFailures.Enqueue(HttpStatusCode.InternalServerError);
		var again = await OpenAsync();
		await WatchAsync(again, 0, 60);
		Assert.Equal("stopped", (await _plays.StopAsync(again.SessionId, 60))!.Outcome);
		await _plays.PlacesSettled;
		Assert.Empty(_fake.Syncs); // an unread state writes nothing
		Assert.Empty(_plays.Open);
	}

	[Fact]
	public async Task RemovedFromContinueWatching_BeforeTheSecondTry_StaysRemoved()
	{
		Holds(300, TimeSpan.FromDays(1));
		_fake.SyncFailures.Enqueue(HttpStatusCode.InternalServerError);
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		_whileWaiting = () => _fake.Held = new(0, 0, false, _now);
		await _plays.StopAsync(session.SessionId, 60);
		await _plays.PlacesSettled;
		Assert.Equal(0, _fake.Held?.Position);
		Assert.Empty(_fake.Syncs);
	}

	[Fact]
	public async Task APlaceWaitingToBeTriedAgain_HoldsUpNoClose_AndIsKeptAllTheSame()
	{
		_fake.SyncFailures.Enqueue(HttpStatusCode.InternalServerError);
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		_held = new(TaskCreationOptions.RunContinuationsAsynchronously);
		await _plays.StopAllAsync().WaitAsync(TimeSpan.FromSeconds(10)); // the stop too: PlaceWait is 30 s here
		Assert.True(_plays.Places.IsCompleted);
		Assert.Empty(_fake.Syncs);
		_held.SetResult();
		await _plays.PlacesSettled.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(60, _fake.Held?.Position);
	}

	[Theory]
	[InlineData(false)] // Silo ended it, and the new start fails
	[InlineData(true)] // its link ran out, and a new session was needed
	public async Task ANewSessionThatDoesntCome_LeavesTheOldOnesPlace(bool link)
	{
		(_fake.StreamLife, _fake.KeepLinkOnReplan) = (link ? TimeSpan.FromHours(1) : null, link);
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		if (link)
		{
			session.OweRestream(session.CredentialsExpire);
		}
		else
		{
			_fake.ProgressAnswers.Enqueue((404, "not_found"));
			await _plays.ProgressAsync(session.SessionId, 60, paused: false);
		}

		_fake.Terminal = "no_compatible_plan";
		_fake.Syncs.Clear();
		_fake.Held = null;
		var ask = new SiloPlayOptions { ReplanSessionId = session.SessionId, StartSeconds = 60, Operation = link ? SiloReplanOperations.SeekReanchor : null };
		Assert.Null((await _plays.PlayInfoAsync(Item, ask)).Session);
		await _plays.PlacesSettled;
		Assert.Equal(60, _fake.Held?.Position);
	}

	[Fact]
	public async Task APlaySiloEnded_AndStartedAgain_CountsAsOne()
	{
		var first = await OpenAsync();
		await WatchAsync(first, 0, 20);
		_fake.ProgressAnswers.Enqueue((404, "not_found"));
		await _plays.ProgressAsync(first.SessionId, 20, paused: false);
		var second = (await _plays.PlayInfoAsync(Item, new SiloPlayOptions { ReplanSessionId = first.SessionId, StartSeconds = 20 })).Session!;
		Assert.NotSame(first, second);
		await WatchAsync(second, 20, 40);
		await _plays.StopAsync(second.SessionId, 40);
		Assert.Equal(40, _fake.Held?.Position);
	}

	[Fact]
	public async Task ASlowSilo_HoldsTheStopNoLonger_AndThePlaceIsToldOnceKept()
	{
		_plays.PlaceWait = TimeSpan.Zero;
		_fake.HoldReads = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var session = await OpenAsync();
		await WatchAsync(session, 0, 60);
		await _plays.StopAsync(session.SessionId, 60);
		Assert.Equal([Content], _told);

		var closing = _plays.StopAllAsync(); // the app's close, Sign out: no open play, but a place on its way
		Assert.False(closing.IsCompleted);
		_fake.HoldReads.SetResult();
		await closing.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(60, _fake.Held?.Position);
		for (var i = 0; i < 200 && _told.Count < 2; i++)
		{
			await Task.Delay(10);
		}

		Assert.Equal([Content, Content], _told);
	}

	[Fact]
	public void HomesGuess_KeepsAShortPlayOnSilo_AndClearsItOnJellyfin()
	{
		static RecentPlay Play(double seconds, ResumeRules rules, double watched = 60) => new(Item, "p", TimeSpan.FromSeconds(seconds).Ticks, TimeSpan.FromMinutes(22).Ticks, "stopped", null,
			Base, Guid.NewGuid(), DateTimeOffset.UtcNow, Rules: rules) { Watched = TimeSpan.FromSeconds(watched) };

		var silo = ResumeRules.Of(new SiloClient(), null);
		Assert.Equal(PlayGuess.Resumable, Play(60, silo).Guess);
		Assert.Equal(PlayGuess.Resumable, Play(10, silo).Guess); // watched, then back near the start
		Assert.Equal(PlayGuess.Unknown, Play(60, silo, watched: 10).Guess); // opened a minute in: Silo keeps what it had
		Assert.Equal(PlayGuess.Unknown, Play(0.5, silo).Guess);
		Assert.Equal(PlayGuess.Watched, Play(1300, silo).Guess);
		Assert.Equal(PlayGuess.NoResumePoint, Play(60, ResumeRules.Of(Mock.Of<IJellyfinClient>(), null)).Guess);
	}
}
