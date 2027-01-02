using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.26.1: whether a show on Jellyfin is being watched again, by the rule Silo's has (<see cref="SiloRewatch.Run"/>), from the dates in
/// the series' episodes Play reads anyway. Play went on with the first unwatched episode after the one watched last, so a show watched
/// again from season 1 came with the season after all those watched. Jellyfin's own Next Up (Home's) has the next episode already
/// (<see cref="JellyfinClient.NextUpRewatching"/>). Nothing here asks the server anything.
/// </summary>
internal static class JellyfinRewatch
{
	/// <summary>
	/// The episode a show being watched again goes on with: the one after the episode watched last, when it was watched before. Null when the
	/// show isn't watched again (fewer than two in a row, or marked by hand together, or both of the last two started only once: seasons
	/// watched out of order), when something was left half way since, and when the next one is unwatched, under way or not there:
	/// <see cref="ItemPlay.StartIndex"/> has those.
	/// </summary>
	internal static BaseItemDto? Next(IReadOnlyList<BaseItemDto> episodes)
	{
		static bool UnderWay(BaseItemDto x) => x.UserData?.PlaybackPositionTicks is > 0;

		List<(BaseItemDto Item, SiloRewatch.Done Done)> done = [];
		var left = long.MinValue;
		foreach (var x in episodes)
		{
			if (x.UserData?.LastPlayedDate?.ToUnixTimeMilliseconds() is not { } at)
			{
				continue;
			}

			if (UnderWay(x))
			{
				left = Math.Max(left, at);
			}
			else if (x is { UserData.Played: true, Id: { } id, ParentIndexNumber: > 0 and var season, IndexNumber: { } number })
			{
				done.Add((x, new(id.ToString("N"), new("", season.ToString(System.Globalization.CultureInfo.InvariantCulture), season, number), at)));
			}
		}

		if (done.Count < 2)
		{
			return null;
		}

		List<SiloRewatch.Done> newest = [.. done.Select(x => x.Done).OrderByDescending(x => x.At)];
		// Jellyfin doesn't say whether a mark made the date, so one beside others counts as a mark (ByHand)
		if (newest[0].At < left || SiloRewatch.Run(newest, new(newest[0].Id, newest[0].At, Completed: true, ByHand: true)) is not { } last)
		{
			return null;
		}

		// Jellyfin counts starts, and a mark by hand adds none: one of the two may be marked, in a show really watched again
		bool Again(SiloRewatch.Done x) => done.First(y => y.Done == x).Item.UserData?.PlayCount is null or >= 2;
		if (!Again(newest[0]) && !Again(newest[1]))
		{
			return null;
		}

		var from = done.First(x => x.Done == last).Item;
		var next = episodes.SkipWhile(x => !ReferenceEquals(x, from)).Skip(1).FirstOrDefault(x => x.ParentIndexNumber is not 0);
		return next?.UserData?.Played == true && !UnderWay(next) ? next : null;
	}
}
