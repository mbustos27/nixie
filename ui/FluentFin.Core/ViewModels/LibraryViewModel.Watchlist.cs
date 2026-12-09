using System.Reactive.Concurrency;
using System.Reactive.Linq;
using DynamicData.Binding;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (Silo extras, B6): a library's watchlist filter ("On your watchlist") and sort ("Added to watchlist"), on a native Silo sign-in only
/// (<see cref="Watchlists.Of"/>). Both work on this PC from the marks the library's own cards brought (<c>user_state.in_watchlist</c>); the list's
/// order is read behind the first page (one request of the list, shared with Home's row), never on an interaction path. A title put on or taken
/// off the watchlist (the menu, Silo's own apps) is filtered and sorted again at once. Kept across Back with the other filters and sorts.
/// The 1.12 review (Minor): the list is read only while the sort is the watchlist's (the filter needs the marks alone), once a visit, and the
/// list read is kept ten minutes (<see cref="SiloClient.WatchlistKept"/>): a visit with neither on asks nothing.
/// </summary>
public partial class LibraryViewModel
{
	private IDisposable? _watchlistChanges;
	private bool _watchlistOrderAsked; // 1.12 review (Minor): the list's order asked for this visit

	/// <summary>The watchlist's filter and sort are offered: a native Silo sign-in.</summary>
	public bool HasWatchlist => Watchlists.Of(JellyfinClient) is not null;

	/// <summary>The list's order, once it is read (tests wait for it).</summary>
	public Task WatchlistOrderRead { get; private set; } = Task.CompletedTask;

	private void ListenToWatchlist()
	{
		if (Watchlists.Of(JellyfinClient) is null)
		{
			return;
		}

		_watchlistChanges?.Dispose();
		_watchlistChanges = Watchlists.Changed
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(changed =>
			{
				if ((Filter.Watchlist || SortBy == LibraryBrowse.WatchlistOrder) && changed.Any(_byId.ContainsKey))
				{
					WatchlistMoved();
				}
			});

		// the list's order, behind the first page (a sort by it places each title once it's in): only for the watchlist's sort
		WatchlistSortChosen();
	}

	// 1.12 review (Minor): the sort is the watchlist's (kept, put back, or picked): its order read once this visit (the list kept ten minutes
	// answers with no request)
	private void WatchlistSortChosen()
	{
		if (SortBy != LibraryBrowse.WatchlistOrder || _watchlistChanges is null || _watchlistOrderAsked || Watchlists.Of(JellyfinClient) is not { } list)
		{
			return;
		}

		_watchlistOrderAsked = true;
		WatchlistOrderRead = ReadWatchlistOrderAsync(list);
	}

	private async Task ReadWatchlistOrderAsync(IWatchlist list)
	{
		if (await list.ReadAsync() is not null && SortBy == LibraryBrowse.WatchlistOrder)
		{
			await Observable.Start(WatchlistMoved, RxSchedulers.MainThreadScheduler); // WatchlistOrderRead ends once the cards are placed
		}
	}

	// the titles filtered and sorted again where the watchlist decides (each card already drawn stays)
	private void WatchlistMoved()
	{
		// 1.12.5 (the review of 5894db4b, Major): the titles' places changed under the same sort: a big library's order kept (merged into
		// by later pages) is the old one, and is made again from every title
		_ordered = null;
		Show();
		Recount();
		UpdateBrowse();
		OnPropertyChanged(nameof(CanSaveFilter)); // the 1.12 review (Major): with the filter on, Save as collection saves the titles shown
	}

	private void StopWatchlist()
	{
		_watchlistChanges?.Dispose();
		_watchlistChanges = null;
		_watchlistOrderAsked = false; // the next visit (Back) reads it again if it's due
	}

	/// <summary>
	/// The watchlist's sort: its titles by when each was added (newest first, or oldest), then those on it whose place isn't read yet, then the
	/// titles not on it (in the tie-break's order, by title), whichever the direction.
	/// </summary>
	private SortExpressionComparer<BaseItemViewModel> WatchlistComparer(SortOrder order)
	{
		var client = JellyfinClient;
		int Bucket(BaseItemViewModel x) => Watchlists.Of(client) is { } list && x.Id is { } id
			? list.AddedOrder(id) is not null ? 0 : list.OnWatchlist(id) == true ? 1 : 2
			: 2;
		long Place(BaseItemViewModel x) => x.Id is { } id && Watchlists.Of(client)?.AddedOrder(id) is { } place ? place : 0;
		var first = SortExpressionComparer<BaseItemViewModel>.Ascending(x => Bucket(x));
		return order == SortOrder.Descending ? first.ThenByDescending(x => Place(x)) : first.ThenByAscending(x => Place(x));
	}
}
