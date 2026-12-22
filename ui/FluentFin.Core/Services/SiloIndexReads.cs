using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FluentFin.Core.SmartCollections;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S3): the library index's reads on Silo's own API (<c>/api/v2</c>), for <see cref="SiloClient"/>'s index members
/// (docs\SILO-NATIVE.md "The library index"). Silo pages by cursor only, has no batch read by ids and no change feed, so:
/// <list type="bullet">
/// <item><b>Lists</b> are read in fixed pages of <see cref="PageSize"/> (the cursor is signed over the whole query, the limit too), and an
/// offset range the index asks is served from them (<see cref="RangeAsync"/>): the page that ends where the range starts goes on by its
/// cursor, any other start jumps with <c>seek</c> beside the list's window cursor, and the rows a range left over are kept for the next
/// one. An <c>invalid_cursor</c> starts the list again once, by seek.</item>
/// <item><b>The account's one budget</b> (<see cref="SiloBudget"/>) holds every request: a pause asked for waits, and once the account's
/// hour passes <see cref="SiloBudget.HourlyMost"/> no list page is asked. <b>Pages first:</b> a detail read is asked only while the hour is
/// under <see cref="SiloBudget.HourlyMost"/> less <see cref="PagesReserve"/>, at most <see cref="DetailsPerHour"/> an hour, and at most
/// <see cref="DetailsPerAsk"/> (a pass's ask by id) or <see cref="CardDetailsPerAsk"/> (a page's cards) at a time.</item>
/// <item><b>Detail reads</b> (<c>catalog/items/{id}</c>, one title each) are the only reads by id there are. They are asked for: a page's
/// cards the index doesn't have, or whose picture isn't known (<see cref="SiloClient.GetItemsByIds"/>); the people of titles
/// (<see cref="SiloClient.GetPeopleByIds"/>: the cast is only on a title's own page); a summary the newest pages didn't have
/// (<see cref="SiloClient.GetTextByIds"/>); a show's marks the history list didn't have (<see cref="SiloClient.GetUserDataByIds"/>).</item>
/// <item><b>Played marks</b> come from <c>GET progress?status=completed</c> (each finished film and episode, when it was finished), read
/// whole once for all of a marks pass's asks (<see cref="CompletedAsync"/>, kept <see cref="ProgressKeptFor"/>), newest first.</item>
/// <item><b>Silo's facts</b> (keywords, networks, critics' scores, ids) of every list card a titles pass reads go to the collector
/// <see cref="BeginFacts"/> gave, so the titles pass is the index's only whole read of the catalog (1.10's second, native read is gone).</item>
/// </list>
/// Logs say counts and durations, never a title, an id or an address (rule 10).
/// </summary>
public sealed class SiloIndexReads
{
	/// <summary>A list page: the most Silo gives (listCatalogItems' and listProgress' limit). Fixed: the cursor is signed over the limit.</summary>
	public const int PageSize = 200;

	/// <summary>The newest pages a by-id ask of summaries looks in before any detail read (the titles new since: 1,000 titles).</summary>
	public const int NewestPagesForIds = 5;

	/// <summary>The history pages a by-id ask of shows' marks looks in before any detail read (the shows played lately: 600).</summary>
	public const int HistoryPagesForIds = 3;

	/// <summary>Detail reads one ask by id of a pass may make (a chunk of <see cref="Anchors.PeoplePass.ByIdsChunk"/>).</summary>
	public const int DetailsPerAsk = 100;

	/// <summary>Detail reads one ask of a page's cards may make (a visit: the page waits for them).</summary>
	public const int CardDetailsPerAsk = 12;

	/// <summary>Detail reads in an hour, every kind together, per account.</summary>
	public const int DetailsPerHour = 600;

	/// <summary>
	/// Nixie 1.21.1: of <see cref="DetailsPerHour"/>, what only a page's cards may use. The people pass used all of an hour's reads in the
	/// first half minute after a start, so every poster still to be read stayed blank for the rest of the hour. The hour's total is the same.
	/// </summary>
	public const int DetailsForPages = 300;

	/// <summary>Pages first: detail reads stop once the account's hour reaches <see cref="SiloBudget.HourlyMost"/> less this (a whole read of 300,000 titles' pages).</summary>
	public const int PagesReserve = 1_500;

	/// <summary>Detail reads asked at once.</summary>
	public const int DetailsAtOnce = 4;

	/// <summary>The most pages of finished items read (40,000).</summary>
	public const int ProgressPagesMost = 200;

	/// <summary>A read of the finished items serves every ask of a marks pass within this.</summary>
	public static readonly TimeSpan ProgressKeptFor = TimeSpan.FromMinutes(2);

	/// <summary>The lists whose pagers (cursors, window, a page's rest) are kept at once.</summary>
	public const int ListsKept = 32;

	private readonly Func<string, CancellationToken, Task<JsonDocument>> _get;
	private readonly Func<SiloBudget> _budget;
	private readonly TimeProvider _time;
	private readonly ILogger? _log;
	private readonly Dictionary<string, SiloPager> _pagers = new(StringComparer.Ordinal);
	private readonly Lock _detailsLock = new();
	private readonly Queue<long> _detailsAt = new(); // this hour's detail reads (ms of the time provider)
	private readonly Queue<long> _passDetailsAt = new(); // of those, the passes' (not a page's cards)
	private SiloIndexFacts? _facts;
	private int _requests;
	private int _details;

	public SiloIndexReads(Func<string, CancellationToken, Task<JsonDocument>> get, Func<SiloBudget> budget, TimeProvider? time = null, ILogger? log = null)
	{
		_get = get;
		_budget = budget;
		_time = time ?? TimeProvider.System;
		_log = log;
	}

	/// <summary>1.21.1: titles whose own page Silo answered with no picture, or no longer has: not asked for one again in this session.</summary>
	internal ConcurrentDictionary<Guid, byte> NoPicture { get; } = new();

	/// <summary>Requests asked so far (every try).</summary>
	public int Requests => Volatile.Read(ref _requests);

	/// <summary>Detail reads asked so far.</summary>
	public int Details => Volatile.Read(ref _details);

	private SiloBudget Budget => _budget();

	// ---- Silo's facts, from the titles pass's own pages ----

	/// <summary>
	/// The facts of every list card read from now on (the titles of a whole read, or of a read of what was added), until the next
	/// <see cref="BeginFacts"/>. The library index takes them when its titles are in.
	/// </summary>
	public SiloIndexFacts BeginFacts()
	{
		var facts = new SiloIndexFacts();
		Volatile.Write(ref _facts, facts);
		return facts;
	}

	/// <summary>Ends the collecting <paramref name="facts"/> began (a later <see cref="BeginFacts"/>'s goes on).</summary>
	public void EndFacts(SiloIndexFacts facts) => Interlocked.CompareExchange(ref _facts, null, facts);

	/// <summary>The facts collector of the titles pass, if one is collecting.</summary>
	internal SiloIndexFacts? Facts => Volatile.Read(ref _facts);

	// ---- lists: fixed pages, offset ranges served from them (S2's pager) ----

	/// <summary>A range of a list: its rows (cloned, the answers let go), the list's count when asked, whether the list ends there.</summary>
	internal sealed record Range(IReadOnlyList<JsonElement> Items, int? Total, bool End);

	/// <summary>A range of a list, each row as <c>map</c> made it (a row it made nothing of is left out, but counted).</summary>
	internal sealed record Range<T>(IReadOnlyList<T> Items, int? Total, bool End);

	private sealed record Row(JsonElement Card);

	/// <summary>The rows of a range as they came (cloned): <see cref="RangeAsync{T}"/> with no mapping.</summary>
	internal async Task<Range> RangeAsync(string query, int start, int count, bool withTotal, CancellationToken cancellationToken, Func<JsonElement, bool>? stop = null)
	{
		var range = await RangeAsync(query, start, count, withTotal, card => new Row(card.Clone()), cancellationToken, stop).ConfigureAwait(false);
		return new Range([.. range.Items.Select(x => x.Card)], range.Total, range.End);
	}

	/// <summary>
	/// The rows <paramref name="start"/> to <paramref name="start"/> + <paramref name="count"/> of the list <paramref name="query"/>
	/// (<c>/api/v2/catalog?...</c>, without limit, cursor, seek or skip_total), each through <paramref name="map"/> as its page comes (no copy
	/// of a card is kept), from fixed pages of <see cref="PageSize"/>, by S2's <see cref="SiloPager"/>: a page's cursor where the last one
	/// ended, else <c>seek</c> beside the window cursor; a page's rest kept for the next range; <c>invalid_cursor</c> started again once; a
	/// server that ignores the cursor ends the read. A read from the list's start is a new read (its own pager: the count asked again, no
	/// cursor of an older read). <paramref name="withTotal"/>: the list's count. <paramref name="stop"/>: a row past which the range ends (the
	/// list's order says no later row is wanted); such a range is read a page at a time, so no page after it is asked. Every request goes
	/// through the account's budget (<see cref="AskAsync"/>). Throws <see cref="SiloException"/> when a page couldn't be read, and
	/// <see cref="SiloBudgetSpentException"/> once the hour's budget is spent.
	/// </summary>
	internal async Task<Range<T>> RangeAsync<T>(string query, int start, int count, bool withTotal, Func<JsonElement, T?> map, CancellationToken cancellationToken,
		Func<JsonElement, bool>? stop = null) where T : class
	{
		start = Math.Max(0, start);
		count = Math.Max(1, count);
		var pager = Pager(query, fresh: start == 0);
		if (stop is null)
		{
			var read = await pager.ReadAsync(start, count, withTotal, map, cancellationToken).ConfigureAwait(false);
			return new Range<T>(read.Items, withTotal ? read.Total : null, read.End);
		}

		var rows = new List<T>(Math.Min(count, 4 * PageSize));
		var at = start;
		int? total = null;
		var stopped = false;
		while (at - start < count && !stopped)
		{
			var step = Math.Min(PageSize - at % PageSize, count - (at - start)); // to the page's end: the next step goes on by its cursor
			var read = await pager.ReadAsync(at, step, withTotal && total is null, card =>
			{
				if (stopped || stop(card))
				{
					stopped = true;
					return null;
				}

				return map(card);
			}, cancellationToken).ConfigureAwait(false);
			total ??= withTotal ? read.Total : null;
			rows.AddRange(read.Items);
			at += step;
			if (read.End)
			{
				return new Range<T>(rows, total, true);
			}
		}

		return new Range<T>(rows, total, stopped);
	}

	private SiloPager Pager(string query, bool fresh)
	{
		lock (_pagers)
		{
			if (fresh || !_pagers.TryGetValue(query, out var pager))
			{
				if (_pagers.Count >= ListsKept && !_pagers.ContainsKey(query))
				{
					_pagers.Clear();
				}

				_pagers[query] = pager = new SiloPager(AskAsync, query, PageSize);
			}

			return pager;
		}
	}

	/// <summary>Forgets every list's pager and the finished items kept (a sign-out, another server).</summary>
	public void Forget()
	{
		lock (_pagers)
		{
			_pagers.Clear();
		}

		_finished.At = _underWay.At = long.MinValue; // read again at the next ask
	}

	// ---- one request ----

	/// <summary>The code of a read failed at once because the account is held longer than <see cref="SiloClient.BusyWaitMost"/> (S2's rule).</summary>
	internal const string HeldCode = "held";

	/// <summary>
	/// One request of the account's budget, refused once the hour's budget is spent. A pause asked for is waited out when it is short
	/// (<see cref="SiloClient.BusyWaitMost"/>); a longer one fails the read at once, with no request (as S2's reads do): a 600 s
	/// <c>Retry-After</c> never holds a page's cards for ten minutes.
	/// </summary>
	internal async Task<JsonDocument> AskAsync(string pathAndQuery, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var budget = Budget;
		if (budget.Spent)
		{
			throw new SiloBudgetSpentException();
		}

		if (budget.Left is var left && left > SiloClient.BusyWaitMost)
		{
			throw new SiloException(SiloFailure.Busy, 429, left, code: HeldCode);
		}

		await budget.WaitAsync(cancellationToken).ConfigureAwait(false);
		Interlocked.Increment(ref _requests);
		return await _get(pathAndQuery, cancellationToken).ConfigureAwait(false);
	}

	// ---- detail reads, capped ----

	// pages first: detail reads stop once the account's hour reaches HourlyMost less PagesReserve
	private bool PagesFirst => Budget.ThisHour >= SiloBudget.HourlyMost - PagesReserve;

	/// <summary>
	/// Whether a detail read may be asked now (pages first: the account's hour under <see cref="SiloBudget.HourlyMost"/> less
	/// <see cref="PagesReserve"/>, and fewer than <see cref="DetailsPerHour"/> this hour; a pass's, not <paramref name="forPage"/>, fewer
	/// than that less <see cref="DetailsForPages"/>); taken when it may.
	/// </summary>
	internal bool TakeDetail(bool forPage = false)
	{
		if (PagesFirst)
		{
			return false;
		}

		lock (_detailsLock)
		{
			var now = Now();
			while (_detailsAt.Count > 0 && now - _detailsAt.Peek() >= 3_600_000)
			{
				_detailsAt.Dequeue();
			}

			while (_passDetailsAt.Count > 0 && now - _passDetailsAt.Peek() >= 3_600_000)
			{
				_passDetailsAt.Dequeue();
			}

			if (_detailsAt.Count >= DetailsPerHour || (!forPage && _passDetailsAt.Count >= DetailsPerHour - DetailsForPages))
			{
				return false;
			}

			_detailsAt.Enqueue(now);
			if (!forPage)
			{
				_passDetailsAt.Enqueue(now);
			}

			return true;
		}
	}

	/// <summary>How many detail reads the caps allow a pass now (none while pages come first; never the pages' own share).</summary>
	internal int DetailsAllowed => PagesFirst ? 0 : Math.Max(0, DetailsLeft);

	/// <summary>What is left of this hour's detail reads for the passes.</summary>
	internal int DetailsLeft
	{
		get
		{
			lock (_detailsLock)
			{
				var now = Now();
				return Math.Min(DetailsPerHour - _detailsAt.Count(x => now - x < 3_600_000), DetailsPerHour - DetailsForPages - _passDetailsAt.Count(x => now - x < 3_600_000));
			}
		}
	}

	/// <summary>The outcome of one title's detail read.</summary>
	internal enum DetailOutcome
	{
		Read,
		Gone,
		Capped,
		Failed,
	}

	/// <summary>
	/// These content ids' own pages (<c>catalog/items/{id}</c>), <see cref="DetailsAtOnce"/> at a time, at most <paramref name="most"/>
	/// and only while the caps allow (<see cref="TakeDetail"/>): each answer handed to <paramref name="read"/> as it comes. Per id: read,
	/// gone (404: Silo no longer has it), capped (not asked), or failed. A 401 or 403 throws (the caller's refusal).
	/// </summary>
	internal async Task<IReadOnlyDictionary<string, DetailOutcome>> DetailsAsync(IReadOnlyList<string> contentIds, int most, Action<string, JsonElement> read, CancellationToken cancellationToken, bool forPage = false)
	{
		var outcome = new ConcurrentDictionary<string, DetailOutcome>(StringComparer.Ordinal);
		var asked = 0;
		var watch = Stopwatch.StartNew();
		await Parallel.ForEachAsync(contentIds.Distinct(StringComparer.Ordinal), new ParallelOptions { MaxDegreeOfParallelism = DetailsAtOnce, CancellationToken = cancellationToken },
			async (id, token) =>
			{
				if (Interlocked.Increment(ref asked) > most || !TakeDetail(forPage))
				{
					outcome[id] = DetailOutcome.Capped;
					return;
				}

				Interlocked.Increment(ref _details);
				try
				{
					using var doc = await AskAsync("/api/v2/catalog/items/" + Uri.EscapeDataString(id), token).ConfigureAwait(false);
					read(id, doc.RootElement);
					outcome[id] = DetailOutcome.Read;
				}
				catch (SiloException ex) when (ex.Status == 404)
				{
					outcome[id] = DetailOutcome.Gone;
				}
				catch (SiloBudgetSpentException)
				{
					outcome[id] = DetailOutcome.Capped;
				}
				catch (SiloException ex) when (ex.Failure != SiloFailure.Refused && ex.Status is not (401 or 403))
				{
					outcome[id] = DetailOutcome.Failed;
				}
			}).ConfigureAwait(false);
		var counts = outcome.Values.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
		_log?.LogInformation("Silo index: {Read} titles read in detail, {Gone} gone, {Capped} left for later (the hour's cap), {Failed} failed, {Ms} ms",
			counts.GetValueOrDefault(DetailOutcome.Read), counts.GetValueOrDefault(DetailOutcome.Gone), counts.GetValueOrDefault(DetailOutcome.Capped),
			counts.GetValueOrDefault(DetailOutcome.Failed), watch.ElapsedMilliseconds);
		return outcome;
	}

	// ---- the finished and the under-way films and episodes (listProgress) ----

	/// <summary>One entry of the progress lists: a film or episode, when it was last touched, and (under way) where it is, in seconds.</summary>
	internal sealed record Finished(string ContentId, DateTimeOffset At, double Position = 0, double Duration = 0);

	/// <summary>One progress list (<c>status=completed</c> or <c>in_progress</c>) as read so far: newest first, read on as asked.</summary>
	private sealed class ProgressList(string status)
	{
		public string Status { get; } = status;

		public SemaphoreSlim Gate { get; } = new(1, 1);

		public List<Finished> Rows { get; } = [];

		public HashSet<string> Seen { get; } = new(StringComparer.Ordinal);

		public string? Cursor { get; set; }

		public bool Complete { get; set; }

		public int Pages { get; set; }

		public long At { get; set; } = long.MinValue;
	}

	private readonly ProgressList _finished = new("completed");
	private readonly ProgressList _underWay = new("in_progress");

	/// <summary>
	/// Every film and episode the profile finished (<c>GET progress?status=completed</c>), newest first, read whole (at most
	/// <see cref="ProgressPagesMost"/> pages): a whole titles read's last-played dates, the played episodes. Kept
	/// <see cref="ProgressKeptFor"/> for every ask. Throws when a page couldn't be read.
	/// </summary>
	internal async Task<IReadOnlyList<Finished>> CompletedAsync(CancellationToken cancellationToken) =>
		(await ProgressAsync(_finished, int.MaxValue, cancellationToken).ConfigureAwait(false)).Rows;

	/// <summary>
	/// The newest <paramref name="atLeast"/> finished films and episodes (or all, when fewer), newest first: only the pages they need (a
	/// marks pass reads down to its last time, as the Jellyfin path's five pages do; a page's cards, the newest page). Read on from where
	/// the last ask stopped within <see cref="ProgressKeptFor"/>.
	/// </summary>
	internal Task<(IReadOnlyList<Finished> Rows, bool Complete)> NewestFinishedAsync(int atLeast, CancellationToken cancellationToken) =>
		ProgressAsync(_finished, atLeast, cancellationToken);

	/// <summary>The films and episodes under way (<c>status=in_progress</c>), newest first: the newest page, kept <see cref="ProgressKeptFor"/>.</summary>
	internal async Task<IReadOnlyList<Finished>> UnderWayAsync(CancellationToken cancellationToken) =>
		(await ProgressAsync(_underWay, PageSize, cancellationToken).ConfigureAwait(false)).Rows;

	// a progress list's rows, read on page by page (by its cursor) until it has atLeast or ends; started again once ProgressKeptFor is
	// past. In the server's order (newest first: the marks pass checks it), each item once (its newest)
	private async Task<(IReadOnlyList<Finished> Rows, bool Complete)> ProgressAsync(ProgressList list, int atLeast, CancellationToken cancellationToken)
	{
		await list.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (Now() - list.At > (long)ProgressKeptFor.TotalMilliseconds)
			{
				list.Rows.Clear();
				list.Seen.Clear();
				(list.Cursor, list.Complete, list.Pages, list.At) = (null, false, 0, Now());
			}

			var watch = Stopwatch.StartNew();
			var pages = 0;
			while (!list.Complete && list.Rows.Count < atLeast && list.Pages < ProgressPagesMost)
			{
				var url = $"/api/v2/progress?status={list.Status}&limit={PageSize}" + (list.Cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(list.Cursor));
				using var doc = await AskAsync(url, cancellationToken).ConfigureAwait(false);
				var root = doc.RootElement;
				if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
				{
					foreach (var item in items.EnumerateArray())
					{
						var done = !(item.TryGetProperty("completed", out var c) && c.ValueKind == JsonValueKind.False);
						if (Text(item, "media_item_id") is { Length: > 0 } id && done == (list.Status == "completed") && Instant(item, "updated_at") is { } at && list.Seen.Add(id))
						{
							list.Rows.Add(new Finished(id, at, Number(item, "position_seconds"), Number(item, "duration_seconds")));
						}
					}
				}

				list.Cursor = root.TryGetProperty("page", out var page) && page.ValueKind == JsonValueKind.Object && page.TryGetProperty("has_more", out var more)
					&& more.ValueKind == JsonValueKind.True && Text(page, "next_cursor") is { Length: > 0 } next ? next : null;
				list.Complete = list.Cursor is null;
				list.Pages++;
				pages++;
			}

			if (pages > 0)
			{
				_log?.LogInformation("Silo index: {Rows} {Status} films and episodes read ({Pages} pages now, {Ms} ms){More}", list.Rows.Count, list.Status, pages,
					watch.ElapsedMilliseconds, list.Complete ? "" : " (more not read: not asked for)");
			}

			return ([.. list.Rows], list.Complete);
		}
		finally
		{
			list.Gate.Release();
		}
	}

	private static double Number(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && n > 0 ? n : 0;

	// ---- content ids ----

	/// <summary>The kind a content id names by its first part (<c>movie</c>, <c>series</c>, <c>season</c>, <c>episode</c>); null for a local id or another form.</summary>
	internal static string? KindOf(string contentId) => contentId.IndexOf('-') is > 0 and var dash ? contentId[..dash] switch
	{
		"movie" or "series" or "season" or "episode" => contentId[..dash],
		_ => null,
	} : null;

	/// <summary>An episode's series, season and episode numbers from its content id (<c>episode-tvdb-73587-1-2</c>); null for any other form.</summary>
	internal static (string Series, int Season, int Episode)? EpisodeParts(string contentId)
	{
		var parts = contentId.Split('-');
		return parts is ["episode", var provider, var id, var season, var episode]
			&& int.TryParse(season, NumberStyles.None, CultureInfo.InvariantCulture, out var s) && int.TryParse(episode, NumberStyles.None, CultureInfo.InvariantCulture, out var e)
			? ($"series-{provider}-{id}", s, e)
			: null;
	}

	internal static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	internal static DateTimeOffset? Instant(JsonElement e, string name) =>
		Text(e, name) is { } at && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : null;

	private long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();
}

/// <summary>Nixie 1.11 (silo, S3): the account's reads this hour passed <see cref="SiloBudget.HourlyMost"/>: no list page is asked until the next.</summary>
public sealed class SiloBudgetSpentException() : Exception($"the account's reads this hour passed {SiloBudget.HourlyMost}");

/// <summary>
/// Nixie 1.11 (silo, S3): Silo's facts of the titles one titles pass read (<see cref="SiloIndexReads.BeginFacts"/>), by the index's title id,
/// and the newest <c>added_at</c> seen: what 1.10's second, native whole read brought, now from the titles' own pages.
/// </summary>
public sealed class SiloIndexFacts
{
	private readonly ConcurrentDictionary<Guid, SiloFacts> _facts = new();
	private long _newest = DateTimeOffset.MinValue.UtcTicks;

	/// <summary>The facts read so far.</summary>
	public IReadOnlyDictionary<Guid, SiloFacts> Read => _facts;

	/// <summary>The newest <c>added_at</c> read; default when none.</summary>
	public DateTimeOffset Newest => Interlocked.Read(ref _newest) is var ticks && ticks == DateTimeOffset.MinValue.UtcTicks ? default : new DateTimeOffset(ticks, TimeSpan.Zero);

	/// <summary>A list card's facts (a film's or a show's; any other is skipped).</summary>
	public void Note(JsonElement card)
	{
		if (SiloCatalogRead.Card(card) is not { Type: not null } read)
		{
			return;
		}

		_facts[SiloIds.Compat(SiloIdKind.Item, read.ContentId)] = read.Facts;
		if (read.Added is { } added)
		{
			var ticks = added.UtcTicks;
			long now;
			do
			{
				now = Interlocked.Read(ref _newest);
			}
			while (ticks > now && Interlocked.CompareExchange(ref _newest, ticks, now) != now);
		}
	}

	/// <summary>
	/// The index's Silo facts after a whole titles pass that began at <paramref name="began"/>: these facts (each title's box set and the
	/// box sets' names kept from <paramref name="had"/>, which no list carries), the whole read's times, Silo's recommendations kept.
	/// </summary>
	public SiloIndex Whole(SiloIndex? had, DateTimeOffset began)
	{
		had ??= SiloIndex.Empty;
		var facts = new Dictionary<Guid, SiloFacts>(_facts.Count);
		foreach (var (id, f) in _facts)
		{
			facts[id] = had.Facts.TryGetValue(id, out var before) && before.BoxSet is { } set && f.BoxSet is null ? f with { BoxSet = set } : f;
		}

		return had with
		{
			Facts = facts,
			WholeAt = began,
			DeltaAt = began,
			DeltaTriedAt = began,
			NewestAdded = Newest == default ? had.NewestAdded : Newest,
			WholeDue = false,
			Untied = 0,
		};
	}

	/// <summary>The index's Silo facts after a read of what was added since, which began at <paramref name="began"/>: these laid over <paramref name="had"/>'s.</summary>
	public SiloIndex Added(SiloIndex? had, DateTimeOffset began)
	{
		had ??= SiloIndex.Empty;
		if (_facts.IsEmpty)
		{
			return had with { DeltaAt = began, DeltaTriedAt = began };
		}

		var facts = new Dictionary<Guid, SiloFacts>(had.Facts);
		foreach (var (id, f) in _facts)
		{
			facts[id] = facts.TryGetValue(id, out var before) && before.BoxSet is { } set && f.BoxSet is null ? f with { BoxSet = set } : f;
		}

		return had with
		{
			Facts = facts,
			DeltaAt = began,
			DeltaTriedAt = began,
			NewestAdded = Newest > had.NewestAdded ? Newest : had.NewestAdded,
		};
	}
}
