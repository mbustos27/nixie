using System.Collections.ObjectModel;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (Silo extras, B6): Home's "Your watchlist" row, on a native Silo sign-in only (<see cref="Watchlists.Of"/>): the library's titles on
/// the profile's watchlist, newest entry first, after Up next in every theme. It's in Home's saved page, so it paints at once and the read fills
/// in behind (a failed read keeps what shows). A title taken off the watchlist (the menu, Silo's own apps) leaves the row at once; one put on it
/// has the row read again. A Jellyfin server has no row: nothing is asked there.
/// </summary>
public partial class HomeViewModel
{
	/// <summary>How many titles the row shows.</summary>
	public const int WatchlistRowLength = 40;

	/// <summary>The row's titles, newest entry first.</summary>
	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> WatchlistItems { get; set; } = [];

	/// <summary>The row shows: a Silo sign-in with titles on its watchlist.</summary>
	[ObservableProperty]
	public partial bool HasWatchlistItems { get; set; }

	/// <summary>The row's title.</summary>
	public string WatchlistTitle => WatchlistWords.RowTitle;

	// the whole read's titles (the row shows the first WatchlistRowLength): a title already among them asks nothing again
	private HashSet<Guid> _watchlistRead = [];

	// the marks' version (Watchlists.Version) the last saved page's row was read at, in this run of the app; and the one this Home's row reflects
	private static long s_savedWatchlistVersion;
	private long _watchlistVersion = Interlocked.Read(ref s_savedWatchlistVersion);
	private IReadOnlyList<BaseItemDto> _watchlistAll = [];
	private bool _watchlistWhole = true; // 1.12 review (Minor): the row's read was the whole list (else See all reads the rest)
	private int _watchlistAsking;

	partial void OnWatchlistItemsChanged(ObservableCollection<BaseItemViewModel> value) => HasWatchlistItems = value.Count > 0 && !SiloHides(HomeRowKey.Watchlist); // 1.13 (silo2, #18)

	/// <summary>The row's See all: every title of the list read (up to <see cref="SiloClient.WatchlistMost"/>), newest first, without those taken off since.</summary>
	public IReadOnlyList<BaseItemViewModel> WatchlistSeeAll()
	{
		var list = Watchlists.Of(JellyfinClient);
		return [.. _watchlistAll.Where(x => list?.OnWatchlist(x.Id) != false).Select(BaseItemViewModel.FromDto)];
	}

	/// <summary>
	/// The 1.12 review (Minor): what See all opens: the titles the row read at once, and, when that wasn't the whole list (the row reads only
	/// the pages its newest titles need), the rest read when See all opens (<see cref="ItemGridRequest.Rest"/>).
	/// </summary>
	public ItemGridRequest WatchlistSeeAllRequest()
	{
		var client = JellyfinClient;
		return new ItemGridRequest(WatchlistTitle, WatchlistSeeAll())
		{
			Rest = _watchlistWhole ? null : async cancellationToken =>
			{
				if (Watchlists.Of(client) is not { } list || await list.ReadAsync(cancellationToken) is not { } all)
				{
					return null;
				}

				return [.. all.Where(x => list.OnWatchlist(x.Id) != false).Select(BaseItemViewModel.FromDto)];
			},
			// Nixie 1.13 review (Minor): each time the grid opens (Back too, whose rest is the one kept), a title taken off since stays off
			Shows = x => Watchlists.Of(client)?.OnWatchlist(x.Id) != false,
		};
	}

	private void ShowWatchlist(IReadOnlyList<BaseItemDto> items, bool whole = true)
	{
		_watchlistAll = items;
		_watchlistWhole = whole;
		var shown = items.Take(WatchlistRowLength).ToList();
		if (!KeepCards(WatchlistItems, shown))
		{
			WatchlistItems = [.. shown.Select(BaseItemViewModel.FromDto)];
		}

		HasWatchlistItems = WatchlistItems.Count > 0 && !SiloHides(HomeRowKey.Watchlist); // 1.13 (silo2, #18): unless the profile hid it on Silo
	}

	/// <summary>Reads the row (none on Jellyfin: the saved row, which only a Silo sign-in has, stays as it is); a failed read keeps what shows.</summary>
	private async Task UpdateWatchlistRow(Func<bool>? newest = null)
	{
		if (Watchlists.Of(JellyfinClient) is not { } list)
		{
			return;
		}

		var version = Watchlists.Version;
		var read = await list.ReadNewestAsync(WatchlistRowLength); // 1.12 review (Minor): the pages the row needs; its duration is logged by the read
		if (read is null || newest?.Invoke() == false)
		{
			return;
		}

		_watchlistRead = [.. read.Items.Select(x => x.Id).OfType<Guid>()];
		_watchlistVersion = version;
		ShowWatchlist(read.Items, read.Whole);
	}

	/// <summary>The saved page was written with this Home's row: a Home made later over it knows which changes it has.</summary>
	private void WatchlistSaved() => Interlocked.Exchange(ref s_savedWatchlistVersion, _watchlistVersion);

	/// <summary>
	/// Home shows again (a new visit over a fresh saved page, or Back): a watchlist change made while it wasn't listening (the library's menu, a
	/// title's page) has its row read again, behind what shows.
	/// </summary>
	private void CatchUpWatchlist()
	{
		if (Watchlists.Of(JellyfinClient) is not null && Watchlists.Version != _watchlistVersion)
		{
			_ = AskWatchlistAgain();
		}
	}

	/// <summary>Follows the marks while Home shows: a title off the watchlist leaves the row at once; one onto it reads the row again.</summary>
	private void ListenToWatchlist()
	{
		Watchlists.Changed
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(WatchlistChanged)
			.DisposeWith(_disposable);
	}

	/// <summary>
	/// The marks of <paramref name="changed"/> changed: a title off the watchlist leaves the row; one onto it reads the row again.
	/// 1.13 (the silo2 review's Major 2): the row is walked as a copy, so a change to it meanwhile (a read again landing) never
	/// stops the walk with "Collection was modified".
	/// </summary>
	internal void WatchlistChanged(IReadOnlyCollection<Guid> changed)
	{
		if (Watchlists.Of(JellyfinClient) is not { } list)
		{
			return;
		}

		foreach (var card in WatchlistItems.ToArray().Where(x => x.Dto.Id is { } id && changed.Contains(id) && list.OnWatchlist(id) != true).ToList())
		{
			WatchlistItems.Remove(card);
		}

		// off the list now: put on again later, it's read again
		_watchlistRead.ExceptWith(changed.Where(id => list.OnWatchlist(id) != true));

		HasWatchlistItems = WatchlistItems.Count > 0 && !SiloHides(HomeRowKey.Watchlist); // 1.13 (silo2, #18)
		if (changed.Any(id => list.OnWatchlist(id) == true && !_watchlistRead.Contains(id)))
		{
			_ = AskWatchlistAgain();
		}
	}

	// one read again at a time (a burst of adds is one read)
	private async Task AskWatchlistAgain()
	{
		if (Interlocked.Exchange(ref _watchlistAsking, 1) == 1)
		{
			return;
		}

		try
		{
			await Task.Yield();
			var before = _watchlistVersion;
			await UpdateWatchlistRow();
			if (_watchlistVersion != before)
			{
				await SaveShown(); // the saved page has the row too (Back, and the next Home over it, show it at once)
			}
		}
		finally
		{
			Interlocked.Exchange(ref _watchlistAsking, 0);
		}
	}
}
