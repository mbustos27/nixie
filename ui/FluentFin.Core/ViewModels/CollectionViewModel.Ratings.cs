using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (silo, B4): "My rating" in the Collection page's Order menu, where the server keeps ratings (a native Silo sign-in): the user's
/// stars, highest first, the titles not rated last either way. Kept across Back, Forward and R as the other orders are
/// (<see cref="CollectionPlaces"/>); a kept "My rating" of a sign-in that no longer offers it is the collection's own order. While the page
/// is shown, a rating that changes (a sync brought Silo's) orders it again; Back does too (one changed on a title's page).
/// </summary>
public partial class CollectionViewModel
{
	/// <summary>The user's ratings; null in tests that give none (and so "My rating" is never offered).</summary>
	public Journal.IMyRatings? MyRatings { get; } = myRatings;

	/// <summary>Whether the Order menu offers "My rating" now.</summary>
	public bool OffersMyRating => MyRatings?.Offered == true;

	/// <summary>The Order menu opens: it offers "My rating" as the sign-in does now (a native session may have begun since the page was shown).</summary>
	public void OrderMenuOpening() => OnPropertyChanged(nameof(OffersMyRating));

	private SynchronizationContext? _ratingsContext;
	private bool _listeningToRatings;

	// a title's rating for the order (1-10, 0 for none)
	private int RatingOf(BaseItemDto item) => MyRatings is { } ratings && item.Id is { } id ? ratings.RatingOf(id) : 0;

	// what stays last whichever way the cards run: the titles not rated under "My rating", else the order's undated ones
	private Func<BaseItemDto, bool>? LastEitherWay() => Order == CollectionOrder.MyRating && MyRatings is not null
		? x => RatingOf(x) == 0
		: SortDirections.Undated(Order, IsPlaylist, OwnDisplayOrder);

	// an order the menu doesn't offer now ("My rating" kept from a Silo sign-in that has ended) is the collection's own
	private CollectionOrder Offered(CollectionOrder order) => order == CollectionOrder.MyRating && !OffersMyRating ? CollectionOrder.Collection : order;

	private void ListenToRatings(bool listen)
	{
		OnPropertyChanged(nameof(OffersMyRating));
		if (MyRatings is not { } ratings || listen == _listeningToRatings)
		{
			return;
		}

		_listeningToRatings = listen;
		if (listen)
		{
			_ratingsContext = SynchronizationContext.Current;
			ratings.Changed += OnRatingsChanged;
		}
		else
		{
			ratings.Changed -= OnRatingsChanged;
		}
	}

	private void OnRatingsChanged(object? sender, EventArgs e)
	{
		if (_ratingsContext is { } context && context != SynchronizationContext.Current)
		{
			context.Post(_ => Reorder(), null);
		}
		else
		{
			Reorder();
		}

		void Reorder()
		{
			if (_listeningToRatings && Order == CollectionOrder.MyRating && _placeKnown)
			{
				Update(keepCards: true);
			}
		}
	}

	// Back: listening again, the order offered now, and "My rating" ordered by the ratings now
	private void RatingsBack()
	{
		ListenToRatings(true);
		if (Order == CollectionOrder.MyRating)
		{
			if (!OffersMyRating)
			{
				Order = CollectionOrder.Collection;
			}
			else if (_placeKnown)
			{
				Update(keepCards: true);
			}
		}
	}
}
