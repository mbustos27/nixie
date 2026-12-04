using System.Globalization;
using System.Text;
using FluentFin.Core.SmartCollections;

namespace Nixie.Collections;

/// <summary>
/// Nixie 1.10 (silo, B2): the bar's count, on the app's own lineup: the watched shows (<see cref="Census.WatchedShows"/>) that land in a
/// shown row, the week's Categories row (twelve) and the "For fans of" row of taste clusters (Silo's For you rows, as Nixie names them),
/// each and together; and those in any taste cluster made. A first week's lineup (no weeks kept). Counts only: never a title.
/// </summary>
public static class Shown
{
	/// <summary>The counts of the app's lineup of <paramref name="index"/> on <paramref name="now"/>.</summary>
	public sealed record Counts(int Watched, int InCategoriesRow, int InClustersRow, int InEither, int Clusters, int ClustersShown, int InAnyCluster, int Rows);

	public static Counts Of(Census census, IndexSnapshot index, DateTimeOffset now)
	{
		var build = CollectionLineup.BuildAsync(index, now, kindsOff: new HashSet<SmartCollectionKind>(), extra: [], outside: FluentFin.Core.Outside.OutsideListsSnapshot.Empty)
			.GetAwaiter().GetResult();
		var byId = build.All.GroupBy(x => x.Id, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
		var clustersRow = build.Lineup.Clusters.Select(id => byId.GetValueOrDefault(id)).OfType<SmartCollection>().ToList();
		var clusters = build.All.Where(x => x.Kind == SmartCollectionKind.TasteCluster).ToList();
		var inCategories = Held(census, build.Lineup.Categories);
		var inClusters = Held(census, clustersRow);
		return new Counts(census.WatchedShows.Count, inCategories.Count, inClusters.Count, inCategories.Union(inClusters).Count(), clusters.Count, clustersRow.Count,
			Held(census, clusters).Count, build.Lineup.Categories.Count);
	}

	// the watched shows the collections hold (copies are one title)
	private static HashSet<Guid> Held(Census census, IEnumerable<SmartCollection> collections)
	{
		var held = new HashSet<Guid>();
		foreach (var id in collections.SelectMany(x => x.ItemIds))
		{
			if (census.Titles.TitleOf(id) is { } title && census.WatchedShows.Contains(title.Id))
			{
				held.Add(title.Id);
			}
		}

		return held;
	}

	/// <summary>The lines: "shown rows (the app's lineup, a first week): ...".</summary>
	public static string Lines(Counts c)
	{
		var text = new StringBuilder();
		text.AppendLine(string.Create(CultureInfo.InvariantCulture,
			$"shown rows (the app's lineup, a first week): watched shows in the Categories row ({c.Rows} categories) {c.InCategoriesRow} of {c.Watched}; in the For fans of row ({c.ClustersShown} of {c.Clusters} taste clusters) {c.InClustersRow}; in either {c.InEither} of {c.Watched}"));
		text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"watched shows in any taste cluster made: {c.InAnyCluster} of {c.Watched}"));
		return text.ToString();
	}
}
