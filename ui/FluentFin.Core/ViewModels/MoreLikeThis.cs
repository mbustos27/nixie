using System.Diagnostics;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Anchors;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (F5, "fewer clicks"): "More like this"'s See all on a film's or a show's page, in every theme. Before 1.13 it showed the
/// row's titles again (the server's similar ones, at most 12). It still shows them first, at once, and then goes past them: the titles of
/// the library index alike to this one (<see cref="TitleSimilarity"/>, the likeness Made by Nixie's "More like" ranks by: a rare trait shared,
/// rarity-weighted, films with films and shows with shows), most alike first, up to <see cref="Most"/> in all. Watched titles stay (as in the
/// row); titles marked Not interested don't. The index is the one in memory or saved on this PC (never read from the server for this); none
/// yet, the grid shows the row. The likeness of an index is made once and shared with Home's rows (about 150 ms at 27,000 titles, off the
/// UI thread); the cards are the server's records (fresh watch state), the index's own when it doesn't answer.
/// </summary>
public static class MoreLikeThis
{
	/// <summary>The grid's title (sentence case: it was "More Like This").</summary>
	public const string Title = "More like this";

	/// <summary>The most titles the See all grid shows, the row's included.</summary>
	public const int Most = 100;

	/// <summary>
	/// What the row's See all opens: its titles at once, then the index's alike ones after them. <paramref name="index"/>: where the index
	/// comes from (tests); the app's library index in memory, else the one saved on this PC.
	/// </summary>
	public static ItemGridRequest SeeAllRequest(IJellyfinClient client, BaseItemDto? item, IEnumerable<BaseItemViewModel>? shown, Func<Task<IndexSnapshot?>>? index = null)
	{
		IReadOnlyList<BaseItemViewModel> cards = [.. shown ?? []];
		var source = index ?? (SmartCollectionServices.Index is { } library ? async () => library.Current ?? await library.SavedAsync() : null);
		return new ItemGridRequest(Title, cards)
		{
			Rest = item?.Id is { } id && source is not null && cards.Count < Most
				? cancellationToken => RestAsync(client, source, id, [.. cards.Select(x => x.Dto?.Id).OfType<Guid>()], cancellationToken)
				: null,
			Shows = x => !SiloShelves.MarkedNotInterested(client, x.Dto), // 1.14: one marked Not interested on the grid stays gone on Back
		};
	}

	internal static async Task<IReadOnlyList<BaseItemViewModel>?> RestAsync(IJellyfinClient client, Func<Task<IndexSnapshot?>> source, Guid id, IReadOnlyList<Guid> shown, CancellationToken cancellationToken)
	{
		var watch = Stopwatch.StartNew();
		var index = await source().ConfigureAwait(true); // this PC's: never a read of the server for this
		if (index is null || cancellationToken.IsCancellationRequested)
		{
			Log?.LogInformation("More like this, See all: no library index on this PC yet; the row's {Shown} titles", shown.Count);
			return null;
		}

		var silo = SiloShelves.Of(client); // 1.14: Silo's own marks (the cards'), not only the index's
		var alike = await Task.Run(() => Alike(index, id, shown, Most - shown.Count, silo is null ? null : silo.MarkedNotInterested), cancellationToken).ConfigureAwait(true);
		var found = watch.ElapsedMilliseconds;
		if (alike.Count == 0)
		{
			Log?.LogInformation("More like this, See all: nothing more alike in the library index ({Ms} ms)", found);
			return [];
		}

		var cards = await client.GetItemsByIds([.. alike.Select(x => x.Id)], cancellationToken).ConfigureAwait(true) ?? [.. alike.Select(x => x.ToDto())];
		Log?.LogInformation("More like this, See all: {Count} more from the library index in {Found} ms, their cards in {Ms} ms", cards.Count, found, watch.ElapsedMilliseconds - found);
		return [.. cards.Select(BaseItemViewModel.FromDto)];
	}

	/// <summary>
	/// The titles of <paramref name="index"/> alike to the one with <paramref name="id"/> (any copy's id), most alike first, at most
	/// <paramref name="most"/>: neither it nor a copy of it, nor a title <paramref name="shown"/> has (any copy's id), nor one marked Not
	/// interested (the index's mark, or any copy's in <paramref name="marked"/>: Silo's own, on a native sign-in). Empty when the index hasn't the
	/// title. Whole-index work the first time an index is asked: call it off the UI thread.
	/// </summary>
	public static IReadOnlyList<IndexEntry> Alike(IndexSnapshot index, Guid id, IReadOnlyCollection<Guid> shown, int most, Func<Guid, bool>? marked = null)
	{
		if (most <= 0)
		{
			return [];
		}

		var titles = SmartCollectionCatalog.CollapsedOf(index);
		if (titles.TitleOf(id) is not { } anchor)
		{
			return [];
		}

		var left = new HashSet<Guid>(titles.CopyIds(anchor.Id)) { id };
		foreach (var shownId in shown)
		{
			left.Add(shownId);
			left.UnionWith(titles.CopyIds(shownId));
		}

		var notInterested = NotInterestedTitles.Of(index);
		var context = new BuildContext(index, SmartCollectionCatalog.Now(), new HashSet<string>()) { Collapsed = titles };
		var similarity = AnchoredSlots.DataOf(context, IndexAnchorSource.For(context)).Similarity; // made once an index, shared with Home's rows
		return [.. similarity.Like(anchor, x => !left.Contains(x.Id) && !notInterested.Contains(x.Id) && !MarkedOnSilo(titles, x.Id, marked)).Take(most).Select(x => x.Title)];
	}

	// 1.14: a title Silo's card says the profile marked (any of its copies)
	private static bool MarkedOnSilo(CanonicalTitles titles, Guid id, Func<Guid, bool>? marked)
	{
		if (marked is null)
		{
			return false;
		}

		return marked(id) || titles.CopyIds(id).Any(marked);
	}

	private static ILogger? Log => SmartCollectionCatalog.Log;
}
