namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.16: the titles a screen already shows, so a title is in at most one of its rows. Pure (ids in, ids out), in the order
/// the rows are drawn: an earlier row has the title, a later one shows its next.
/// </summary>
public sealed class ShownSet
{
	/// <summary>A row the screen's other rows leave fewer cards than this isn't shown (unless it never had that many).</summary>
	public const int LeastCards = 3;

	private readonly HashSet<Guid> _ids = [];

	public void Add(IEnumerable<Guid> ids) => _ids.UnionWith(ids);

	/// <summary>
	/// A row's first <paramref name="most"/> titles no earlier row has, now shown; empty when too few are left.
	/// <paramref name="ownOrder"/>: a franchise or an award, whose order means something: kept whole, and counted.
	/// </summary>
	/// <param name="hasPoster">Nixie 1.16 with 1.15.1: when given, a row not in its own order takes the titles with a poster first (those without follow only to fill out a row).</param>
	public List<Guid> Take(IReadOnlyList<Guid> ids, int most, bool ownOrder = false, int least = LeastCards, Func<Guid, bool>? hasPoster = null)
	{
		var left = (ownOrder ? ids : ids.Where(x => !_ids.Contains(x))).Distinct().ToList();
		var row = (ownOrder || hasPoster is null ? left : HomeTitles.WithArtFirst(left, hasPoster)).Take(most).ToList();
		if (row.Count < Math.Min(least, Math.Min(ids.Count, most)))
		{
			return [];
		}

		_ids.UnionWith(row);
		return row;
	}

	/// <summary>
	/// The collections with covers that don't repeat: each cover takes its first four posters no earlier cover has, and keeps its
	/// own where fewer than four are left.
	/// </summary>
	/// <param name="taken">Titles the screen shows already (the Collections page's pick and rows): no cover takes them.</param>
	public static List<SmartCollection> Covers(IReadOnlyList<SmartCollection> row, Func<Guid, IndexEntry?> titleOf, IReadOnlySet<Guid>? taken = null)
	{
		var used = new HashSet<Guid>(taken ?? (IReadOnlySet<Guid>)new HashSet<Guid>());
		return [.. row.Select(collection =>
		{
			var cover = collection.ItemIds.Select(titleOf).OfType<IndexEntry>().Where(x => x.PrimaryTag is not null && !used.Contains(x.Id)).DistinctBy(x => x.Id).Take(4).ToList();
			var made = cover.Count == 4 && collection.Cover.Any(x => used.Contains(x.Id)) ? collection with { Cover = cover } : collection;
			used.UnionWith(made.Cover.Select(x => x.Id));
			return made;
		})];
	}
}
