using System.Globalization;
using System.Text.Json;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>What one read of <see cref="SiloPager"/> brought: the items, the catalog's total when known, and whether the list ended.</summary>
public sealed record SiloRange<T>(IReadOnlyList<T> Items, int? Total, bool TotalExact, bool End);

/// <summary>
/// Nixie 1.11 (silo, S2): Nixie's offset ranges served from Silo's cursor pages (<c>listCatalogItems</c>). Silo pages by cursor only, and a
/// cursor is signed over the whole query, its <c>limit</c> too (not <c>cursor</c>, <c>seek</c> or <c>skip_total</c>; seen on the QA
/// server), so a pager reads one query in fixed pages of <see cref="Size"/> (<see cref="ScreenPage"/> for what a screen shows,
/// <see cref="BulkPage"/> for bulk reads):
/// <list type="bullet">
/// <item><b>In order:</b> each page's <c>next_cursor</c> is kept under the offset it starts at, so the next range goes on from there.</item>
/// <item><b>A jump</b> (an offset no cursor starts at) is the query's <c>window_cursor</c> sent back as <c>cursor=</c> with
/// <c>seek=</c> the offset (Silo has no <c>window_cursor</c> parameter: 422), or <c>seek=</c> alone before any window is known.</item>
/// <item><b><c>invalid_cursor</c></b> (a cursor of another query, or one the server no longer takes): every cursor is forgotten and the page
/// asked again by <c>seek</c>, once per read; a second one fails the read.</item>
/// <item><b>The total</b> is the catalog's <c>total</c> (exact or an estimate, <see cref="TotalExact"/>), asked with the first page only
/// (later pages skip it: <c>skip_total=true</c>); reaching the end makes it exact.</item>
/// <item>The rest of a page a range didn't need is kept for a minute, so the next range starting there asks nothing.</item>
/// </list>
/// One read at a time (a pager is one query's). Never logs a cursor.
/// </summary>
public sealed class SiloPager
{
	/// <summary>A screen's page (what Moonfin reads too).</summary>
	public const int ScreenPage = 100;

	/// <summary>A bulk read's page: the most Silo gives.</summary>
	public const int BulkPage = 200;

	/// <summary>The most cursors one pager keeps (a jump past them seeks).</summary>
	public const int CursorsMost = 4096;

	/// <summary>How long the rest of a page is kept for the next range.</summary>
	public static readonly TimeSpan RestKeptFor = TimeSpan.FromMinutes(1);

	/// <summary>
	/// The review's Major 1: how long the cursors, the window and the total are kept. The window carries Silo's insertion fence, so a title
	/// added (or removed) after it would be missing from (or twice in) a later jump, and the total would stay as it was: past this, the
	/// next page is sought afresh, with a new fence and the total asked again. A read from the start drops the pager anyway (SiloClient).
	/// </summary>
	public static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(3);

	// when the current window was given (the first answer since this pager began or forgot)
	private long _windowAt;

	private readonly Func<string, CancellationToken, Task<JsonDocument>> _get;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly Dictionary<int, string> _cursorAt = [];
	private string? _window;

	// the rest of the last page: its items from Offset on, and what followed it
	private (int Offset, JsonElement[] Items, bool HasMore, long At)? _rest;

	// the last page's first title and where it began (a page that begins with it again elsewhere: the server ignored the cursor)
	private (string Id, int Offset)? _lastFirst;

	/// <param name="get">An authenticated read of Silo's API (refreshed, budgeted); throws <see cref="SiloException"/>.</param>
	/// <param name="query">The query, its path and filters, without <c>limit</c>, <c>cursor</c>, <c>seek</c> or <c>skip_total</c>.</param>
	/// <param name="size">The page size: <see cref="ScreenPage"/> or <see cref="BulkPage"/>.</param>
	public SiloPager(Func<string, CancellationToken, Task<JsonDocument>> get, string query, int size)
	{
		_get = get;
		Query = query;
		Size = Math.Clamp(size, 1, BulkPage);
	}

	public string Query { get; }

	public int Size { get; }

	/// <summary>The catalog's total for the query, when an answer said it; null before.</summary>
	public int? Total { get; private set; }

	/// <summary>Whether <see cref="Total"/> is exact (else Silo's estimate).</summary>
	public bool TotalExact { get; private set; }

	/// <summary>The requests made (every try).</summary>
	public int Requests { get; private set; }

	/// <summary>How many reads started over after <c>invalid_cursor</c>.</summary>
	public int Restarts { get; private set; }

	/// <summary>Tests: the clock (milliseconds).</summary>
	internal Func<long> Ticks { get; init; } = () => Environment.TickCount64;

	/// <summary>
	/// The items from <paramref name="start"/>, at most <paramref name="count"/>, each through <paramref name="map"/> (null: left out, but
	/// counted: offsets are the server's). Throws <see cref="SiloException"/> when a page couldn't be read (after one restart for
	/// <c>invalid_cursor</c>), or cancellation.
	/// </summary>
	public async Task<SiloRange<T>> ReadAsync<T>(int start, int count, bool withTotal, Func<JsonElement, T?> map, CancellationToken cancellationToken) where T : class
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			var items = new List<T>(Math.Clamp(count, 0, 1000));
			var offset = Math.Max(0, start);
			var taken = 0;
			var restarted = false;
			var end = false;
			while (taken < count && !end)
			{
				cancellationToken.ThrowIfCancellationRequested();
				if (Rest(offset) is { } rest)
				{
					// this read goes on inside the last page: its rest first, then (when more follows) the page its cursor starts
					var used = Take(rest.Items, offset - rest.Offset, count - taken, map, items);
					taken += used;
					offset += used;
					if (offset >= rest.Offset + rest.Items.Length)
					{
						_rest = null;
						end = !rest.HasMore;
					}

					continue;
				}

				JsonDocument doc;
				try
				{
					doc = await PageAt(offset, withTotal && Total is null, cancellationToken).ConfigureAwait(false);
				}
				catch (SiloException ex) when (ex.Code == "invalid_cursor" && !restarted)
				{
					restarted = true;
					Restarts++;
					Forget();
					continue;
				}

				using (doc)
				{
					var root = doc.RootElement;
					var page = root.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray()] : System.Array.Empty<JsonElement>();
					var hasMore = Paging(root, out var next);

					// a server that ignores the cursor answers its first page again: the read ends there, never a loop
					var first = page.Length > 0 ? SiloCatalogMap.Text(page[0], "content_id") : null;
					if (first is not null && _lastFirst is { } last && last.Id == first && last.Offset != offset)
					{
						_cursorAt.Clear();
						end = true;
						continue;
					}

					_lastFirst = first is null ? _lastFirst : (first, offset);
					if (hasMore && next is not null && page.Length > 0)
					{
						KeepCursor(offset + page.Length, next);
					}

					if (!hasMore && page.Length > 0)
					{
						Total = offset + page.Length; // the end: exact
						TotalExact = true;
					}

					var used = Take(page, 0, count - taken, map, items);
					_rest = used < page.Length ? (offset + used, [.. page.Skip(used).Select(x => x.Clone())], hasMore, Ticks()) : null;
					taken += used;
					offset += used;
					end = page.Length == 0 || (!hasMore && used >= page.Length);
				}
			}

			return new SiloRange<T>(items, Total, TotalExact, end);
		}
		finally
		{
			_gate.Release();
		}
	}

	// page[from..], at most want of them, mapped (a null is left out but counted: the offsets are the server's); how many were used
	private static int Take<T>(IReadOnlyList<JsonElement> page, int from, int want, Func<JsonElement, T?> map, List<T> into) where T : class
	{
		var used = 0;
		for (var i = from; i < page.Count && used < want; i++, used++)
		{
			if (map(page[i]) is { } mapped)
			{
				into.Add(mapped);
			}
		}

		return used;
	}

	// the kept rest of the last page when this offset is in it and it is fresh. It never holds a page's first item (a read from the start
	// of a page, a refresh, asks afresh); a read elsewhere lets it go
	private (int Offset, JsonElement[] Items, bool HasMore, long At)? Rest(int offset)
	{
		if (_rest is not { } rest)
		{
			return null;
		}

		if (Ticks() - rest.At > RestKeptFor.TotalMilliseconds || offset < rest.Offset || offset >= rest.Offset + rest.Items.Length)
		{
			_rest = null;
			return null;
		}

		return rest;
	}

	private Task<JsonDocument> PageAt(int offset, bool withTotal, CancellationToken cancellationToken)
	{
		if (_window is not null && Ticks() - _windowAt > KeptFor.TotalMilliseconds)
		{
			Forget(); // too old: a new fence, and the total asked again with the next page that wants it
			Total = null;
			TotalExact = false;
			withTotal = true;
		}

		var path = With(Query, "limit", Size.ToString(CultureInfo.InvariantCulture));
		if (offset > 0)
		{
			if (_cursorAt.TryGetValue(offset, out var cursor))
			{
				path = With(path, "cursor", cursor);
			}
			else
			{
				if (_window is { } window)
				{
					path = With(path, "cursor", window);
				}

				path = With(path, "seek", offset.ToString(CultureInfo.InvariantCulture));
			}
		}

		if (!withTotal)
		{
			path = With(path, "skip_total", "true");
		}

		Requests++;
		return ReadPage(path, offset, withTotal, cancellationToken);
	}

	private async Task<JsonDocument> ReadPage(string path, int offset, bool withTotal, CancellationToken cancellationToken)
	{
		var doc = await _get(path, cancellationToken).ConfigureAwait(false);
		var root = doc.RootElement;
		if (SiloCatalogMap.Text(root, "window_cursor") is { Length: > 0 } window && _window is null)
		{
			_window = window;
			_windowAt = Ticks();
		}

		// a total only from an answer that counted (skip_total answers 0, not exact); past the end Silo answers 0 too
		if (withTotal && root.TryGetProperty("total", out var total) && total.ValueKind == JsonValueKind.Number && total.TryGetInt32(out var n) && (n > 0 || offset == 0))
		{
			Total = n;
			TotalExact = SiloCatalogMap.Bool(root, "total_exact") == true;
		}

		return doc;
	}

	private static bool Paging(JsonElement root, out string? next)
	{
		next = null;
		if (!root.TryGetProperty("page", out var page) || page.ValueKind != JsonValueKind.Object)
		{
			return false; // a bounded collection: one page
		}

		next = SiloCatalogMap.Text(page, "next_cursor") is { Length: > 0 } cursor ? cursor : null;
		return SiloCatalogMap.Bool(page, "has_more") == true;
	}

	private void KeepCursor(int offset, string cursor)
	{
		if (_cursorAt.Count >= CursorsMost)
		{
			_cursorAt.Clear();
		}

		_cursorAt[offset] = cursor;
	}

	/// <summary>Every cursor and the window are forgotten (after <c>invalid_cursor</c>): the next page is sought afresh.</summary>
	public void Forget()
	{
		_cursorAt.Clear();
		_window = null;
		_rest = null;
		_lastFirst = null;
	}

	/// <summary><paramref name="query"/> with one more parameter, its value escaped.</summary>
	public static string With(string query, string name, string value) =>
		query + (query.Contains('?', StringComparison.Ordinal) ? "&" : "?") + name + "=" + Uri.EscapeDataString(value);
}

/// <summary>
/// Nixie 1.11 (silo, S2): Nixie's sorts on Silo's catalog, which sorts by one term (<c>sort=field</c> or <c>-field</c>). The fields Silo takes
/// (seen on the QA server): <c>title</c>, <c>year</c>, <c>release_date</c>, <c>added_at</c>, <c>runtime</c>, <c>rating_tmdb</c>,
/// <c>rating_imdb</c>, <c>rating_rt_critic</c>; <c>rating</c>, <c>random</c>, <c>play_count</c> and <c>viewed_at</c> are refused (422).
/// docs\SILO-NATIVE.md "The catalog" has the table.
/// </summary>
public static class SiloSorts
{
	/// <summary>
	/// The term for Nixie's sort; null for one Silo has no term for: date played is the history list itself (<c>source=history</c>, its
	/// own order, newest first), and random, play count and the rest fall back to the title (the caller's own order).
	/// </summary>
	public static string? Term(ItemSortBy by, bool descending)
	{
		var field = by switch
		{
			ItemSortBy.SortName or ItemSortBy.Name or ItemSortBy.SeriesSortName => "title",
			ItemSortBy.ProductionYear => "year",
			ItemSortBy.PremiereDate => "release_date",
			ItemSortBy.DateCreated => "added_at",
			ItemSortBy.Runtime => "runtime",
			ItemSortBy.CommunityRating => "rating_tmdb",
			ItemSortBy.CriticRating => "rating_rt_critic",
			_ => null,
		};

		return field is null ? null : descending ? "-" + field : field;
	}

	/// <summary>Whether Nixie's sort is the history list (date played): <c>source=history</c>, not a sort term.</summary>
	public static bool IsHistory(ItemSortBy by) => by is ItemSortBy.DatePlayed or ItemSortBy.SeriesDatePlayed;
}
