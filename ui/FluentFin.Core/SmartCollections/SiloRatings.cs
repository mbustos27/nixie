using System.Text.Json.Serialization;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.12 (silo, B4; the review's 4): the profile's own ratings of films and shows on Silo (1-10, <c>/api/v2/ratings</c>), by the index's
/// title ids (every copy), in the index beside the native facts (<see cref="SiloIndex.Ratings"/>), apart from Silo's recommendations: a
/// liked title anchors Made by Nixie and a disliked one leaves its candidates whatever More like and For fans of say
/// (<see cref="RatedTitles"/>). Read on their own at most once a local day after a whole native read (one cursor-paged read; none when
/// they're not due), and laid over at once when the Journal sends one or its sync brings one (<see cref="LibraryIndex.LayRatings"/>).
/// Saved with the index under short names; an index of a server that isn't Silo has none.
/// </summary>
public sealed record SiloRatings
{
	public static SiloRatings Empty { get; } = new();

	/// <summary>When the last read that finished began: the next is due on another local day.</summary>
	[JsonPropertyName("at")]
	public DateTimeOffset ReadAt { get; init; }

	/// <summary>When the last read began, done or not: the next waits <see cref="LibraryIndex.NativeDeltaEvery"/> from it.</summary>
	[JsonPropertyName("tried")]
	public DateTimeOffset TriedAt { get; init; }

	/// <summary>Each rated title's score (1-10), by the index's title id (every copy).</summary>
	[JsonPropertyName("s")]
	public IReadOnlyDictionary<Guid, int> Scores { get; init => field = value ?? new Dictionary<Guid, int>(); } = new Dictionary<Guid, int>();

	/// <summary>When each of <see cref="Scores"/> was set (Silo's <c>rated_at</c>; a rating just sent, its time here).</summary>
	[JsonPropertyName("w")]
	public IReadOnlyDictionary<Guid, DateTimeOffset> At { get; init => field = value ?? new Dictionary<Guid, DateTimeOffset>(); } = new Dictionary<Guid, DateTimeOffset>();

	/// <summary>Whether two hold the same ratings (the read times aside): a read that brought nothing new publishes nothing.</summary>
	public bool SameScores(SiloRatings? other) =>
		other is not null
		&& Scores.Count == other.Scores.Count && Scores.All(x => other.Scores.TryGetValue(x.Key, out var o) && o == x.Value)
		&& At.Count == other.At.Count && At.All(x => other.At.TryGetValue(x.Key, out var o) && o == x.Value);
}
