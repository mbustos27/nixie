using FluentFin.Core.Services;

namespace FluentFin.Core.Journal;

/// <summary>Nixie 1.12 (silo, B4): one rating the server keeps: the title's Guid (Nixie's id of it), its score 1–10, and when it was set.</summary>
public sealed record ServerRating(Guid ItemId, RatedItemKind Kind, int Rating, DateTimeOffset RatedAt);

/// <summary>
/// Nixie 1.12 (silo, B4): every rating the server keeps for the profile, newest first. <see cref="Whole"/> is false when the list ran past
/// what is read at once (<see cref="SiloClient.RatingsPagesMost"/> pages): a rating missing from it isn't taken as cleared.
/// </summary>
public sealed record ServerRatings(IReadOnlyList<ServerRating> Items, bool Whole);

/// <summary>
/// Nixie 1.12 (silo, B4): a server that keeps the user's own ratings itself: Silo's <c>/api/v2/ratings</c> (scores 1–10, a film's or a
/// show's; Silo keeps none of a season or an episode, checked on the QA server). On a native Silo sign-in the Journal's rating of a film
/// or show is Silo's: every change is sent, a clear too, and Silo's list comes back at each Journal sync. A Jellyfin server has none
/// (<see cref="ServerRatingsOf.Of"/> is null), so the Journal there works as in 1.11 (its own setting, off by default).
/// </summary>
public interface IServerRatings
{
	/// <summary>Whether the sign-in in use keeps ratings now (a native Silo session); false before it begins and after it ends.</summary>
	bool KeepsRatings { get; }

	/// <summary>Sets the rating (1–10) or clears it (0): <c>PUT</c> or <c>DELETE /api/v2/ratings/{id}</c>. True when the server took it.</summary>
	Task<bool> SaveRatingAsync(Guid itemId, int rating, CancellationToken cancellationToken = default);

	/// <summary>Every rating the profile has, newest first (<c>GET /api/v2/ratings</c>, page by page); null when a page couldn't be read.</summary>
	Task<ServerRatings?> ReadRatingsAsync(CancellationToken cancellationToken = default);

	// 1.12 review (Minor): the list read once a local day, shared by the Journal and the library index (SiloRatingsDay)

	/// <summary>
	/// The list: with <paramref name="fresh"/> read now (the Diary's Sync); else the one read on this local day when there is one (by the Journal
	/// or the index), or the read under way, or read now. A server that keeps no such day reads now.
	/// </summary>
	Task<ServerRatings?> ReadRatingsAsync(bool fresh, CancellationToken cancellationToken = default) => ReadRatingsAsync(cancellationToken);

	/// <summary>The list read on this local day, with Nixie's own changes since, and no request; null when none was read today in this run.</summary>
	ServerRatings? ReadToday() => null;
}

/// <summary>Nixie 1.12 (silo, B4): the ratings of the client in use (through the app's router); null for a Jellyfin server or none kept.</summary>
public static class ServerRatingsOf
{
	/// <summary>The server's ratings when the sign-in in use keeps them, else null.</summary>
	public static IServerRatings? Of(object? server) => (server switch
	{
		ServerClient router => router.Active as IServerRatings,
		IServerRatings own => own,
		_ => null,
	}) is { KeepsRatings: true } ratings ? ratings : null;

	/// <summary>Whether the server keeps this kind's rating: a film's or a show's (Silo keeps none of a season or an episode).</summary>
	public static bool Keeps(RatedItemKind kind) => kind is RatedItemKind.Movie or RatedItemKind.Series;
}
