using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

public class Recency116Tests
{
	private static readonly DateOnly Today = new(2026, 12, 15);

	[Fact]
	public void Weight_halves_its_part_above_the_floor_every_eight_years()
	{
		Assert.Equal(1, Recency.Weight(Today, Today), 3);
		Assert.Equal(0.9, Recency.Weight(Today.AddYears(-8), Today), 3);
		Assert.Equal(0.85, Recency.Weight(Today.AddYears(-16), Today), 3);
		Assert.InRange(Recency.Weight(new DateOnly(1920, 1, 1), Today), Recency.Floor, 0.801);
		Assert.Equal(1, Recency.Weight(null, Today));
		Assert.Equal(1, Recency.Weight(Today.AddMonths(3), Today));
	}

	[Fact]
	public void Old_titles_are_at_most_three_in_ten_while_newer_ones_are_left()
	{
		// o: old, n: newer
		var row = Enumerable.Range(0, 10).Select(i => $"o{i}").Concat(Enumerable.Range(0, 10).Select(i => $"n{i}")).ToList();
		var made = Recency.CapOld(row, x => x[0] == 'o');

		Assert.Equal(3, made.Take(10).Count(x => x[0] == 'o'));
		Assert.Equal(row.Order(), made.Order());
		Assert.Equal(row.Where(x => x[0] == 'o'), made.Where(x => x[0] == 'o'));
		Assert.Equal(["o0", "o1"], Recency.CapOld(["o0", "o1"], x => true));
		Assert.Equal(["n0", "n1", "o0"], Recency.CapOld(["n0", "n1", "o0"], x => x[0] == 'o'));
	}

	[Theory]
	[InlineData("Timeless classics", true)]
	[InlineData("80s action", true)]
	[InlineData("Dramas of the 1970s", true)]
	[InlineData("Acclaimed, not seen yet", false)]
	public void A_classics_or_decade_row_is_left_alone(string title, bool classics) => Assert.Equal(classics, Recency.IsClassicsRow(title));
}
