using FluentFin.Core.SmartCollections;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

/// <summary>Nixie 1.13 (silo2, #2 and #7): one of Silo's rows on Home: its kind, words and cards.</summary>
public sealed partial class SiloHomeRowViewModel(SiloShelfKind kind) : ObservableObject
{
	public SiloShelfKind Kind { get; } = kind;

	public string Title => SiloShelfWords.Title(Kind);

	/// <summary>The small kicker over the row (Classic, Cinematic), Drive-in's sign's subtitle, Editorial's caption.</summary>
	public string Kicker => SiloShelfWords.Kicker;

	/// <summary>Drive-in's bulb sign: the title in capitals.</summary>
	public string SignTitle => Title.ToUpperInvariant();

	/// <summary>What the row holds (its header's tooltip, Narrator's help text).</summary>
	public string Detail => SiloShelfWords.Detail(Kind);

	[ObservableProperty]
	public partial ObservableCollection<BaseItemViewModel> Items { get; set; } = [];
}

/// <summary>
/// Nixie 1.13 (silo2): Silo's own rows on Home, on a native Silo sign-in only (<see cref="SiloShelves.Of"/>): Watch tonight, Popular and
/// Recently added (#2), and the profile's favorites where it put a Favorites row on Silo's Home (#7), after the watchlist in every theme. The
/// profile's Home layout on Silo (#18) hides what it hid there (these rows, the watchlist, the "New in" rows of a kind) and orders Silo's rows
/// as it ordered them; the rest of the page keeps its own order until the home stream (D1) places every row (<see cref="SiloLayout"/>).
/// They're in Home's saved page, so they paint at once and the reads fill in behind; a read that fails keeps what shows. A title marked Not
/// interested leaves them at once. A Jellyfin server has none of it: nothing is asked there.
/// </summary>
public partial class HomeViewModel
{
	/// <summary>How many cards a Silo row shows (Silo's lists are one page: See all shows them all).</summary>
	public const int SiloRowLength = 20;

	/// <summary>Silo's rows, in the profile's order.</summary>
	public ObservableCollection<SiloHomeRowViewModel> SiloRows { get; } = [];

	/// <summary>
	/// For the home stream (D1): the profile's Home layout on Silo as last read (or saved), none on Jellyfin. <see cref="SiloHomeLayout.Order"/>
	/// places Home's rows (<see cref="HomeRowKey"/>) in the profile's order, <see cref="SiloHomeLayout.Hides"/> says what it hid.
	/// </summary>
	public SiloHomeLayout SiloLayout { get; private set; } = SiloHomeLayout.None;

	// each row's whole read (the row shows the first SiloRowLength; See all, all of it)
	private readonly Dictionary<SiloShelfKind, IReadOnlyList<BaseItemDto>> _siloShelves = [];

	// the rows the layout hides, as the saved page has them
	private IReadOnlySet<HomeRowKey> _siloHidden = new HashSet<HomeRowKey>();

	// a kind of "New in" row the profile showed again on Silo since: the rows are read again once this load's reads are in
	private bool _newInShownAgain;

	/// <summary>The "New in" rows again, after the load that found a kind of them shown again on Silo (their views were left out of its read).</summary>
	private async Task NewInShownAgain(Func<bool>? newest)
	{
		if (_newInShownAgain)
		{
			_newInShownAgain = false;
			await UpdateRecentItems(newest);
		}
	}

	/// <summary>Whether Silo's layout hides <paramref name="key"/> on this Home (a Jellyfin server: never).</summary>
	public bool SiloHides(HomeRowKey key) => _siloHidden.Contains(key);

	/// <summary>The Home row a "New in" row is: a film library's or a show library's (a mixed one is neither: never hidden).</summary>
	internal static HomeRowKey? NewInKey(BaseItemDto library) => library.CollectionType switch
	{
		BaseItemDto_CollectionType.Movies => HomeRowKey.NewMovies,
		BaseItemDto_CollectionType.Tvshows => HomeRowKey.NewShows,
		_ => null,
	};

	// a "New in" row the profile hid on Silo (its kind's Recently Added rows, all hidden)
	private bool NewInHidden(BaseItemDto library) => NewInKey(library) is { } key && SiloHides(key);

	/// <summary>
	/// 1.14 (D1 with silo2; the coordinator's decision): Silo's own Recently added row is on Home. The profile's sections win: it is the
	/// profile's recently_added sections, so D1's New films and New shows (the same sections) don't show beside it as duplicates. Without
	/// it (an older Silo that has no such list, or an empty one) they show as on Jellyfin. A library row of Settings' switch still shows.
	/// </summary>
	internal bool SilosRecentlyAddedShown => SiloRows.Any(x => x.Kind == SiloShelfKind.RecentlyAdded);

	// a New films or New shows row that Silo's Recently added row on Home stands for
	private bool NewRowForSilo(BaseItemDto library) => HomeNewRows.KindOf(library) is not null && SilosRecentlyAddedShown;

	/// <summary>The row's See all: every card of Silo's list (its one page), as a grid.</summary>
	public ItemGridRequest SiloRowSeeAllRequest(SiloHomeRowViewModel row) =>
		new(row.Title, [.. (_siloShelves.TryGetValue(row.Kind, out var all) ? all : row.Items.Select(x => x.Dto)).Select(BaseItemViewModel.FromDto)])
		{
			Shows = x => !SiloShelves.MarkedNotInterested(JellyfinClient, x.Dto), // 1.14: one marked Not interested on the grid stays gone on Back
		};

	private void ShowSiloRows(IReadOnlyList<HomeSnapshotSiloRow> rows, IReadOnlyList<HomeRowKey> hidden, IReadOnlyList<SiloSectionSetting>? sections = null)
	{
		_siloHidden = hidden.ToHashSet();
		if (sections is { Count: > 0 })
		{
			SiloLayout = new SiloHomeLayout(sections); // 1.14 (D1 with silo2): the layout as saved: the saved page's rows are placed by it at once
		}

		foreach (var row in rows)
		{
			_siloShelves[row.Kind] = row.Items;
		}

		PlaceSiloRows([.. rows.Select(x => x.Kind)]);
		ApplySiloHides();
	}

	// the rows shown, in this order, each with its read's first cards (a row with none isn't shown); cards kept where nothing changed
	private void PlaceSiloRows(IReadOnlyList<SiloShelfKind> order)
	{
		_siloOrder = order;
		var top = TitlesOnTop();
		var wanted = order.Where(x => _siloShelves.TryGetValue(x, out var items) && items.Count > 0).ToList();
		for (var i = SiloRows.Count - 1; i >= 0; i--)
		{
			if (!wanted.Contains(SiloRows[i].Kind))
			{
				SiloRows.RemoveAt(i);
			}
		}

		var seen = new ShownSet(); // Nixie 1.16: a title is in one of Silo's rows, the first in the profile's order
		for (var i = 0; i < wanted.Count; i++)
		{
			var at = SiloRows.ToList().FindIndex(x => x.Kind == wanted[i]);

			// Nixie 1.15.1: a show is one card (a later episode of it is the same title), and Watch tonight leaves the shows the hero, Up next and
			// Continue watching already have. Nixie 1.16: and a title is in one of Silo's rows (by its show)
			var items = _siloShelves[wanted[i]].Where(x => wanted[i] != SiloShelfKind.WatchTonight || HomeTitles.TitleKey(x) is not { } on || !top.Contains(on)).ToList();
			// the profile's own Favorites keep all theirs, whatever the rows above show (ownOrder: kept whole, and counted for the rows under)
			var first = seen.Take([.. items.Select(HomeTitles.TitleKey).OfType<Guid>()], SiloRowLength, ownOrder: wanted[i] == SiloShelfKind.Favorites, least: 1).ToHashSet(); // the server's own row: any card left shows it
			var done = new HashSet<Guid>();
			var shown = items.Where(x => HomeTitles.TitleKey(x) is not { } id || (first.Contains(id) && done.Add(id))).Take(SiloRowLength).ToList();
			// 1.23.11 (the Home rows hunt, m8): a row with nothing left to show is never put in: it was added and taken out again at each
			// change of the hero, Up next or Continue watching (two changes of the page's rows for nothing)
			if (shown.Count == 0)
			{
				if (at >= 0)
				{
					SiloRows.RemoveAt(at);
				}

				wanted.RemoveAt(i--);
				continue;
			}

			var row = at >= 0 ? SiloRows[at] : new SiloHomeRowViewModel(wanted[i]);
			row.Items = CardsOf(row.Items, shown); // 1.23.11 (M2): in place; (m8) a new row has its cards before the page gets it
			if (at < 0)
			{
				SiloRows.Insert(i, row);
			}
			else if (at != i)
			{
				SiloRows.Move(at, i);
			}
		}
	}

	// the order Silo's rows were last placed in (a hero or Up next that changes since places them again)
	private IReadOnlyList<SiloShelfKind> _siloOrder = [];

	// Nixie 1.15.1: the shows at the top of Home: the hero's, Up next's and Continue watching's
	private HashSet<Guid> TitlesOnTop() =>
		[.. Hero.Select(x => x.Dto).Concat(NextUpItems.Select(x => x.Dto)).Concat(ContinueItems.Select(x => x.Dto)).Select(HomeTitles.TitleKey).OfType<Guid>()];

	// Nixie 1.15.1: the hero, Up next or Continue watching changed: Watch tonight leaves (or takes back) the shows they hold
	private void PlaceSiloRowsAgain()
	{
		if (_siloOrder.Count > 0 && _siloShelves.ContainsKey(SiloShelfKind.WatchTonight))
		{
			PlaceSiloRows(_siloOrder);
		}
	}

	// what the layout hides of the page's own rows: the watchlist, and the "New in" rows of a kind it hid (#18)
	private void ApplySiloHides()
	{
		if (SiloHides(HomeRowKey.Watchlist))
		{
			HasWatchlistItems = false;
		}

		foreach (var row in RecentItems.Where(x => NewInHidden(x.Library) || NewRowForSilo(x.Library)).ToList()) // 1.14: Silo's Recently added stands for New films and New shows
		{
			RecentItems.Remove(row);
		}
	}

	// 1.14 (D1 with silo2; the review of D1, Minor 5): the New rows in the profile's order, once a layout read since they were placed says
	// another (they were read beside it); moved, never made again
	private void OrderNewRows()
	{
		var wanted = InSiloOrder(SiloLayout, [.. RecentItems], x => NewInKey(x.Library));
		for (var i = 0; i < wanted.Count; i++)
		{
			var at = RecentItems.IndexOf(wanted[i]);
			if (at > i)
			{
				RecentItems.Move(at, i);
			}
		}
	}

	/// <summary>Reads Silo's rows and the profile's layout (none on Jellyfin: the saved rows, which only a Silo sign-in has, stay).</summary>
	private async Task UpdateSiloRows(Func<bool>? newest = null)
	{
		if (SiloShelves.Of(JellyfinClient) is not { } silo)
		{
			return;
		}

		var watch = Stopwatch.StartNew();
		if (silo is SiloClient client)
		{
			_ = client.KnowNotInterestedAsync(); // #1: once a sign-in, behind the rows (the cards' menu offers Not interested from then on)
		}

		var layout = await silo.ReadHomeLayoutAsync() ?? SiloLayout; // a failed read keeps the last one
		var kinds = SiloShelves.Shown(layout);
		var reads = kinds.Select(kind => silo.ReadShelfAsync(kind)).ToList();
		var shelves = await Task.WhenAll(reads);
		if (newest?.Invoke() == false)
		{
			return;
		}

		SiloLayout = layout;
		var before = _siloHidden;
		var siloRecentBefore = SilosRecentlyAddedShown; // 1.14 (D1 with silo2)
		_siloHidden = Enum.GetValues<HomeRowKey>().Where(layout.Hides).ToHashSet();
		// shown again on Silo since: the watchlist at once, and the "New in" rows read again (their views were left out of this read)
		if (before.Contains(HomeRowKey.Watchlist) && !_siloHidden.Contains(HomeRowKey.Watchlist))
		{
			HasWatchlistItems = WatchlistItems.Count > 0;
		}

		_newInShownAgain |= before.Any(x => x is HomeRowKey.NewMovies or HomeRowKey.NewShows && !_siloHidden.Contains(x));
		foreach (var shelf in shelves.OfType<SiloShelf>())
		{
			_siloShelves[shelf.Kind] = [.. shelf.Items.Where(x => !NotInterestedNow(x))];
		}

		foreach (var gone in _siloShelves.Keys.Where(x => !kinds.Contains(x)).ToList())
		{
			_siloShelves.Remove(gone); // hidden on Silo since, or no longer offered
		}

		PlaceSiloRows(kinds);
		await LeaveSilosTitles(); // Nixie 1.16
		// 1.14 (D1 with silo2): Silo's Recently added row gone since: New films and New shows are read again once this load's reads are in
		_newInShownAgain |= siloRecentBefore && !SilosRecentlyAddedShown;
		ApplySiloHides();
		OrderNewRows(); // 1.14 (D1 with silo2)
		SmartCollections.SmartCollectionCatalog.Log?.LogInformation("Home: Silo's rows read in {Ms} ms: {Rows} shown, {Hidden} of Home's hidden by the profile's layout",
			watch.ElapsedMilliseconds, SiloRows.Count, _siloHidden.Count); // rule 10: durations and counts only
	}

	// a card the profile marked Not interested since its row was read (#1)
	private bool NotInterestedNow(BaseItemDto item) =>
		item.Id is { } id && item.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series && SiloShelves.Of(JellyfinClient)?.MarkedNotInterested(id) == true;

	/// <summary>#1: a title marked Not interested leaves Silo's rows at once (one cleared may come back with the next read).</summary>
	private void ListenToNotInterested()
	{
		SiloClient.NotInterestedChanged
			.ObserveOn(RxSchedulers.MainThreadScheduler)
			.Subscribe(id =>
			{
				foreach (var kind in _siloShelves.Keys.ToArray())
				{
					_siloShelves[kind] = [.. _siloShelves[kind].Where(x => !(x.Id == id && NotInterestedNow(x)))];
				}

				foreach (var row in SiloRows.ToArray())
				{
					foreach (var card in row.Items.ToArray().Where(x => x.Dto.Id == id && NotInterestedNow(x.Dto)).ToList()) // a copy: never "Collection was modified"
					{
						row.Items.Remove(card);
					}

					if (row.Items.Count == 0)
					{
						SiloRows.Remove(row);
					}
				}
			})
			.DisposeWith(_disposable);
	}

	private IReadOnlyList<HomeSnapshotSiloRow> SiloSnapshot() =>
		[.. SiloRows.Select(x => new HomeSnapshotSiloRow(x.Kind, _siloShelves.TryGetValue(x.Kind, out var all) ? all : [.. x.Items.Select(i => i.Dto)]))];
}
