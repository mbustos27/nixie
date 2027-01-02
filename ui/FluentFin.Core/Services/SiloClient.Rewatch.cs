using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.25.3: a show being watched again goes on where it is (<see cref="SiloRewatch"/>), on Home's Next up and its See all, a show's
/// Next up and its Play, in both of Silo's Next Up modes; Silo's own next episode is the next unwatched one, so a rewatch of season 4 came
/// with the first episode of season 10. Settings' "Include shows I'm rewatching" turns it off. The rules (docs\SILO-NATIVE.md):
/// <list type="bullet">
/// <item>Silo's own answer is read first. What only a rewatch needs is asked after it, never while the account is paused, and never again
/// after a 429. A page waits <see cref="RewatchWait"/> for it at most; the lookup goes on behind the page until the profile changes, and
/// Home reads its rows again when it has other cards (<see cref="HomeReads.Late"/>).</item>
/// <item>Until then, and where something can't be read, a show keeps the card it was last known by while Silo's own next episode is the same.</item>
/// <item>A show looked at is known until another of its episodes ends. Home and the show's page know what the other found.</item>
/// </list>
/// </summary>
public sealed partial class SiloClient
{
	/// <summary>The most Home's rows, a show's next episode or its Play wait for where a rewatch is, once Silo's own answer is in.</summary>
	internal TimeSpan RewatchWait { get; set; } = TimeSpan.FromSeconds(1.5);

	/// <summary>The most shows not looked at yet whose lists one read of Home asks for.</summary>
	private const int RewatchShows = 3;

	private const int FinishedPage = 200;
	private const int WatchesPage = 50;
	private const int RewatchKept = 500;

	// Settings' "Include shows I'm rewatching"; none (tests): in, its default
	internal ISettings? RewatchSettings { get; set; }

	private bool FollowsRewatches => RewatchSettings?.LeaveOutRewatching != true;

	// by a show's newest finished episode and when: the content id of the episode it goes on with, "" when that is Silo's own
	private readonly ConcurrentDictionary<string, string> _rewatchNext = new(StringComparer.Ordinal);

	private sealed record RewatchShow(string Series, IReadOnlyList<SiloRewatch.Done> Done, string? Next, string Key)
	{
		/// <summary>1.26: a rewatch that went on with its held episode after an Undo (<see cref="GoneOn"/>).</summary>
		public SiloRewatch.Done? GoneOn { get; init; }
		public SiloEpisodeId? NextEpisode { get; } = SiloEpisodeId.Of(Next);
	}

	// an episode of a season's list, as far as a rewatch needs it
	private sealed record ListedEpisode(string Id, int Number, bool Played, bool UnderWay);

	// a show's card where it was last found to go on, in place of Silo's own next (null: in neither row, added); when it was last watched then
	// 1.26: HeldSince: started over, and when (UpNextHold)
	internal sealed record RewatchKnown(string Series, string? Next, BaseItemDto Card, string Id, long Watched, long? HeldSince = null);

	// by profile, in the order they were shown
	private readonly ConcurrentDictionary<string, IReadOnlyList<RewatchKnown>> _rewatchShown = new(StringComparer.Ordinal);

	// each show's last watch, read for that list of the finished
	private (string Home, string Held, Task<Dictionary<string, SiloRewatch.Watch>?> Read)? _rewatchHistory;
	private readonly Lock _rewatchLock = new();

	// the cards Home was last told of, by profile: never told twice in a row of the same ones
	private readonly Dictionary<string, string> _rewatchTold = new(StringComparer.Ordinal);

	/// <summary>1.25.3: the shows hidden from Home on this PC (Silo has no read of a profile's hides). Tests give their own.</summary>
	internal HiddenShows? Hides { get; set; }

	private static string RewatchKey(string home, IReadOnlyList<SiloRewatch.Done> done) => $"{home}/{done[0].Id}@{done[0].At.ToString(CultureInfo.InvariantCulture)}";

	private void RememberRewatch(string key, string next)
	{
		if (_rewatchNext.Count >= RewatchKept)
		{
			_rewatchNext.Clear();
		}

		_rewatchNext[key] = next;
	}

	/// <summary>Tests: the last lookup a page went on without is in, and Home was told.</summary>
	internal Task RewatchesSettled { get; private set; } = Task.CompletedTask;

	/// <summary>Tests: where each show goes on is looked up again; the cards shown stay known.</summary>
	internal void ForgetRewatchesForTests() => _rewatchNext.Clear();

	/// <summary>The most one lookup goes on behind a page.</summary>
	private static readonly TimeSpan RewatchMost = TimeSpan.FromMinutes(2);

	/// <summary>
	/// What a rewatch needs, once Silo's own answer is in hand: begun here, ended by the sign-in's end or after <see cref="RewatchMost"/>.
	/// Null when it can't be read. In a trace of its own, so a failure here is never the page's (<see cref="AnswerTrace"/>).
	/// </summary>
	private Task<T?> LookUp<T>(Func<CancellationToken, Task<T?>> ask) where T : class
	{
		CancellationToken ending;
		try
		{
			ending = _catalog?.Ending.Token ?? default;
		}
		catch (ObjectDisposedException)
		{
			return Task.FromResult<T?>(null);
		}

		return Task.Run(async () =>
		{
			AnswerTrace.Begin();
			using var most = CancellationTokenSource.CreateLinkedTokenSource(ending);
			most.CancelAfter(RewatchMost);
			try
			{
				var answer = await ask(most.Token).WaitAsync(most.Token);
				return ending.IsCancellationRequested ? null : answer;
			}
			catch (OperationCanceledException)
			{
				return null;
			}
			catch (Exception ex) when (ex is SiloException or JsonException)
			{
				_logger.LogInformation("[silo] Where a show is watched again couldn't be read ({Status} {Code})", (ex as SiloException)?.Status,
					(ex as SiloException)?.Code ?? ex.GetType().Name);
				return null;
			}
		});
	}

	// a lookup's answer when it is in within RewatchWait
	private async Task<T?> InTimeAsync<T>(Task<T?> look) where T : class
	{
		if (await Task.WhenAny(look, Task.Delay(RewatchWait)) == look)
		{
			return await look;
		}

		_logger.LogInformation("[silo] Where a show is watched again didn't come in time; it is looked up behind the page");
		return null;
	}

	// a read Silo's own answer can do without: not begun during a pause, and its own 429 fails it at once
	private Task<JsonDocument> SpareReadAsync(ISiloHomeSession session, string path, CancellationToken cancellationToken) =>
		AskAsync(session, HttpMethod.Get, path, null, repeatable: false, cancellationToken, optional: true);

	// the newest page of the titles finished, by show
	internal async Task<IReadOnlyList<(string Series, IReadOnlyList<SiloRewatch.Done> Done)>> FinishedLatelyAsync(ISiloHomeSession session, CancellationToken cancellationToken)
	{
		using var page = await SpareReadAsync(session, $"/api/v2/progress?status=completed&limit={FinishedPage}", cancellationToken);
		return Finished(page.RootElement).Shows;
	}

	// not dated at its end, though on the list of the finished: a watched episode with a spot is dated at the spot, and one whose short play's
	// spot was removed (it has no length) at the removal (the QA server, 2027-01-01)
	internal static bool NotItsEnd(JsonElement entry) => SiloShortPlay.Number(entry, "position_seconds") > 0 || SiloShortPlay.Number(entry, "duration_seconds") == 0;

	// the newest page of the titles finished: by show, and what it held (when that is another list, something was watched since). 1.26:
	// Ended, each title dated at its end; All, every one; More, there are older ones
	private sealed record FinishedTitles(IReadOnlyList<(string Series, IReadOnlyList<SiloRewatch.Done> Done)> Shows, string Held,
		IReadOnlyList<(string Id, long At)> Ended, IReadOnlyList<(string Id, long At)> All, bool More)
	{
		public long? Newest => All.Count > 0 ? All.Max(x => x.At) : null;

		/// <summary>Whether everything finished after <paramref name="at"/> is in <see cref="All"/>.</summary>
		public bool KnownSince(long at) => !More || (All.Count > 0 && All.Min(x => x.At) <= at);
	}

	private static FinishedTitles Finished(JsonElement page)
	{
		static (string Id, long At)? Title(JsonElement x) => HomeJson.Text(x, "media_item_id") is { } id && InstantMs(HomeJson.Text(x, "updated_at")) is { } at ? (id, at) : null;

		List<(string Id, long At)> ended = [.. HomeJson.Items(page).Where(x => !NotItsEnd(x)).Select(Title).OfType<(string, long)>()];
		return new(SiloRewatch.Shows(ended), string.Join('|', HomeJson.Items(page).Select(x => $"{HomeJson.Text(x, "media_item_id")}@{HomeJson.Text(x, "updated_at")}")),
			ended, [.. HomeJson.Items(page).Select(Title).OfType<(string, long)>()], HomeJson.NextCursor(page) is not null);
	}

	private async Task<FinishedTitles> FinishedAsync(ISiloHomeSession session, CancellationToken cancellationToken)
	{
		var home = HomeKey;
		using var page = await SpareReadAsync(session, $"/api/v2/progress?status=completed&limit={FinishedPage}", cancellationToken);
		var finished = Finished(page.RootElement);
		var byShow = finished.All.Select(x => (SiloEpisodeId.Of(x.Id)?.Series, x.At)).Where(x => x.Series is not null).GroupBy(x => x.Series!, StringComparer.Ordinal)
			.ToDictionary(x => x.Key, x => x.Max(y => y.At), StringComparer.Ordinal);
		_finishedAt[home] = (finished.Newest, byShow);
		return finished;
	}

	// each show's last watch, read once for a list of the finished and shared; null when it can't be read (asked again next time)
	private async Task<Dictionary<string, SiloRewatch.Watch>?> HistoryAsync(ISiloHomeSession session, string home, string held)
	{
		Task<Dictionary<string, SiloRewatch.Watch>?> read;
		lock (_rewatchLock)
		{
			if (_rewatchHistory is { } had && had.Home == home && had.Held == held && !(had.Read.IsCompleted && had.Read.Result is null))
			{
				read = had.Read;
			}
			else
			{
				read = LookUp(async token => (Dictionary<string, SiloRewatch.Watch>?)await LastWatchesAsync(session, token));
				_rewatchHistory = (home, held, read);
			}
		}

		return await read;
	}

	// each show's last watch, of the newest page of the history
	internal async Task<Dictionary<string, SiloRewatch.Watch>> LastWatchesAsync(ISiloHomeSession session, CancellationToken cancellationToken)
	{
		using var page = await SpareReadAsync(session, $"/api/v2/history?limit={WatchesPage}&image_size=small", cancellationToken);
		var watches = new Dictionary<string, SiloRewatch.Watch>(StringComparer.Ordinal);
		foreach (var row in HomeJson.Items(page.RootElement))
		{
			if (row.TryGetProperty("watch", out var watch) && HomeJson.Text(watch, "media_item_id") is { } id && SiloEpisodeId.Of(id) is { } episode
				&& InstantMs(HomeJson.Text(watch, "watched_at")) is { } at)
			{
				watches.TryAdd(episode.Series, new(id, at, HomeJson.Flag(watch, "completed") == true, HomeJson.Text(watch, "source") == "manual"));
			}
		}

		return watches;
	}

	private static long? InstantMs(string? text) =>
		DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUnixTimeMilliseconds() : null;

	/// <summary>
	/// Home's Next up with each show watched again at the episode it goes on with, in the place Silo's had. With <paramref name="adds"/>
	/// (Silo's own Next Up row: the "separate" mode) the shows finished last that are in neither row (nothing of them is unwatched) come
	/// after Silo's, from the first episode watched again.
	/// </summary>
	private async Task FollowRewatchesAsync(ISiloHomeSession session, HomeRow nextUp, HomeRow continuing, bool adds)
	{
		string? ContentId(BaseItemDto card) => card.Id is { } id ? session.NativeId(id, SiloIdKind.Item) : null;

		// 1.26: an episode's id names its show only where the show has an outside id; else the card does
		string? SeriesOf(BaseItemDto card) => SiloEpisodeId.Of(ContentId(card))?.Series ?? (card.SeriesId is { } of ? session.NativeId(of, SiloIdKind.Item) : null);

		var holds = HoldsNow(); // 1.26: the shows started over
		if (!FollowsRewatches && holds.Count == 0)
		{
			return;
		}

		// where each show's first card is (Home shows one of a show)
		var listed = new Dictionary<string, (int At, string Id)>(StringComparer.Ordinal);
		for (var i = 0; i < nextUp.Cards.Count; i++)
		{
			if (ContentId(nextUp.Cards[i]) is { } id && SeriesOf(nextUp.Cards[i]) is { } series)
			{
				listed.TryAdd(series, (i, id));
			}
		}

		adds &= !nextUp.Full && FollowsRewatches;
		if (listed.Count == 0 && !adds && holds.Count == 0)
		{
			return;
		}

		var underWay = continuing.Cards.Select(SeriesOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
		var home = HomeKey;
		var silos = listed.ToDictionary(x => x.Key, x => x.Value.Id);
		var look = LookUp(token => RewatchesAsync(session, home, silos, underWay, adds, token));
		if (await InTimeAsync(look) is not { } again)
		{
			again = AsLastKnown(session, home, silos, underWay, adds);
			RewatchesSettled = TellLateAsync(home, look, again);
		}
		else
		{
			Told(home, null);
		}

		foreach (var one in again.Where(x => listed.ContainsKey(x.Series)))
		{
			nextUp.Cards[listed[one.Series].At] = one.Card;
			nextUp.Followed++;
		}

		PlaceHeld(nextUp, home, again.Where(x => x.HeldSince is not null && !listed.ContainsKey(x.Series)), SeriesOf);
		foreach (var one in again.Where(x => x.HeldSince is null && !listed.ContainsKey(x.Series)))
		{
			if (!nextUp.Full)
			{
				nextUp.Cards.Add(one.Card);
				nextUp.UpNext++;
				nextUp.Followed++;
			}
		}
	}

	// the rows went on without this lookup: once it is in with other cards, Home reads them again. Told of the same cards twice in a row, it
	// would ask without end
	internal async Task TellLateAsync(string home, Task<List<RewatchKnown>?> look, IReadOnlyList<RewatchKnown> shown)
	{
		static string Cards(IEnumerable<RewatchKnown> of) => string.Join('|', of.Select(x => $"{x.Series}/{x.Id}"));

		if (await look is not { } came || home != HomeKey)
		{
			return;
		}

		var cards = Cards(came);
		if (cards == Cards(shown))
		{
			Told(home, null);
		}
		else if (Told(home, cards))
		{
			_logger.LogInformation("[silo] Where a show is watched again came after the rows: Home reads them again");
			HomeReads.SayLate(home);
		}
	}

	// whether these cards are news to Home; null: it shows what was found
	private bool Told(string home, string? cards)
	{
		lock (_rewatchLock)
		{
			if (cards is null)
			{
				return _rewatchTold.Remove(home);
			}

			var news = _rewatchTold.GetValueOrDefault(home) != cards;
			_rewatchTold[home] = cards;
			return news;
		}
	}

	// hidden on this PC, and not watched since
	private static bool IsHidden(Dictionary<string, long> hidden, string series, long watched) => hidden.TryGetValue(series, out var at) && watched <= at;

	private List<RewatchKnown> AsLastKnown(ISiloHomeSession session, string home, Dictionary<string, string> listed, HashSet<string> underWay, bool adds)
	{
		var hidden = HiddenOnHome(session);
		var holds = HoldsNow();
		bool Held(RewatchKnown x) => holds.Any(y => y.Series == x.Series);
		return [.. _rewatchShown.GetValueOrDefault(home, []).Where(x => !underWay.Contains(x.Series) && x.Next == listed.GetValueOrDefault(x.Series)
			&& StillAt(x, holds) && (x.Next is not null || ((adds || Held(x)) && !IsHidden(hidden, x.Series, x.Watched))))];
	}

	// 1.26: a show started over since isn't at its old episode any more, and one whose hold is gone isn't at that one's
	private bool StillAt(RewatchKnown known, List<UpNextHold> holds) =>
		holds.FirstOrDefault(x => x.Series == known.Series) is { } hold ? hold.Again || hold.Episode == known.Id : FollowsRewatches && known.HeldSince is null;

	// the shows hidden from Home on this PC, by Silo's id, and when (ms)
	private Dictionary<string, long> HiddenOnHome(ISiloHomeSession session)
	{
		return ((Hides ?? HiddenShows.App)?.All(BaseUrl, UserId) ?? []).Select(x => (Id: session.NativeId(x.Series, SiloIdKind.Item), At: x.At.ToUnixTimeMilliseconds())).Where(x => x.Id is not null)
			.GroupBy(x => x.Id!, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Max(y => y.At), StringComparer.Ordinal);
	}

	// the next episode of each show watched again, the shows in neither row as they were finished. What is known costs its card alone; for
	// the rest the history is read once, then the lists of RewatchShows at most, a show at a season's end (as in a first watch) last.
	// A show hidden from Home is in neither row either: one with episodes left to watch is that, whatever device hid it, and for one seen to its
	// end the hides made on this PC say so, until it is watched again after the hide
	private async Task<List<RewatchKnown>?> RewatchesAsync(ISiloHomeSession session, string home, Dictionary<string, string> listed, HashSet<string> underWay, bool adds,
		CancellationToken cancellationToken)
	{
		var finished = await FinishedAsync(session, cancellationToken);
		var shows = finished.Shows.Where(x => !underWay.Contains(x.Series)).ToList();
		cancellationToken.ThrowIfCancellationRequested();
		if (home == HomeKey)
		{
			var last = finished.Shows.ToDictionary(x => x.Series, x => x.Done[0].At, StringComparer.Ordinal);
			(Hides ?? HiddenShows.App)?.WatchedAgain(BaseUrl, UserId, x =>
				session.NativeId(x, SiloIdKind.Item) is { } series && last.TryGetValue(series, out var at) ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null);
		}

		var holds = HoldsNow();
		var hidden = adds || holds.Count > 0 ? HiddenOnHome(session) : [];
		bool Hidden(string series, long watched) => IsHidden(hidden, series, watched);

		// 1.26: the shows started over first (UpNextHold); one under way is Continue watching's, and one hidden stays away unless Silo lists it
		bool MayShow(UpNextHold hold) => listed.ContainsKey(hold.Series) || !Hidden(hold.Series, hold.Since);
		var held = (await Task.WhenAll(holds.Where(x => !underWay.Contains(x.Series) && MayShow(x)).Take(HeldShows).Select(async x =>
			(await HeldCardAsync(session, home, x, finished, cancellationToken)).Card is { } card ? new RewatchKnown(x.Series, listed.GetValueOrDefault(x.Series), card, x.Episode, x.Since, x.Since) : null)))
			.OfType<RewatchKnown>().ToList();
		var apart = held.Select(x => x.Series).ToHashSet(StringComparer.Ordinal);
		if (!FollowsRewatches)
		{
			shows = [];
		}

		SiloRewatch.Done? Gone(string series, IReadOnlyList<SiloRewatch.Done> done) => GoneOn(holds.FirstOrDefault(x => x.Series == series), done);
		List<RewatchShow> candidates =
		[
			.. shows.Where(x => listed.ContainsKey(x.Series) && !apart.Contains(x.Series))
				.Select(x => new RewatchShow(x.Series, x.Done, listed[x.Series], RewatchKey(home, x.Done)) { GoneOn = Gone(x.Series, x.Done) })
				.Where(x => SiloRewatch.MayBeAhead(x.Done, x.NextEpisode)).OrderBy(x => SiloRewatch.OpensNextSeason(x.NextEpisode, x.Done[0].Episode)),
			// known apart: a show in neither row goes on from one episode, a listed one from a run
			.. adds ? shows.Where(x => !listed.ContainsKey(x.Series) && !apart.Contains(x.Series) && !Hidden(x.Series, x.Done[0].At)).Take(RewatchShows)
				.Select(x => new RewatchShow(x.Series, x.Done, null, AddedKey(home, x.Done)) { GoneOn = Gone(x.Series, x.Done) }) : [],
		];

		var ends = new Dictionary<string, SiloRewatch.Done>(StringComparer.Ordinal);
		var known = candidates.Where(x => _rewatchNext.ContainsKey(x.Key)).Select(x => x.Series).ToHashSet(StringComparer.Ordinal);
		if (known.Count < candidates.Count)
		{
			var watches = await HistoryAsync(session, home, finished.Held);
			foreach (var show in candidates.Where(x => !known.Contains(x.Series)))
			{
				if (EndOf(show, watches) is { } last && ends.Count < RewatchShows && !(show.Next is null && Hidden(show.Series, last.At)))
				{
					ends[show.Series] = last;
				}
			}
		}

		var before = _rewatchShown.GetValueOrDefault(home, []);
		var cards = await Task.WhenAll(candidates.Select(CardAsync));
		cancellationToken.ThrowIfCancellationRequested();
		hidden = adds || holds.Count > 0 ? HiddenOnHome(session) : []; // one may have been hidden meanwhile
		List<RewatchKnown> found = [.. held, .. cards.OfType<RewatchKnown>()];
		found.RemoveAll(x => x.Next is null && Hidden(x.Series, x.Watched));
		// not asked for the added ones (the combined mode): they stay as they were
		_rewatchShown[home] = adds ? found : [.. before.Where(x => x.Next is null && x.HeldSince is null && !listed.ContainsKey(x.Series) && !apart.Contains(x.Series)), .. found];
		return found;

		async Task<RewatchKnown?> CardAsync(RewatchShow show)
		{
			// the card it was last known by, when nothing read since says otherwise
			var still = before.FirstOrDefault(x => x.Series == show.Series && x.Next == show.Next && x.Id != show.Done[0].Id
				&& (!_rewatchNext.TryGetValue(show.Key, out var said) || said == x.Id));
			if (!known.Contains(show.Series) && !ends.ContainsKey(show.Series))
			{
				return still is null ? null : still with { Watched = show.Done[0].At };
			}

			try
			{
				var next = ends.TryGetValue(show.Series, out var last)
					? await AfterAsync(session, show, last, cancellationToken)
					: _rewatchNext.GetValueOrDefault(show.Key);
				if (next is not { Length: > 0 } || next == show.Next)
				{
					return null;
				}

				var hiddenElsewhere = show.Next is null ? LeftToWatchAsync(session, show.Series, cancellationToken) : Task.FromResult(false);
				var card = SpareCardAsync(session, next, HomePictures, cancellationToken);
				await Task.WhenAll(hiddenElsewhere, card);
				return await card is { } shown && !await hiddenElsewhere ? new(show.Series, show.Next, shown, next, show.Done[0].At) : null;
			}
			catch (SiloException ex)
			{
				_logger.LogInformation("[silo] A show's next episode of a rewatch couldn't be read ({Status} {Code})", ex.Status, ex.Code ?? "");
				return still is null ? null : still with { Watched = show.Done[0].At };
			}
		}
	}

	// whether a show in neither row has an unwatched episode: Silo lists such a show unless it was hidden, here or on another device. Read each
	// time, as a new episode may have come; specials left are no reason
	private async Task<bool> LeftToWatchAsync(ISiloHomeSession session, string series, CancellationToken cancellationToken)
	{
		using var detail = await SpareReadAsync(session, $"/api/v2/catalog/items/{HomeJson.E(series)}?image_size=small", cancellationToken);
		return NextOf(detail.RootElement) is { } next && SiloEpisodeId.Of(next)?.SeasonNumber != 0;
	}

	// a show with nothing unwatched goes on from one episode, a listed one from a run: known apart
	private static string AddedKey(string home, IReadOnlyList<SiloRewatch.Done> done) => RewatchKey(home, done) + "/added";

	// the last episode played, when what follows it is to be looked up (takes one of the lists' places); a show with nothing to look up is
	// known so, unless the history couldn't be read
	private SiloRewatch.Done? EndOf(RewatchShow show, Dictionary<string, SiloRewatch.Watch>? watches)
	{
		if (watches is null)
		{
			return null;
		}

		var watch = watches.GetValueOrDefault(show.Series);
		var last = show.GoneOn ?? (show.Next is null ? SiloRewatch.Last(show.Done, watch) : SiloRewatch.Run(show.Done, watch));
		if (last is not null && !SiloRewatch.Follows(show.NextEpisode, last.Episode))
		{
			return last;
		}

		RememberRewatch(show.Key, "");
		return null;
	}

	private async Task<BaseItemDto?> SpareCardAsync(ISiloHomeSession session, string contentId, string pictures, CancellationToken cancellationToken)
	{
		using var detail = await SpareReadAsync(session, $"/api/v2/catalog/items/{HomeJson.E(contentId)}?{pictures}", cancellationToken);
		return session.Item(detail.RootElement, null);
	}

	// the episode after the one finished last (after a season's last, the next season's first), when it was watched before and isn't under
	// way; kept once looked up. Null: Silo's own stands
	private async Task<string?> AfterAsync(ISiloHomeSession session, RewatchShow show, SiloRewatch.Done last, CancellationToken cancellationToken)
	{
		var here = last.Episode;
		var after = (await EpisodesListedAsync(session, here.Season, cancellationToken)).Where(x => x.Number > here.Number).MinBy(x => x.Number);
		if (after is null && !SiloRewatch.OpensNextSeason(show.NextEpisode, here) && await SeasonAfterAsync(session, here, cancellationToken) is { } season)
		{
			after = (await EpisodesListedAsync(session, season, cancellationToken)).MinBy(x => x.Number);
		}

		if (after is { UnderWay: true })
		{
			return null; // not kept: it changes without another episode ending
		}

		var next = after is { Played: true } ? after.Id : "";
		RememberRewatch(show.Key, next);
		return next;
	}

	private async Task<List<ListedEpisode>> EpisodesListedAsync(ISiloHomeSession session, string season, CancellationToken cancellationToken)
	{
		using var list = await SpareReadAsync(session, $"/api/v2/catalog/items/{HomeJson.E(season)}/episodes?image_size=small", cancellationToken);
		return [.. HomeJson.Items(list.RootElement)
			.Where(x => HomeJson.Text(x, "content_id") is not null)
			.Select(x => new ListedEpisode(HomeJson.Text(x, "content_id")!, Number(x, "episode_number") ?? 0, HomeJson.Flag(x, "user_data", "played") ?? false,
				x.TryGetProperty("user_data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("position_seconds", out var at)
					&& at.ValueKind == JsonValueKind.Number && at.GetDouble() > 0))];
	}

	// the first season after this one that has a number, specials apart
	private async Task<string?> SeasonAfterAsync(ISiloHomeSession session, SiloEpisodeId here, CancellationToken cancellationToken)
	{
		using var seasons = await SpareReadAsync(session, $"/api/v2/catalog/series/{HomeJson.E(here.Series)}/seasons", cancellationToken);
		return HomeJson.Items(seasons.RootElement)
			.Select(x => (Id: HomeJson.Text(x, "content_id"), Number: Number(x, "season_number") ?? 0))
			.Where(x => x.Id is not null && x.Number > here.SeasonNumber)
			.OrderBy(x => x.Number).FirstOrDefault().Id;
	}

	private static int? Number(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

	// what a show watched again goes on with; no id: Silo's own stands. 1.26: its card, when that was read
	private sealed record RewatchGoes(string? Id, BaseItemDto? Card = null);

	/// <summary>The most shows started over one read of Home asks for (a card each).</summary>
	private const int HeldShows = 8;

	/// <summary>
	/// The episode a show's page goes on with when the show is watched again and Silo's <paramref name="next"/> is another one. Null: it can't
	/// be read. By the same rules as Home, each knowing what the other found.
	/// </summary>
	private async Task<RewatchGoes?> GoesOnAsync(ISiloHomeSession session, string home, string series, string? next,
		Func<RewatchShow, SiloRewatch.Done, CancellationToken, Task<string?>> after, CancellationToken cancellationToken, bool held = true,
		Func<SiloRewatch.Done, CancellationToken, Task<string?>>? open = null)
	{
		var finished = await FinishedAsync(session, cancellationToken);
		var hold = held ? HoldsNow().FirstOrDefault(x => x.Series == series) : null; // 1.26: started over: at its episode first, as on Home
		if (hold is not null)
		{
			var (card, known) = await HeldCardAsync(session, home, hold, finished, cancellationToken);
			if (card is not null)
			{
				return new(hold.Episode == next ? null : hold.Episode, card);
			}

			if (!known)
			{
				return null;
			}
		}

		var done = finished.Shows.FirstOrDefault(x => x.Series == series).Done;
		var page = next;
		if (open is not null && done is not null && SiloEpisodeId.Of(next) is { } named && done.Any(x => SiloRewatch.IsBehind(named, x.Episode)))
		{
			// 1.26: an episode skipped after a start over: on after the one finished last, as Silo's Home does; a rewatch goes by that one
			if (await HistoryAsync(session, home, finished.Held) is not { } watched)
			{
				return null;
			}

			// several marked by hand make no last play, but Silo's Home goes on after the newest of them (the QA server)
			var last = SiloRewatch.Last(done, watched.GetValueOrDefault(series)) ?? done.Where(x => x.At == done[0].At).MaxBy(x => (x.Episode.SeasonNumber, x.Episode.Number))!;
			if (SiloRewatch.IsBehind(named, last.Episode) && await open(last, cancellationToken) is { } ahead)
			{
				next = ahead;
			}
		}

		var own = next == page ? null : next;
		if (!FollowsRewatches)
		{
			return new(own);
		}

		if (done is null || (next is not null && !SiloRewatch.MayBeAhead(done, SiloEpisodeId.Of(next))))
		{
			return new(own);
		}

		var show = new RewatchShow(series, done, next, next is null ? AddedKey(home, done) : RewatchKey(home, done)) { GoneOn = GoneOn(hold, done) };
		if (!_rewatchNext.TryGetValue(show.Key, out var goesOn))
		{
			if (await HistoryAsync(session, home, finished.Held) is not { } watches)
			{
				return null;
			}

			goesOn = EndOf(show, watches) is { } last ? await after(show, last, cancellationToken) : null;
		}

		return new(goesOn is { Length: > 0 } ? goesOn == page ? null : goesOn : own);
	}

	// the card Home last had for the show in place of Silo's next
	private RewatchKnown? LastKnownOf(string home, string series, string? next) =>
		_rewatchShown.GetValueOrDefault(home, []).FirstOrDefault(x => x.Series == series && x.Next == next && StillAt(x, HoldsNow()));

	private bool IsHeld(string series) => HoldsNow().Any(x => x.Series == series);

	/// <summary>A show's Next up when it is watched again: the episode's card; null: Silo's own stands.</summary>
	private async Task<BaseItemDto?> RewatchCardAsync(ISiloHomeSession session, string series, string? next)
	{
		if (!FollowsRewatches && !IsHeld(series) && !_finishedHere.ContainsKey((HomeKey, series)))
		{
			return null;
		}

		var home = HomeKey;
		var found = await InTimeAsync(LookUp(async token =>
			await GoesOnAsync(session, home, series, next, (show, last, t) => AfterAsync(session, show, last, t), token, open: (last, t) => OpenAfterAsync(session, last, t)) is { } goes
				? new RewatchPage(goes.Id is { } id ? goes.Card ?? await SpareCardAsync(session, id, "image_size=medium", token) : null) : null));
		if (found is not null)
		{
			return found.Card;
		}

		if (LastKnownOf(home, series, next) is { } last)
		{
			return last.Card;
		}

		// 1.26: started over, and what was finished since didn't come (in time): its episode's own card says whether it is still to be watched
		return HoldsNow().FirstOrDefault(x => x.Series == series && !x.Again) is { } hold && hold.Episode != next
			&& await InTimeAsync(LookUp(token => SpareCardAsync(session, hold.Episode, "image_size=medium", token))) is { } card && IsUntouched(card) ? card : null;
	}

	private static bool IsUntouched(BaseItemDto episode) => episode.UserData is { } data && data.Played != true && data.PlaybackPositionTicks is not > 0;

	// the first unwatched episode after this one, in its season or the next few
	private async Task<string?> OpenAfterAsync(ISiloHomeSession session, SiloRewatch.Done last, CancellationToken cancellationToken)
	{
		var (here, number) = (last.Episode, last.Episode.Number);
		for (var seasons = 0; seasons < 4; seasons++)
		{
			if ((await EpisodesListedAsync(session, here.Season, cancellationToken)).Where(x => x.Number > number && !x.Played).MinBy(x => x.Number) is { } open)
			{
				return open.Id;
			}

			if (await SeasonAfterAsync(session, here, cancellationToken) is not { } season
				|| (await EpisodesListedAsync(session, season, cancellationToken)).Select(x => SiloEpisodeId.Of(x.Id)).OfType<SiloEpisodeId>().FirstOrDefault() is not { } next)
			{
				return null;
			}

			(here, number) = (next, 0);
		}

		return null;
	}

	// by profile and show: the episode finished or marked watched last in Nixie
	private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Home, string Series), Guid> _finishedHere = new();

	private sealed record RewatchPage(BaseItemDto? Card);

	/// <param name="Episode">What Play goes on with; null: Silo's own stands.</param>
	/// <param name="Late">The lookup, when it wasn't in yet (<see cref="TellPlayLateAsync"/>).</param>
	private sealed record RewatchPlay(BaseItemDto? Episode, Task<RewatchGoes?>? Late = null);

	/// <summary>A show's Play when it is watched again: the episode among the show's own (<paramref name="all"/>, which have each one's state).</summary>
	private async Task<RewatchPlay> RewatchPlayAsync(CatalogSession catalog, Guid seriesId, string? next, IReadOnlyList<BaseItemDto> all)
	{
		string? Id(BaseItemDto episode) => episode.Id is { } id ? ContentId(catalog, id, SiloIdKind.Item) : null;
		BaseItemDto? OpenAfter(BaseItemDto last) => all.SkipWhile(x => x != last).Skip(1).FirstOrDefault(x => x.ParentIndexNumber is not 0 && x.UserData?.Played != true);

		// one watched after Silo's next: it was skipped (SiloRewatch.IsBehind)
		var skipped = all.SkipWhile(x => Id(x) != next).Any(x => x.UserData?.Played == true && x.ParentIndexNumber is not 0);

		// one under way is Silo's next, and a show with fewer than two watched has no run: nothing is asked
		if (HomeSession is not { } session || ContentId(catalog, seriesId, SiloIdKind.Item) is not { } series || all.Any(x => x.UserData?.PlaybackPositionTicks is > 0)
			|| (!IsHeld(series) && !skipped && (!FollowsRewatches || all.Count(x => x.UserData?.Played == true && x.ParentIndexNumber is not 0) < 2)))
		{
			return new(null);
		}

		var home = HomeKey;
		var look = LookUp(token => GoesOnAsync(session, home, series, next, (show, last, _) =>
		{
			if (!all.Any(x => Id(x) == last.Id))
			{
				return Task.FromResult<string?>(null); // not in the show's list: nothing is known to follow it
			}

			var after = all.SkipWhile(x => Id(x) != last.Id).Skip(1).FirstOrDefault(x => x.ParentIndexNumber is not 0);
			var id = after?.UserData?.Played == true ? Id(after) ?? "" : "";
			RememberRewatch(show.Key, id);
			return Task.FromResult<string?>(id);
		}, token, open: (last, _) => Task.FromResult(all.FirstOrDefault(x => Id(x) == last.Id) is { } ended && OpenAfter(ended) is { } on ? Id(on) : null)));
		if (await InTimeAsync(look) is { } goes)
		{
			return new(goes.Id is null ? null : all.FirstOrDefault(x => Id(x) == goes.Id));
		}

		var late = look.IsCompleted ? null : look;
		if (skipped && _finishedHere.TryGetValue((home, series), out var here) && all.SkipWhile(x => Id(x) != next).FirstOrDefault(x => x.Id == here) is { UserData.Played: true } lastHere)
		{
			return new(OpenAfter(lastHere), late); // 1.26: this PC knows it without the lookup
		}

		if (HoldsNow().FirstOrDefault(x => x.Series == series && !x.Again) is { } hold)
		{
			// 1.26: started over: at its episode, by the list just read, or after the last of its season watched since. One of another season
			// watched since is known only by the lookup
			var begins = all.FirstOrDefault(x => Id(x) == hold.Episode);
			var since = begins is null ? null : all.LastOrDefault(x => x.ParentIndexNumber == begins.ParentIndexNumber && x.UserData?.Played == true);
			return new(since is not null ? OpenAfter(since) : begins is not null && IsUntouched(begins) && hold.Episode != next ? begins : null, late);
		}

		return new(LastKnownOf(home, series, next) is { } known ? all.FirstOrDefault(x => Id(x) == known.Id) : null, late);
	}

	// the show's Play went on without this lookup: once it is in with another episode, the same list says so and the open page shows it.
	// Nothing is asked again, so a slow Silo can't make it go round
	private async Task TellPlayLateAsync(Task<RewatchGoes?> late, string home, Guid seriesId, IReadOnlyList<BaseItemDto> all, BaseItemDto? shown, BaseItemDto? own, Func<BaseItemDto, string?> id)
	{
		if (await late is not { } goes || home != HomeKey)
		{
			return;
		}

		var on = goes.Id is null ? own : all.FirstOrDefault(x => id(x) == goes.Id);
		if (ReferenceEquals(on, shown) || (on is null && goes.Id is not null) || (shown is not null && !ItemPlay.IsSaid(shown))) // marked meanwhile: the page asks anew
		{
			return;
		}

		SayPlay(all, goes.Id is null ? null : on, own);
		_logger.LogInformation("[silo] Where a show is watched again came after its page: Play follows");
		HomeReads.SayPlayLate(seriesId);
	}

	private static void SayPlay(IReadOnlyList<BaseItemDto> all, BaseItemDto? again, BaseItemDto? own)
	{
		ItemPlay.Forget(all);
		if (again is not null)
		{
			ItemPlay.RewatchSays(again); // 1.25.3: watched again: its Play goes on where that is
		}
		else if (own is not null)
		{
			ItemPlay.ServerSays(own);
		}
	}

	/// <summary>1.26: an episode (or a whole season or show) was finished or marked watched in Nixie: a start over of its show is over, before Silo says so.</summary>
	void IHomeReads.FinishedHere(BaseItemDto item)
	{
		if (HomeSession is not { } session || item.Id is not { } id || HoldStore is not { } store)
		{
			return;
		}

		var native = session.NativeId(id, SiloIdKind.Item);
		var episode = SiloEpisodeId.Of(native);
		var series = item.Type is BaseItemDto_Type.Series ? native : episode?.Series ?? (item.SeriesId is { } of ? session.NativeId(of, SiloIdKind.Item) : null);
		var season = episode?.SeasonNumber ?? (item.Type is BaseItemDto_Type.Season ? item.IndexNumber : item.ParentIndexNumber);
		if (series is not null && season is not 0 && item.Type is not (BaseItemDto_Type.Series or BaseItemDto_Type.Season))
		{
			_finishedHere[(HomeKey, series)] = id;
		}

		foreach (var hold in store.All(BaseUrl, UserId).Where(x => x.Series == series && !x.Again && (season is not 0 || SiloEpisodeId.Of(x.Episode)?.SeasonNumber == 0)))
		{
			store.End(BaseUrl, UserId, hold);
			if (_endedHere.GetValueOrDefault((HomeKey, hold.Series))?.Hold != hold)
			{
				_endedHere[(HomeKey, hold.Series)] = new(hold);
			}
		}

		if (series is not null && _endedHere.GetValueOrDefault((HomeKey, series)) is { } ended)
		{
			lock (_endedLock)
			{
				ended.By[(item.Type, season)] = ended.By.GetValueOrDefault((item.Type, season), []).Append(id).ToHashSet();
			}
		}
	}

	// 1.26.1: a start over that ended here, and what ended it, by kind and season's number
	private sealed record EndedHold(UpNextHold Hold)
	{
		public Dictionary<(BaseItemDto_Type? Type, int? Season), HashSet<Guid>> By { get; } = [];
	}

	private readonly Lock _endedLock = new();

	// by profile and show, for this run
	private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Home, string Series), EndedHold> _endedHere = new();

	void IHomeReads.UndoneHere(BaseItemDto item) => TakenBack(item, undone: true);

	// 1.26.1: marked watched by mistake, then unmarked, or its Undo: the start over that the mark ended is back, unless something else of the show was
	// finished since. The whole show unmarked is no mistake taken back: it begins at its first episode
	private void TakenBack(BaseItemDto item, bool undone = false)
	{
		if (HomeSession is not { } session || item.Id is not { } id || HoldStore is not { } store)
		{
			return;
		}

		var native = session.NativeId(id, SiloIdKind.Item);
		var episode = SiloEpisodeId.Of(native);
		var series = item.Type is BaseItemDto_Type.Series ? native : episode?.Series ?? (item.SeriesId is { } of ? session.NativeId(of, SiloIdKind.Item) : null);
		if (series is null || _endedHere.GetValueOrDefault((HomeKey, series)) is not { } ended)
		{
			return;
		}

		if (item.Type is BaseItemDto_Type.Series && !undone)
		{
			_endedHere.TryRemove((HomeKey, series), out _);
			return;
		}

		var season = episode?.SeasonNumber ?? (item.Type is BaseItemDto_Type.Season ? item.IndexNumber : item.ParentIndexNumber);
		lock (_endedLock)
		{
			foreach (var (by, ids) in ended.By.ToList())
			{
				ids.Remove(id);
				if (ids.Count == 0 || (item.Type is BaseItemDto_Type.Season && !undone && by.Season == season))
				{
					ended.By.Remove(by);
				}
			}

			if (ended.By.Count > 0)
			{
				return;
			}
		}

		if (!store.All(BaseUrl, UserId).Any(x => x.Series == series))
		{
			store.Set(BaseUrl, UserId, series, ended.Hold);
		}
	}
}
