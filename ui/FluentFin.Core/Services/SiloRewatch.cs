using System.Globalization;
using System.Text.RegularExpressions;

namespace FluentFin.Core.Services;

/// <summary>A packed episode id of Silo's (<c>episode-tvdb-73587-1-2</c>) and what it names: its show, its season, its number.</summary>
internal sealed partial record SiloEpisodeId(string Series, string Season, int SeasonNumber, int Number)
{
	[GeneratedRegex(@"\Aepisode-([a-z]+)-([^-]+)-([0-9]{1,9})-([0-9]{1,9})\z", RegexOptions.CultureInvariant)]
	private static partial Regex Packed();

	internal static SiloEpisodeId? Of(string? id)
	{
		if (id is null || Packed().Match(id) is not { Success: true } match)
		{
			return null;
		}

		var show = $"{match.Groups[1].Value}-{match.Groups[2].Value}";
		return new($"series-{show}", $"season-{show}-{match.Groups[3].Value}", int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
			int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture));
	}
}

/// <summary>
/// Nixie 1.25.3: whether a show on Silo is being watched again (Nixie TV 1.5.6's rule, <c>SiloRewatch.kt</c>). Silo's own next episode is
/// the next unwatched one, seasons ahead of a rewatch. Two of Silo's lists say where the rewatch is, each half of it (measured on the QA
/// server with real plays, 2027-01-01):
/// <list type="bullet">
/// <item>The titles finished (<c>progress?status=completed</c>: each episode once, by its last change) have the order. A watched episode
/// played to its end again is dated then; but so is one only removed from Continue watching, and one left half way when the next one ends.</item>
/// <item>The history (one row per show) has the show's last watch (<see cref="Watch"/>): which episode, and whether it was finished.</item>
/// </list>
/// Nothing here asks Silo anything.
/// </summary>
internal static class SiloRewatch
{
	/// <summary>An episode of the finished titles, and when it last changed (Unix milliseconds).</summary>
	internal sealed record Done(string Id, SiloEpisodeId Episode, long At);

	/// <summary>A show's last watch: the episode, when, whether it was finished, and whether a watched mark made it.</summary>
	internal sealed record Watch(string Id, long At, bool Completed, bool ByHand = false);

	/// <summary>Episodes dated closer together than this weren't all played.</summary>
	private const long ByHandMs = 2 * 60_000L;

	/// <summary>How far apart the two lists may date one watch.</summary>
	private const long SameMs = 5_000L;

	/// <summary>The most time between two episodes of one run.</summary>
	private const long RunMs = 30 * 86_400_000L;

	/// <summary>
	/// Each show's finished episodes, newest first, the show finished last first. Specials are left out (one watched between two episodes
	/// ends no run), and so is an episode whose id doesn't name its show.
	/// </summary>
	internal static IReadOnlyList<(string Series, IReadOnlyList<Done> Done)> Shows(IEnumerable<(string Id, long At)> finished) =>
		[.. finished.Select(x => SiloEpisodeId.Of(x.Id) is { SeasonNumber: > 0 } episode ? new Done(x.Id, episode, x.At) : null)
			.OfType<Done>()
			.OrderByDescending(x => x.At)
			.DistinctBy(x => x.Id)
			.GroupBy(x => x.Episode.Series)
			.Select(x => (x.Key, (IReadOnlyList<Done>)[.. x]))];

	/// <summary>
	/// The episode of a show finished last (<paramref name="done"/>: <see cref="Shows"/>'s), when it was played. By <paramref name="watch"/>
	/// that is the episode of the show's last watch, or the second of its file; one that watch left unfinished (removed from Continue
	/// watching since) isn't, so it is the one before. Null for a mark by hand beside others (a season or show marked), and for a last
	/// watch no longer marked watched. With no <paramref name="watch"/>, the dates alone say it.
	/// </summary>
	internal static Done? Last(IReadOnlyList<Done> done, Watch? watch)
	{
		if (watch is null || SiloEpisodeId.Of(watch.Id)?.SeasonNumber == 0)
		{
			return done.Count > 0 && Played(done[0], done) ? done[0] : null;
		}

		if (!watch.Completed)
		{
			var before = done.Where(x => x.Id != watch.Id && x.At <= watch.At + SameMs).ToList();
			return before.Count > 0 && NotMarked(before[0], before) ? before[0] : null;
		}

		if (done.FirstOrDefault(x => x.Id == watch.Id) is not { } own)
		{
			return null;
		}

		if (watch.ByHand)
		{
			return Beside(own, done).Count == 0 ? own : null;
		}

		return done.FirstOrDefault(x => x.At == own.At && Follows(x.Episode, own.Episode)) ?? own;
	}

	/// <summary>
	/// <see cref="Last"/>, when it ends a run: the one finished before it comes before it in the show, at most <see cref="RunMs"/> earlier,
	/// in the same season, or the season before with nothing finished between them. One other episode dated between the two is passed over
	/// (removed from Continue watching, or watched by chance), but not the one after the last. So one old episode watched by chance is no rewatch, and a rewatch
	/// is one from its second episode on. Null with no <paramref name="watch"/>.
	/// </summary>
	internal static Done? Run(IReadOnlyList<Done> done, Watch? watch)
	{
		if (watch is null || Last(done, watch) is not { } last)
		{
			return null;
		}

		var earlier = done.Where(x => x.At < last.At).ToList();
		if (earlier.Count == 0)
		{
			return null;
		}

		// where the last file starts: with the episode before, when it holds two
		var start = done.FirstOrDefault(x => x.At == last.At && Follows(last.Episode, x.Episode)) ?? last;
		var before = earlier[0];
		if (!InOrder(before, start, done))
		{
			// the one after it: the last one only played twice
			if (Follows(before.Episode, last.Episode) || earlier.Count < 2 || !InOrder(earlier[1], start, done))
			{
				return null;
			}

			before = earlier[1];
		}

		return last.At - before.At <= RunMs && NotMarked(before, earlier) ? last : null;
	}

	/// <summary>
	/// 1.26: whether <paramref name="next"/> comes before <paramref name="last"/> in the show. After a season was unmarked Silo's page names the first
	/// unwatched episode, though a later one was watched since; Silo's Home goes on after that one.
	/// </summary>
	internal static bool IsBehind(SiloEpisodeId? next, SiloEpisodeId last) =>
		next is { SeasonNumber: > 0 } && (next.SeasonNumber, next.Number).CompareTo((last.SeasonNumber, last.Number)) < 0;

	/// <summary>Whether <paramref name="next"/> is the episode numbered right after <paramref name="last"/>.</summary>
	internal static bool Follows(SiloEpisodeId? next, SiloEpisodeId last) => next is not null && next.Season == last.Season && next.Number == last.Number + 1;

	/// <summary>Whether <paramref name="next"/> is the first episode of the season after <paramref name="last"/>'s.</summary>
	internal static bool OpensNextSeason(SiloEpisodeId? next, SiloEpisodeId last) =>
		next is not null && next.Series == last.Series && next.SeasonNumber == last.SeasonNumber + 1 && next.Number == 1;

	/// <summary>
	/// Whether Silo's <paramref name="next"/> may be further on than where the show is watched; an id that names no show isn't known to be. Not
	/// when the newest two lead to it; the newest alone may be an old one removed from Continue watching.
	/// </summary>
	internal static bool MayBeAhead(IReadOnlyList<Done> done, SiloEpisodeId? next) => done.Count > 1 && next is not null
		&& !(Follows(next, done[0].Episode) && (Follows(done[0].Episode, done[1].Episode) || OpensNextSeason(done[0].Episode, done[1].Episode)));

	private static bool InOrder(Done before, Done last, IReadOnlyList<Done> done) => (last.Episode.SeasonNumber - before.Episode.SeasonNumber) switch
	{
		0 => before.Episode.Number < last.Episode.Number,
		1 => !done.Any(x => Place(x).CompareTo(Place(before)) > 0 && Place(x).CompareTo(Place(last)) < 0),
		_ => false,
	};

	private static (int Season, int Number) Place(Done x) => (x.Episode.SeasonNumber, x.Episode.Number);

	private static List<Done> Beside(Done it, IReadOnlyList<Done> done) => [.. done.Where(x => x != it && Math.Abs(x.At - it.At) < ByHandMs)];

	// played by its date alone: none beside it, but for the other episode of its file (dated alike)
	private static bool Played(Done it, IReadOnlyList<Done> done) => Beside(it, done) switch
	{
		[] => true,
		[var one] => one.At == it.At && (Follows(one.Episode, it.Episode) || Follows(it.Episode, one.Episode)),
		_ => false,
	};

	// not one of a season marked by hand. One beside it says nothing: Silo clears an episode left half way, and dates it, as the next one ends
	private static bool NotMarked(Done it, IReadOnlyList<Done> done) => Beside(it, done).Count < 2;
}
