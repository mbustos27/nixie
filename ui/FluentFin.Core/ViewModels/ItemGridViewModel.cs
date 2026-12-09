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

	public ObservableCollection<BaseItemViewModel> Items { get; } = [];

	public Task OnNavigatedTo(object parameter)
	{
		if (parameter is ItemGridRequest request)
		{
			Title = request.Title;
			Items.Clear();
			foreach (var item in request.Items)
			{
				Items.Add(item);
			}

			if (request.Rest is { } rest)
			{
				_restCancel?.Cancel();
				_restCancel = new CancellationTokenSource();
				// Nixie 1.13 (F5): Back (or Forward) to this grid shows the rest it read at once, so the card left and the place are there
				// again; it isn't read again
				RestRead = s_restRead.TryGetValue(request, out var kept) ? Task.FromResult(Add(kept)) : AddRestAsync(request, rest, _restCancel.Token);
			}
		}

		return Task.CompletedTask;
	}

	public Task OnNavigatedFrom()
	{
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

		if (all is null || cancellationToken.IsCancellationRequested)
		{
			return;
		}

		s_restRead.AddOrUpdate(request, all); // 1.13 (F5)
		Add(all);
	}

	private int Add(IReadOnlyList<BaseItemViewModel> all)
	{
		var shown = Items.Select(x => x.Id).OfType<Guid>().ToHashSet();
		var added = 0;
		foreach (var item in all.Where(x => x.Id is { } id && shown.Add(id)))
		{
			Items.Add(item);
			added++;
		}

		return added;
	}

	// ---- Seaglass 1.1.4 (interaction audit, item 5): Back to the grid puts the user where they were ------------------

	private static readonly Lock s_lock = new();
	private static readonly Dictionary<(Guid User, string Title), (Guid? Item, double Offset)> s_places = [];

	/// <summary>The user leaves the grid for an item: the card they were on and how far down the grid was, kept for Back.</summary>
	public void LeftAt(BaseItemViewModel? item, double offset)
	{
		lock (s_lock)
		{
			s_places[(JellyfinClient.UserId, Title)] = (item?.Id, offset);
		}
	}

	/// <summary>Back: the card to focus (its index here, or -1 when it is no longer in the grid) and how far down to scroll; null when this grid was never left.</summary>
	public (int Index, double Offset)? ReturnPlace()
	{
		lock (s_lock)
		{
			if (!s_places.TryGetValue((JellyfinClient.UserId, Title), out var place))
			{
				return null;
			}

			var index = place.Item is { } id ? Items.ToList().FindIndex(x => x.Id == id) : -1;
			return (index, place.Offset);
		}
	}
}
