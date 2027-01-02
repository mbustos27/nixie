using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>
/// 1.2.0: what an item page's Play button says. <see cref="Label"/> is the visible text, <see cref="Name"/> what
/// Narrator reads and the tooltip shows (it starts with the label), <see cref="Progress"/> the resume bar (0-100) or null.
/// </summary>
/// <param name="EpisodeId">Nixie 1.4.0 (the UX review's X12, C-m10): the episode a series' or a season's Play starts while it
/// is up next (not when every episode is watched): the episode lists mark it "Up next" in every theme.</param>
/// <param name="Episode">Nixie 1.23.1: that episode itself (<paramref name="EpisodeId"/>'s), for what a page says beside Play (the time
/// left of the one it resumes) and marks in its list: one answer for the button, the note and the mark.</param>
public sealed record PlayTarget(string Label, string Name, double? Progress, Guid? EpisodeId = null, BaseItemDto? Episode = null)
{
	/// <summary>Before the episodes are known, or when they could not be loaded: plain "Play".</summary>
	public static PlayTarget Plain { get; } = new("Play", "Play", null);

	public bool HasProgress => Progress is not null;

	public double ProgressValue => Progress ?? 0;
}

/// <summary>
/// 1.2.0: Play on a series or a season names what it starts (Seaglass UX review, fix 12): "Resume S1 E4" with its
/// progress, "Play S2 E1" for the next episode not watched, "Play from the start" once all are watched. It starts what both
/// players start: <see cref="Mpv.MpvQueue"/> and FluentFin's playlist (PlaylistViewModel.AutoSelect) begin a season or a
/// series where <see cref="StartIndex"/> says (Nixie 1.23.1: the one rule), at its resume point, and at the first episode when
/// all are played (a season's Play too, so it can name an episode of another season). ItemPlayTests holds the two to the
/// same episode.
/// </summary>
public static class ItemPlay
{
	/// <summary>
	/// Where a season's or a series' Play starts in the series' episodes (in play order). Nixie 1.23.1: the one rule for what is up
	/// next in a series, in every theme: the button, the time left beside it, the "Up next" mark in the list and the queue the
	/// player gets (it was "the first not played", so with episode 3 half watched and 1 and 2 never marked, Play said and started
	/// episode 1 while Drive-in's board marked episode 3 and showed its time left).
	/// <para>An episode is <b>under way</b> when it has a resume point, watched or not (Jellyfin 12 and Silo keep an episode
	/// watched while it is watched again); specials (season 0) are extras: one under way is resumed, but Play never starts a
	/// show at them nor counts them as watched progress, while the show has other episodes.</para>
	/// <list type="number">
	/// <item>Nixie 1.25.3: where the show is being watched again, when the client knows it (<see cref="RewatchSays"/>), though that episode
	/// is marked watched.</item>
	/// <item>Nixie 1.26.1: the same on Jellyfin, by the dates (<see cref="FollowsRewatches"/>, <see cref="Services.JellyfinRewatch"/>).</item>
	/// <item>The server's own answer, when a read named one (<see cref="ServerSays"/>: Silo's <c>play_content_id</c>) and that
	/// episode is not finished.</item>
	/// <item>With dates (Jellyfin): what was played last decides. An episode under way: it is resumed. A watched one: the first
	/// episode after it that is not finished, so one left half watched long ago, in any season, does not hold Play, and an
	/// earlier episode watched again leads back to the one under way after it.</item>
	/// <item>Without dates (Silo's episode rows carry none): the last episode under way in order, unless a later one is
	/// watched (it was left behind); then the first not finished after the last watched one.</item>
	/// <item>Else the first episode not watched at all; else one under way (a show watched to the end and started again);
	/// else, with every episode watched, the first one ("Play from the start").</item>
	/// </list>
	/// </summary>
	public static int StartIndex(IReadOnlyList<BaseItemDto> episodes)
	{
		if (Rewatched(episodes) is { } rewatched)
		{
			return episodes.TakeWhile(x => !ReferenceEquals(x, rewatched)).Count();
		}

		static bool Watched(BaseItemDto e) => e.UserData?.Played == true;
		static bool UnderWay(BaseItemDto e) => e.UserData?.PlaybackPositionTicks is > 0;
		static DateTimeOffset At(BaseItemDto e) => e.UserData?.LastPlayedDate ?? DateTimeOffset.MinValue;

		var regular = episodes.Any(e => e.ParentIndexNumber is not 0);
		bool Counts(BaseItemDto e) => !regular || e.ParentIndexNumber is not 0;
		bool Open(BaseItemDto e) => UnderWay(e) || (!Watched(e) && Counts(e)); // something of it is left to watch

		var latest = -1;       // played last, by date: one under way, or a watched one that counts (the later in order on a tie)
		var lastUnderWay = -1; // in order
		var lastWatched = -1;  // in order, of those that count and are not under way again
		for (var i = 0; i < episodes.Count; i++)
		{
			var e = episodes[i];
			if (ServerNext.TryGetValue(e, out var said) && (ReferenceEquals(said, Again) || Open(e)))
			{
				return i;
			}

			if (UnderWay(e))
			{
				lastUnderWay = i;
			}
			else if (Watched(e) && Counts(e))
			{
				lastWatched = i;
			}
			else
			{
				continue;
			}

			if (latest < 0 || At(e) >= At(episodes[latest]))
			{
				latest = i;
			}
		}

		int after;
		if (latest >= 0 && At(episodes[latest]) > DateTimeOffset.MinValue)
		{
			if (UnderWay(episodes[latest]))
			{
				return latest;
			}

			after = latest;
		}
		else
		{
			if (lastUnderWay > lastWatched)
			{
				return lastUnderWay;
			}

			after = lastWatched;
		}

		for (var i = after + 1; i < episodes.Count; i++)
		{
			if (Open(episodes[i]))
			{
				return i;
			}
		}

		for (var i = 0; i < episodes.Count; i++)
		{
			if (!Watched(episodes[i]) && Counts(episodes[i]))
			{
				return i;
			}
		}

		if (lastUnderWay >= 0)
		{
			// every episode is watched and one is under way again (or only a special is): the one played last, else the last in order
			var again = lastUnderWay;
			for (var i = 0; i < episodes.Count; i++)
			{
				if (UnderWay(episodes[i]) && At(episodes[i]) > At(episodes[again]))
				{
					again = i;
				}
			}

			return again;
		}

		// every episode is watched: the first one (not a special, when there are others)
		for (var i = 0; i < episodes.Count; i++)
		{
			if (Counts(episodes[i]))
			{
				return i;
			}
		}

		return 0;
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BaseItemDto, object> ServerNext = [];
	private static readonly object Said = new();
	private static readonly object Again = new();

	/// <summary>
	/// Nixie 1.23.1: the server itself named <paramref name="episode"/> as the one its series plays next, in the read that made
	/// this copy of it (Silo's <c>play_content_id</c>; its episode rows carry no dates to work it out from). It holds for this
	/// copy only, and until its series' state changes here (<see cref="Forget"/>).
	/// </summary>
	public static void ServerSays(BaseItemDto episode) => ServerNext.AddOrUpdate(episode, Said);

	/// <summary>
	/// Nixie 1.25.3: the show is being watched again and goes on with <paramref name="episode"/>, which was watched before (so its mark
	/// doesn't pass it over, as it does for <see cref="ServerSays"/>). For this copy, until <see cref="Forget"/>.
	/// </summary>
	public static void RewatchSays(BaseItemDto episode) => ServerNext.AddOrUpdate(episode, Again);

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BaseItemDto, Func<bool>> ByDates = [];

	/// <summary>
	/// Nixie 1.26.1: these copies of a series' episodes say by their dates whether the show is being watched again, as long as
	/// <paramref name="included"/> (Settings' "Include shows I'm rewatching"). It is worked out at each look, so a mark made here counts at once.
	/// </summary>
	public static void FollowsRewatches(IEnumerable<BaseItemDto> episodes, Func<bool> included)
	{
		foreach (var episode in episodes)
		{
			ByDates.AddOrUpdate(episode, included);
		}
	}

	private static BaseItemDto? Rewatched(IReadOnlyList<BaseItemDto> episodes) =>
		episodes.Count > 0 && ByDates.TryGetValue(episodes[0], out var included) && included() ? Services.JellyfinRewatch.Next(episodes) : null;

	/// <summary>Nixie 1.26: whether this copy is still the one named (<see cref="ServerSays"/>, <see cref="RewatchSays"/>).</summary>
	internal static bool IsSaid(BaseItemDto episode) => ServerNext.TryGetValue(episode, out _);

	/// <summary>The watch state of these copies changed on this PC (a mark, an Undo): what the server said before no longer stands.</summary>
	public static void Forget(IEnumerable<BaseItemDto> episodes)
	{
		foreach (var episode in episodes)
		{
			ServerNext.Remove(episode);
		}
	}

	/// <param name="item">The page's item.</param>
	/// <param name="seriesEpisodes">For a series or a season: the series' episodes in play order
	/// (<c>IJellyfinClient.GetSeriesEpisodes</c>); null while unknown.</param>
	public static PlayTarget For(BaseItemDto? item, IReadOnlyList<BaseItemDto>? seriesEpisodes)
	{
		if (item?.Type is not (BaseItemDto_Type.Series or BaseItemDto_Type.Season))
		{
			// a movie or an episode starts at itself: "Resume at 12:34" or "Play", as before
			var label = ItemLabels.PlayLabel(item);
			return new PlayTarget(label, label, ItemLabels.ResumePosition(item) is null ? null : Percent(item));
		}

		var episodes = seriesEpisodes?.Where(x => x.Id is not null).ToList();
		if (episodes is not { Count: > 0 })
		{
			return PlayTarget.Plain;
		}

		var start = StartIndex(episodes);
		var episode = episodes[start];
		var title = ItemLabels.EpisodeSpoken(episode);
		var code = ItemLabels.EpisodeCode(episode);
		// an episode without a number is named by its title
		var which = code.Length > 0 ? code : episode.Name?.Trim() ?? "";

		if (ItemLabels.ResumePosition(episode) is not null)
		{
			var percent = Percent(episode);
			var label = Join("Resume", which);
			var name = string.Join(", ", new[] { Join("Resume", title), percent is { } p ? ItemLabels.WatchedPercent(p) : "" }.Where(x => x.Length > 0));
			return new PlayTarget(label, name, percent, episode.Id, episode);
		}

		if (episode.UserData?.Played == true && !(ServerNext.TryGetValue(episode, out var said) && ReferenceEquals(said, Again)) && !ReferenceEquals(Rewatched(episodes), episode))
		{
			// every episode is watched and none is under way again: Play starts the first one, from its beginning
			return new PlayTarget("Play from the start", title.Length > 0 ? $"Play from the start, {title}" : "Play from the start", null);
		}

		return new PlayTarget(Join("Play", which), Join("Play", title), null, episode.Id, episode);
	}

	/// <summary>How far into the item its resume point is (0-100), from the server's percentage or the ticks; null when unknown.</summary>
	private static double? Percent(BaseItemDto? item)
	{
		if (item?.UserData?.PlayedPercentage is > 0 and var percent)
		{
			return Math.Clamp(percent, 0, 100);
		}

		if (item?.UserData?.PlaybackPositionTicks is > 0 and var position && item.RunTimeTicks is > 0 and var runtime)
		{
			return Math.Clamp(100.0 * position / runtime, 0, 100);
		}

		return null;
	}

	private static string Join(string first, string second) => second.Length > 0 ? $"{first} {second}" : first;
}
