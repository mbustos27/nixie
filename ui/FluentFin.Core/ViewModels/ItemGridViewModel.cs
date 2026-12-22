using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.ViewModels;

/// <summary>What "See all" on a row opens: the row's items as they are (a title and the cards).</summary>
public sealed record ItemGridRequest(string Title, IReadOnlyList<BaseItemViewModel> Items)
{
	/// <summary>
	/// The 1.12 review (Minor): the rest of a row whose read stopped at what it shows (Home's watchlist reads only the pages its row needs):
	/// read when the grid opens, the whole list in its order; null when it couldn't be read (the grid keeps what it has). None: the items are all.
	/// </summary>
	public Func<CancellationToken, Task<IReadOnlyList<BaseItemViewModel>?>>? Rest { get; init; }

	/// <summary>
	/// The 1.13 review (Minor): what the grid still shows each time it opens, Back included (the rest kept for Back too): a title taken off
	/// since goes (the watchlist's: one taken off its page). None: everything.
	/// </summary>
	public Func<BaseItemViewModel, bool>? Shows { get; init; }

	/// <summary>1.13 (silo2, #14): the grid that shows the request, each time one does (Back makes it again): a page's own actions on its cards.</summary>
	public Action<ItemGridViewModel>? Opened { get; init; }

	/// <summary>1.13 (silo2, #14): the line while <see cref="Rest"/> reads a grid that opens empty; none: no line.</summary>
	public string? LoadingText { get; init; }

	/// <summary>1.13 (silo2, #14): the line when the grid has nothing (none: no line).</summary>
	public string? EmptyText { get; init; }

	/// <summary>1.13 (silo2, #14): the line when <see cref="Rest"/> couldn't be read and the grid has nothing (none: <see cref="EmptyText"/>).</summary>
	public string? FailedText { get; init; }

	/// <summary>
	/// 1.13 (silo2, #14): a page of its own, opened from the account menu (the watch history), not a row's See all: the top bar lights
	/// nothing over it (<see cref="TopTabs.MarkFor"/>), as no section holds it.
	/// </summary>
	public bool OwnPage { get; init; }
}

/// <summary>
/// Seaglass scrolling: the vertical grid page behind a row's "See all" where the row has no library of its own (Continue
/// Watching, Next Up). It shows the items the row had, in the row's order.
/// </summary>
public partial class ItemGridViewModel(IJellyfinClient jellyfinClient) : ObservableObject, INavigationAware
{
	public IJellyfinClient JellyfinClient { get; } = jellyfinClient;

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	/// <summary>1.13 (silo2, #14): the line under the title of a grid with no cards (reading, nothing, or not read); null: none.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNote))]
	public partial string? Note { get; set; }

	public bool HasNote => !string.IsNullOrEmpty(Note);

	private ItemGridRequest? _request;
	private bool _restFailed;

	/// <summary>1.13 (silo2, #14): a card left the grid (a removal): the line says when none is left.</summary>
	public void ItemsChanged() => Note = NoteNow(reading: false);

	private string? NoteNow(bool reading) => Items.Count > 0 || _request is not { } request ? null
		: reading ? request.LoadingText
		: _restFailed ? request.FailedText ?? request.EmptyText
		: request.EmptyText;

	public ObservableCollection<BaseItemViewModel> Items { get; } = [];

	public Task OnNavigatedTo(object parameter)
	{
		if (parameter is ItemGridRequest request)
		{
			_request = request;
			Title = request.Title;
			_restFailed = false;
			Items.Clear();
			foreach (var item in request.Items.Where(x => request.Shows?.Invoke(x) != false))
			{
				Items.Add(item);
			}

			Pictures.Again(); // 1.21.1
			request.Opened?.Invoke(this); // 1.13 (silo2, #14)
			Note = NoteNow(reading: request.Rest is not null);
			if (request.Rest is { } rest)
			{
				_restCancel?.Cancel();
				_restCancel = new CancellationTokenSource();
				// Nixie 1.13 (F5): Back (or Forward) to this grid shows the rest it read at once, so the card left and the place are there
				// again; it isn't read again
				RestRead = s_restRead.TryGetValue(request, out var kept) ? Task.FromResult(Add(request, kept)) : AddRestAsync(request, rest, _restCancel.Token);
			}
		}

		return Task.CompletedTask;
	}

	/// <summary>1.21.1: on Silo, the posters not known yet (More like this's titles come from the library index), read behind the grid.</summary>
	internal Services.SiloRowPictures Pictures => field ??= new(() => JellyfinClient, () => Items.Select(x => x.Dto), came =>
	{
		foreach (var item in Items.Where(x => x.Dto?.Id is { } id && came.Contains(id)))
		{
			item.DrawAgain();
		}
	});

	public Task OnNavigatedFrom()
	{
		Pictures.Leave(); // 1.21.1
		_restCancel?.Cancel(); // 1.12 review (Minor): a grid left doesn't wait for its rest
		return Task.CompletedTask;
	}

	// ---- the 1.12 review (Minor): the rest of a row whose read stopped at what it shows ----

	private CancellationTokenSource? _restCancel;

	/// <summary>The rest's read (tests wait for it).</summary>
	public Task RestRead { get; private set; } = Task.CompletedTask;

	// Nixie 1.13 (F5): each request's rest once read, for Back to it (the request is the back stack's parameter, kept while its entry is)
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ItemGridRequest, IReadOnlyList<BaseItemViewModel>> s_restRead = new();

	/// <summary>
	/// Nixie 1.13 (F5): the grid is being left (its page's OnNavigatingFrom, before the frame shows what comes next). For the same grid made anew with its request (<paramref name="refresh"/>:
	/// R, which asks the server again) the rest kept for Back is dropped, so it is read again; Back and Forward keep it.
	/// </summary>
	public void Leaving(bool refresh, object? parameter)
	{
		if (refresh && parameter is ItemGridRequest request)
		{
			s_restRead.Remove(request);
		}
	}

	// the titles the grid shows stay where they are (the keyboard and the place too); the rest come after them, in the list's order
	private async Task AddRestAsync(ItemGridRequest request, Func<CancellationToken, Task<IReadOnlyList<BaseItemViewModel>?>> rest, CancellationToken cancellationToken)
	{
		IReadOnlyList<BaseItemViewModel>? all;
		try
		{
			all = await rest(cancellationToken);
		}
		catch (OperationCanceledException)
		{
			return;
		}

		if (cancellationToken.IsCancellationRequested)
		{
			return;
		}

		if (all is null)
		{
			_restFailed = true;
			Note = NoteNow(reading: false); // 1.13 (silo2, #14): a grid with nothing says why
			return;
		}

		s_restRead.AddOrUpdate(request, all); // 1.13 (F5)
		Add(request, all);
	}

	private int Add(ItemGridRequest request, IReadOnlyList<BaseItemViewModel> all)
	{
		var shown = Items.Select(x => x.Id).OfType<Guid>().ToHashSet();
		var added = 0;
		foreach (var item in all.Where(x => x.Id is { } id && request.Shows?.Invoke(x) != false && shown.Add(id)))
		{
			Items.Add(item);
			added++;
		}

		Pictures.Start(); // 1.21.1
		Note = NoteNow(reading: false); // 1.13 (silo2, #14); the rest kept for Back (F5) too
		return added;
	}

	// ---- Seaglass 1.1.4 (interaction audit, item 5): Back to the grid puts the user where they were ------------------

	// The 1.13 review (Minor): the place is kept per grid (its request, the back stack's parameter, which Back gives again), no longer per
	// title: Back from one film's More like this to another's put the keyboard on the first one's card
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ItemGridRequest, Place> s_places = new();

	private sealed record Place(Guid User, Guid? Item, double Offset);

	/// <summary>The user leaves the grid for an item: the card they were on and how far down the grid was, kept for Back.</summary>
	public void LeftAt(BaseItemViewModel? item, double offset)
	{
		if (_request is { } request)
		{
			s_places.AddOrUpdate(request, new Place(JellyfinClient.UserId, item?.Id, offset));
		}
	}

	/// <summary>Back: the card to focus (its index here, or -1 when it is no longer in the grid) and how far down to scroll; null when this grid was never left.</summary>
	public (int Index, double Offset)? ReturnPlace()
	{
		if (_request is null || !s_places.TryGetValue(_request, out var place) || place.User != JellyfinClient.UserId)
		{
			return null;
		}

		var index = place.Item is { } id ? Items.ToList().FindIndex(x => x.Id == id) : -1;
		return (index, place.Offset);
	}
}
