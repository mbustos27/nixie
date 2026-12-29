using System.Diagnostics;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.4.1 (big libraries): a library's titles read a page at a time, by sort name, one request after another. A whole
/// library in one request took the server over 100 s on 25,842 movies (the client gave up at 100 s, and the library page
/// stayed empty); a page of a hundred comes back at once, so the first cards show, and the rest follows page by page.
/// <para>
/// The first page is <see cref="FirstPageSize"/> titles, with the library's size. Each page after it is sized from how
/// long the one before took: a page faster than <see cref="PageTarget"/> makes the next one larger (up to twice), one
/// slower than <see cref="SlowPage"/> halves it, and between them a larger one is tried, kept growing only while the time
/// does not grow with it (<see cref="Grow"/>); between <see cref="MinPageSize"/> and <see cref="MaxPageSize"/>, so no
/// request asks for more than <see cref="MaxPageSize"/>. The end is an empty page, or a short one once the first page's
/// count is reached (titles added meanwhile are read too). A page that fails or takes longer than
/// <see cref="PageTimeout"/> is asked again, half as large, after a pause, <see cref="Tries"/> times in all; then the
/// reader stops (<see cref="HasFailed"/>) and what came stays.
/// </para>
/// </summary>
public sealed class LibraryPageReader(IJellyfinClient client, BaseItemDto library)
{
	// 1.6 collections: the same paging over another request (the library index's pages, its people, the played episodes)
	private readonly Func<int, int, bool, CancellationToken, Task<BaseItemDtoQueryResult?>>? _ask;

	/// <summary>Nixie 1.6: pages of <paramref name="ask"/> (start, limit, with the total, cancellation) instead of the library's cards.</summary>
	public LibraryPageReader(BaseItemDto library, Func<int, int, bool, CancellationToken, Task<BaseItemDtoQueryResult?>> ask)
		: this(null!, library) => _ask = ask;
	// end 1.6 collections

	/// <summary>The first page: a screen of cards at the smallest size, at once.</summary>
	public const int FirstPageSize = 100;

	public const int MinPageSize = 50;

	/// <summary>The most titles any one request asks for.</summary>
	public const int MaxPageSize = 1000;

	/// <summary>How long a page should take: pages grow or shrink toward it.</summary>
	public static readonly TimeSpan PageTarget = TimeSpan.FromSeconds(2);

	/// <summary>A page slower than this halves the next one.</summary>
	public static readonly TimeSpan SlowPage = TimeSpan.FromSeconds(6);

	/// <summary>How many times a page is asked before the reader stops.</summary>
	public const int Tries = 3;

	/// <summary>How long one page may take before it is asked again (the client's own limit is 100 s).</summary>
	public static readonly TimeSpan DefaultPageTimeout = TimeSpan.FromSeconds(45);

	/// <summary>How long one page may take here (<see cref="DefaultPageTimeout"/>; tests shorten it).</summary>
	internal TimeSpan PageTimeout { get; init; } = DefaultPageTimeout;

	/// <summary>The pause before try <c>n + 1</c>: 1 s, then 2 s (tests shorten it).</summary>
	internal Func<int, CancellationToken, Task> Pause { get; init; } = (tried, cancellationToken) => Task.Delay(TimeSpan.FromSeconds(tried), cancellationToken);

	/// <summary>Where each page, each try again and the end go (the app's log: a page's time is what a big server costs).</summary>
	public ILogger? Log { get; init; }

	/// <summary>
	/// Nixie 1.12.3 (the review's Major: a kept sort on a big library opened on a grid that shuffled for a minute): the order the pages are
	/// asked in, the one the library shows where the server sorts by it (<see cref="IJellyfinClient.SortsLibraryBy"/>); by title otherwise.
	/// </summary>
	public LibraryOrder Order { get; init; } = LibraryOrder.ByTitle;

	private readonly Stopwatch _reading = new();
	private Guid? _lastFirst;

	/// <summary>Where the next page starts (the titles read so far, as the server counts them).</summary>
	public int Next { get; private set; }

	/// <summary>The library's size as the server counted it with the first page; null before it, or when it did not say.</summary>
	public int? Total { get; private set; }

	/// <summary>The next page's size.</summary>
	public int Size { get; private set; } = FirstPageSize;

	/// <summary>Every page is in.</summary>
	public bool IsDone { get; private set; }

	/// <summary>A page failed every try: the reader stopped with the library part read.</summary>
	public bool HasFailed { get; private set; }

	/// <summary>The requests made, tried again ones too.</summary>
	public int Requests { get; private set; }

	/// <summary>
	/// The first page and the library's size; null when it failed (asked once: the page offers Retry). Throws
	/// <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> is cancelled.
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>?> ReadFirstAsync(CancellationToken cancellationToken = default)
	{
		_reading.Restart();
		var (answer, took) = await AskAsync(0, FirstPageSize, withTotal: true, cancellationToken).ConfigureAwait(false);
		cancellationToken.ThrowIfCancellationRequested();
		if (answer?.Items is not { } items)
		{
			HasFailed = true;
			Log?.LogWarning("Library {Library}: the first page failed or took over {Seconds} s", library.Name, PageTimeout.TotalSeconds);
			return null;
		}

		Total = answer.TotalRecordCount is >= 0 and var total && (total > 0 || items.Count == 0) ? total : null;
		Took(items.Count, FirstPageSize, took, items);
		return items;
	}

	/// <summary>
	/// The next page; null when every page is in (<see cref="IsDone"/>) or a page failed every try (<see cref="HasFailed"/>).
	/// Throws <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> is cancelled.
	/// </summary>
	/// <remarks>
	/// Nixie 1.23.10 (the Libraries review's Major 2): a page that failed while the server's own pause runs (native Silo's 429 or 503 with a
	/// <c>Retry-After</c>: <see cref="IJellyfinClient.PauseAsked"/>) waits the pause out and is asked again, the same size, and the wait is
	/// no failed try. One pause of 30 s used up all three tries in 3 s (each failed at once, with nothing sent), and the library stayed part
	/// read. A pause of up to <see cref="PauseMost"/> is waited, <see cref="PausesMost"/> in a row for one page; past either the reader
	/// stops (<see cref="HasFailed"/>) and <see cref="Resume"/> lets it go on from the same page. Not with
	/// <paramref name="waitPauses"/> off (a first screen that waits on this page: it fails as before, and its page says why).
	/// </remarks>
	public async Task<IReadOnlyList<BaseItemDto>?> ReadNextAsync(CancellationToken cancellationToken = default, bool waitPauses = true)
	{
		if (IsDone || HasFailed)
		{
			return null;
		}

		// the person asked to go on (Resume) while the server's pause still runs: that one pause is waited out, up to AskedPauseMost
		if (_asked)
		{
			_asked = false;
			if (waitPauses && PauseLeft() is var left && left > PauseMost && left <= AskedPauseMost)
			{
				Log?.LogInformation("Library {Library}: asked to go on; the server's pause has {Seconds:0} s left, then the page from {Start}", library.Name, left.TotalSeconds, Next);
				await WaitOutAsync(left, cancellationToken).ConfigureAwait(false);
			}
		}

		var pauses = 0;
		for (var tried = 1; ; tried++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var size = Size;
			// a pause still running that is longer than is waited: the page would fail with nothing sent
			(BaseItemDtoQueryResult? Answer, TimeSpan Took) asked = waitPauses && PauseLeft() > PauseMost
				? (null, TimeSpan.Zero)
				: await AskAsync(Next, size, withTotal: false, cancellationToken, ErrorsFailAPage).ConfigureAwait(false);
			var (answer, took) = asked;
			cancellationToken.ThrowIfCancellationRequested();
			if (answer?.Items is { } items)
			{
				Took(items.Count, size, took, items);
				return items;
			}

			// 1.23.10: the server asked for a pause: waited out, then the same page again; not a failed try
			if (waitPauses && PauseLeft() is var pause && pause > TimeSpan.Zero)
			{
				if (pause > PauseMost || pauses >= PausesMost)
				{
					HasFailed = true;
					Log?.LogWarning("Library {Library}: stopped at {Read} of {Total} titles: the server asked for a pause of {Seconds:0} s ({Pauses} waited for this page)", library.Name, Next, Total?.ToString() ?? "?", pause.TotalSeconds, pauses);
					return null;
				}

				// 1.23.11: from the second pause in a row the page is asked half as large. A page of 1,000 titles is several requests to
				// Silo; a server that asks for a pause before they are all through was asked the same ones again after each pause, and the
				// page never came
				if (pauses >= 1)
				{
					Size = Math.Max(MinPageSize, size / 2);
				}

				pauses++;
				tried--;
				Log?.LogInformation("Library {Library}: the server asked for a pause; the page from {Start} is asked again in {Seconds:0.0} s ({Size} titles)", library.Name, Next, pause.TotalSeconds, Size);
				await WaitOutAsync(pause, cancellationToken).ConfigureAwait(false);
				continue;
			}

			// failed or too slow: smaller, after a pause
			Size = Math.Max(MinPageSize, size / 2);
			Log?.LogWarning("Library {Library}: the page from {Start} ({Size} titles) failed or took over {Seconds} s (try {Try} of {Tries})", library.Name, Next, size, PageTimeout.TotalSeconds, tried, Tries);
			if (tried >= Tries)
			{
				HasFailed = true;
				Log?.LogWarning("Library {Library}: stopped at {Read} of {Total} titles", library.Name, Next, Total?.ToString() ?? "?");
				return null;
			}

			await Pause(tried, cancellationToken).ConfigureAwait(false);
		}
	}

	// ---- Nixie 1.23.10: the server's own pause -----------------------------------------------------------------------------------

	/// <summary>The longest pause the server asks for that a page waits out; a longer one stops the reader (the page offers to go on).</summary>
	public static readonly TimeSpan PauseMost = TimeSpan.FromMinutes(2);

	/// <summary>How many pauses in a row one page waits out before the reader stops.</summary>
	public const int PausesMost = 3;

	// what is left of the pause the server asked for (none for a reader of another request: it has no client)
	private TimeSpan PauseLeft() => client is null ? TimeSpan.Zero : client.PauseAsked;

	/// <summary>
	/// A reader that stopped part way (<see cref="HasFailed"/>, after its first page) reads on from the page it stopped at with the next
	/// <see cref="ReadNextAsync"/>. False when there is nothing to go on with.
	/// </summary>
	public bool Resume()
	{
		if (!HasFailed || IsDone || Next <= 0)
		{
			return false;
		}

		HasFailed = false;
		_asked = true;
		return true;
	}

	/// <summary>
	/// The longest pause waited out once the person asked to go on (<see cref="Resume"/>): the button would else do nothing they can see
	/// for as long as the server's pause runs. A longer one stops the reader again at once.
	/// </summary>
	public static readonly TimeSpan AskedPauseMost = TimeSpan.FromMinutes(10);

	private bool _asked;
	// end 1.23.10

	// ---- Nixie 1.23.11 (1.23.10's known issues) ------------------------------------------------------------------------------------

	/// <summary>
	/// Told when a pause the server asked for begins to be waited out (how long is left of it) and when the wait is over
	/// (<see cref="TimeSpan.Zero"/>; cancelled too), so the page can say that it waits and why: for up to two minutes a pause (ten after
	/// "Load the rest") the count stood still at "Loading…", as a load that is stuck does. Called on the reader's thread.
	/// </summary>
	public Action<TimeSpan>? Waiting { get; set; }

	private async Task WaitOutAsync(TimeSpan left, CancellationToken cancellationToken)
	{
		Waiting?.Invoke(left);
		try
		{
			await client.WaitOutPause(cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			Waiting?.Invoke(TimeSpan.Zero);
		}
	}

	/// <summary>
	/// The read stopped outside the reader (the wait for a pause threw, or its caller did while it took a page in): the reader counts
	/// as stopped part way (<see cref="HasFailed"/>), so <see cref="Resume"/> reads on from the next page. A read that stopped this way
	/// had no "Load the rest": only R went past it, from the start. Nothing to stop once every page is in.
	/// </summary>
	public void Stop()
	{
		if (IsDone || HasFailed)
		{
			return;
		}

		HasFailed = true;
		Log?.LogWarning("Library {Library}: stopped at {Read} of {Total} titles: the read ended on an error", library.Name, Next, Total?.ToString() ?? "?");
	}
	// end 1.23.11

	/// <summary>Every page, one after another; null when one failed every try.</summary>
	/// <remarks>
	/// Nixie 1.23.10 (the review round): the server's pauses are not waited out here. Its callers show nothing until every page is in (a
	/// saved filter's page), so a pause held the page on its loading state for minutes with no word; it fails as in 1.23.9, in about 3 s,
	/// and the page says why with Try again.
	/// </remarks>
	public async Task<IReadOnlyList<BaseItemDto>?> ReadAllAsync(CancellationToken cancellationToken = default)
	{
		if (await ReadFirstAsync(cancellationToken).ConfigureAwait(false) is not { } first)
		{
			return null;
		}

		var all = new List<BaseItemDto>(first);
		while (await ReadNextAsync(cancellationToken, waitPauses: false).ConfigureAwait(false) is { } page)
		{
			all.AddRange(page);
		}

		return HasFailed ? null : all;
	}

	/// <summary>
	/// The next page's size from the last one's: <paramref name="size"/> titles took <paramref name="took"/>. Faster than
	/// <see cref="PageTarget"/>: larger, toward it, at most twice; slower than <see cref="SlowPage"/>: half; else the same.
	/// Between <see cref="MinPageSize"/> and <see cref="MaxPageSize"/>.
	/// </summary>
	public static int NextSize(int size, TimeSpan took)
	{
		int next;
		if (took < PageTarget)
		{
			next = (int)Math.Round(Math.Min(size * 2.0, size * PageTarget.TotalSeconds / Math.Max(took.TotalSeconds, 0.001)));
		}
		else if (took > SlowPage)
		{
			next = size / 2;
		}
		else
		{
			next = size; // a server whose requests cost the same whatever their size is not asked ever smaller pages
		}

		return Math.Clamp(next, MinPageSize, MaxPageSize);
	}

	/// <summary>
	/// The next size after a page: <see cref="NextSize"/>, but between the target and a slow page (where it would hold) a
	/// larger page is tried once, and pages go on growing while twice the titles do not take half again as long: a server
	/// whose requests cost the same whatever their size is read in large pages, not a hundred at a time.
	/// </summary>
	internal static int Grow(int size, TimeSpan took, int lastSize, TimeSpan lastTook, ref bool triedLarger)
	{
		var next = NextSize(size, took);
		if (next != size || took < PageTarget || took > SlowPage)
		{
			return next;
		}

		if (lastSize > 0 && size > lastSize && took.TotalSeconds < lastTook.TotalSeconds * 1.5)
		{
			return Math.Min(MaxPageSize, size * 2); // twice the titles, about the same time: the cost is the request's
		}

		if (!triedLarger)
		{
			triedLarger = true;
			return Math.Min(MaxPageSize, size * 2);
		}

		return size;
	}

	private int _lastSize;
	private TimeSpan _lastTook;
	private bool _triedLarger;

	private void Took(int count, int asked, TimeSpan took, IReadOnlyList<BaseItemDto> items)
	{
		var start = Next;
		Next += count;
		Size = Grow(asked, took, _lastSize, _lastTook, ref _triedLarger);
		(_lastSize, _lastTook) = (asked, took);
		// done: an empty page, or a short one with the server's count reached (or none said). The count only says how many
		// to expect: titles added since are read too (a full page at the count asks once more), and a short page under the
		// count (a title removed, a proxy's short answer) asks once more from where it ended
		IsDone = count == 0 || (count < asked && (Total is not { } expected || Next >= expected));
		// a server that leaves StartIndex out answers the first titles again: stop rather than read them for ever
		var first = items.Count > 0 ? items[0].Id : null;
		if (!IsDone && start > 0 && first is not null && first == _lastFirst)
		{
			IsDone = true;
			Log?.LogWarning("Library {Library}: the page from {Start} began with the same title as the one before; stopped", library.Name, start);
		}

		_lastFirst = first ?? _lastFirst;
		Log?.LogDebug("Library {Library}: titles {From} to {To} in {Ms} ms (next page {Size})", library.Name, start, Next, (int)took.TotalMilliseconds, Size);
		if (IsDone)
		{
			Log?.LogInformation("Library {Library}: {Read} titles in {Requests} requests, {Seconds:0.0} s", library.Name, Next, Requests, _reading.Elapsed.TotalSeconds);
		}
	}

	/// <summary>
	/// Nixie 1.23.11 (the library page sets it): a page after the first whose request throws (anything but the caller's own
	/// cancellation) is a failed try, as one answered with nothing is: asked again, smaller, and after <see cref="Tries"/> the reader
	/// stops where "Load the rest" goes on. The throw ended the whole read with no way on but R. The first page still throws: its page
	/// shows the failure's own words. Off for the other readers (the index's, a saved filter's), whose callers handle the throw.
	/// </summary>
	public bool ErrorsFailAPage { get; init; }

	private async Task<(BaseItemDtoQueryResult? Answer, TimeSpan Took)> AskAsync(int start, int limit, bool withTotal, CancellationToken cancellationToken, bool errorsFail = false)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(PageTimeout);
		Requests++;
		var started = Stopwatch.GetTimestamp();
		// 1.6 collections: _ask; 1.12.3: a library's pages in the order asked (by title as before: the same request)
		// Nixie 1.12.5 (the 35 s freeze after a sort on a 191,000-title server): asked with no context. Asked from the window (the
		// library page reads its pages there), a client whose awaits keep the caller's context (Silo's) came back to the window with
		// the answer and read it there: the text, the JSON and the 1,000 cards of every page, a page every half second. Without the
		// context its awaits come back on the thread pool; a client that answers at once still answers at once
		Task<BaseItemDtoQueryResult?> asked;
		var context = SynchronizationContext.Current;
		SynchronizationContext.SetSynchronizationContext(null);
		try
		{
			asked = _ask is { } ask ? ask(start, limit, withTotal, timeout.Token)
				: Order.IsByTitle ? client.GetLibraryItems(library, start, limit, withTotal, timeout.Token)
				: client.GetLibraryItems(library, Order, start, limit, withTotal, timeout.Token);
		}
		catch (Exception ex) when (errorsFail && !cancellationToken.IsCancellationRequested)
		{
			return Threw(ex, start, started);
		}
		finally
		{
			SynchronizationContext.SetSynchronizationContext(context);
		}

		try
		{
			var answer = await asked.ConfigureAwait(false);
			return (answer, Stopwatch.GetElapsedTime(started));
		}
		catch (Exception ex) when (errorsFail && !cancellationToken.IsCancellationRequested)
		{
			return Threw(ex, start, started);
		}
	}

	// 1.23.11: the kind of error only (its message may name a title or an address)
	private (BaseItemDtoQueryResult? Answer, TimeSpan Took) Threw(Exception ex, int start, long started)
	{
		Log?.LogWarning("Library {Library}: the page from {Start} ended on an error ({Error})", library.Name, start, ex.GetType().Name);
		return (null, Stopwatch.GetElapsedTime(started));
	}
}

/// <summary>
/// Nixie 1.12.3: the order a library's pages are asked in: a key of the Sort menu and its direction. By title (A to Z) is what every
/// server was always asked; another key only where the server sorts by it (<see cref="IJellyfinClient.SortsLibraryBy"/>).
/// </summary>
public readonly record struct LibraryOrder(ItemSortBy SortBy, SortOrder Order)
{
	public static LibraryOrder ByTitle { get; } = new(ItemSortBy.Name, SortOrder.Ascending);

	public bool IsByTitle => SortBy is ItemSortBy.Name or ItemSortBy.SortName && Order == SortOrder.Ascending;

	public bool Descending => Order == SortOrder.Descending;

	public override string ToString() => $"{SortBy} {(Descending ? "descending" : "ascending")}";
}
