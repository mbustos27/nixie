using System.Runtime.CompilerServices;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (silo2, #14): Account &gt; Watch history on a native Silo sign-in: the profile's history on Silo, most recent watch first, as
/// the item grid (See all's page), and on each of its cards' menus "Remove from watch history" (<see cref="ItemMenuCommand.RemoveFromHistory"/>),
/// asked first, as Silo can't put a removal back. The grid reads up to <see cref="MostPages"/> pages; a card removed leaves it at once.
/// </summary>
public sealed class WatchHistoryGrid
{
	/// <summary>The most pages read (Silo's pages of <see cref="SiloClient.HistoryPage"/>): the latest 500 titles.</summary>
	public const int MostPages = 5;

	// the cards on a history grid now: their menus offer the removal (a card elsewhere, the same title, doesn't)
	private static readonly ConditionalWeakTable<BaseItemDto, WatchHistoryGrid> s_cards = new();

	private readonly ISiloHistory _history;
	private ItemGridViewModel? _grid;

	// the 1.13 integration (silo2 with seeall's F5): the titles removed, which Back to the grid leaves out of the history it kept
	private readonly HashSet<Guid> _removed = [];

	private WatchHistoryGrid(ISiloHistory history) => _history = history;

	/// <summary>The history grid a card is on; null for any other card (its menu offers no removal).</summary>
	public static WatchHistoryGrid? Of(BaseItemDto? dto) => dto is not null && s_cards.TryGetValue(dto, out var grid) ? grid : null;

	/// <summary>The grid's request: the history read when it opens, in Silo's order.</summary>
	public static ItemGridRequest Request(ISiloHistory history)
	{
		var grid = new WatchHistoryGrid(history);
		return new ItemGridRequest(SiloHistory.Title, [])
		{
			Rest = grid.ReadAsync,
			// the 1.13 integration: Back to the grid shows the history read before (seeall's F5), less what was removed since
			Shows = card => card.Dto.Id is not { } id || !grid._removed.Contains(id),
			Opened = vm => grid._grid = vm,
			EmptyText = SiloHistory.EmptyText,
			FailedText = SiloHistory.FailedText,
			LoadingText = SiloHistory.LoadingText,
			OwnPage = true,
		};
	}

	private async Task<IReadOnlyList<BaseItemViewModel>?> ReadAsync(CancellationToken cancellationToken)
	{
		List<BaseItemViewModel> cards = [];
		string? cursor = null;
		for (var page = 0; page < MostPages; page++)
		{
			var read = await _history.ReadHistoryAsync(cursor, cancellationToken);
			if (read is null)
			{
				return page == 0 ? null : cards; // a later page failed: what was read shows
			}

			foreach (var entry in read.Entries)
			{
				s_cards.AddOrUpdate(entry.Item, this);
				cards.Add(BaseItemViewModel.FromDto(entry.Item));
			}

			if ((cursor = read.Next) is null)
			{
				break;
			}
		}

		return cards;
	}

	/// <summary>
	/// The card's removal, once confirmed: Silo hides the title's watches from the history, on every device; the card leaves the grid and the
	/// window's notice says so. What Silo didn't take says why, and the card stays. True when Silo took it.
	/// </summary>
	public async Task<bool> RemoveAsync(BaseItemDto dto)
	{
		var trace = AnswerTrace.Begin();
		bool took;
		try
		{
			took = await _history.RemoveFromHistoryAsync(dto);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			took = false; // the client logs its own failures
		}

		if (!took)
		{
			ItemUserData.SayRefused(ItemUserData.SiloRefusedText($"Couldn't remove {ItemLabels.ActionTarget(dto)} from your watch history", trace));
			return false;
		}

		s_cards.Remove(dto);
		if (dto.Id is { } removed)
		{
			_removed.Add(removed);
		}

		if (_grid is { } grid)
		{
			foreach (var card in grid.Items.Where(x => x.Dto.Id == dto.Id).ToList())
			{
				grid.Items.Remove(card);
			}

			grid.ItemsChanged();
		}

		ItemUserData.Say(SiloHistory.Removed(dto));
		return true;
	}
}
