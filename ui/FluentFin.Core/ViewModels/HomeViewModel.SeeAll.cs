using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (F5, "fewer clicks": See all on every row that holds more): what Continue watching's and Up next's See all open. The grid
/// shows the row's cards at once (the same records: a Continue watching card plays on a press there too); when the row's read stopped at
/// its size (12 and 24, <see cref="Services.JellyfinClient.ContinueWatchingRead"/>, <see cref="Services.JellyfinClient.NextUpRead"/>) the
/// rest of the list is read when the grid opens and comes after them, under the row's own rules (Settings' days and rewatching, one episode
/// a show, no show Continue watching has). Before 1.13 See all showed the same 12 and 24. Every theme asks these: the shared Home and
/// Drive-in open the two rows apart, Cinematic and Editorial their one Up next (Continue watching, then Next up).
/// </summary>
public partial class HomeViewModel
{
	/// <summary>Continue watching's read stopped at its size: the server may hold more.</summary>
	internal bool ContinueHoldsMore => !RowsReadWhole && _continueReadFull;

	/// <summary>Next up's read stopped at its size: the server may hold more (Drive-in's sign says "All of Up next (24+)").</summary>
	public bool NextUpHoldsMore => !RowsReadWhole && _nextUpReadFull;

	// whether the last answer (the server's, or the saved one) filled the row's read: set from the answer itself, as the answers kept here
	// shrink when a card is taken out (Remove from Continue watching, finished on another device, hidden): the 1.13 review's Major (11 of
	// 40 left after one removal said "no more" and See all read nothing)
	private bool _continueReadFull;
	private bool _nextUpReadFull;

	private void TakeContinueAnswer(IReadOnlyList<BaseItemDto> items)
	{
		_continueReadFull = items.Count >= Services.JellyfinClient.ContinueWatchingRead;
		SetContinueItems(items);
	}

	private void TakeNextUpAnswer(IReadOnlyList<BaseItemDto> items)
	{
		_nextUpReadFull = items.Count >= Services.JellyfinClient.NextUpRead;
		SetNextUpItems(items);
	}

	// a native Silo sign-in reads its rows whole (SiloClient.Home, up to 100 a row): however long its answer, there is nothing past it
	private bool RowsReadWhole => HomeDismissals.Of(JellyfinClient) is not null;

	/// <summary>Continue watching's See all: the row, then the rest of the resume list when the row's read stopped at its size.</summary>
	public ItemGridRequest ContinueSeeAllRequest() =>
		new("Continue watching", [.. ContinueItems]) { Rest = ContinueHoldsMore ? async cancellationToken => Cards(await ContinueRestAsync(cancellationToken)) : null };

	/// <summary>Up next's See all (the shared Home's and Drive-in's Next up row): the row, then the rest when its read stopped at its size.</summary>
	public ItemGridRequest NextUpSeeAllRequest() =>
		new("Up next", [.. NextUpItems]) { Rest = NextUpHoldsMore ? async cancellationToken => Cards(await NextUpRestAsync([.. ContinueItems.Select(x => x.Dto)], cancellationToken)) : null };

	/// <summary>
	/// Cinematic's and Editorial's one Up next: Continue watching, then Next up (<see cref="UpNextShelf.Merge"/>); the rest of either list
	/// whose read stopped at its size comes after them (the grid never moves what it shows), Continue watching's first.
	/// </summary>
	public ItemGridRequest UpNextSeeAllRequest() =>
		new("Up next", UpNextShelf.Merge(ContinueItems, NextUpItems)) { Rest = ContinueHoldsMore || NextUpHoldsMore ? UpNextRestAsync : null };

	private async Task<IReadOnlyList<BaseItemDto>?> ContinueRestAsync(CancellationToken cancellationToken) =>
		await JellyfinClient.GetContinueWatchingAll(cancellationToken) is { } all ? ContinueShownOf(all) : null;

	private async Task<IReadOnlyList<BaseItemDto>?> NextUpRestAsync(IReadOnlyList<BaseItemDto> continueWatching, CancellationToken cancellationToken) =>
		await JellyfinClient.GetNextUpAll(cancellationToken) is { } all ? NextUpShownOf(all, continueWatching) : null;

	// as the row shows Next up (ShowNextUp, NextUpOf): without the episodes just played to the end, nor a show Continue watching has; one
	// episode a show; 1.23.3: nor, on Silo with rewatching off, the next episodes marked watched
	private IReadOnlyList<BaseItemDto> NextUpShownOf(IReadOnlyList<BaseItemDto> all, IReadOnlyList<BaseItemDto> continueWatching) => NextUpOf(all, continueWatching);

	private async Task<IReadOnlyList<BaseItemViewModel>?> UpNextRestAsync(CancellationToken cancellationToken)
	{
		// both lists asked together; a list whose row is whole (or whose read failed) is the row's
		var none = Task.FromResult<IReadOnlyList<BaseItemDto>?>(null);
		var continueRead = ContinueHoldsMore ? JellyfinClient.GetContinueWatchingAll(cancellationToken) : none;
		var nextUpRead = NextUpHoldsMore ? JellyfinClient.GetNextUpAll(cancellationToken) : none;
		await Task.WhenAll(continueRead, nextUpRead); // both observed, should the grid be left meanwhile
		var (continueAll, nextUpAll) = (continueRead.Result, nextUpRead.Result);
		if (continueAll is null && nextUpAll is null)
		{
			return null;
		}

		var continueWatching = continueAll is null ? null : WithoutShowsShown(ContinueShownOf(continueAll), ContinueItems, NextUpItems);
		var nextUp = nextUpAll is null ? null : NextUpShownOf(nextUpAll, continueWatching ?? [.. ContinueItems.Select(x => x.Dto)]);
		return UpNextShelf.Merge(Cards(continueWatching) ?? [.. ContinueItems], Cards(nextUp) ?? [.. NextUpItems]);
	}

	/// <summary>
	/// The 1.13 review (Minor): one card a show in the merged Up next, as the row has (its Next up leaves out Continue watching's shows). The
	/// row's Next up was made against Continue watching's first 12, so an episode in progress past them (its rest) may be of a show whose next
	/// episode the grid already shows; the grid never moves what it shows, so that rest card goes (the row's own cards stay).
	/// </summary>
	internal static IReadOnlyList<BaseItemDto> WithoutShowsShown(IReadOnlyList<BaseItemDto> continueRest, IEnumerable<BaseItemViewModel> continueShown, IEnumerable<BaseItemViewModel> nextUpShown)
	{
		var row = continueShown.Select(x => x.Dto?.Id).OfType<Guid>().ToHashSet();
		var shows = nextUpShown.Select(x => x.Dto?.SeriesId).OfType<Guid>().ToHashSet();
		return [.. continueRest.Where(x => x.Id is { } id && row.Contains(id) || x.SeriesId is not { } show || !shows.Contains(show))];
	}

	private static IReadOnlyList<BaseItemViewModel>? Cards(IReadOnlyList<BaseItemDto>? items) => items is null ? null : [.. items.Select(BaseItemViewModel.FromDto)];
}
