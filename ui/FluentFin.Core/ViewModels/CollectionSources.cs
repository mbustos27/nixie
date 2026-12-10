using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.6 (plan 4.3): where a Collection page's titles come from. The page logic stays shared; only the load and the
/// header's facts differ: a server's box set or playlist (<see cref="ServerCollection"/>, the 1.4.0 code) or a collection
/// Nixie made (<see cref="NixieCollection"/>).
/// </summary>
public interface ICollectionSource
{
	/// <summary>The title as shown.</summary>
	string Title { get; }

	/// <summary>Over the title: "Collection", "Playlist", "Made by Nixie · Franchise".</summary>
	string Eyebrow { get; }

	/// <summary>The line under the summary saying where it came from ("" for the server's own).</summary>
	string Why { get; }

	/// <summary>Its order means something (a franchise's release order): its page numbers the cards.</summary>
	bool HasOwnOrder { get; }

	/// <summary>Its titles in its order; null when the server could not be read.</summary>
	Task<IReadOnlyList<BaseItemDto>?> LoadItems(IJellyfinClient client, CancellationToken cancellationToken = default);
}

/// <summary>A box set or a playlist on the server: the 1.4.0 Collection page's own load.</summary>
public sealed record ServerCollection(BaseItemDto Set) : ICollectionSource
{
	public string Title => CollectionNames.Display(Set);

	public string Eyebrow => CollectionBrowse.KindOf(Set);

	public string Why => "";

	public bool HasOwnOrder => true;

	public async Task<IReadOnlyList<BaseItemDto>?> LoadItems(IJellyfinClient client, CancellationToken cancellationToken = default)
	{
		var result = Set.Type == BaseItemDto_Type.Playlist && Set.Id is { } id ? await client.GetPlaylistItems(id) : await client.GetItems(Set);
		return result?.Items;
	}
}

/// <summary>
/// A collection Nixie made (<see cref="SmartCollection"/>): its titles by id from the server (fresh watch state), in the
/// rule's order; a saved filter reads its library page by page and keeps what passes, the way the library page filters.
/// </summary>
public sealed record NixieCollection(SmartCollection Collection) : ICollectionSource
{
	public string Title => Collection.Title;

	public string Eyebrow => Collection.Eyebrow;

	public string Why => Collection.Why;

	public bool HasOwnOrder => Collection.HasOwnOrder;

	/// <summary>
	/// The item record the page shows for it (its title, no server id: nothing on it is sent to the server; Favourite is
	/// kept on this PC, <paramref name="favorite"/>).
	/// </summary>
	public BaseItemDto AsItem(bool favorite) => new()
	{
		Name = Collection.Title,
		Type = BaseItemDto_Type.BoxSet,
		DisplayOrder = OrderOf(Collection), // 1.7 trending: ListOrder; 1.9.1: each kind's own
		UserData = new UserItemDataDto { IsFavorite = favorite },
	};

	/// <summary>
	/// 1.9.1 (the owner: "the categories themselves shouldnt be alphabetical they need to be individually sorted"): the order a
	/// collection opens in, by its kind. A franchise, an award and Next in: release order. Trending, Spotlight: the list's own.
	/// More like and More from: the order that picked them, a title played since last. A category: the builder's best fit and
	/// quality, unwatched first. The other kinds Nixie makes (a decade, a country, Acclaimed, Under 90 minutes, Unfinished series,
	/// the holidays...): best rated, unwatched first. A saved filter keeps A to Z, as it always did.
	/// </summary>
	public static string OrderOf(SmartCollection collection) =>
		collection.Kind == SmartCollectionKind.UnfinishedSeries ? CollectionBrowse.RecentOrder
		: collection.InListOrder ? collection.Kind is SmartCollectionKind.MoreLike or SmartCollectionKind.MoreFrom ? CollectionBrowse.PickOrder : CollectionBrowse.ListOrder
		: collection.HasOwnOrder ? "PremiereDate"
		: collection.Kind is SmartCollectionKind.MicroGenre or SmartCollectionKind.TasteCluster ? CollectionBrowse.BestForYouOrder // 1.10 (silo, B2): a taste cluster's too
		: collection.Kind is SmartCollectionKind.Decade or SmartCollectionKind.Network or SmartCollectionKind.Studio or SmartCollectionKind.Country
			or SmartCollectionKind.GenreMix or SmartCollectionKind.Keyword or SmartCollectionKind.Actor or SmartCollectionKind.HighlyRated
			or SmartCollectionKind.ShortFilms or SmartCollectionKind.Seasonal ? CollectionBrowse.BestRatedOrder
		: "SortName";

	public async Task<IReadOnlyList<BaseItemDto>?> LoadItems(IJellyfinClient client, CancellationToken cancellationToken = default)
	{
		if (Collection.Filter is { } filter)
		{
			return await Filtered(client, filter, cancellationToken);
		}

		return Collection.ItemIds.Count == 0 ? [] : await client.GetItemsByIds(Collection.ItemIds, cancellationToken);
	}

	private static async Task<IReadOnlyList<BaseItemDto>?> Filtered(IJellyfinClient client, SavedFilter saved, CancellationToken cancellationToken)
	{
		var library = (await client.GetUserViews()).FirstOrDefault(x => x.Id == saved.LibraryId);
		if (library is null)
		{
			return null;
		}

		var reader = new LibraryPageReader(client, library);
		if (await reader.ReadAllAsync(cancellationToken) is not { } all)
		{
			return null;
		}

		// a Nixie preset was on too ("Heists" in Movies): its titles only, as the collection is now
		var preset = saved.PresetId is { } id ? await PresetItems(id, saved.LibraryId, saved.Revision) : null;
		return Keeps(saved, all, preset);
	}

	/// <summary>
	/// The titles of <paramref name="all"/> a saved filter keeps, the way the library page filters (values of one kind any, kinds all), in
	/// <paramref name="preset"/>'s titles when it was saved with one. 1.14 (the review of foryou's Minor 3): saved on a genre page, every
	/// title has that genre too (<see cref="SavedFilter.Genre"/>), as the page showed them.
	/// </summary>
	internal static List<BaseItemDto> Keeps(SavedFilter saved, IEnumerable<BaseItemDto> all, IReadOnlySet<Guid>? preset = null)
	{
		var filter = new LibraryFilter { Unwatched = saved.Unwatched, Favorites = saved.Favorites };
		foreach (var (list, into) in new[] { (saved.Genres, filter.Genres), (saved.Tags, filter.Tags), (saved.OfficialRatings, filter.OfficialRatings), (saved.Years, filter.Years) })
		{
			foreach (var value in list ?? [])
			{
				into.Add(value);
			}
		}

		var genre = saved.Genre?.Trim();
		return [.. all.Where(x => filter.IsVisible(BaseItemViewModel.FromDto(x)) && (preset is null || x.Id is { } item && preset.Contains(item))
			&& (string.IsNullOrEmpty(genre) || x.Genres?.Any(g => string.Equals(g?.Trim(), genre, StringComparison.OrdinalIgnoreCase)) == true))];
	}

	// the titles of the Nixie collection a saved filter's preset was ("nixie:franchise:2344"), from the library index; an empty
	// set when that collection is no longer made (the saved filter then keeps nothing, rather than everything)
	// 1.7.3 (P0-3): found by id, of any kind (Find): a decade, genre mix or country preset is no longer a published collection,
	// so BuildAll doesn't make it. 1.7.3 (P0-2a): a title the server lists in two libraries is in both. Fix round (BH-173-M2):
	// every title of its rule (no display cap), and a filter saved before 1.7.3 keeps its "Highly rated" or "Short films"
	private static async Task<IReadOnlySet<Guid>> PresetItems(string presetId, Guid libraryId, int revision)
	{
		if (SmartCollectionServices.Index is not { } library || await library.GetAsync() is not { } index)
		{
			return new HashSet<Guid>();
		}

		var own = index with { Entries = [.. index.Entries.Where(x => x.InLibrary(libraryId))] };
		return await Task.Run(() => SavedFilterPresets.Titles(own, presetId, revision, SmartCollectionCatalog.Now()));
	}
}
