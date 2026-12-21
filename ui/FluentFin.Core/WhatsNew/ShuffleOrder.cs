using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.WhatsNew;

/// <summary>
/// Nixie 1.17 (Silo, what's new: shuffle): the order a shuffled show, library or playlist plays in. Each title once, the ones not
/// watched yet only (all of them when every one is watched, as a collection's Shuffle does), and no two episodes of one show in
/// a row while another show is left to put between them. Pure: the items come from the caller, the dice too. It takes any
/// server's items, so Silo and Jellyfin shuffle alike.
/// </summary>
public static class ShuffleOrder
{
	/// <summary>What a queue can hold by itself. A show or a season is its episodes: the caller reads those first.</summary>
	public static bool CanQueue(BaseItemDto? item) =>
		item is { Id: not null, Type: BaseItemDto_Type.Movie or BaseItemDto_Type.Episode or BaseItemDto_Type.Video or BaseItemDto_Type.MusicVideo };

	/// <param name="items">What to shuffle; repeats and what can't be queued are left out.</param>
	/// <param name="pick">The dice: a number from 0 to n-1 (<c>Random.Shared.Next</c>; tests fix it).</param>
	/// <param name="most">The longest queue wanted.</param>
	/// <param name="playing">The title on screen when a queue is shuffled during a play: left out, and its show doesn't come next.</param>
	public static IReadOnlyList<BaseItemDto> Of(IEnumerable<BaseItemDto> items, Func<int, int> pick, int most = int.MaxValue, BaseItemDto? playing = null)
	{
		ArgumentNullException.ThrowIfNull(items);
		ArgumentNullException.ThrowIfNull(pick);

		var all = items.Where(x => CanQueue(x) && (playing?.Id is null || x.Id != playing.Id)).DistinctBy(x => x.Id).ToList();
		var pool = all.Where(x => x.UserData?.Played != true).ToList();
		if (pool.Count == 0)
		{
			pool = all;
		}

		// Fisher-Yates: every order equally likely
		for (var i = pool.Count - 1; i > 0; i--)
		{
			var at = Math.Clamp(pick(i + 1), 0, i);
			(pool[i], pool[at]) = (pool[at], pool[i]);
		}

		return Spread(pool, most, playing is null ? null : ShowOf(playing));
	}

	private static Guid ShowOf(BaseItemDto item) => item.SeriesId ?? item.Id ?? Guid.Empty;

	// The shuffled order, taken from the front, except that a title of the show just played waits for the next one of another
	// show. A show with more than half of what is left goes next whenever it may: otherwise its episodes would pile up at the end.
	private static List<BaseItemDto> Spread(List<BaseItemDto> shuffled, int most, Guid? last)
	{
		var order = new List<BaseItemDto>(Math.Max(0, Math.Min(most, shuffled.Count)));
		var left = new LinkedList<BaseItemDto>(shuffled);
		var counts = shuffled.CountBy(ShowOf).ToDictionary();

		// only one show can have more than half, and it is the biggest one at the start or a later equal of it: looked for again
		// only when the one known no longer does
		Guid? big = null;
		var sinceLook = 0;
		while (left.Count > 0 && order.Count < most)
		{
			if (big is not { } known || counts[known] * 2 <= left.Count)
			{
				// a share can pass half only after enough titles have gone, so the look waits for that many
				big = null;
				if (sinceLook <= 0)
				{
					var (show, count) = counts.MaxBy(x => x.Value);
					big = count * 2 > left.Count ? show : null;
					sinceLook = left.Count - (count * 2) + 1;
				}
			}

			var node = left.First!;
			if (big is { } must && must != last)
			{
				while (ShowOf(node.Value) != must)
				{
					node = node.Next!;
				}
			}
			else if (last is { } just && counts.GetValueOrDefault(just) < left.Count)
			{
				while (ShowOf(node.Value) == just)
				{
					node = node.Next!;
				}
			}

			var show0 = ShowOf(node.Value);
			order.Add(node.Value);
			left.Remove(node);
			counts[show0]--;
			sinceLook--;
			last = show0;
		}

		return order;
	}
}
