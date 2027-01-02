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
		public SiloEpisodeId? NextEpisode { get; } = SiloEpisodeId.Of(Next);
	}

	// an episode of a season's list, as far as a rewatch needs it
	private sealed record ListedEpisode(string Id, int Number, bool Played, bool UnderWay);

	// a show's card where it was last found to go on, in place of Silo's own next (null: in neither row, added); when it was last watched then
	internal sealed record RewatchKnown(string Series, string? Next, BaseItemDto Card, string Id, long Watched);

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

	// the page's shows, and what it held (when that is another list, something was watched since)
	private static (IReadOnlyList<(string Series, IReadOnlyList<SiloRewatch.Done> Done)> Shows, string Held) Finished(JsonElement page)
	{
		return (SiloRewatch.Shows(HomeJson.Items(page)
			.Where(x => !NotItsEnd(x))
			.Select(x => (Id: HomeJson.Text(x, "media_item_id"), At: InstantMs(HomeJson.Text(x, "updated_at"))))
			.Where(x => x.Id is not null && x.At is not null)
			.Select(x => (x.Id!, x.At!.Value))), string.Join('|', HomeJson.Items(page).Select(x => $"{HomeJson.Text(x, "media_item_id")}@{HomeJson.Text(x, "updated_at")}")));
	}

	private async Task<(IReadOnlyList<(string Series, IReadOnlyList<SiloRewatch.Done> Done)> Shows, string Held)> FinishedAsync(ISiloHomeSession session, CancellationToken cancellationToken)
	{
		using var page = await SpareReadAsync(session, $"/api/v2/progress?status=completed&limit={FinishedPage}", cancellationToken);
		return Finished(page.RootElement);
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

		if (!FollowsRewatches)
		{
			return;
		}

		// where each show's first card is (Home shows one of a show)
		var listed = new Dictionary<string, (int At, string Id)>(StringComparer.Ordinal);
		for (var i = 0; i < nextUp.Cards.Count; i++)
		{
			if (ContentId(nextUp.Cards[i]) is { } id && SiloEpisodeId.Of(id) is { } episode)
			{
				listed.TryAdd(episode.Series, (i, id));
			}
		}

		adds &= !nextUp.Full;
		if (listed.Count == 0 && !adds)
		{
			return;
		}

		var underWay = continuing.Cards.Select(x => SiloEpisodeId.Of(ContentId(x))?.Series).OfType<string>().ToHashSet(StringComparer.Ordinal);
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

		foreach (var (series, _, card, _, _) in again)
		{
			if (listed.TryGetValue(series, out var place))
			{
				nextUp.Cards[place.At] = card;
				nextUp.Followed++;
			}
			else if (!nextUp.Full)
			{
				nextUp.Cards.Add(card);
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
		return [.. _rewatchShown.GetValueOrDefault(home, []).Where(x => !underWay.Contains(x.Series) && x.Next == listed.GetValueOrDefault(x.Series)
			&& (x.Next is not null || (adds && !IsHidden(hidden, x.Series, x.Watched))))];
	}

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

		var hidden = adds ? HiddenOnHome(session) : [];
		bool Hidden(string series, long watched) => IsHidden(hidden, series, watched);
		List<RewatchShow> candidates =
		[
			.. shows.Where(x => listed.ContainsKey(x.Series)).Select(x => new RewatchShow(x.Series, x.Done, listed[x.Series], RewatchKey(home, x.Done)))
				.Where(x => SiloRewatch.MayBeAhead(x.Done, x.NextEpisode)).OrderBy(x => SiloRewatch.OpensNextSeason(x.NextEpisode, x.Done[0].Episode)),
			// known apart: a show in neither row goes on from one episode, a listed one from a run
			.. adds ? shows.Where(x => !listed.ContainsKey(x.Series) && !Hidden(x.Series, x.Done[0].At)).Take(RewatchShows).Select(x => new RewatchShow(x.Series, x.Done, null, AddedKey(home, x.Done))) : [],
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
		hidden = adds ? HiddenOnHome(session) : []; // one may have been hidden meanwhile
		var found = cards.OfType<RewatchKnown>().Where(x => x.Next is not null || !Hidden(x.Series, x.Watched)).ToList();
		// not asked for the added ones (the combined mode): they stay as they were
		_rewatchShown[home] = adds ? found : [.. before.Where(x => x.Next is null && !listed.ContainsKey(x.Series)), .. found];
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
		var last = show.Next is null ? SiloRewatch.Last(show.Done, watch) : SiloRewatch.Run(show.Done, watch);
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

	// what a show watched again goes on with; no id: Silo's own stands
	private sealed record RewatchGoes(string? Id);

	/// <summary>
	/// The episode a show's page goes on with when the show is watched again and Silo's <paramref name="next"/> is another one. Null: it can't
	/// be read. By the same rules as Home, each knowing what the other found.
	/// </summary>
	private async Task<RewatchGoes?> GoesOnAsync(ISiloHomeSession session, string home, string series, string? next,
		Func<RewatchShow, SiloRewatch.Done, CancellationToken, Task<string?>> after, CancellationToken cancellationToken)
	{
		var finished = await FinishedAsync(session, cancellationToken);
		var done = finished.Shows.FirstOrDefault(x => x.Series == series).Done;
		if (done is null || (next is not null && !SiloRewatch.MayBeAhead(done, SiloEpisodeId.Of(next))))
		{
			return new(null);
		}

		var show = new RewatchShow(series, done, next, next is null ? AddedKey(home, done) : RewatchKey(home, done));
		if (!_rewatchNext.TryGetValue(show.Key, out var goesOn))
		{
			if (await HistoryAsync(session, home, finished.Held) is not { } watches)
			{
				return null;
			}

			goesOn = EndOf(show, watches) is { } last ? await after(show, last, cancellationToken) : null;
		}

		return new(goesOn is { Length: > 0 } && goesOn != next ? goesOn : null);
	}

	// the card Home last had for the show in place of Silo's next
	private RewatchKnown? LastKnownOf(string home, string series, string? next) =>
		_rewatchShown.GetValueOrDefault(home, []).FirstOrDefault(x => x.Series == series && x.Next == next);

	/// <summary>A show's Next up when it is watched again: the episode's card; null: Silo's own stands.</summary>
	private async Task<BaseItemDto?> RewatchCardAsync(ISiloHomeSession session, string series, string? next)
	{
		if (!FollowsRewatches)
		{
			return null;
		}

		var home = HomeKey;
		var found = await InTimeAsync(LookUp(async token =>
			await GoesOnAsync(session, home, series, next, (show, last, t) => AfterAsync(session, show, last, t), token) is { } goes
				? new RewatchPage(goes.Id is { } id ? await SpareCardAsync(session, id, "image_size=medium", token) : null) : null));
		return found is null ? LastKnownOf(home, series, next)?.Card : found.Card;
	}

	private sealed record RewatchPage(BaseItemDto? Card);

	/// <summary>A show's Play when it is watched again: the episode among the show's own (<paramref name="all"/>, which have each one's state); null: Silo's own stands.</summary>
	private async Task<BaseItemDto?> RewatchPlayAsync(CatalogSession catalog, Guid seriesId, string? next, IReadOnlyList<BaseItemDto> all)
	{
		// one under way is Silo's next, and a show with fewer than two watched has no run: nothing is asked
		if (!FollowsRewatches || HomeSession is not { } session || ContentId(catalog, seriesId, SiloIdKind.Item) is not { } series
			|| all.Any(x => x.UserData?.PlaybackPositionTicks is > 0) || all.Count(x => x.UserData?.Played == true && x.ParentIndexNumber is not 0) < 2)
		{
			return null;
		}

		string? Id(BaseItemDto episode) => episode.Id is { } id ? ContentId(catalog, id, SiloIdKind.Item) : null;

		var home = HomeKey;
		var goes = await InTimeAsync(LookUp(token => GoesOnAsync(session, home, series, next, (show, last, _) =>
		{
			if (!all.Any(x => Id(x) == last.Id))
			{
				return Task.FromResult<string?>(null); // not in the show's list: nothing is known to follow it
			}

			var after = all.SkipWhile(x => Id(x) != last.Id).Skip(1).FirstOrDefault(x => x.ParentIndexNumber is not 0);
			var id = after?.UserData?.Played == true ? Id(after) ?? "" : "";
			RememberRewatch(show.Key, id);
			return Task.FromResult<string?>(id);
		}, token)));
		var goesOn = goes is null ? LastKnownOf(home, series, next)?.Id : goes.Id;
		return goesOn is null ? null : all.FirstOrDefault(x => Id(x) == goesOn);
	}
}
