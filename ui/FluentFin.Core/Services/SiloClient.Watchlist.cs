using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Outside;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.12 (Silo extras, B6): the profile's watchlist on Silo's own API (docs\SILO-NATIVE.md, "The watchlist"). On S4's Home session (its
/// reads, budget, mappers and ids, <see cref="HomeSession"/>), so every rule of Home's requests holds here too: the account's budget, a short
/// pause waited out, a long one failing at once with nothing sent, and why a request wasn't sent (<see cref="AnswerTrace"/>).
/// <list type="bullet">
/// <item><b>The list</b> (<c>GET /watchlist</c>): the library's titles on it, newest entry first, in pages of <see cref="WatchlistPage"/>, at most
/// <see cref="WatchlistMost"/>. Asked together, callers share one read; it is kept <see cref="WatchlistKept"/>, and a write, a live update or R
/// (<see cref="Watchlists.MarkStale"/>) starts another. The 1.12 review (Minor): Home's row reads only the pages its newest titles need
/// (<see cref="ReadNewestAsync"/>: Silo lists the newest entry first), and a whole read kept answers it with no request.</item>
/// <item><b>The titles the library doesn't have</b> (<c>GET /watchlist/titles</c>): by TMDb id, no picture (Nixie shows none from TMDb). Kept
/// only while the server takes requests (<see cref="TitleRulesAsync"/>, <c>GET /requests/status</c>): otherwise those routes answer 409 or 403, so
/// nothing by TMDb id is offered.</item>
/// <item><b>Writes:</b> <c>PUT</c>/<c>DELETE /watchlist/{id}</c> for a film or show of the library (Silo lets them be repeated: asked once more
/// after a short pause); <c>PUT</c>/<c>DELETE /watchlist/titles/{movie|series}/{tmdb id}</c> for a title by its TMDb id, sent once (Silo:
/// "automatic retries are unsafe", an add may request the title).</item>
/// <item><b>The marks</b> (<see cref="SiloWatchlistMarks"/>): every card the catalog maps notes its <c>user_state.in_watchlist</c>, and the
/// list, the writes and the live updates note theirs; a card shows "On your watchlist" only when it's known to be on it.</item>
/// </list>
/// Nothing here runs on a Jellyfin server: <see cref="Watchlists.Of"/> finds no watchlist there.
/// </summary>
public sealed partial class SiloClient : IWatchlist
{
	/// <summary>A page of the list (Silo's most is 200).</summary>
	public const int WatchlistPage = 100;

	/// <summary>The most titles of the list read (Home's row shows the first of them; the library's sort places the rest after).</summary>
	public const int WatchlistMost = 1_000;

	/// <summary>
	/// How long a read of the list is kept before it's asked again (a write, a live update or R asks again at once). The 1.12 review (Minor): ten
	/// minutes, not two: every library visit and Home read it again.
	/// </summary>
	public static readonly TimeSpan WatchlistKept = TimeSpan.FromMinutes(10);

	private readonly Lock _watchlistLock = new();

	// the read kept: its sign-in, when it began, how many of the newest titles it was for (int.MaxValue: the whole list), and its answer
	private (string Key, DateTimeOffset At, int Wanted, Task<WatchlistPart?> Read)? _watchlistRead;

	/// <summary>Tests: the marks, where no catalog session keeps them (<see cref="HomeSessionForTests"/>).</summary>
	internal SiloWatchlistMarks? WatchlistMarksForTests { get; set; }

	// the sign-in's marks: the catalog session's (a sign-out takes them)
	private SiloWatchlistMarks? Marks => WatchlistMarksForTests ?? CatalogMap?.Watchlist;

	/// <summary>A native session with its marks: the watchlist is offered (<see cref="Watchlists.Of"/>).</summary>
	internal bool HasWatchlist => Marks is not null && HomeSession is not null;

	public bool? OnWatchlist(Guid? itemId) => itemId is { } id && Marks is { } marks ? marks.Of(id) : null;

	public long? AddedOrder(Guid itemId) => Marks?.OrderOf(itemId);

	/// <summary>A live update: the title is on the watchlist, or off it (the list is read again at its next ask).</summary>
	internal void WatchlistHeard(Guid itemId, bool on)
	{
		ForgetWatchlist();
		Marks?.Seen(itemId, on);
	}

	internal void ForgetWatchlist()
	{
		lock (_watchlistLock)
		{
			_watchlistRead = null;
			_watchlistChanges++; // 1.23.9: a read under way began before this change (ReadWatchlistAsync)
		}
	}

	// 1.23.9 (the shipped-feature review's 6): how many times the list changed here (a write Silo took, a live update, R), guarded by
	// _watchlistLock. A read that began before a change and ended after it still named a title just taken off: its mark came back
	private long _watchlistChanges;

	private long WatchlistChanges
	{
		get
		{
			lock (_watchlistLock)
			{
				return _watchlistChanges;
			}
		}
	}

	/// <summary>How many times a list that changed while it was read is read again before what there is is shown, not kept.</summary>
	internal const int WatchlistReadsAgain = 2;

	// ---- the list ----

	public async Task<IReadOnlyList<BaseItemDto>?> ReadAsync(CancellationToken cancellationToken = default) =>
		(await ReadPartAsync(int.MaxValue, cancellationToken).ConfigureAwait(false))?.Items;

	/// <summary>
	/// The 1.12 review (Minor): the newest <paramref name="count"/> titles at least (Home's row), reading only the pages they need: Silo lists
	/// the newest entry first (<c>listWatchlist</c>). A read kept that covers them (the whole list, or as many newest) answers with no request.
	/// </summary>
	public Task<WatchlistPart?> ReadNewestAsync(int count, CancellationToken cancellationToken = default) => ReadPartAsync(Math.Max(1, count), cancellationToken);

	private Task<WatchlistPart?> ReadPartAsync(int count, CancellationToken cancellationToken)
	{
		if (HomeSession is not { } session || Marks is not { } marks)
		{
			return Task.FromResult<WatchlistPart?>(null);
		}

		var key = HomeKey;
		var now = HomeTime.GetUtcNow();
		Task<WatchlistPart?> read;
		lock (_watchlistLock)
		{
			if (_watchlistRead is { } kept && kept.Key == key && (kept.Wanted >= count || kept.Read is { IsCompletedSuccessfully: true, Result.Whole: true })
				// 1.23.9 (the shipped-feature review's 9): a read cut short isn't kept either (it answered ten minutes as "the newest N")
				&& (!kept.Read.IsCompleted || (kept.Read is { IsCompletedSuccessfully: true, Result: { Cut: false } } && now - kept.At < WatchlistKept && now >= kept.At)))
			{
				read = kept.Read;
			}
			else
			{
				read = ReadWatchlistAsync(session, marks, count); // a failed read isn't kept: the next ask asks again
				_watchlistRead = (key, now, count, read);
			}
		}

		return read.WaitAsync(cancellationToken); // one caller's leaving ends only its own wait
	}

	private async Task<WatchlistPart?> ReadWatchlistAsync(ISiloHomeSession session, SiloWatchlistMarks marks, int count)
	{
		// 1.23.9 (the shipped-feature review's 6): a list that changed while it was read (a title taken off, the answer on its way) is
		// read again; past WatchlistReadsAgain what was read is shown without the titles known to be off, marks nothing and isn't kept
		for (var again = 0; ; again++)
		{
			var changes = WatchlistChanges;
			var part = await ReadWatchlistOnceAsync(session, marks, count, () => WatchlistChanges == changes, last: again >= WatchlistReadsAgain).ConfigureAwait(false);
			if (part is null || WatchlistChanges == changes || again >= WatchlistReadsAgain)
			{
				return part;
			}

			_logger.LogDebug("[silo] the watchlist changed while it was read: read again");
		}
	}

	private async Task<WatchlistPart?> ReadWatchlistOnceAsync(ISiloHomeSession session, SiloWatchlistMarks marks, int count, Func<bool> unchanged, bool last)
	{
		var watch = Stopwatch.StartNew();
		var items = new List<BaseItemDto>();
		var seen = new HashSet<Guid>();
		var whole = false;
		var cut = false;
		var most = Math.Min(count, WatchlistMost);
		try
		{
			string? cursor = null;
			for (var page = 0; items.Count < most; page++)
			{
				var path = $"/api/v2/watchlist?limit={WatchlistPage.ToString(CultureInfo.InvariantCulture)}&{HomePictures}" + (cursor is null ? "" : "&cursor=" + HomeJson.E(cursor));
				// the first page is the row; the pages after it are ones a page can do without (not asked once the hour is spent)
				using var doc = await AskAsync(session, HttpMethod.Get, path, null, repeatable: true, CancellationToken.None, optional: page > 0);
				foreach (var card in HomeJson.Items(doc.RootElement))
				{
					if (items.Count < WatchlistMost && session.Item(card, null) is { Id: { } id } item && seen.Add(id))
					{
						items.Add(item);
					}
				}

				if ((cursor = HomeJson.NextCursor(doc.RootElement)) is null)
				{
					whole = true;
					break;
				}
			}
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("the watchlist", ex);
			if (items.Count == 0)
			{
				return null;
			}

			cut = true; // 1.23.9 (the shipped-feature review's 9): a page after the first failed: shown, not kept as the list
		}

		session.Saved();
		if (!unchanged())
		{
			if (!last)
			{
				return new WatchlistPart(items, whole) { Cut = true }; // read again (ReadWatchlistAsync)
			}

			// still changing: what was read, less the titles known to be off; no mark is made from it
			items.RemoveAll(x => marks.Of(x.Id!.Value) == false);
			_logger.LogDebug("[silo] the watchlist read in {Ms} ms ({Count}, changed meanwhile: not kept)", watch.ElapsedMilliseconds, items.Count);
			return new WatchlistPart(items, Whole: false) { Cut = true };
		}

		marks.Read([.. items.Select(x => x.Id!.Value)], whole);
		_logger.LogDebug("[silo] the watchlist read in {Ms} ms ({Count}{More})", watch.ElapsedMilliseconds, items.Count, cut ? ", a page failed: not kept" : whole ? "" : ", more not read");
		return new WatchlistPart(items, whole) { Cut = cut };
	}

	/// <summary>The most entries of titles the library doesn't have that are read.</summary>
	public const int WatchlistTitlesMost = 500;

	/// <summary>How long the server's rules for those titles are kept (a refused write of one asks again).</summary>
	public static readonly TimeSpan TitleRulesKept = TimeSpan.FromMinutes(10);

	private (string Key, long At, WatchlistTitleRules Rules)? _titleRules;

	/// <summary>Tests: the profile's age limits, where no native session reads them (<see cref="ProfileLimitsAsync"/>).</summary>
	internal Func<CancellationToken, Task<SiloProfileLimits?>>? ProfileLimitsForTests { get; set; }

	public async Task<WatchlistTitleRules?> TitleRulesAsync(bool fresh = false, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.SignedOut);
			return null;
		}

		var key = HomeKey;
		var now = Environment.TickCount64;
		lock (_watchlistLock)
		{
			if (!fresh && _titleRules is { } kept && kept.Key == key && now - kept.At < (long)TitleRulesKept.TotalMilliseconds)
			{
				return kept.Rules;
			}
		}

		try
		{
			// Silo's FeatureStatus: watchlist_titles_supported is false while requests are off on the server, or the profile may not request
			using var doc = await AskAsync(session, HttpMethod.Get, "/api/v2/requests/status", null, repeatable: true, cancellationToken, optional: !fresh);
			// the review's Major 3: Discover's titles carry no rating Nixie can hold to the profile's age limits; limits not known count as limits
			var limits = await (ProfileLimitsForTests ?? ProfileLimitsAsync)(cancellationToken);
			var rules = new WatchlistTitleRules(HomeJson.Flag(doc.RootElement, "watchlist_titles_supported") == true, HomeJson.Flag(doc.RootElement, "watchlist_requests") == true,
				Limited: limits is not { Any: false });
			lock (_watchlistLock)
			{
				_titleRules = (key, now, rules);
			}

			_logger.LogDebug("[silo] the watchlist's rules: titles the library lacks {Kept}{Requests}{Limited}", rules.Kept ? "kept" : "not kept",
				rules.AlsoRequests ? ", an add requests" : "", rules.Limited ? ", the profile has age limits (or they aren't known)" : "");
			return rules;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the watchlist's rules", ex);
			return null;
		}
	}

	// the library titles an add's answer named, by TMDb id (guarded by _watchlistLock)
	private readonly Dictionary<(ListedKind Kind, long Tmdb), Guid> _titleItems = [];

	// the library's title a TMDb id may name: one an add's answer named, and Silo's own id for a title matched by its TMDb id
	private List<Guid> LibraryTitlesOf(ListedKind kind, long tmdbId)
	{
		var ids = new List<Guid> { SiloIds.Compat(SiloIdKind.Item, $"{MediaType(kind)}-tmdb-{tmdbId.ToString(CultureInfo.InvariantCulture)}") };
		lock (_watchlistLock)
		{
			if (_titleItems.TryGetValue((kind, tmdbId), out var named) && !ids.Contains(named))
			{
				ids.Add(named);
			}
		}

		return ids;
	}

	private void ForgetTitleRules()
	{
		lock (_watchlistLock)
		{
			_titleRules = null;
		}
	}

	public async Task<IReadOnlyList<WatchlistTitle>?> ReadTitlesAsync(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.SignedOut);
			return null;
		}

		var watch = Stopwatch.StartNew();
		var titles = new List<WatchlistTitle>();
		try
		{
			string? cursor = null;
			for (var page = 0; titles.Count < WatchlistTitlesMost; page++)
			{
				var path = $"/api/v2/watchlist/titles?limit={WatchlistPage.ToString(CultureInfo.InvariantCulture)}" + (cursor is null ? "" : "&cursor=" + HomeJson.E(cursor));
				using var doc = await AskAsync(session, HttpMethod.Get, path, null, repeatable: true, cancellationToken, optional: page > 0);
				titles.AddRange(HomeJson.Items(doc.RootElement).Select(TitleOf).OfType<WatchlistTitle>());
				if ((cursor = HomeJson.NextCursor(doc.RootElement)) is null)
				{
					break;
				}
			}
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			Declined(ex);
			HomeFailed("the watchlist's titles", ex);
			if (titles.Count == 0)
			{
				return null;
			}
		}

		_logger.LogDebug("[silo] the watchlist's titles read in {Ms} ms ({Count})", watch.ElapsedMilliseconds, titles.Count);
		return titles;
	}

	// a WatchlistTitle: a film or show by TMDb id, with its title, year, when it was added and its id's status; none without a kind or an id
	internal static WatchlistTitle? TitleOf(JsonElement e)
	{
		if (KindOf(HomeJson.Text(e, "media_type")) is not { } kind || Long(e, "tmdb_id") is not (> 0 and var tmdb))
		{
			return null;
		}

		var added = HomeJson.Text(e, "added_at") is { } at && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : DateTimeOffset.MinValue;
		return new WatchlistTitle(kind, tmdb, HomeJson.Text(e, "title") ?? "", Long(e, "year") is { } year and > 0 and < 10_000 ? (int)year : null, added)
		{
			Status = HomeJson.Text(e, "status") ?? "active",
			Following = Following(e),
			Request = RequestOf(e),
		};
	}

	// the profile's own request (requested_by_viewer): pending, or sent on (approved, processing, or a state not known: it stays either way)
	internal static WatchlistRequest RequestOf(JsonElement e) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty("request", out var request) && request.ValueKind == JsonValueKind.Object && HomeJson.Flag(request, "requested_by_viewer") == true
			? HomeJson.Text(request, "state") == "pending" ? WatchlistRequest.Pending : WatchlistRequest.Sent
			: WatchlistRequest.None;

	// the review's Minor 4: a 403 or 409 is Silo's refusal, said as one (the action's trace)
	private static void Declined(Exception ex)
	{
		if (ex is SiloException { Status: 403 or 409 } refused)
		{
			AnswerTrace.Current?.Decline(refused.Status);
		}
	}

	private static bool Following(JsonElement e) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty("request", out var request) && (HomeJson.Flag(request, "following") == true || HomeJson.Flag(request, "requested_by_viewer") == true);

	private static ListedKind? KindOf(string? mediaType) => mediaType switch
	{
		"movie" => ListedKind.Movie,
		"series" or "tv" => ListedKind.Series,
		_ => null,
	};

	internal static string MediaType(ListedKind kind) => kind == ListedKind.Movie ? "movie" : "series";

	private static long? Long(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

	// ---- writes ----

	public async Task<bool> SetAsync(BaseItemDto item, bool onWatchlist, CancellationToken cancellationToken = default)
	{
		// a film or a show: the kinds the title menu offers it for
		if (item is not { Id: { } id, Type: BaseItemDto_Type.Movie or BaseItemDto_Type.Series } || Writable(id) is not ({ } session, { } contentId))
		{
			return false;
		}

		// Silo: adding one already there, or removing one that isn't, succeeds and changes nothing, so it may be asked again after a short pause
		bool took;
		try
		{
			using var _ = await AskAsync(session, onWatchlist ? HttpMethod.Put : HttpMethod.Delete, $"/api/v2/watchlist/{HomeJson.E(contentId)}", null, repeatable: true,
				cancellationToken);
			took = true;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			// 1.12 bug hunt (M1): a 403 is Silo's refusal for this profile, said as one (Silo's contract has no 409 here: "refused it")
			if (ex is SiloException { Status: 403 })
			{
				Declined(ex);
			}

			HomeFailed(onWatchlist ? "a watchlist add" : "a watchlist removal", ex);
			took = false;
		}
		finally
		{
			ForgetHome();
		}

		if (took)
		{
			ForgetWatchlist();
			Marks?.Wrote(id, onWatchlist);
			_logger.LogInformation("[silo] the watchlist took a title {Change}", onWatchlist ? "added" : "removed");
		}

		return took;
	}

	public async Task<WatchlistTitleAnswer?> SetTitleAsync(ListedKind kind, long tmdbId, bool onWatchlist, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.SignedOut);
			return null;
		}

		if (tmdbId < 1)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.NotKnown);
			return null;
		}

		var path = $"/api/v2/watchlist/titles/{MediaType(kind)}/{tmdbId.ToString(CultureInfo.InvariantCulture)}";
		try
		{
			// sent once either way (Silo: an add may request the title, and a removal may withdraw that request)
			using var answer = await AskAsync(session, onWatchlist ? HttpMethod.Put : HttpMethod.Delete, path, null, repeatable: false, cancellationToken);
			Guid? inLibrary = onWatchlist && HomeJson.Text(answer.RootElement, "item_id") is { } itemId ? SiloIds.Compat(SiloIdKind.Item, itemId) : null;
			if (inLibrary is { } listed)
			{
				Marks?.Wrote(listed, true); // the library has it: the entry went to the library's watchlist
				lock (_watchlistLock)
				{
					_titleItems[(kind, tmdbId)] = listed;
				}
			}

			if (!onWatchlist && Marks is { } marks)
			{
				// the review's Minor 5: Silo took it off the library's watchlist too, so the library's title loses its mark (Silo answers no id)
				foreach (var id in LibraryTitlesOf(kind, tmdbId).Where(id => marks.Of(id) is not null))
				{
					marks.Wrote(id, false);
				}
			}

			_logger.LogInformation("[silo] the watchlist took a title by its TMDb id {Change}{Where}", onWatchlist ? "added" : "removed",
				inLibrary is null ? "" : " (the library has it)");
			return new WatchlistTitleAnswer(kind, tmdbId, inLibrary)
			{
				Following = onWatchlist && Following(answer.RootElement),
				Request = onWatchlist ? RequestOf(answer.RootElement) : WatchlistRequest.None,
			};
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			if (ex is SiloException { Status: 403 or 409 })
			{
				ForgetTitleRules(); // the server stopped keeping them (requests turned off, or the profile may no longer request): asked again
				Declined(ex);
			}

			HomeFailed(onWatchlist ? "a watchlist title's add" : "a watchlist title's removal", ex);
			return null;
		}
		finally
		{
			ForgetWatchlist();
			ForgetHome();
		}
	}
}
