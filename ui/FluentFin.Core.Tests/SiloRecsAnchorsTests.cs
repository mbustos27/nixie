using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 review (Minor): the titles Silo is asked "because you watched" and "similar" of (<see cref="SiloRecsRead.AnchorsOf"/>) follow the
/// profile's own ratings, as Made by Nixie's anchors do (<see cref="RatedTitles"/>): one rated 4 or under is never asked of; one rated 8 or more
/// is, played or not, dated by its rating; still at most 8.
/// </summary>
public sealed class SiloRecsAnchorsTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);

	private static IndexEntry Film(string name, DateTimeOffset? played = null) =>
		new() { Id = Guid.NewGuid(), Name = name, Kind = IndexKind.Movie, Year = 2010, Played = played is not null, LastPlayed = played };

	private static IReadOnlyList<Guid> Anchors(IReadOnlyList<IndexEntry> films, params (IndexEntry Title, int Rating, DateTimeOffset? At)[] ratings)
	{
		var index = new IndexSnapshot([], films, new Dictionary<Guid, SeriesPlays>(), HasPeople: true, Now);
		var silo = new SiloIndex
		{
			WholeAt = Now,
			Facts = films.ToDictionary(x => x.Id, x => new SiloFacts { ContentId = $"movie-tmdb-{x.Id:N}" }),
			Ratings = new SiloRatings
			{
				ReadAt = Now,
				Scores = ratings.ToDictionary(x => x.Title.Id, x => x.Rating),
				At = ratings.Where(x => x.At is not null).ToDictionary(x => x.Title.Id, x => x.At!.Value),
			},
		};
		return SiloRecsRead.AnchorsOf(index, silo, Now);
	}

	[Fact]
	public void ATitleRated4OrUnder_IsNeverAnAnchor_AndOneRated8OrMore_Is_PlayedOrNot_WithinTheSame8()
	{
		var played = Enumerable.Range(1, 9).Select(i => Film($"Played {i}", Now.AddDays(-i))).ToList(); // nine played, the newest first
		var disliked = played[0]; // played yesterday, rated 3: before, the first anchor
		var liked = Film("Loved, never played");
		var middling = Film("Rated 6, never played");
		var likedLongAgo = played[8]; // played nine days ago, rated 10 an hour ago: dated by its rating

		var anchors = Anchors([.. played, liked, middling],
			(disliked, 3, Now.AddHours(-2)), (liked, 9, Now.AddHours(-3)), (middling, 6, Now.AddHours(-1)), (likedLongAgo, 10, Now.AddHours(-1)));

		Assert.Equal(SiloRecsRead.AnchorsMost, anchors.Count);
		Assert.DoesNotContain(disliked.Id, anchors);
		Assert.DoesNotContain(middling.Id, anchors); // a score between changes nothing: not played, not an anchor
		Assert.Equal([likedLongAgo.Id, liked.Id, played[1].Id], anchors.Take(3)); // rated the latest first, then the plays as before
		Assert.DoesNotContain(played[7].Id, anchors); // the oldest play gives way, within the same 8
	}

	[Fact]
	public void WithNoRatings_TheAnchorsAreThePlays_AsBefore()
	{
		var played = Enumerable.Range(1, 10).Select(i => Film($"Played {i}", Now.AddDays(-i))).ToList();

		var anchors = Anchors(played);

		Assert.Equal(played.Take(SiloRecsRead.AnchorsMost).Select(x => x.Id), anchors);
	}
}
