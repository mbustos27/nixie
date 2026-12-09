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
			Title = request.Title;
			_request = request;
			_restFailed = false;
			Items.Clear();
			foreach (var item in request.Items)
			{
				Items.Add(item);
			}

			request.Opened?.Invoke(this); // 1.13 (silo2, #14)
			Note = NoteNow(reading: request.Rest is not null);
			if (request.Rest is { } rest)
			{
				_restCancel?.Cancel();
				_restCancel = new CancellationTokenSource();
				RestRead = AddRestAsync(rest, _restCancel.Token);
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

	// the titles the grid shows stay where they are (the keyboard and the place too); the rest come after them, in the list's order
	private async Task AddRestAsync(Func<CancellationToken, Task<IReadOnlyList<BaseItemViewModel>?>> rest, CancellationToken cancellationToken)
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

		var shown = Items.Select(x => x.Id).OfType<Guid>().ToHashSet();
		foreach (var item in all.Where(x => x.Id is { } id && shown.Add(id)))
		{
			Items.Add(item);
		}

		Note = NoteNow(reading: false);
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
