namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.7: Drive-in's season strip. With the first or the last season current the strip is at its end and has no place
/// where no number is cut, so it gets room at that end (<see cref="StripReveal.Rest"/>); and it is brought to the current
/// season again when the seasons themselves change (<see cref="StripReveal.Key"/>). The running app:
/// tools\ui-harness\offscreen\then-1236-overlap.ps1, parts seasonends and seasonadded.
/// </summary>
public sealed class Strip1237Tests
{
	/// <summary>Drive-in's seasons as the app lays them out: a tube is 42 px, two are 82, 6 px between seasons.</summary>
	private static List<(double Left, double Width)> Tubes(int seasons)
	{
		var items = new List<(double Left, double Width)>();
		var left = 0d;
		for (var season = 1; season <= seasons; season++)
		{
			var width = season < 10 ? 42d : 82d;
			items.Add((left, width));
			left += width + 6;
		}

		return items;
	}

	/// <summary>What shows of a season of two tubes cut by <paramref name="edge"/>; 0 when the edge cuts none.</summary>
	private static double Cut(List<(double Left, double Width)> items, double edge, bool right)
	{
		foreach (var (left, width) in items.Where(i => i.Width > 60))
		{
			if (edge > left && edge < left + width)
			{
				return right ? edge - left : left + width - edge;
			}
		}

		return 0;
	}

	private static bool Reads(double shows) => shows > StripReveal.CutShare * 42 && shows < 81;

	[Fact]
	public void TheLastSeasonCurrent_In386Px_GetsRoomAfterIt_SoSeason10IsNotCutToA0()
	{
		// the second review's case: the show's page at 1100 px with season 14 picked
		var items = Tubes(14);
		var extent = items[^1].Left + items[^1].Width;
		const double viewport = 386;
		var (left, width) = items[13];
		var plain = StripReveal.Offset(left, width, 0, viewport, extent);
		Assert.Equal(extent - viewport, plain); // the strip's end
		Assert.Equal(plain, StripReveal.Settle(plain, viewport, extent, items, 13)); // 1.23.6: no place, left as it came
		Assert.Equal(34, Cut(items, plain, right: false)); // season 10: most of its second tube, a "0"

		var rest = StripReveal.Rest(plain, viewport, extent, items, 13);

		Assert.Equal(0, rest.Lead);
		Assert.Equal(9, rest.Trail); // the least room that leaves under most of a tube
		Assert.Equal(plain + 9, rest.Offset);
		Assert.False(Reads(Cut(items, rest.Offset, right: false)));
		Assert.True(StripReveal.IsInView(left, width, rest.Offset, viewport));
	}

	[Fact]
	public void TheFirstSeasonCurrent_GetsRoomBeforeIt_WhereTheStripsEndCutsANumber()
	{
		// 14 seasons in a 480 px strip at its start: season 10 (432 to 514) shows 48 px, its "1" and a little
		var items = Tubes(14);
		var extent = items[^1].Left + items[^1].Width;
		const double viewport = 480;
		Assert.Equal(48, Cut(items, viewport, right: true));
		Assert.Equal(0, StripReveal.Settle(0, viewport, extent, items, 0));

		var rest = StripReveal.Rest(0, viewport, extent, items, 0);

		Assert.Equal(0, rest.Offset);
		Assert.Equal(0, rest.Trail);
		Assert.Equal(23, rest.Lead); // season 10 then shows 25 px
		// with that room the first season starts 23 px in and is whole; the edge is 23 px earlier along the seasons
		Assert.False(Reads(Cut(items, viewport - rest.Lead, right: true)));
		Assert.True(StripReveal.IsInView(items[0].Left + rest.Lead, items[0].Width, rest.Offset, viewport));
	}

	[Fact]
	public void TheFirstAndTheLastSeason_RestWhole_WithNoNumberCut_AtEveryWidth()
	{
		var checkedCases = 0;
		for (var seasons = 10; seasons <= 40; seasons++)
		{
			var items = Tubes(seasons);
			var extent = items[^1].Left + items[^1].Width;
			// a strip from 150 px (the show's page at 1100 gives it 386) to as wide as a 2560 px window could give it
			for (var viewport = 150d; viewport < extent && viewport <= 2400; viewport += 1)
			{
				foreach (var current in new[] { 0, seasons - 1 })
				{
					foreach (var from in new[] { 0d, extent - viewport })
					{
						var (left, width) = items[current];
						var plain = StripReveal.Offset(left, width, from, viewport, extent);
						var rest = StripReveal.Rest(plain, viewport, extent, items, current);
						checkedCases++;
						var where = $"{seasons} seasons, season {current + 1} current, {viewport} px";

						// the view along the seasons alone: the room before them moves them right
						var at = rest.Offset - rest.Lead;
						Assert.True(StripReveal.IsInView(left, width, at, viewport), where);
						Assert.False(Reads(Cut(items, at, right: false)), where);
						Assert.False(Reads(Cut(items, at + viewport, right: true)), where);
						// room at one end only, never more than an item and a tube, and the offset inside the strip as it then is
						Assert.True(rest.Lead == 0 || rest.Trail == 0, where);
						Assert.InRange(rest.Lead + rest.Trail, 0, 124);
						Assert.InRange(rest.Offset, 0, extent + rest.Lead + rest.Trail - viewport);
						// a place inside the strip is taken as 1.23.6 took it
						var settled = StripReveal.Settle(plain, viewport, extent, items, current);
						if (!Reads(Cut(items, settled, right: false)) && !Reads(Cut(items, settled + viewport, right: true)))
						{
							Assert.Equal(new StripReveal.Resting(settled, 0, 0), rest);
						}
					}
				}
			}
		}

		Assert.True(checkedCases > 100_000, $"{checkedCases} cases");
	}

	[Fact]
	public void AStripThatFits_OrIsNotLaidOut_OrRestsWell_GetsNoRoom()
	{
		var items = Tubes(14);
		var extent = items[^1].Left + items[^1].Width;
		Assert.Equal(new StripReveal.Resting(0, 0, 0), StripReveal.Rest(0, 900, extent, items, 13));        // it fits
		Assert.Equal(new StripReveal.Resting(120, 0, 0), StripReveal.Rest(120, 0, extent, items, 3));      // not laid out
		Assert.Equal(new StripReveal.Resting(120, 0, 0), StripReveal.Rest(120, 386, extent, [], 0));       // no items known
		Assert.Equal(new StripReveal.Resting(120, 0, 0), StripReveal.Rest(120, 386, extent, items, 99));   // no such season
		Assert.Equal(new StripReveal.Resting(92, 0, 0), StripReveal.Rest(92, 426, extent, items, 5));      // rests well as it is
		// 1.23.6's middle case is as it was: 13 px back, no room
		var plain = StripReveal.Offset(items[11].Left, items[11].Width, 0, 386, extent);
		Assert.Equal(new StripReveal.Resting(plain - 13, 0, 0), StripReveal.Rest(plain, 386, extent, items, 11));
	}

	[Fact]
	public void TheStripsKey_IsTheSameForTheSameSeasons_AndAnotherForAnotherSeasonOrAnotherCurrentOne()
	{
		var seasons = Enumerable.Range(0, 14).Select(_ => (Guid?)Guid.NewGuid()).ToList();
		var key = StripReveal.Key(seasons[11], seasons);

		// the seasons made again after an episode is marked: the same key (the strip stays where the mouse left it)
		Assert.Equal(key, StripReveal.Key(seasons[11], [.. seasons]));
		// another season picked
		Assert.NotEqual(key, StripReveal.Key(seasons[13], seasons));
		// a refresh that adds a season, before the others (specials) or after them, or takes one away: the current one the same
		Assert.NotEqual(key, StripReveal.Key(seasons[11], [Guid.NewGuid(), .. seasons]));
		Assert.NotEqual(key, StripReveal.Key(seasons[11], [.. seasons, Guid.NewGuid()]));
		Assert.NotEqual(key, StripReveal.Key(seasons[11], [.. seasons.Skip(1)]));
		// seasons with no id yet do not throw
		Assert.Equal(StripReveal.Key(null, [null, null]), StripReveal.Key(null, [null, null]));
		Assert.NotEqual(StripReveal.Key(null, [null]), StripReveal.Key(null, [null, null]));
	}
}
