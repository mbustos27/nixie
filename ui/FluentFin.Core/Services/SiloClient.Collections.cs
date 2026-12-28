using System.Diagnostics;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.12 (silo, B5): what a "Save as a Silo collection" did: the collection made (or filled), as a box set of the profile's own; or why
/// Silo didn't make it (<see cref="Status"/>, <see cref="Code"/>: 0 for no answer, 401 for no sign-in).
/// </summary>
/// <param name="Added">The titles Silo took into it.</param>
/// <param name="NotFound">Titles Silo said it doesn't have (404), or that have no Silo id on this PC: left out, and said so.</param>
/// <param name="NotSent">Titles never sent because Silo stopped taking them part way (<see cref="Stopped"/>): Save again adds them.</param>
/// <param name="Held">Titles asked that the collection held already (a save into an earlier one): not sent again.</param>
/// <param name="StoppedBy">What stopped it part way: Silo's status (0 for no answer); null when it didn't stop.</param>
public sealed record SiloCollectionSave(BaseItemDto? Collection, int Status, string? Code, int Added, int NotFound, int NotSent, int Held = 0, int? StoppedBy = null)
{
	/// <summary>The code of a save that made nothing because Silo has none of its titles (1.12 review, Minor 2: no empty collection).</summary>
	public const string NoneFound = "none_found";

	/// <summary>Silo made the collection (or the earlier one was found to fill); its titles may still be part way (<see cref="Stopped"/>).</summary>
	public bool Made => Collection is not null;

	/// <summary>Silo stopped taking the titles part way (an error, a long pause, the sign-in ended): <see cref="NotSent"/> are still to add.</summary>
	public bool Stopped => Made && NotSent > 0;

	/// <summary>
	/// Stopped because Silo refused the rest (401: the sign-in ended; 403: this profile may not): Save again now would be refused too
	/// (1.12 review, Minor 4).
	/// </summary>
	public bool Refused => Stopped && (StoppedBy is 401 or 403);
}

/// <summary>
/// Nixie 1.12 (silo, B5): the profile's own collections on Silo (<c>/api/v2/collections</c>), which Silo's own apps show too. Silo has no
/// playlists, so on a native Silo sign-in the Collection page's "Save as playlist" is "Save as a Silo collection" through this, and the
/// Collections page keeps the collections list in Silo's own order (<see cref="SiloClient.GetBoxSets"/>). A Jellyfin server has none of it
/// (<see cref="SiloCollections.Of"/> is null there).
/// </summary>
public interface ISiloCollections
{
	/// <summary>
	/// The profile may make collections: <c>collections/capabilities</c> says <c>state</c> available and <c>allowed</c>. Read once per sign-in;
	/// false with no native session. The 1.12 bug hunt's m7: null when it couldn't be read (a busy Silo, a pause, no answer; asked again at the
	/// next page): Save is offered then, and its own refusal words speak if Silo says no.
	/// </summary>
	Task<bool?> CanSaveAsync(CancellationToken cancellationToken = default);

	/// <summary>The profile's own manual collections (<c>collections</c>), in its order, as box sets; null when they can't be read.</summary>
	Task<IReadOnlyList<BaseItemDto>?> OwnCollectionsAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// A manual collection named <paramref name="name"/> with these titles in this order (<c>POST collections</c>, sent once: Silo's contract
	/// says a retry makes a second one; then <c>PUT collections/{id}/items/{content id}</c> with each one's place in the order asked). Nothing
	/// is made when Silo has none of the titles (<see cref="SiloCollectionSave.NoneFound"/>). With <paramref name="into"/> (an own collection
	/// found empty or left part way), nothing new is made: what it holds is read, and only the titles it doesn't hold are sent, each at its
	/// place.
	/// </summary>
	Task<SiloCollectionSave> SaveCollectionAsync(string name, IReadOnlyList<Guid> ids, Guid? into = null, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.12 (silo, B5): the collections of the client in use, through the app's router; null for a Jellyfin server.</summary>
public static class SiloCollections
{
	public static ISiloCollections? Of(IJellyfinClient? client) => client switch
	{
		ServerClient router => router.Active as ISiloCollections,
		ISiloCollections own => own,
		_ => null,
	};

	/// <summary>
	/// What a Silo collection holds from Nixie: films and shows (the QA server, 2026-12-04: an episode is 404 <c>not_found</c>, a show is
	/// taken whole, as one title).
	/// </summary>
	public static bool Holds(BaseItemDto item) =>
		item.Id is not null && item.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series or BaseItemDto_Type.Video or BaseItemDto_Type.MusicVideo;
}

/// <summary>
/// Nixie 1.12 (silo, B5): Save as a Silo collection (<see cref="ISiloCollections"/>), on S4's Home session (its requests, budget, mappers and
/// ids; SiloClient.Home.cs). Every request counts in the account's one budget; a pause Silo asks for is waited out when it is short
/// (<see cref="HomeWaitMost"/>), and a title asked during one is sent once more at the end (a 429 is a request Silo didn't take). Nothing is
/// logged but counts and Silo's problem codes.
/// </summary>
public sealed partial class SiloClient : ISiloCollections
{
	/// <summary>The most titles one save sends (as Save as playlist's <c>PlaylistMost</c>).</summary>
	public const int CollectionSaveMost = 200;

	// the capabilities' answer for one sign-in (HomeKey): read once when it could be read
	private volatile Tuple<string, bool>? _collectionsAllowed;

	/// <summary>Tests: the profile the session acts as (in the app, S1's session).</summary>
	internal Func<string?>? CollectionsProfileForTests { get; set; }

	private string? ActingProfile => CollectionsProfileForTests is { } given ? given() : _sessions?.ProfileIdOf(SessionKey);

	public async Task<bool?> CanSaveAsync(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return false;
		}

		var key = HomeKey;
		if (_collectionsAllowed is { } known && known.Item1 == key)
		{
			return known.Item2;
		}

		try
		{
			using var doc = await AskAsync(session, HttpMethod.Get, "/api/v2/collections/capabilities", null, repeatable: true, cancellationToken, optional: true);
			var can = HomeJson.Text(doc.RootElement, "state") == "available" && HomeJson.Flag(doc.RootElement, "allowed") == true;
			_collectionsAllowed = Tuple.Create(key, can);
			_logger.LogDebug("[silo] collections: this profile {May} make them", can ? "may" : "may not");
			return can;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the collections' capabilities", ex);
			return null; // not known (the 1.12 bug hunt's m7): Save stays offered
		}
	}

	public async Task<IReadOnlyList<BaseItemDto>?> OwnCollectionsAsync(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return null;
		}

		try
		{
			var acting = ActingProfile;
			var own = new List<BaseItemDto>();
			using var doc = await AskAsync(session, HttpMethod.Get, "/api/v2/collections", null, repeatable: true, cancellationToken);
			foreach (var card in HomeJson.Items(doc.RootElement))
			{
				// a manual one of the profile's own: one not shared is always its own (another profile's are listed only when shared); a shared
				// one only when it was made by the profile acting now
				if (HomeJson.Text(card, "collection_type") is "manual" or null
					&& (HomeJson.Flag(card, "is_shared") == false || (acting is not null && HomeJson.Text(card, "creator_profile_id") == acting)))
				{
					AddCollection(session, own, card, "user", null, HomeJson.Text(card, "name") ?? HomeJson.Text(card, "title"));
				}
			}

			session.Saved();
			return own;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the profile's own collections", ex);
			return null;
		}
	}

	public async Task<SiloCollectionSave> SaveCollectionAsync(string name, IReadOnlyList<Guid> ids, Guid? into = null, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.SignedOut);
			return new SiloCollectionSave(null, 401, "no_session", 0, 0, 0);
		}

		var watch = Stopwatch.StartNew();
		// each title's content id, at its place in the order asked: a film or a show (an episode or season isn't one Silo's collections
		// take); none known: left out
		var titles = ids.Take(CollectionSaveMost).Select((id, at) => (Id: session.NativeId(id, SiloIdKind.Item), At: at)).ToList();
		var unknown = titles.Count(x => x.Id is null || x.Id.StartsWith("episode-", StringComparison.Ordinal));
		var send = titles.Where(x => x.Id is not null && !x.Id.StartsWith("episode-", StringComparison.Ordinal)).Select(x => (Id: x.Id!, x.At))
			.DistinctBy(x => x.Id, StringComparer.Ordinal).ToList();
		var notFound = unknown;
		var held = 0;

		BaseItemDto? collection;
		string native;
		try
		{
			if (into is { } earlier && session.NativeId(earlier, SiloIdKind.Collection) is { } kept)
			{
				native = kept;
				using var page = await AskAsync(session, HttpMethod.Get, $"/api/v2/collections/{HomeJson.E(native)}", null, repeatable: true, cancellationToken);
				collection = Own(session, page.RootElement);
				// 1.12 review (Minor 4): what it holds already isn't sent again (Save again goes on where Silo stopped, not from the first title)
				if (collection is not null && await HeldAsync(session, native, cancellationToken) is { } holds)
				{
					held = send.Count(x => holds.Contains(x.Id));
					send = [.. send.Where(x => !holds.Contains(x.Id))];
				}
			}
			else
			{
				// 1.12 review (Minor 2): no empty collection left on Silo: made only once a title Silo has is found (a title with no Silo id,
				// or one Silo answers 404 for, is never what makes it)
				var first = await FirstFoundAsync(session, send, cancellationToken);
				notFound += first < 0 ? send.Count : first;
				if (first < 0)
				{
					_logger.LogInformation("[silo] Save as a Silo collection: none of {Asked} titles found, nothing made", ids.Count);
					return new SiloCollectionSave(null, 404, SiloCollectionSave.NoneFound, 0, notFound, 0);
				}

				send = [.. send.Skip(first)];
				// createCollection is non_retryable (a retry after a lost answer makes a second one): sent once, never repeated here
				using var made = await AskAsync(session, HttpMethod.Post, "/api/v2/collections", new { name, collection_type = "manual" }, repeatable: false, cancellationToken);
				native = HomeJson.Text(made.RootElement, "id") ?? throw new SiloException(SiloFailure.Malformed, 201, code: "malformed");
				collection = Own(session, made.RootElement);
			}
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("a new collection", ex);
			var silo = ex as SiloException;
			return new SiloCollectionSave(null, StatusOf(ex), silo?.Code, 0, notFound, 0);
		}

		if (collection is null)
		{
			_logger.LogWarning("[silo] a new collection: an answer that isn't the contract's");
			return new SiloCollectionSave(null, 201, "malformed", 0, notFound, 0);
		}

		// its titles, each at its place in the order asked (Silo keeps a position as given and lists by it, the QA server 2026-12-04: no
		// shift, no cap, so a title after a gap or sent again at the end lands where it belongs, among what the collection held too).
		// addCollectionItem is non_retryable: each sent once; one Silo didn't take for a pause it asked, a 429, is sent once more at the end
		var added = 0;
		var sentNotFound = 0;
		var again = new List<(string Id, int At)>();
		int? stoppedBy = null;
		foreach (var (id, at) in send)
		{
			if (stoppedBy is not null)
			{
				break;
			}

			var (result, status) = await AddAsync(session, native, id, at, cancellationToken);
			switch (result)
			{
				case Added.Yes:
					added++;
					break;
				case Added.NotFound:
					sentNotFound++;
					break;
				case Added.Paused:
					again.Add((id, at));
					break;
				default:
					stoppedBy = status;
					break;
			}
		}

		foreach (var (id, at) in again)
		{
			if (stoppedBy is not null)
			{
				break;
			}

			var (result, status) = await AddAsync(session, native, id, at, cancellationToken);
			switch (result)
			{
				case Added.Yes:
					added++;
					break;
				case Added.NotFound:
					sentNotFound++;
					break;
				default:
					stoppedBy = status;
					break;
			}
		}

		notFound += sentNotFound;
		var notSent = stoppedBy is null ? 0 : send.Count - added - sentNotFound;
		// a save into an earlier one: what it held, and what this save added
		collection.ChildCount = into is null ? added : Math.Max(collection.ChildCount ?? 0, held) + added;
		ForgetHome();
		ForgetBoxSetsUnread(); // 1.23.10: the profile's collections changed: a list kept as unread is asked again
		session.Saved();
		_logger.LogInformation("[silo] Save as a Silo collection: {Added} of {Asked} titles in {Ms} ms ({Held} held already, {NotFound} not found, {NotSent} not sent){Into}",
			added, ids.Count, watch.ElapsedMilliseconds, held, notFound, notSent, into is null ? "" : " into an earlier one");
		return new SiloCollectionSave(collection, 201, null, added, notFound, notSent, held, stoppedBy);
	}

	/// <summary>The most pages of a collection's titles read before a save into it (200 a page); past them, a title it holds is sent again and stays.</summary>
	private const int HeldPagesMost = 5;

	// the content ids a collection holds (its items, paged); null when they can't be read (every title is then sent: one it holds stays)
	private async Task<HashSet<string>?> HeldAsync(ISiloHomeSession session, string collection, CancellationToken cancellationToken)
	{
		var held = new HashSet<string>(StringComparer.Ordinal);
		string? cursor = null;
		try
		{
			for (var page = 0; page < HeldPagesMost; page++)
			{
				using var doc = await AskAsync(session, HttpMethod.Get,
					$"/api/v2/collections/{HomeJson.E(collection)}/items?limit=200" + (cursor is null ? "" : "&cursor=" + HomeJson.E(cursor)), null, repeatable: true, cancellationToken);
				foreach (var item in HomeJson.Items(doc.RootElement))
				{
					if (HomeJson.Text(item, "media_item_id") is { } id)
					{
						held.Add(id);
					}
				}

				if ((cursor = HomeJson.NextCursor(doc.RootElement)) is null)
				{
					break;
				}
			}

			return held;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("a collection's titles", ex);
			return null;
		}
	}

	// the first title Silo has (its catalog page; a 404 is one it doesn't), as its index in send; -1 for none. Any other failure throws: nothing
	// is made then
	private async Task<int> FirstFoundAsync(ISiloHomeSession session, IReadOnlyList<(string Id, int At)> send, CancellationToken cancellationToken)
	{
		for (var i = 0; i < send.Count; i++)
		{
			try
			{
				using var _ = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(send[i].Id)}?image_size=small", null, repeatable: true, cancellationToken);
				return i;
			}
			catch (SiloException ex) when (ex.Status == 404 && !cancellationToken.IsCancellationRequested)
			{
			}
		}

		return -1;
	}

	// a failure's status as the save says it: 0 for no answer, 401 for a sign-in that ended (none in place), else Silo's
	private static int StatusOf(Exception ex) => ex switch
	{
		SiloException { Failure: SiloFailure.Unreachable } => 0,
		SiloException { Code: "no_session" } => 401,
		SiloException silo => silo.Status,
		_ => 0,
	};

	private enum Added
	{
		Yes,
		NotFound,
		Paused,
		Failed,
	}

	// one title into the collection at its position; a 404 is a title (or, rarely, the collection) Silo doesn't have. A failure's status
	// comes with it (what stopped the save)
	private async Task<(Added, int)> AddAsync(ISiloHomeSession session, string collection, string contentId, int position, CancellationToken cancellationToken)
	{
		try
		{
			using var _ = await AskAsync(session, HttpMethod.Put, $"/api/v2/collections/{HomeJson.E(collection)}/items/{HomeJson.E(contentId)}", new { position }, repeatable: false,
				cancellationToken);
			return (Added.Yes, 204);
		}
		catch (SiloException ex) when (ex.Status == 404 && !cancellationToken.IsCancellationRequested)
		{
			return (Added.NotFound, 404);
		}
		catch (SiloException ex) when (ex.Failure == SiloFailure.Busy && ex.Code != "paused" && (ex.RetryAfter ?? TimeSpan.Zero) <= HomeWaitMost && !cancellationToken.IsCancellationRequested)
		{
			return (Added.Paused, ex.Status); // Silo didn't take it for a short pause (held in the budget): once more at the end
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("a title into a collection", ex);
			return (Added.Failed, StatusOf(ex));
		}
	}

	// a personal collection (createCollection's or getCollection's answer) as a box set of the profile's own (source user)
	private static BaseItemDto? Own(ISiloHomeSession session, JsonElement card)
	{
		var one = new List<BaseItemDto>(1);
		AddCollection(session, one, card, "user", null, HomeJson.Text(card, "name") ?? HomeJson.Text(card, "title"));
		return one.FirstOrDefault();
	}
}
