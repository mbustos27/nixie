using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

public class ShownSet116Tests
{
	private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

	private static List<Guid> Ids(params int[] n) => [.. n.Select(Id)];

	[Fact]
	public void A_row_takes_titles_with_a_poster_first_after_the_earlier_rows_titles_are_left_out()
	{
		var shown = new ShownSet();
		shown.Add(Ids(1));
		var bare = Ids(2, 3).ToHashSet();
		// 1 is taken, 2 and 3 have no poster: 4, 5 first, then the bare ones only to reach three cards (2 here)
		Assert.Equal(Ids(4, 5, 2), shown.Take(Ids(1, 2, 3, 4, 5), 20, hasPoster: x => !bare.Contains(x)));
		Assert.Equal(Ids(3, 2, 1), new ShownSet().Take(Ids(3, 2, 1), 20, ownOrder: true, hasPoster: x => !bare.Contains(x))); // its own order stays
	}

	[Fact]
	public void A_later_row_shows_its_next_titles_not_an_earlier_rows()
	{
		var shown = new ShownSet();
		Assert.Equal(Ids(1, 2, 3), shown.Take(Ids(1, 2, 3, 4), 3));
		Assert.Equal(Ids(4, 5, 6), shown.Take(Ids(2, 4, 3, 5, 6), 3));
		Assert.Empty(shown.Take(Ids(1, 2, 3, 7), 3)); // one card left of a row that had more: not shown
		Assert.Equal(Ids(8), shown.Take(Ids(8), 3)); // it never had more
		Assert.Equal(Ids(1, 2, 3), shown.Take(Ids(1, 2, 3), 3, ownOrder: true));
	}

	[Fact]
	public void A_cover_takes_posters_no_earlier_cover_has()
	{
		var entries = Enumerable.Range(1, 9).ToDictionary(Id, i => new IndexEntry { Id = Id(i), Name = $"T{i}", Kind = IndexKind.Movie, PrimaryTag = "p" });
		SmartCollection Row(string id, params int[] n) => new(id, SmartCollectionKind.HighlyRated, id, "", false, Ids(n)) { Cover = [.. n.Take(4).Select(i => entries[Id(i)])] };

		var made = ShownSet.Covers([Row("a", 1, 2, 3, 4), Row("b", 1, 2, 5, 6, 7, 8), Row("c", 1, 2, 3, 9)], x => entries.GetValueOrDefault(x));

		Assert.Equal(Ids(5, 6, 7, 8), made[1].Cover.Select(x => x.Id));
		Assert.Equal(Ids(1, 2, 3, 9), made[2].Cover.Select(x => x.Id)); // too few left: its own
		Assert.Equal(6, made[1].ItemIds.Count); // only the cover changes
	}
}
