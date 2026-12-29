using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.23.10 (the Libraries review's Minor 4): a watched or favorite mark reaches the library's title whether or not its card is
/// drawn. Only the cards in the window heard <see cref="ItemUserData.Changed"/>: a title far down the grid, marked on its own page, came
/// back with no mark, and the Unwatched count stayed one too high until the library was read again. The library hears it for as long as it
/// lives (a weak listener: a page let go is not held by it), changes the one title, and moves the Unwatched count by that title alone:
/// nothing goes over the library. A title already in the grid under Unwatched stays where it is until the filters change, as a card
/// marked in the grid does.
/// </summary>
public partial class LibraryViewModel
{
	// the id map is read here from the thread a mark is told on, and written as pages come: both under this
	private readonly Lock _marksLock = new();
	private SynchronizationContext? _marksContext;

	private void ListenToMarks()
	{
		_marksContext = SynchronizationContext.Current;
		var weak = new WeakReference<LibraryViewModel>(this);
		EventHandler<ItemUserDataChangedEventArgs>? heard = null;
		heard = (_, e) =>
		{
			if (weak.TryGetTarget(out var page))
			{
				page.Marked(e);
			}
			else
			{
				ItemUserData.Changed -= heard;
			}
		};
		ItemUserData.Changed += heard;
	}

	private void Marked(ItemUserDataChangedEventArgs e)
	{
		BaseItemViewModel? item;
		lock (_marksLock)
		{
			_byId.TryGetValue(e.ItemId, out item);
		}

		if (item is null)
		{
			return; // not one of this library's titles
		}

		// on the library's own thread (the window's), where its cards are bound
		if (_marksContext is { } context && context != SynchronizationContext.Current)
		{
			context.Post(_ => Mark(item, e.UserData), null);
		}
		else
		{
			Mark(item, e.UserData);
		}
	}

	private void Mark(BaseItemViewModel item, UserItemDataDto data)
	{
		var counted = CountsAsUnwatched(item);
		item.Dto.UserData = data;
		item.UserData = UserItemDataViewModel.FromDto(data);
		var counts = CountsAsUnwatched(item);
		if (counted != counts)
		{
			UnwatchedCount = Math.Max(0, UnwatchedCount + (counts ? 1 : -1));
			// 1.23.11 (the 1.23.10 review's Minor 3): the count reaches where it is said: the strip's Unwatched button (Narrator's
			// "Unwatched, 223 titles") and Editorial's "41 unwatched" line, which kept the old number until the filters next changed.
			// One title's change only: nothing here goes over the library (Editorial's line counts its titles, once a mark)
			UpdatePresets();
			OnPropertyChanged(nameof(EditorialUnwatched));
		}
	}

	// as Recount counts it: not watched, among the titles the other filters leave
	private bool CountsAsUnwatched(BaseItemViewModel item) => item.UserData?.Played != true && Filter.Matches(item, FilterGroup.Unwatched);
}
