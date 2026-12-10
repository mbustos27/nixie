using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

// Nixie 1.13 (D1, the home stream): one "New films" and one "New shows" row in place of a "New in" row for each film or show
// library ("Bring Nixie's picks to the first screen", D1). A library of another kind (home videos, music videos, a mixed one)
// keeps its own "New in" row. Settings' "A New in row for each library" (SettingKeys.HomeNewInEachLibrary, off) brings the
// rows of 1.12 back. The rows are NamedQueryResults as before (every theme draws them as it drew "New in"), each under a
// library record of its own kind (HomeNewRows.Films, .Shows) that the saved page keeps; what it is made of is Libraries.

/// <summary>Nixie 1.13 (D1): a merged row's kind.</summary>
public enum HomeNewKind
{
	/// <summary>"New films": every film library's newest.</summary>
	Films,

	/// <summary>"New shows": every show library's newest.</summary>
	Shows,
}

/// <summary>Nixie 1.13 (D1): one "New" row Home asks for: the record it is kept under, and the libraries it is read from.</summary>
/// <param name="Key">The library itself, or a merged row's own record (<see cref="HomeNewRows.Films"/>, <see cref="HomeNewRows.Shows"/>).</param>
/// <param name="Libraries">What its cards are read from: the library alone, or every library of the merged row's kind, in the server's order.</param>
public sealed record HomeNewRow(BaseItemDto Key, IReadOnlyList<BaseItemDto> Libraries);

/// <summary>Nixie 1.13 (D1): Home's "New" rows: which there are, and their cards merged.</summary>
public static class HomeNewRows
{
	/// <summary>The most cards a merged row shows (its See all shows every one read).</summary>
	public const int MergedLength = 20;

	/// <summary>The merged rows' titles.</summary>
	public const string FilmsTitle = "New films";

	public const string ShowsTitle = "New shows";

	// fixed ids, so the saved page's row is the same row at the next visit (a server's library never has them)
	private static readonly Guid FilmsId = new("6e697869-6531-3133-0000-6e6577666c6d");
	private static readonly Guid ShowsId = new("6e697869-6531-3133-0000-6e657773686f");

	/// <summary>The record "New films" is kept under (the saved page's row; never a library of the server's).</summary>
	public static BaseItemDto Films { get; } = new() { Id = FilmsId, Name = FilmsTitle, CollectionType = BaseItemDto_CollectionType.Movies };

	/// <summary>The record "New shows" is kept under.</summary>
	public static BaseItemDto Shows { get; } = new() { Id = ShowsId, Name = ShowsTitle, CollectionType = BaseItemDto_CollectionType.Tvshows };

	/// <summary>The merged row a record stands for; null for a library of the server's.</summary>
	public static HomeNewKind? KindOf(BaseItemDto? key) => key?.Id == FilmsId ? HomeNewKind.Films : key?.Id == ShowsId ? HomeNewKind.Shows : null;

	/// <summary>The merged row's title.</summary>
	public static string TitleOf(HomeNewKind kind) => kind == HomeNewKind.Films ? FilmsTitle : ShowsTitle;

	/// <summary>The kind of merged row a library's newest go to: films, shows, or none (it keeps its own "New in" row).</summary>
	public static HomeNewKind? MergedInto(BaseItemDto library) => library.CollectionType switch
	{
		BaseItemDto_CollectionType.Movies => HomeNewKind.Films,
		BaseItemDto_CollectionType.Tvshows => HomeNewKind.Shows,
		_ => null,
	};

	/// <summary>Whether Home shows a "New in" row for each library (Settings' switch; off by default).</summary>
	public static bool EachLibrary(ILocalSettingsService? settings) => settings?.ReadSetting(SettingKeys.HomeNewInEachLibrary) == true;

	/// <summary>
	/// The rows for <paramref name="views"/> (the libraries with a "New" row, in the server's order): with
	/// <paramref name="eachLibrary"/>, one a library, as before 1.13; else "New films" where the first film library is, "New shows" where
	/// the first show library is, and a row of its own for a library of any other kind, in its place.
	/// </summary>
	public static IReadOnlyList<HomeNewRow> Of(IReadOnlyList<BaseItemDto> views, bool eachLibrary)
	{
		if (eachLibrary)
		{
			return [.. views.Select(v => new HomeNewRow(v, [v]))];
		}

		var rows = new List<HomeNewRow>();
		var merged = new Dictionary<HomeNewKind, List<BaseItemDto>>();
		foreach (var view in views)
		{
			if (MergedInto(view) is not { } kind)
			{
				rows.Add(new HomeNewRow(view, [view]));
				continue;
			}

			if (!merged.TryGetValue(kind, out var libraries))
			{
				merged[kind] = libraries = [];
				rows.Add(new HomeNewRow(kind == HomeNewKind.Films ? Films : Shows, libraries));
			}

			libraries.Add(view);
		}

		return rows;
	}

	/// <summary>
	/// The libraries' newest as one row: each library's own order kept, and between them the newest first by the date each was added
	/// (a show by its newest episode's, when the server says it); a library whose titles say no date is taken in turn with the
	/// others. Each title once (a film in two libraries is one card).
	/// </summary>
	public static List<BaseItemDto> Merge(IReadOnlyList<IReadOnlyList<BaseItemDto>> lists, int most = int.MaxValue)
	{
		var heads = new int[lists.Count];
		var seen = new HashSet<Guid>();
		var merged = new List<BaseItemDto>();
		var dated = lists.All(l => l.All(x => AddedOf(x) is not null));
		var turn = 0;
		while (merged.Count < most)
		{
			var pick = -1;
			if (dated)
			{
				for (var i = 0; i < lists.Count; i++)
				{
					if (heads[i] < lists[i].Count && (pick < 0 || AddedOf(lists[i][heads[i]]) > AddedOf(lists[pick][heads[pick]])))
					{
						pick = i;
					}
				}
			}
			else
			{
				// in turn: the next library with a title left, from the one after the last taken
				for (var step = 0; step < lists.Count && pick < 0; step++)
				{
					var i = (turn + step) % lists.Count;
					if (heads[i] < lists[i].Count)
					{
						pick = i;
					}
				}

				turn = pick + 1;
			}

			if (pick < 0)
			{
				break;
			}

			var item = lists[pick][heads[pick]++];
			if (item.Id is not { } id || seen.Add(id))
			{
				merged.Add(item);
			}
		}

		return merged;
	}

	// when a title was added: a show's newest episode's when the server says it, else its own
	private static DateTimeOffset? AddedOf(BaseItemDto item) => item.Type == BaseItemDto_Type.Series && item.DateLastMediaAdded is { } last ? last : item.DateCreated;
}

public partial class HomeViewModel
{
	/// <summary>1.13 (D1): whether Home shows a "New in" row for each library (Settings' switch), read at each load.</summary>
	private bool NewInEachLibrary => HomeNewRows.EachLibrary(localSettings);

	/// <summary>
	/// 1.13 (D1): a row's cards: its library's newest, or a merged row's libraries' newest, asked together and merged
	/// (<see cref="HomeNewRows.Merge"/>); null when no library answered (a merged row shows what the others did). Every card read is
	/// kept on the row for its See all (<see cref="NamedQueryResult.AllItems"/>).
	/// </summary>
	private async Task<List<BaseItemDto>?> LatestOf(NamedQueryResult row)
	{
		if (row.Libraries.Count == 0)
		{
			return null;
		}

		if (!row.IsMerged)
		{
			var own = await JellyfinClient.GetLatestItems(row.Libraries[0]);
			row.AllItems = own;
			return own;
		}

		var answers = await Task.WhenAll(row.Libraries.Select(JellyfinClient.GetLatestItems));
		if (answers.All(x => x is null))
		{
			return null;
		}

		var all = HomeNewRows.Merge([.. answers.OfType<List<BaseItemDto>>()]);
		row.AllItems = all;
		return [.. all.Take(HomeNewRows.MergedLength)];
	}

	/// <summary>
	/// 1.13 (D1): the libraries a row is read from. A merged row shown from the saved page before this visit read the views (a page
	/// saved under five minutes ago isn't read again) learns them from the views now (the client keeps them five minutes).
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>> LibrariesOf(NamedQueryResult row)
	{
		if (row.Libraries.Count > 0 || HomeNewRows.KindOf(row.Library) is not { } kind)
		{
			return row.Libraries;
		}

		var views = (await JellyfinClient.GetUserViews()).Where(HasLatestRow).Where(v => HomeNewRows.MergedInto(v) == kind).ToList();
		row.Libraries = views;
		return views;
	}

	/// <summary>
	/// 1.13 (D1): what a "New" row's See all opens: a library's own page (a row of one library, or a merged row of one), else every
	/// card the merged row read, as a grid. Null when the row isn't Home's now.
	/// </summary>
	public async Task<object?> RecentSeeAllTarget(BaseItemDto key)
	{
		if (HomeNewRows.KindOf(key) is null)
		{
			return key; // a library's own row: its page, as before
		}

		if (RecentItems.FirstOrDefault(x => x.Library.Id == key.Id) is not { } row)
		{
			return null;
		}

		var libraries = await LibrariesOf(row);
		if (libraries.Count == 1)
		{
			return libraries[0];
		}

		var cards = row.AllItems is { Count: > 0 } all ? all.Select(BaseItemViewModel.FromDto) : row.Items;
		return new ItemGridRequest(row.Title, [.. cards]);
	}

	/// <summary>
	/// 1.13 (D1): the saved page's "New" rows as this Home shows them: a page saved by 1.12 (a "New in" row for each film or show
	/// library) shows "New films" and "New shows" at once, merged from its saved cards; with the switch on, a merged row's cards
	/// don't show (each library's row comes as before). Other rows as they were saved.
	/// </summary>
	internal static IReadOnlyList<HomeSnapshotRow> NewRowsOf(IReadOnlyList<HomeSnapshotRow> saved, bool eachLibrary)
	{
		if (eachLibrary)
		{
			return [.. saved.Where(x => HomeNewRows.KindOf(x.Library) is null)];
		}

		var rows = new List<HomeSnapshotRow>();
		var merged = new Dictionary<HomeNewKind, (int At, List<IReadOnlyList<BaseItemDto>> Lists)>();
		foreach (var row in saved)
		{
			if (HomeNewRows.KindOf(row.Library) is null && HomeNewRows.MergedInto(row.Library) is { } kind)
			{
				if (!merged.TryGetValue(kind, out var group))
				{
					merged[kind] = group = (rows.Count, []);
					rows.Add(row); // its place; replaced below
				}

				group.Lists.Add(row.Items);
				continue;
			}

			rows.Add(row);
		}

		foreach (var (kind, group) in merged)
		{
			// a merged row saved as well (a page saved by 1.13 has no per-library row of its kind): that one is kept
			if (rows.Any(x => HomeNewRows.KindOf(x.Library) == kind))
			{
				rows[group.At] = null!;
				continue;
			}

			rows[group.At] = new HomeSnapshotRow(kind == HomeNewKind.Films ? HomeNewRows.Films : HomeNewRows.Shows,
				[.. HomeNewRows.Merge(group.Lists)]); // every saved card: the row shows the first MergedLength, See all them all
		}

		return [.. rows.Where(x => x is not null)];
	}
}
