using System.Collections.Concurrent;
using System.Text.Json;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

// Nixie 1.26: Start over's requests on Silo's own API (StartOver has the steps), and the episode Next up has after it (UpNextHold)
public sealed partial class SiloClient : IStartOverServer
{
	/// <summary>The shows started over, by profile; tests give their own.</summary>
	internal UpNextHolds? Holds { get; set; }

	private UpNextHolds? HoldStore => Holds ?? UpNextHolds.App;

	// a rewatch's place after an Undo is a rewatch's: not with Settings' "Include shows I'm rewatching" off
	private List<UpNextHold> HoldsNow() => [.. (HoldStore?.All(BaseUrl, UserId) ?? []).Where(x => FollowsRewatches || !x.Again)];

	public IStartOverSession? OpenStartOver() => HomeSession is null || _catalog is null ? null : new SiloStartOver(this, HomeKey);

	private sealed class SiloStartOver(SiloClient client, string key) : IStartOverSession
	{
		public IStartOverServer Server => client;

		public bool BringsDatesBack => false;

		public bool IsOpen => client.HomeKey == key && client.HomeSession is not null && client._catalog is not null;

		// the session now, when it is still the one's it is for. A pause is waited out first: the one signed in may be another after it
		private async Task<(ISiloHomeSession Session, CatalogSession Catalog)> SessionAsync()
		{
			if (client.HomeSession is { } before && before.Budget.Left <= HomeWaitMost)
			{
				await before.Budget.WaitAsync();
			}

			return IsOpen && client.HomeSession is { } session && client._catalog is { } catalog ? (session, catalog) : throw new OtherSignInException();
		}

		private async Task<List<T>> AllAsync<T>(string path, Func<CatalogSession, JsonElement, T?> read) where T : class
		{
			var all = new List<T>();
			var cursors = new HashSet<string>(StringComparer.Ordinal);
			string? cursor = null;
			do
			{
				var (session, catalog) = await SessionAsync();
				using var page = await client.AskAsync(session, HttpMethod.Get, cursor is null ? path : $"{path}&cursor={HomeJson.E(cursor)}", null, repeatable: true, CancellationToken.None);
				if (!page.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
				{
					throw new SiloException(SiloFailure.Malformed, code: "no_list");
				}

				foreach (var item in items.EnumerateArray())
				{
					all.Add(read(catalog, item) ?? throw new SiloException(SiloFailure.Malformed, code: "not_named_item"));
				}

				cursor = null;
				if (page.RootElement.TryGetProperty("page", out var about) && HomeJson.Flag(about, "has_more") == true)
				{
					cursor = HomeJson.Text(about, "next_cursor") is { } next && cursors.Add(next) ? next : throw new SiloException(SiloFailure.Malformed, code: "list_cut_short");
				}
			}
			while (cursor is not null);
			return all;
		}

		public async Task<IReadOnlyList<EpisodeWatch>> EpisodesAsync(Guid item)
		{
			var (session, _) = await SessionAsync();
			string? series = null;
			List<string> seasons;
			if (session.NativeId(item, SiloIdKind.Season) is { } season)
			{
				seasons = [season];
			}
			else
			{
				series = session.NativeId(item, SiloIdKind.Item) ?? throw new SiloException(SiloFailure.Other, code: "not_named");
				seasons = await AllAsync($"/api/v2/catalog/series/{HomeJson.E(series)}/seasons?image_size=small", (_, x) => HomeJson.Text(x, "content_id"));
			}

			var all = new List<BaseItemDto>();
			foreach (var some in seasons.Chunk(StartOver.AtOnce))
			{
				foreach (var episodes in await Task.WhenAll(some.Select(x =>
					AllAsync($"/api/v2/catalog/items/{HomeJson.E(x)}/episodes?image_size=small", (catalog, e) => SiloCatalogMap.Episode(e, catalog.Map, series ?? catalog.Map.SeriesIdOf(x) ?? x, null, x)))))
				{
					all.AddRange(episodes);
				}
			}

			client.SaveIds(); // an Undo cut off is finished in the next run, by these
			return [.. all.OrderBy(x => x.ParentIndexNumber ?? int.MaxValue).ThenBy(x => x.IndexNumber ?? int.MaxValue).Select(x =>
				new EpisodeWatch(x.Id!.Value, x.ParentIndexNumber, x.UserData?.Played == true, x.UserData?.PlaybackPositionTicks ?? 0, Favorite: x.UserData?.IsFavorite))];
		}

		private async Task<JsonDocument> WriteAsync(HttpMethod method, Func<ISiloHomeSession, string> path, object? body = null)
		{
			var (session, _) = await SessionAsync();
			try
			{
				return await client.AskAsync(session, method, path(session), body, repeatable: false, CancellationToken.None);
			}
			finally
			{
				client.ForgetHome();
			}
		}

		private static string Named(ISiloHomeSession session, Guid id) => HomeJson.E(ContentIdOf(session, id) ?? throw new SiloException(SiloFailure.Other, code: "not_named"));

		public async Task UnmarkAsync(Guid item)
		{
			using var _ = await WriteAsync(HttpMethod.Delete, x => $"/api/v2/watched/{Named(x, item)}");
		}

		public async Task ClearPositionAsync(Guid episode)
		{
			using var _ = await WriteAsync(HttpMethod.Delete, x => $"/api/v2/progress/{Named(x, episode)}/position");
		}

		// the marks first (one clears the resume point), then the resume points, with no date: Silo dates both now
		public async Task RestoreAsync(IReadOnlyList<EpisodeWatch> back, IReadOnlyDictionary<Guid, EpisodeWatch> now)
		{
			foreach (var some in back.Where(x => x.Played && now.GetValueOrDefault(x.Id)?.Played != true).Chunk(StartOver.AtOnce))
			{
				await Task.WhenAll(some.Select(async x =>
				{
					using var _ = await WriteAsync(HttpMethod.Post, y => $"/api/v2/watched/{Named(y, x.Id)}");
				}));
			}

			foreach (var some in back.Where(x => x.PositionTicks > 0).Chunk(SyncMost))
			{
				var (session, _) = await SessionAsync();
				var body = new
				{
					items = some.Select(x => new
					{
						media_item_id = ContentIdOf(session, x.Id),
						position_ms = x.PositionTicks / TimeSpan.TicksPerMillisecond,
						duration_ms = 0L, // not known here
						force_overwrite = true,
					}).ToArray(),
				};
				using var answer = await WriteAsync(HttpMethod.Post, _ => "/api/v2/sync/progress", body);
				if (HomeJson.Items(answer.RootElement).Count(x => HomeJson.Text(x, "status") == "success") < some.Length)
				{
					throw new SiloException(SiloFailure.Other, 200, code: "not_taken");
				}
			}
		}

		public async Task<UpNextBefore?> HoldAsync(Guid show, IReadOnlyList<EpisodeWatch> episodes) => IsOpen ? await client.StartingOverAsync(key, show, episodes) : null;

		public Task EndHoldAsync(UpNextBefore before, bool undone) => IsOpen ? client.StartOverEndedAsync(key, before, undone) : Task.CompletedTask;
	}

	private sealed record HadHold(UpNextHold? Hold);

	// by profile: when the title finished last was, and each show's last finished episode, as last read
	private readonly ConcurrentDictionary<string, (long? Newest, IReadOnlyDictionary<string, long> ByShow)> _finishedAt = new(StringComparer.Ordinal);

	private long NowMs => HomeTime.GetUtcNow().ToUnixTimeMilliseconds();

	/// <summary>
	/// The first of <paramref name="episodes"/> is what Next up has for the show from now on. Its first episode is enough for it; the rest has
	/// <see cref="RewatchWait"/>: the date (else this PC's), and what Next up had: a hold that stands, or the episode a rewatch goes on with.
	/// </summary>
	private async Task<UpNextBefore?> StartingOverAsync(string home, Guid show, IReadOnlyList<EpisodeWatch> episodes)
	{
		if (HomeSession is not { } session || HoldStore is not { } store || session.NativeId(show, SiloIdKind.Item) is not { } series
			|| (episodes.FirstOrDefault(x => x.SeasonNumber is > 0) ?? episodes.FirstOrDefault()) is not { } first || session.NativeId(first.Id, SiloIdKind.Item) is not { } episode)
		{
			return null;
		}

		var (server, user) = (BaseUrl, UserId);
		var earlier = HoldsNow().FirstOrDefault(x => x.Series == series);
		var finished = LookUp(async token => (FinishedTitles?)await FinishedAsync(session, token));
		var had = LookUp(async token => await finished is { } read ? await HadBeforeAsync(session, home, series, earlier, read, token) : null);
		await Task.WhenAny(had, Task.Delay(RewatchWait));
		var before = had.IsCompletedSuccessfully && had.Result is { } known ? known.Hold : earlier;
		var made = NowMs;
		var since = (finished.IsCompletedSuccessfully ? finished.Result?.Newest : null) ?? Math.Max(made, _finishedAt.GetValueOrDefault(home).Newest ?? 0);
		if (home != HomeKey)
		{
			return null;
		}

		_finishedHere.TryRemove((home, series), out _);
		_endedHere.TryRemove((home, series), out _);
		store.Set(server, user, series, new(series, episode, since, Made: made));
		return new UpNextBefore(series, before);
	}

	private async Task<HadHold?> HadBeforeAsync(ISiloHomeSession session, string home, string series, UpNextHold? earlier, FinishedTitles finished, CancellationToken cancellationToken)
	{
		if (earlier is not null && await HeldCardAsync(session, home, earlier, finished, cancellationToken) is { } held && (held.Card is not null || !held.Known))
		{
			return new(earlier);
		}

		if (!FollowsRewatches)
		{
			return new(null);
		}

		string? next;
		using (var detail = await SpareReadAsync(session, $"/api/v2/catalog/items/{HomeJson.E(series)}?image_size=small", cancellationToken))
		{
			next = NextOf(detail.RootElement);
		}

		var goes = await GoesOnAsync(session, home, series, next, (show, last, token) => AfterAsync(session, show, last, token), cancellationToken, held: false);
		return goes is null ? null : new(goes.Id is { } id ? new(series, id, finished.Newest ?? NowMs, Again: true, Made: NowMs) : null);
	}

	// not made: what it had. Undone: that too, and nothing was finished since the marks the Undo made anew
	private async Task StartOverEndedAsync(string home, UpNextBefore before, bool undone)
	{
		var (server, user) = (BaseUrl, UserId);
		var hold = before.Hold;
		if (undone && hold is not null && HomeSession is { } session)
		{
			var finished = await InTimeAsync(LookUp(async token => (FinishedTitles?)await FinishedAsync(session, token)));
			hold = hold with { Since = finished?.Newest ?? NowMs };
		}

		if (home == HomeKey)
		{
			_endedHere.TryRemove((home, before.Series), out _);
			HoldStore?.Set(server, user, before.Series, hold);
		}
	}

	/// <summary>How long a reset may take from its hold on: until then its episode may still be watched.</summary>
	private const long ResetMs = 10 * 60_000L;

	/// <summary>A hold older than a year goes, as Next up leaves such a show out on a Jellyfin server.</summary>
	private const long HoldMostMs = JellyfinClient.NextUpDays * 86_400_000L;

	// what was finished of the hold's show since it was made. Not a special, but where one is held; nor the episode its last watch left
	// unfinished: one removed from Continue watching is dated as a finish. Null: the history, which tells them apart, can't be read
	private async Task<List<string>?> FinishedSinceAsync(ISiloHomeSession session, string home, UpNextHold hold, FinishedTitles finished)
	{
		var specials = SiloEpisodeId.Of(hold.Episode)?.SeasonNumber == 0;
		var later = finished.Ended.Where(x => x.At > hold.Since && SiloEpisodeId.Of(x.Id) is { } id && id.Series == hold.Series && (specials || id.SeasonNumber > 0)).Select(x => x.Id).Distinct().ToList();
		if (later.Count > 0)
		{
			if (await HistoryAsync(session, home, finished.Held) is not { } watches)
			{
				return null;
			}

			if (watches.GetValueOrDefault(hold.Series) is { Completed: false } left)
			{
				later.Remove(left.Id);
			}
		}

		return later;
	}

	/// <summary>
	/// The card of a show started over while its hold stands, by one rule for Home's rows and the show's page: nothing of the show was finished
	/// since, and the episode is unwatched (but for a rewatch's, after an Undo) and not under way. No card else. A hold that is over is removed,
	/// but not before its reset had its time, and not by a read that failed: that is no answer (not <c>Known</c>), and the last known card stays.
	/// </summary>
	private async Task<(BaseItemDto? Card, bool Known)> HeldCardAsync(ISiloHomeSession session, string home, UpNextHold hold, FinishedTitles finished, CancellationToken cancellationToken)
	{
		try
		{
			var read = await FinishedSinceAsync(session, home, hold, finished);
			var since = read ?? [];
			var old = hold.Since < NowMs - HoldMostMs || (hold.Again && !finished.KnownSince(hold.Since));
			var card = old || since.Count > 0 ? null : await SpareCardAsync(session, hold.Episode, HomePictures, cancellationToken);
			var stands = card is not null && (hold.Again || card.UserData?.Played != true);
			// a rewatch's place is needed until its second episode is finished: it is a run from then on (GoneOn)
			var goesOn = !old && hold.Again && since is [var only] && only == hold.Episode;
			if (read is not null && !stands && !goesOn && home == HomeKey && (old || since.Count > 0 || NowMs - hold.Made is < 0 or > ResetMs))
			{
				HoldStore?.End(BaseUrl, UserId, hold);
			}

			return (stands && card!.UserData?.PlaybackPositionTicks is not > 0 ? card : null, read is not null);
		}
		catch (SiloException ex)
		{
			_logger.LogInformation("[silo] The episode of a show started over couldn't be read ({Status} {Code})", ex.Status, ex.Code ?? "");
			return (_rewatchShown.GetValueOrDefault(home, []).FirstOrDefault(x => x.Series == hold.Series && x.Id == hold.Episode)?.Card, false);
		}
	}

	// the held episode of a rewatch, once it is all that was finished since: the rewatch went on with it, and its run begins anew
	private static SiloRewatch.Done? GoneOn(UpNextHold? hold, IReadOnlyList<SiloRewatch.Done> done) =>
		hold is { Again: true } && done.Where(x => x.At > hold.Since).ToList() is [var one] && one.Id == hold.Episode ? one : null;

	// where the shows started over that Silo doesn't list go in Next up: each after the shows watched since it was
	private void PlaceHeld(HomeRow nextUp, string home, IEnumerable<RewatchKnown> held, Func<BaseItemDto, string?> seriesOf)
	{
		var at = _finishedAt.GetValueOrDefault(home).ByShow;
		foreach (var one in held.OrderBy(x => x.HeldSince))
		{
			var place = nextUp.Cards.FindLastIndex(x => seriesOf(x) is { } series && at?.GetValueOrDefault(series) > one.HeldSince) + 1;
			if (nextUp.Full)
			{
				if (place >= nextUp.Cards.Count)
				{
					continue;
				}

				nextUp.Cards.RemoveAt(nextUp.Cards.Count - 1);
				nextUp.PastMost++;
			}
			else
			{
				nextUp.UpNext++;
			}

			nextUp.Cards.Insert(place, one.Card);
			nextUp.Followed++;
		}
	}
}
