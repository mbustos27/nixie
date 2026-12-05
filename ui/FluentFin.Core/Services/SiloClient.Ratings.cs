using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Journal;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.12 (silo, B4): the profile's own ratings on Silo's API (<c>/api/v2/ratings</c>; docs\SILO-NATIVE.md, "Ratings (B4)"). Silo keeps a
/// film's or a show's (scores 1–10); a season's or an episode's is a 404 (checked on the QA server), so the Journal keeps those on this PC.
/// Through Home's session (<see cref="ISiloHomeSession"/>): the account's budget, the profile's headers, a short pause waited out.
/// </summary>
public sealed partial class SiloClient : IServerRatings
{
	/// <summary>Pages of the ratings list read at most (200 a page): 5,000 ratings. A longer list is read in part (<see cref="ServerRatings.Whole"/>).</summary>
	public const int RatingsPagesMost = 25;

	/// <summary>The ratings list's page (the contract's most).</summary>
	public const int RatingsPage = 200;

	/// <summary>A native session is in place (Home's: the catalog begun by the sign-in).</summary>
	public bool KeepsRatings => HomeSession is not null;

	/// <summary>
	/// The Journal's rating through <see cref="IJournalServer"/> (the setting's mirror, never asked on Silo: the Journal sends a film's or a
	/// show's itself, <see cref="SaveRatingAsync"/>): 1–10 is set; anything else is refused here, with no request.
	/// </summary>
	public Task<bool> SetRatingAsync(Guid itemId, int rating, CancellationToken cancellationToken = default) =>
		rating is >= 1 and <= 10 ? SaveRatingAsync(itemId, rating, cancellationToken) : Task.FromResult(false);

	/// <summary>
	/// Sets the rating (1–10, <c>PUT /api/v2/ratings/{id}</c> with <c>{"rating": n}</c>) or clears it (0, <c>DELETE</c>; one Silo hasn't
	/// is cleared all the same). Each is sent once: Silo's contract marks both <c>non_retryable</c> (the 1.12 bug hunt's q1), so a pause Silo
	/// asks for fails it with nothing sent again (the Journal owes it, and sends it at the next sync).
	/// False with no request for a title with no Silo id or a score out of range; false when Silo didn't take it.
	/// </summary>
	public async Task<bool> SaveRatingAsync(Guid itemId, int rating, CancellationToken cancellationToken = default)
	{
		if (rating is < 0 or > 10 || Writable(itemId) is not ({ } session, { } contentId))
		{
			return false;
		}

		var key = RatingsKey;
		var path = $"/api/v2/ratings/{HomeJson.E(contentId)}";
		var taken = rating == 0
			? await WriteAsync(session, HttpMethod.Delete, path, null, repeatable: false, "a rating's clear", cancellationToken)
			: await WriteAsync(session, HttpMethod.Put, path, new { rating }, repeatable: false, "a rating", cancellationToken);
		if (taken)
		{
			RatingsDay.Rated(key, contentId, rating); // 1.12 review (Minor): the day's list holds it, so neither the Journal nor the index takes it back
		}

		return taken;
	}

	// 1.12 review (Minor)
	/// <summary>
	/// The profile's ratings list, read once a local day and shared by the Journal and the library index (<see cref="SiloRatingsDay"/>). The
	/// app's one Silo client holds it; the index is given it (<c>LibraryIndex.RatingsDay</c>).
	/// </summary>
	public SiloRatingsDay RatingsDay { get; init; } = new();

	/// <summary>Tests: the profile's key in <see cref="RatingsDay"/>; else the signed-in server's and profile's (<see cref="HomeCache.FileKey"/>, as the index keys it).</summary>
	internal string? RatingsKeyForTests { get; set; }

	private string RatingsKey => RatingsKeyForTests ?? HomeCache.FileKey(BaseUrl, UserId);

	/// <summary>The list read on this local day (by the Journal or the index; Nixie's own changes since laid over it), with no request; null when none was.</summary>
	public ServerRatings? ReadToday() => HomeSession is null || RatingsDay.Today(RatingsKey) is not { } today ? null : Of(today);

	/// <summary>
	/// Every rating of the profile: with <paramref name="fresh"/> read now (the Diary's Sync), else the list read on this local day when there is
	/// one, or the read under way (the index's), or read now; what is read is kept for the day. Null as <see cref="ReadRatingsAsync(CancellationToken)"/>.
	/// </summary>
	public async Task<ServerRatings?> ReadRatingsAsync(bool fresh, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.SignedOut);
			return null;
		}

		var key = RatingsKey;
		var list = await RatingsDay.GetAsync(key, ct => ReadListAsync(session, ct), fresh, () => HomeSession == session && RatingsKey == key, cancellationToken).ConfigureAwait(false);
		return list is null ? null : Of(list);
	}

	private static ServerRatings Of(SiloRatingsList list) => new([.. list.Items.Select(Rating)], list.Whole);

	private static ServerRating Rating(SiloRatingEntry x) =>
		new(SiloIds.Compat(SiloIdKind.Item, x.ContentId), x.ContentId.StartsWith("series-", StringComparison.Ordinal) ? RatedItemKind.Series : RatedItemKind.Movie, x.Rating, x.RatedAt ?? DateTimeOffset.MinValue);
	// end 1.12 review

	/// <summary>
	/// Every rating of the profile, newest first: <c>GET /api/v2/ratings</c> in pages of <see cref="RatingsPage"/>, at most
	/// <see cref="RatingsPagesMost"/>. Each title's Guid is its content id's (<see cref="SiloIds.Compat"/>, the rule the index and the
	/// Journal key titles by); a <c>series-</c> id is a show's, any other a film's. Null when a page couldn't be read (the Journal keeps its
	/// own until the next sync); a read Nixie can do without, so not asked once the hour's reads are spent. Read now, whatever was read today, and
	/// kept for the day (1.12 review: <see cref="RatingsDay"/>).
	/// </summary>
	public Task<ServerRatings?> ReadRatingsAsync(CancellationToken cancellationToken = default) => ReadRatingsAsync(fresh: true, cancellationToken);

	// the list, page by page; null when a page couldn't be read
	private async Task<SiloRatingsList?> ReadListAsync(ISiloHomeSession session, CancellationToken cancellationToken)
	{
		var began = RatingsDay.Now;
		var ratings = new List<SiloRatingEntry>();
		string? cursor = null;
		try
		{
			for (var page = 0; page < RatingsPagesMost; page++)
			{
				var path = $"/api/v2/ratings?limit={RatingsPage.ToString(CultureInfo.InvariantCulture)}" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
				using var doc = await AskAsync(session, HttpMethod.Get, path, null, repeatable: true, cancellationToken, optional: true);
				var root = doc.RootElement;
				if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
				{
					foreach (var item in items.EnumerateArray())
					{
						if (SiloRatingEntry.Of(item) is { } rating)
						{
							ratings.Add(rating);
						}
					}
				}

				cursor = root.TryGetProperty("page", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True
					&& p.TryGetProperty("next_cursor", out var next) && next.ValueKind == JsonValueKind.String && next.GetString() is { Length: > 0 } nextCursor
					? nextCursor
					: null;
				if (cursor is null)
				{
					return new SiloRatingsList(ratings, Whole: true, began);
				}
			}

			_logger.LogInformation("[silo] the ratings list is longer than {Pages} pages: read in part", RatingsPagesMost);
			return new SiloRatingsList(ratings, Whole: false, began);
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the ratings list", ex);
			return null;
		}
	}

	// a RatingEntry: its content id, a score 1–10 and when it was set; null for one that isn't the contract's (SiloRatingEntry.Of, which the
	// index reads with too)
	internal static ServerRating? Rating(JsonElement e) => SiloRatingEntry.Of(e) is { } entry ? Rating(entry) : null;
}
