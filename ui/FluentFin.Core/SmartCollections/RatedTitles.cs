using System.Runtime.CompilerServices;
using FluentFin.Core.Journal;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.12 (silo, B4): the profile's own ratings in Made by Nixie, on a Silo server (briefs\silo-plan.md, Phase 2b, B4). The ratings are
/// Silo's (<see cref="SiloIndex.Ratings"/>: read on their own, whatever More like and For fans of say, and laid over at once when the
/// Journal sends one or its sync brings one, <see cref="Follow"/>):
/// <list type="bullet">
/// <item>a title rated <see cref="LikedFrom"/> or more (four stars and up) is <b>liked</b>: it anchors the personal slots ("More like",
/// "More from", "Next in") as a finished one does, dated by its rating when that is later than its last play (one rated today comes first,
/// as one finished today does), its reason saying the stars ("You gave Arrival 4½ stars");</item>
/// <item>one rated <see cref="DislikedTo"/> or less (two stars and under) is <b>disliked</b>: it anchors nothing, and every Made by Nixie
/// collection leaves it out, as one marked Not interested (<see cref="NotInterestedTitles.LeftOut"/>);</item>
/// <item>the scores between change nothing.</item>
/// </list>
/// Every copy of a title shares its rating. A server that isn't Silo has none: today's Nixie.
/// </summary>
public static class RatedTitles
{
	/// <summary>Four stars and up (8 of 10) is liked.</summary>
	public const int LikedFrom = 8;

	/// <summary>Two stars and under (4 of 10) is disliked.</summary>
	public const int DislikedTo = 4;

	private static readonly IReadOnlyDictionary<Guid, int> s_none = new Dictionary<Guid, int>();
	private static readonly IReadOnlySet<Guid> s_noIds = new HashSet<Guid>();
	private static readonly ConditionalWeakTable<IndexSnapshot, IReadOnlySet<Guid>> s_liked = new();
	private static readonly ConditionalWeakTable<IndexSnapshot, IReadOnlySet<Guid>> s_disliked = new();

	/// <summary>The index's ratings by title id (every copy), 1-10; none for an index without Silo's.</summary>
	public static IReadOnlyDictionary<Guid, int> Of(IndexSnapshot index) => index.Silo?.Ratings?.Scores is { Count: > 0 } ratings ? ratings : s_none;

	/// <summary>The ids (every copy) of the titles rated <see cref="LikedFrom"/> or more. Made once an index.</summary>
	public static IReadOnlySet<Guid> Liked(IndexSnapshot index) =>
		Of(index) is { Count: > 0 } ratings ? s_liked.GetValue(index, _ => ratings.Where(x => x.Value >= LikedFrom).Select(x => x.Key).ToHashSet()) : s_noIds;

	/// <summary>The ids (every copy) of the titles rated <see cref="DislikedTo"/> or less. Made once an index.</summary>
	public static IReadOnlySet<Guid> Disliked(IndexSnapshot index) =>
		Of(index) is { Count: > 0 } ratings ? s_disliked.GetValue(index, _ => ratings.Where(x => x.Value <= DislikedTo).Select(x => x.Key).ToHashSet()) : s_noIds;

	/// <summary>A title's rating (its own id's, else any copy's), or null when it has none.</summary>
	public static int? RatingOf(IndexSnapshot index, CanonicalTitles titles, IndexEntry title) => Rated(index, titles, title)?.Rating;

	/// <summary>A title's rating and when it was set (its own id's, else any copy's; no time for one Silo gave none), or null when it has none.</summary>
	public static (int Rating, DateTimeOffset? At)? Rated(IndexSnapshot index, CanonicalTitles titles, IndexEntry title)
	{
		var ratings = Of(index);
		if (ratings.Count == 0)
		{
			return null;
		}

		var at = index.Silo!.Ratings!.At;
		foreach (var id in titles.CopyIds(title.Id).Prepend(title.Id))
		{
			if (ratings.TryGetValue(id, out var rating))
			{
				return (rating, at.TryGetValue(id, out var when) ? when : null);
			}
		}

		return null;
	}

	/// <summary>
	/// Follows the Journal: each rating Silo has now (one sent, one owed and sent later, what a sync brought) is laid over the signed-in user's
	/// index at once (<see cref="LibraryIndex.LayRatings"/>), so Made by Nixie builds again with it. Only the current journal's; nothing for a
	/// Jellyfin server (its Journal sends none). Dispose to stop.
	/// </summary>
	public static IDisposable Follow(JournalService journal, LibraryIndex index)
	{
		void OnRatings(JournalProfile profile, IReadOnlyList<(Guid Id, int Rating)> ratings)
		{
			if (journal.CurrentProfile == profile)
			{
				_ = index.LayRatings(ratings).ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
			}
		}

		journal.RatingsOnServer += OnRatings;
		return new Unfollow(() => journal.RatingsOnServer -= OnRatings);
	}

	private sealed class Unfollow(Action stop) : IDisposable
	{
		private Action? _stop = stop;

		public void Dispose() => Interlocked.Exchange(ref _stop, null)?.Invoke();
	}
}
