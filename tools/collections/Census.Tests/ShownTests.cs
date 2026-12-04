using FluentFin.Core.SmartCollections;
using Nixie.Collections;
using static Census.Tests.Fx;

namespace Census.Tests;

/// <summary>
/// Nixie 1.10 (silo, B2): the bar's count on the app's own lineup: the watched shows in the Categories row and in the For fans of row of
/// taste clusters (Silo's For you rows as Nixie names them), counts only.
/// </summary>
public class ShownTests
{
	[Fact]
	public void TheShownRows_CountTheWatchedShowsTheTasteClustersHold_AndSayNoTitle()
	{
		var now = DateTimeOffset.Now;
		// two tastes of four watched shows each, each with a Silo row of twelve shows not watched; and two watched shows near nothing
		List<IndexEntry> titles = [];
		var plays = new Dictionary<Guid, SeriesPlays>();
		var rows = new List<SiloTasteRow>();
		var likes = new Dictionary<Guid, SiloLikes>();
		foreach (var genre in new[] { "Comedy", "Crime" })
		{
			var cards = Enumerable.Range(0, 12).Select(i => Show($"Qzx {genre} pick {i}", genres: [genre])).ToList();
			var watched = Enumerable.Range(0, 4).Select(i => Show($"Qzx {genre} seen {i}", genres: [genre])).ToList();
			titles.AddRange(cards);
			titles.AddRange(watched);
			rows.Add(new SiloTasteRow { Key = genre, Label = "Because you enjoy " + genre, Titles = [.. cards.Select(x => x.Id)] });
			foreach (var (show, i) in watched.Select((x, i) => (x, i)))
			{
				plays[show.Id] = new SeriesPlays(5 + i, now.AddDays(-1 - i));
				likes[show.Id] = new SiloLikes { Because = [.. cards.Skip(i * 3).Take(3).Select(x => x.Id)], AskedAt = now };
			}
		}

		foreach (var i in Enumerable.Range(0, 2))
		{
			var alone = Show($"Qzx alone {i}", genres: ["Documentary"]);
			titles.Add(alone);
			plays[alone.Id] = new SeriesPlays(3, now.AddDays(-3));
		}

		titles.AddRange(Enumerable.Range(0, 200).Select(i => Show($"Qzx filler {i}", year: 1980 + (i % 40), genres: [i % 2 == 0 ? "Drama" : "Family"])));
		var file = IndexFile.Of(titles, plays, revision: 5, silo: new SiloIndex { WholeAt = now, Recs = new SiloRecs { ReadAt = now, Rows = rows, Likes = likes } });
		var census = Nixie.Collections.Census.Of(file.Titles, file.Plays, new Catalogue { Version = 1, Categories = [] });

		var counts = Shown.Of(census, file.Snapshot, now);
		var lines = Shown.Lines(counts);

		Assert.Equal(10, counts.Watched);
		Assert.Equal(2, counts.Clusters);
		Assert.Equal(2, counts.ClustersShown);
		Assert.Equal(8, counts.InClustersRow); // the four of each taste; the two documentaries are near no row
		Assert.Equal(8, counts.InAnyCluster);
		Assert.True(counts.InEither >= counts.InClustersRow);
		Assert.Contains("in the For fans of row (2 of 2 taste clusters) 8;", lines, StringComparison.Ordinal);
		Assert.DoesNotContain("Qzx", lines, StringComparison.Ordinal);
		Assert.DoesNotContain("Because you enjoy", lines, StringComparison.Ordinal);
	}

	[Fact]
	public void AnIndexWithoutSilosRecommendations_HasNoCluster_AndTheCategoriesRowAlone()
	{
		var now = DateTimeOffset.Now;
		var shows = Enumerable.Range(0, 30).Select(i => Show($"Qzx {i}", genres: ["Comedy"])).ToList();
		var plays = shows.Take(3).ToDictionary(x => x.Id, x => new SeriesPlays(4, now.AddDays(-1)));
		var file = IndexFile.Of(shows, plays, revision: 5);
		var census = Nixie.Collections.Census.Of(file.Titles, file.Plays, new Catalogue { Version = 1, Categories = [] });

		var counts = Shown.Of(census, file.Snapshot, now);

		Assert.Equal(3, counts.Watched);
		Assert.Equal(0, counts.Clusters);
		Assert.Equal(0, counts.InClustersRow);
		Assert.Equal(counts.InCategoriesRow, counts.InEither);
	}
}
