using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.11 (silo, S4, B8): the Home row a card is hidden from (Silo's home dismissals' <c>surface</c>).</summary>
public enum HomeSurface
{
	/// <summary>Continue watching (<c>continue_watching</c>).</summary>
	ContinueWatching,

	/// <summary>Next up (<c>next_up</c>).</summary>
	NextUp,
}

/// <summary>
/// Nixie 1.11 (silo, S4, B8): a server that keeps Home's hides itself (Silo's <c>home/dismissals/{surface}/{id}</c>). A dismissal drops every
/// card of an episode's show from both rows until it is watched again, and Silo may send the drop to a connected watch service (dropped-show
/// sync), so Remove from Continue watching clears the resume point instead, as on Jellyfin (S4's review, Major 1). 1.12 (B8): called from
/// Home's explicit "Hide show from Continue watching and Next up" only (<see cref="ViewModels.HomeViewModel.HideShow"/>), whose words say all that.
/// </summary>
public interface IHomeDismissals
{
	/// <summary>Hides <paramref name="card"/> from the row; true when the server took it.</summary>
	Task<bool> DismissAsync(BaseItemDto card, HomeSurface surface, CancellationToken cancellationToken = default);

	/// <summary>Shows it again (an Undo); true when the server took it.</summary>
	Task<bool> UndismissAsync(BaseItemDto card, HomeSurface surface, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.11 (silo, S4): the dismissals of the client in use, through the app's router; null for a Jellyfin server.</summary>
public static class HomeDismissals
{
	public static IHomeDismissals? Of(IJellyfinClient? client) => client switch
	{
		ServerClient router => router.Active as IHomeDismissals,
		IHomeDismissals own => own,
		_ => null,
	};
}

/// <summary>
/// Nixie 1.11 (silo, S4): what Home's members need of the other streams, in one place: S1's native session (an authenticated request of any
/// method, refreshed and counted in the account's budget) and S2's catalog (its mappers, the server's ids, its reads). <see cref="SiloClient"/>
/// reaches them only through this: in the app, <see cref="SiloClient.NativeHomeSession"/>.
/// </summary>
internal interface ISiloHomeSession
{
	/// <summary>S1: a request of Silo's own API as the signed-in profile (a JSON body when given); the answer's JSON object, to dispose.</summary>
	Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken);

	/// <summary>The account's one request budget (the session's requests count in it).</summary>
	SiloBudget Budget { get; }

	/// <summary>S2: a catalog card or detail as the pages' item (null for one Nixie doesn't show); read in <paramref name="library"/>.</summary>
	BaseItemDto? Item(JsonElement card, Guid? library);

	/// <summary>S2: a collection card (<c>SectionCollectionCard</c>'s fields) as a box set.</summary>
	BaseItemDto? Collection(JsonElement card);

	/// <summary>S2: the native id of a Guid of this kind (decoded, or from the server's id map); null when unknown.</summary>
	string? NativeId(Guid id, SiloIdKind kind);

	/// <summary>S2: an item's collections ("Part of", <c>catalog/items/{id}/collections</c>).</summary>
	Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken);

	/// <summary>S2: the ids the mappers met are saved (the server's id map).</summary>
	void Saved();
}

/// <summary>
/// Nixie 1.11 (silo, S4): Home's rows, the user-data writes, the collections list and Home's hides (B8) on Silo's own API
/// (docs\SILO-NATIVE.md; briefs\111-plan.md). The rules:
/// <list type="bullet">
/// <item><b>Continue watching and Next up</b> are one read: the profile's <c>continue_watching</c> section (<c>home/sections/{id}/items</c>),
/// whose cards are <c>in_progress</c> (Continue watching, at most <see cref="ContinueMost"/>) or <c>next_up</c> (Next up, at most
/// <see cref="NextUpMost"/>). A section with more cards (<c>has_more</c>, or full at its own <c>item_limit</c>: <see cref="HoldsMore"/>) is
/// paged on (<c>catalog?source=section</c>) until both rows are full, so titles under way never starve Next up. The section's id is found
/// once among <c>home/sections</c>. Asked together (Home asks both at once), they share the read; a write since starts a new one. A server with no home sections lists Continue watching from
/// <c>progress?status=in_progress</c>.</item>
/// <item><b>A series' Next up</b> is the <c>play_content_id</c> of a fresh read of the series. <b>Latest</b> is a library's catalog by
/// <c>-added_at</c>.</item>
/// <item><b>Writes:</b> favourites (<c>favorites/{id}</c>), watched (<c>watched/{id}</c>), positions (<c>sync/progress</c>, in ms, at most
/// 100 a request; <c>DELETE progress/{id}/position</c> for none: Remove from Continue watching and Reset watch progress, as on Jellyfin).
/// Silo answers none with the user data, so the answer is the item's own copy with the change. Those Silo marks <c>non_retryable</c>
/// (watched, sync, the position's removal) are sent once; the others are asked once more after a short <c>Retry-After</c>.</item>
/// <item><b>The budget:</b> every request counts in the account's <see cref="SiloBudget"/> (S1's session counts it). A pause Silo asked for
/// is waited out when it is short (<see cref="HomeWaitMost"/>); a longer one fails the request at once with no request sent (Home shows
/// its saved copy, a toggle springs back). The reads a page can do without (a series' next episode, more of the section, the Journal's,
/// a title of the progress list) aren't asked once the hour's reads are spent or while a pause holds them: pages first, as S2's.</item>
/// <item><b>Not sent</b> (no native session, a title with no Silo id, a pause): <see cref="AnswerTrace.Withheld"/> says why, for words that
/// are this PC's, not "the server didn't answer".</item>
/// <item><b>Failures</b> answer what <see cref="JellyfinClient"/> answers for them (null, false, empty), logged without tokens or picture
/// addresses; nothing throws but cancellation.</item>
/// </list>
/// </summary>
public sealed partial class SiloClient : IHomeDismissals
{
	/// <summary>The most Continue watching cards (Jellyfin's resume list asks 12).</summary>
	public const int ContinueMost = 12;

	/// <summary>The most Next up cards (Jellyfin's next up asks 24).</summary>
	public const int NextUpMost = 24;

	/// <summary>The most cards a home section is asked for (the contract's most).</summary>
	public const int SectionCards = 100;

	/// <summary>A library's latest titles on Home (as <see cref="JellyfinClient"/> asks).</summary>
	public const int LatestMost = 16;

	/// <summary>The most collections the list reads (pages of the profile's own, every library's server collections).</summary>
	public const int CollectionsMost = 5_000;

	/// <summary>A pause Silo asked for up to this long is waited out and the request asked once more (when Silo lets it be repeated).</summary>
	public static readonly TimeSpan HomeWaitMost = TimeSpan.FromSeconds(10);

	// Home's pictures: posters at the list size, backdrops wide enough for the hero
	private const string HomePictures = "image_size=medium&backdrop_width=1920";

	// what Home keeps between reads, for one sign-in only (its server and profile: HomeKey): the read the two rows share, the Continue
	// watching section's id, and whether the server refused item_limit
	private readonly Lock _homeLock = new();
	private (string Key, Task<HomeCards?> Read)? _continueRead;
	private volatile Tuple<string, string>? _continueSection;
	private volatile string? _noItemLimit;

	private string HomeKey => HomeCache.FileKey(BaseUrl, UserId);

	private sealed record HomeCards(List<BaseItemDto> InProgress, List<BaseItemDto> NextUp)
	{
		public bool Full => InProgress.Count >= ContinueMost && NextUp.Count >= NextUpMost;
	}

	/// <summary>Tests: S1's session and S2's catalog as a test gives them.</summary>
	internal ISiloHomeSession? HomeSessionForTests { get; set; }

	/// <summary>Tests: the clock of the writes' times.</summary>
	internal TimeProvider HomeTime { get; set; } = TimeProvider.System;

	/// <summary>
	/// The native session's catalog (S2's, begun by S1's sign-in: <see cref="BeginCatalog"/>): Home's reads, its mappers, the server's ids and
	/// the account's budget. None before a native sign-in (or after its end): every Home member answers its failure value with no request.
	/// </summary>
	internal ISiloHomeSession? HomeSession => HomeSessionForTests ?? (_catalog is { } catalog ? new NativeHomeSession(this, catalog) : null);

	/// <summary>
	/// S1's request of any method as the signed-in profile (<see cref="SendAsync"/>: refreshed at about 80% of the token's life, a <c>401</c>
	/// refreshed and replayed once), for Home's writes. No native session: <c>no_session</c>, nothing sent.
	/// </summary>
	private Task<JsonDocument> NativeSendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) =>
		SendAsync(method, pathAndQuery, body, cancellationToken); // 1.11 (S1)

	/// <summary>The app's <see cref="ISiloHomeSession"/>: S2's catalog session (reads, budget, mappers, ids) and S1's writes.</summary>
	private sealed class NativeHomeSession(SiloClient client, CatalogSession catalog) : ISiloHomeSession
	{
		public SiloBudget Budget => catalog.Budget;

		// reads go the catalog's way (S1's session read, refreshed and counted); every other method through S1's request
		public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) =>
			method == HttpMethod.Get && body is null ? catalog.Read(pathAndQuery, cancellationToken) : client.NativeSendAsync(method, pathAndQuery, body, cancellationToken);

		public BaseItemDto? Item(JsonElement card, Guid? library) => SiloCatalogMap.Item(card, catalog.Map, library);

		public BaseItemDto? Collection(JsonElement card) => SiloCatalogMap.Collection(card, catalog.Map);

		public string? NativeId(Guid id, SiloIdKind kind) => catalog.Map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => client.PartOfAsync(itemId, cancellationToken);

		public void Saved() => client.SaveIds();
	}

	// ---- Home's rows ----

	public async Task<BaseItemDtoQueryResult?> GetContinueWatching() =>
		HomeSession is { } session && await ContinueCardsAsync(session) is { } cards ? HomeResult(cards.InProgress) : null;

	public async Task<BaseItemDtoQueryResult?> GetNextUp() =>
		HomeSession is { } session && await ContinueCardsAsync(session) is { } cards ? HomeResult(cards.NextUp) : null;

	/// <summary>A series' page: its next episode (the series' <c>play_content_id</c>); none for a show watched to the end. Not a series: Home's.</summary>
	public async Task<BaseItemDtoQueryResult?> GetNextUp(BaseItemDto dto)
	{
		if (dto?.Type != BaseItemDto_Type.Series)
		{
			return await GetNextUp();
		}

		if (HomeSession is not { } session || dto.Id is not { } id || session.NativeId(id, SiloIdKind.Item) is not { } series)
		{
			return null;
		}

		try
		{
			// the review's Minor 4: always a fresh read (the page's card can be older than a play), mapped so the catalog keeps what it named now
			string? next;
			using (var detail = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(series)}?image_size=small", null, repeatable: true, CancellationToken.None, optional: true))
			{
				next = NextOf(detail.RootElement);
				session.Item(detail.RootElement, null);
			}

			if (next is null)
			{
				return HomeResult([]);
			}

			using var episode = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(next)}?image_size=medium", null, repeatable: true, CancellationToken.None, optional: true);
			var item = session.Item(episode.RootElement, null);
			session.Saved();
			return HomeResult(item is null ? [] : [item]);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("a series' next episode", ex);
			return null;
		}
	}

	// the episode a series plays next: its play_content_id, unless it was watched to the end (and nothing of it is under way again)
	internal static string? NextOf(JsonElement series)
	{
		var next = HomeJson.Text(series, "play_content_id");
		if (next is null || next == HomeJson.Text(series, "content_id"))
		{
			return null;
		}

		var finished = HomeJson.Flag(series, "user_state", "played") ?? HomeJson.Flag(series, "user_data", "played") ?? false;
		var underway = series.TryGetProperty("user_data", out var data) && data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty("in_progress_count", out var going) && going.ValueKind == JsonValueKind.Number && going.TryGetInt32(out var n) && n > 0;
		return finished && !underway ? null : next;
	}

	/// <summary>A library's latest titles (its catalog by <c>-added_at</c>), for its "New in" row.</summary>
	public async Task<List<BaseItemDto>?> GetLatestItems(BaseItemDto library)
	{
		if (HomeSession is not { } session || library?.Id is not { } id || session.NativeId(id, SiloIdKind.Library) is not { } native)
		{
			return null;
		}

		var watch = Stopwatch.StartNew();
		try
		{
			using var doc = await AskAsync(session, HttpMethod.Get,
				$"/api/v2/catalog?library_id={HomeJson.E(native)}&sort=-added_at&limit={LatestMost}&skip_total=true&{HomePictures}", null, repeatable: true, CancellationToken.None);
			var items = HomeJson.Items(doc.RootElement).Select(x => session.Item(x, id)).OfType<BaseItemDto>().Take(LatestMost).ToList();
			session.Saved();
			_logger.LogDebug("[silo] Home: a library's latest titles read in {Ms} ms ({Count})", watch.ElapsedMilliseconds, items.Count);
			return items;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("a library's latest titles", ex);
			return null;
		}
	}

	private static BaseItemDtoQueryResult HomeResult(IReadOnlyList<BaseItemDto> items) => new() { Items = [.. items], TotalRecordCount = items.Count, StartIndex = 0 };

	// Continue watching and Next up asked together share one read; a write since starts another (ForgetHome)
	private Task<HomeCards?> ContinueCardsAsync(ISiloHomeSession session)
	{
		var key = HomeKey;
		lock (_homeLock)
		{
			if (_continueRead is { } shared && shared.Key == key && !shared.Read.IsCompleted)
			{
				return shared.Read;
			}

			var read = ReadContinueAsync(session, key);
			_continueRead = (key, read);
			return read;
		}
	}

	/// <summary>A write changed what the rows show: a read begun before it isn't shared with a later ask.</summary>
	private void ForgetHome()
	{
		lock (_homeLock)
		{
			_continueRead = null;
		}
	}

	private async Task<HomeCards?> ReadContinueAsync(ISiloHomeSession session, string key)
	{
		var watch = Stopwatch.StartNew();
		try
		{
			if (await ContinueSectionAsync(session, key) is not { } found)
			{
				_logger.LogDebug("[silo] Home: no Continue watching section ({Ms} ms)", watch.ElapsedMilliseconds);
				return new HomeCards([], []);
			}

			var (section, sectionId) = found;

			var cards = new HomeCards([], []);
			var seen = new HashSet<string>(StringComparer.Ordinal);
			using (section)
			{
				Add(session, section.RootElement, cards, seen);
				if (HoldsMore(section.RootElement) && !cards.Full)
				{
					await MoreOfSectionAsync(session, sectionId, cards, seen);
				}
			}

			session.Saved();
			_logger.LogDebug("[silo] Home: Continue watching read in {Ms} ms ({InProgress} under way, {NextUp} up next)", watch.ElapsedMilliseconds, cards.InProgress.Count, cards.NextUp.Count);
			return cards;
		}
		catch (SiloException ex) when (ex.Status is 404 or 501 || (ex.Status == 503 && ex.Code is "not_configured" or "unsupported"))
		{
			// a server with no home sections: Continue watching from the profile's progress (no Next up there)
			_logger.LogInformation("[silo] Home: no home sections on this server ({Status}); Continue watching comes from the progress list", ex.Status);
			return await FromProgressAsync(session);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("Continue watching", ex);
			return null;
		}
	}

	// the section's cards and its id: by its id once known (a 404 finds it again), else found among the home's sections; null when there is none
	private async Task<(JsonDocument Section, string Id)?> ContinueSectionAsync(ISiloHomeSession session, string key)
	{
		if (_continueSection is { } kept && kept.Item1 == key && kept.Item2 is var known)
		{
			try
			{
				return (await HomeReadAsync(session, $"/api/v2/home/sections/{HomeJson.E(known)}/items?{HomePictures}", SectionCards), known);
			}
			catch (SiloException ex) when (ex.Status == 404)
			{
				_continueSection = null; // the profile's home was laid out again
			}
		}

		string? id;
		using (var all = await HomeReadAsync(session, "/api/v2/home/sections?image_size=small", 1))
		{
			id = all.RootElement.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array
				? sections.EnumerateArray().Where(x => HomeJson.Text(x, "section_type") == "continue_watching").Select(x => HomeJson.Text(x, "id")).FirstOrDefault(x => x is { Length: > 0 })
				: throw new SiloException(SiloFailure.Malformed, 200);
		}

		if (id is null)
		{
			return null; // no section with cards: nothing to continue
		}

		_continueSection = Tuple.Create(key, id);
		return (await HomeReadAsync(session, $"/api/v2/home/sections/{HomeJson.E(id)}/items?{HomePictures}", SectionCards), id);
	}

	// a home read with item_limit; a server that refuses the parameter (an older one: 422) is asked without it from then on
	private async Task<JsonDocument> HomeReadAsync(ISiloHomeSession session, string path, int itemLimit)
	{
		var server = BaseUrl;
		if (_noItemLimit != server)
		{
			try
			{
				return await AskAsync(session, HttpMethod.Get, path + (path.Contains('?') ? "&" : "?") + "item_limit=" + itemLimit.ToString(CultureInfo.InvariantCulture), null, repeatable: true, CancellationToken.None);
			}
			catch (SiloException ex) when (ex.Status == 422)
			{
				_noItemLimit = server;
				_logger.LogInformation("[silo] Home: this server takes no item_limit; its sections are read whole");
			}
		}

		return await AskAsync(session, HttpMethod.Get, path, null, repeatable: true, CancellationToken.None);
	}

	/// <summary>The most more pages of the section read for the two rows (the review's Minor 5: <c>has_more</c> followed).</summary>
	public const int SectionPagesMost = 5;

	/// <summary>
	/// 1.12.3 (has_more): whether the section may hold more than it sent. <c>has_more</c> says so only when the request's
	/// <c>item_limit</c> cut it; a section cut at its own limit (a setting on the server or the profile, 20 on some) sends no
	/// <c>has_more</c> and a <c>total_count</c> no bigger than its cards (the QA server, 2026-12-08), so one that came back full at its
	/// <c>item_limit</c> is read on too, as Nixie TV 1.2 does. Without it Continue watching and Next up together stopped at that limit.
	/// </summary>
	internal static bool HoldsMore(JsonElement section) =>
		HomeJson.Flag(section, "has_more") == true
		|| (section.ValueKind == JsonValueKind.Object && section.TryGetProperty("item_limit", out var own) && own.ValueKind == JsonValueKind.Number
			&& own.TryGetInt32(out var limit) && limit >= 1 && limit <= HomeJson.Items(section).Count());

	// a page of the section's cards into the two rows, in its order (newest activity first): in_progress cards and next_up ones, each once
	private static void Add(ISiloHomeSession session, JsonElement page, HomeCards cards, HashSet<string> seen)
	{
		foreach (var card in HomeJson.Items(page))
		{
			if (HomeJson.Text(card, "content_id") is not { } contentId || !seen.Add(contentId))
			{
				continue;
			}

			var next = (HomeJson.Text(card, "item_source") ?? (card.TryGetProperty("position_seconds", out _) ? "in_progress" : "next_up")) == "next_up";
			var row = next ? cards.NextUp : cards.InProgress;
			if (row.Count < (next ? NextUpMost : ContinueMost) && session.Item(card, null) is { } dto)
			{
				row.Add(dto);
			}
		}
	}

	// the rest of a section that has more than one read gives (HoldsMore: has_more, or full at its own item_limit): the catalog pages it
	// (source=section, scope=home) from where the read ended, until both rows are full; what came before a page that fails stands
	private async Task MoreOfSectionAsync(ISiloHomeSession session, string sectionId, HomeCards cards, HashSet<string> seen)
	{
		var query = $"/api/v2/catalog?source=section&scope=home&section_id={HomeJson.E(sectionId)}&limit={SectionCards}&skip_total=true&{HomePictures}";
		string? cursor = null;
		try
		{
			for (var pages = 0; pages < SectionPagesMost && !cards.Full; pages++)
			{
				using var page = await AskAsync(session, HttpMethod.Get, cursor is null ? query + "&seek=" + seen.Count.ToString(CultureInfo.InvariantCulture) : query + "&cursor=" + HomeJson.E(cursor),
					null, repeatable: true, CancellationToken.None, optional: true);
				Add(session, page.RootElement, cards, seen);
				if ((cursor = HomeJson.NextCursor(page.RootElement)) is null)
				{
					break;
				}
			}
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("more of Continue watching", ex);
		}
	}

	// Continue watching on a server with no home sections: the newest progress under way, each title read (at most ContinueMost)
	private async Task<HomeCards?> FromProgressAsync(ISiloHomeSession session)
	{
		try
		{
			List<string> ids;
			using (var progress = await AskAsync(session, HttpMethod.Get, $"/api/v2/progress?status=in_progress&limit={ContinueMost}", null, repeatable: true, CancellationToken.None))
			{
				ids = [.. HomeJson.Items(progress.RootElement).Select(x => HomeJson.Text(x, "media_item_id")).OfType<string>().Distinct().Take(ContinueMost)];
			}

			var items = new List<BaseItemDto>();
			foreach (var id in ids)
			{
				if (session.Budget.Spent)
				{
					break; // the hour's reads are spent: the titles read so far
				}

				try
				{
					using var detail = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(id)}?{HomePictures}", null, repeatable: true, CancellationToken.None, optional: true);
					if (session.Item(detail.RootElement, null) is { } dto)
					{
						items.Add(dto);
					}
				}
				catch (SiloException ex) when (ex.Status == 404)
				{
					// a title gone since: the next
				}
			}

			session.Saved();
			return new HomeCards(items, []);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("Continue watching (progress)", ex);
			return null;
		}
	}

	// ---- the collections list ----

	/// <summary>
	/// The collections the profile sees, as box sets: the server's (<c>collections/server</c>, each library's) and the profile's own and
	/// shared ones (<c>collections</c>, one list), in Silo's own order (1.12, B5). A list that can't be read is left out; null only when
	/// neither could be.
	/// </summary>
	public async Task<BaseItemDtoQueryResult?> GetBoxSets(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return null;
		}

		var watch = Stopwatch.StartNew();
		var sets = new List<BaseItemDto>();
		var read = 0;
		try
		{
			using (var server = await AskAsync(session, HttpMethod.Get, "/api/v2/collections/server", null, repeatable: true, cancellationToken))
			{
				foreach (var library in HomeJson.List(server.RootElement, "libraries"))
				{
					var libraryId = HomeJson.Text(library, "library_id");
					foreach (var card in HomeJson.List(library, "collections"))
					{
						AddCollection(session, sets, card, "library", libraryId, HomeJson.Text(card, "title"));
					}
				}
			}

			read++;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the server's collections", ex);
		}

		try
		{
			// the review's Minor 7: listCollections takes no cursor (one bounded list)
			using (var mine = await AskAsync(session, HttpMethod.Get, "/api/v2/collections", null, repeatable: true, cancellationToken))
			{
				foreach (var card in HomeJson.Items(mine.RootElement))
				{
					AddCollection(session, sets, card, "user", null, HomeJson.Text(card, "name") ?? HomeJson.Text(card, "title"));
				}
			}

			read++;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the profile's collections", ex);
		}

		cancellationToken.ThrowIfCancellationRequested();
		if (read == 0)
		{
			return null;
		}

		session.Saved();
		// 1.12 (silo, B5): in Silo's own order, as its apps show them: each library's server collections in the order the server's owner
		// set (the QA server, 2026-12-04: collections/server follows the library's manual order, not the names), then the profile's own
		// and shared ones in the profile's order (listCollections). It was by name
		List<BaseItemDto> named = [.. sets.DistinctBy(x => x.Id)];
		ViewModels.CollectionNames.RememberBoxSets(named); // as JellyfinClient's: tidy names stay unique against the list read
		_logger.LogDebug("[silo] the collections list read in {Ms} ms ({Count})", watch.ElapsedMilliseconds, named.Count);
		return new BaseItemDtoQueryResult { Items = named, TotalRecordCount = named.Count, StartIndex = 0 };
	}

	// a collection of either list into S2's collection card (SectionCollectionCard: id, source, title, poster, count, library), then mapped
	private static void AddCollection(ISiloHomeSession session, List<BaseItemDto> sets, JsonElement card, string source, string? libraryId, string? title)
	{
		if (sets.Count >= CollectionsMost || HomeJson.Text(card, "id") is not { Length: > 0 } id)
		{
			return;
		}

		var shaped = new Dictionary<string, object?>
		{
			["id"] = id,
			["source"] = source,
			["title"] = title ?? "",
			["poster_url"] = HomeJson.Text(card, "poster_url") ?? "",
			["poster_is_collage"] = HomeJson.Flag(card, "poster_is_collage") ?? false,
			["item_count"] = card.TryGetProperty("item_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var n) ? n : 0,
		};
		if (libraryId is not null)
		{
			shaped["library_id"] = libraryId;
		}

		if (HomeJson.Text(card, "creator_profile_id") is { } creator)
		{
			shaped["creator_profile_id"] = creator;
		}

		using var doc = JsonDocument.Parse(JsonSerializer.Serialize(shaped));
		if (session.Collection(doc.RootElement) is { } set)
		{
			sets.Add(set);
		}
	}

	/// <summary>"Part of": the collections Silo lists for a film or show (S2's read: <c>catalog/items/{id}/collections</c>); none on a failure.</summary>
	public async Task<IReadOnlyList<BaseItemDto>> GetItemCollections(Guid itemId)
	{
		if (HomeSession is not { } session)
		{
			return [];
		}

		try
		{
			return await session.PartOfAsync(itemId, CancellationToken.None);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("an item's collections", ex);
			return [];
		}
	}

	// ---- user data ----

	public async Task<UserItemDataDto?> SetIsFavorite(BaseItemDto dto, bool isFavorite)
	{
		if (dto?.Id is not { } id || Writable(id) is not ({ } session, { } contentId))
		{
			return null;
		}

		// natural_idempotent: asked once more after a short pause
		if (!await WriteAsync(session, isFavorite ? HttpMethod.Put : HttpMethod.Delete, $"/api/v2/favorites/{HomeJson.E(contentId)}", null, repeatable: true, "a favourite"))
		{
			return null;
		}

		var data = Copy(dto.UserData, id);
		data.IsFavorite = isFavorite;
		return data;
	}

	public async Task<UserItemDataDto?> SetPlayed(BaseItemDto dto, bool played)
	{
		if (dto?.Id is not { } id || Writable(id) is not ({ } session, { } contentId))
		{
			return null;
		}

		// non_retryable: sent once (a repeated mark is another play)
		if (!await WriteAsync(session, played ? HttpMethod.Post : HttpMethod.Delete, $"/api/v2/watched/{HomeJson.E(contentId)}", null, repeatable: false, "a watched mark"))
		{
			return null;
		}

		var data = Copy(dto.UserData, id);
		data.Played = played;
		data.PlaybackPositionTicks = 0; // a mark either way clears the resume point
		data.PlayedPercentage = null;
		if (played)
		{
			data.PlayCount = (data.PlayCount ?? 0) + 1;
			data.LastPlayedDate = HomeTime.GetUtcNow();
		}

		if (dto.Type is BaseItemDto_Type.Series or BaseItemDto_Type.Season)
		{
			data.UnplayedItemCount = played ? 0 : dto.RecursiveItemCount ?? dto.ChildCount;
		}

		return data;
	}

	/// <summary>
	/// The Journal's mark: <c>watched/{id}</c> (Silo dates it now; it takes no date). On a title being watched again (a resume point on a
	/// watched film or episode) Silo records another play and clears the resume point (markWatched): docs\SILO-NATIVE.md, the review's Minor 8.
	/// </summary>
	public async Task<bool> MarkPlayedAsync(Guid itemId, DateTimeOffset datePlayed, CancellationToken cancellationToken = default) =>
		Writable(itemId) is ({ } session, { } contentId)
			&& await WriteAsync(session, HttpMethod.Post, $"/api/v2/watched/{HomeJson.E(contentId)}", null, repeatable: false, "the Journal's watched mark", cancellationToken);

	/// <summary>The Journal's read of an item's user data (its detail's <c>user_state</c> and progress); null when it can't be read.</summary>
	public async Task<JournalUserData?> GetUserDataAsync(Guid itemId, CancellationToken cancellationToken = default)
	{
		if (Writable(itemId) is not ({ } session, { } contentId))
		{
			return null;
		}

		try
		{
			using var detail = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(contentId)}?image_size=small", null, repeatable: true, cancellationToken, optional: true);
			var data = session.Item(detail.RootElement, null)?.UserData;
			session.Saved();
			return data is null ? null : new JournalUserData(data.Played ?? false, data.PlayCount ?? 0, data.LastPlayedDate, data.IsFavorite ?? false);
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed("the Journal's user data", ex);
			return null;
		}
	}

	public Task ResetProgress(Guid id) => SetResumePosition(id, 0);

	/// <summary>
	/// The resume point: none (<c>DELETE progress/{id}/position</c>: Remove from Continue watching and Reset watch progress, as on Jellyfin; the
	/// review's Major 1), or this one (<c>sync/progress</c> as given: their Undo puts the old one back). Both sent once.
	/// </summary>
	public async Task<bool> SetResumePosition(Guid id, long positionTicks)
	{
		if (Writable(id) is not ({ } session, { } contentId))
		{
			return false;
		}

		return positionTicks <= 0
			? await WriteAsync(session, HttpMethod.Delete, $"/api/v2/progress/{HomeJson.E(contentId)}/position", null, repeatable: false, "a resume point's removal")
			: await SyncAsync(session, contentId, positionTicks, at: null, force: true);
	}

	/// <summary>An episode put back as it was (a series' or season's Undo): its watched state, then its resume point. Each write sent once.</summary>
	public async Task<UserItemDataDto?> SetUserData(Guid id, bool played, long positionTicks)
	{
		if (Writable(id) is not ({ } session, { } contentId))
		{
			return null;
		}

		if (!await WriteAsync(session, played ? HttpMethod.Post : HttpMethod.Delete, $"/api/v2/watched/{HomeJson.E(contentId)}", null, repeatable: false, "a watched state put back")
			|| (positionTicks > 0 && !await SyncAsync(session, contentId, positionTicks, at: null, force: true)))
		{
			return null;
		}

		return new UserItemDataDto { ItemId = id, Played = played, PlaybackPositionTicks = Math.Max(0, positionTicks), IsFavorite = null };
	}

	/// <summary>
	/// A play's place after Sign in again (RecentPlays): watched (<c>watched/{id}</c>), then its resume point at the time it stopped
	/// (<c>sync/progress</c> with <c>updated_at</c>: a newer play on Silo wins), or no resume point. Each write sent once.
	/// </summary>
	public async Task<UserItemDataDto?> SetPlace(Guid id, bool played, long positionTicks, DateTimeOffset lastPlayed)
	{
		if (Writable(id) is not ({ } session, { } contentId))
		{
			return null;
		}

		var ok = played
			? await WriteAsync(session, HttpMethod.Post, $"/api/v2/watched/{HomeJson.E(contentId)}", null, repeatable: false, "a play's place")
				&& (positionTicks <= 0 || await SyncAsync(session, contentId, positionTicks, lastPlayed, force: false))
			: positionTicks > 0
				? await SyncAsync(session, contentId, positionTicks, lastPlayed, force: false)
				: await WriteAsync(session, HttpMethod.Delete, $"/api/v2/progress/{HomeJson.E(contentId)}/position", null, repeatable: false, "a play's place");
		return ok ? new UserItemDataDto { ItemId = id, Played = played, PlaybackPositionTicks = Math.Max(0, positionTicks), LastPlayedDate = lastPlayed } : null;
	}

	/// <summary>Most positions one <c>sync/progress</c> request carries (the contract's).</summary>
	public const int SyncMost = 100;

	// one position (in ms) through sync/progress: its own result must be a success. `at` only for a write made later than its event (SetPlace's
	// owed place): Silo orders on it, last write wins. A write made now sends none, so Silo dates it itself: this PC's clock behind the
	// server's would otherwise date it before the write it follows (the live check: an Undo after the removal, dropped)
	private async Task<bool> SyncAsync(ISiloHomeSession session, string contentId, long positionTicks, DateTimeOffset? at, bool force)
	{
		var body = new
		{
			items = new[]
			{
				new
				{
					media_item_id = contentId,
					position_ms = positionTicks / TimeSpan.TicksPerMillisecond,
					duration_ms = 0L, // not known here
					force_overwrite = force,
					updated_at = at is { } when ? Instant(when) : null, // left out when null (the session's JSON writes no nulls)
				},
			},
		};

		try
		{
			using var answer = await AskAsync(session, HttpMethod.Post, "/api/v2/sync/progress", body, repeatable: false, CancellationToken.None);
			var result = HomeJson.Items(answer.RootElement).FirstOrDefault();
			if (HomeJson.Text(result, "status") == "success")
			{
				return true;
			}

			_logger.LogWarning("[silo] a resume point wasn't taken ({Code})", result.ValueKind == JsonValueKind.Object && result.TryGetProperty("failure", out var failure) ? SiloApi.ProblemCodeOf(failure) : "no result");
			return false;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("a resume point", ex);
			return false;
		}
		finally
		{
			ForgetHome();
		}
	}

	// ---- Home's hides (B8) ----

	/// <summary>
	/// Hides a card from Continue watching (until it is played again; an episode's hides its whole show from both rows, Silo's rule) or a
	/// show's episode from Next up: <c>PUT home/dismissals/{surface}/{id}</c>. Its resume point stays. 1.12 (B8): Home's "Hide show from
	/// Continue watching and Next up" (<see cref="IHomeDismissals"/>).
	/// </summary>
	public async Task<bool> DismissAsync(BaseItemDto card, HomeSurface surface, CancellationToken cancellationToken = default)
	{
		if (card?.Id is not { } id || Writable(id) is not ({ } session, { } contentId))
		{
			return false;
		}

		object body;
		if (surface == HomeSurface.ContinueWatching)
		{
			// the card's progress_updated_at (the mapper's last played): the hide holds until a newer play
			body = new { progress_updated_at = Instant(card.UserData?.LastPlayedDate ?? HomeTime.GetUtcNow()) };
		}
		else if (card.SeriesId is { } series && session.NativeId(series, SiloIdKind.Item) is { } seriesId)
		{
			body = new { series_id = seriesId };
		}
		else
		{
			return false; // Next up's cards are episodes of a series
		}

		return await WriteAsync(session, HttpMethod.Put, $"/api/v2/home/dismissals/{Surface(surface)}/{HomeJson.E(contentId)}", body, repeatable: true, "a hide from Home", cancellationToken);
	}

	/// <summary>Shows a hidden card again (an Undo): <c>DELETE home/dismissals/{surface}/{id}</c> (an episode's shows its show again).</summary>
	public async Task<bool> UndismissAsync(BaseItemDto card, HomeSurface surface, CancellationToken cancellationToken = default) =>
		card?.Id is { } id && Writable(id) is ({ } session, { } contentId)
			&& await WriteAsync(session, HttpMethod.Delete, $"/api/v2/home/dismissals/{Surface(surface)}/{HomeJson.E(contentId)}", null, repeatable: true, "a hide undone", cancellationToken);

	internal static string Surface(HomeSurface surface) => surface == HomeSurface.NextUp ? "next_up" : "continue_watching";

	// ---- the requests ----

	/// <summary>
	/// What a write needs (the native session, the title's Silo id); null when it can't be sent, with why in the work's
	/// <see cref="AnswerTrace"/> (the review's Minor 2: the words say so, not "the server didn't answer").
	/// </summary>
	private (ISiloHomeSession Session, string ContentId)? Writable(Guid id)
	{
		if (HomeSession is not { } session)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.SignedOut);
			return null;
		}

		if (ContentIdOf(session, id) is not { } contentId)
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.NotKnown);
			_logger.LogInformation("[silo] a title with no Silo id wasn't asked for");
			return null;
		}

		return (session, contentId);
	}

	// a write with no answer to read; true when Silo took it. A write changes what the rows show: no read begun before it is shared after
	private async Task<bool> WriteAsync(ISiloHomeSession session, HttpMethod method, string path, object? body, bool repeatable, string what, CancellationToken cancellationToken = default)
	{
		try
		{
			using var _ = await AskAsync(session, method, path, body, repeatable, cancellationToken);
			return true;
		}
		catch (Exception ex) when (ex is SiloException or JsonException && !cancellationToken.IsCancellationRequested)
		{
			HomeFailed(what, ex);
			return false;
		}
		finally
		{
			ForgetHome();
		}
	}

	/// <summary>
	/// One request of Home's, in the account's budget: a pause Silo asked for (a 429 or 503's <c>Retry-After</c>, either side) is waited out
	/// when it is short, and a request Silo lets be repeated (<paramref name="repeatable"/>: reads, favourites, hides) is asked once more after
	/// it; a longer pause fails it at once, with nothing sent. Never repeated otherwise. An <paramref name="optional"/> read (one a page can do
	/// without) isn't asked once the hour's reads are spent or while a pause holds them, as S2's (the review's Minor 6).
	/// </summary>
	private async Task<JsonDocument> AskAsync(ISiloHomeSession session, HttpMethod method, string path, object? body, bool repeatable, CancellationToken cancellationToken,
		bool optional = false)
	{
		var budget = session.Budget;
		if (budget.Left is var paused && paused > HomeWaitMost || optional && (budget.Spent || budget.Left > TimeSpan.Zero))
		{
			AnswerTrace.Current?.Withhold(AnswerWithheld.Paused);
			throw new SiloException(SiloFailure.Busy, 429, budget.Left, code: "paused");
		}

		await budget.WaitAsync(cancellationToken);
		try
		{
			return await Traced(session.SendAsync(method, path, body, cancellationToken));
		}
		catch (SiloException busy) when (busy.Failure == SiloFailure.Busy && busy.RetryAfter is var asked && (asked ?? TimeSpan.Zero) <= HomeWaitMost)
		{
			budget.HoldFor(asked ?? TimeSpan.FromSeconds(1)); // the session's API holds it too; once is enough
			if (!repeatable)
			{
				AnswerTrace.Current?.Withhold(AnswerWithheld.Paused); // Silo asked for a pause: this one isn't sent again
				throw;
			}

			await budget.WaitAsync(cancellationToken);
			return await Traced(session.SendAsync(method, path, body, cancellationToken));
		}
		catch (SiloException busy) when (busy.Failure == SiloFailure.Busy && busy.RetryAfter is { } pause)
		{
			budget.HoldFor(pause);
			AnswerTrace.Current?.Withhold(AnswerWithheld.Paused);
			throw;
		}
	}

	// what Silo answered, for the words of a toggle that springs back (AnswerTrace): its own error, or no answer
	private static async Task<JsonDocument> Traced(Task<JsonDocument> request)
	{
		try
		{
			return await request;
		}
		catch (SiloException ex)
		{
			if (AnswerTrace.Current is { } trace)
			{
				if (ex.Failure == SiloFailure.Refused && ex.Status == 0 && ex.Code == "no_session")
				{
					trace.Withhold(AnswerWithheld.SignedOut); // S1's session: none in place, nothing sent
				}
				else if (ex.Failure == SiloFailure.Unreachable)
				{
					trace.NoAnswer();
				}
				else if (ex.Status > 0)
				{
					trace.Answered((System.Net.HttpStatusCode)ex.Status, "application/json");
				}
			}

			throw;
		}
	}

	private void HomeFailed(string what, Exception ex)
	{
		if (ex is SiloException silo)
		{
			_logger.LogWarning("[silo] {What} failed: {Failure} {Status} {Code}", what, silo.Failure, silo.Status, silo.Code ?? "");
		}
		else
		{
			_logger.LogWarning("[silo] {What}: an answer that isn't the contract's ({Error})", what, ex.GetType().Name);
		}
	}

	// an item's content id (a film, show, season or episode): decoded from its Guid, else the server's id map
	private static string? ContentIdOf(ISiloHomeSession session, Guid id) => session.NativeId(id, SiloIdKind.Item) ?? session.NativeId(id, SiloIdKind.Season);

	// the item's user data as it was (its copy, never the item's own), for the answer of a write
	private static UserItemDataDto Copy(UserItemDataDto? data, Guid id) => new()
	{
		ItemId = id,
		Key = data?.Key,
		Played = data?.Played ?? false,
		IsFavorite = data?.IsFavorite ?? false,
		PlayCount = data?.PlayCount,
		PlaybackPositionTicks = data?.PlaybackPositionTicks ?? 0,
		PlayedPercentage = data?.PlayedPercentage,
		LastPlayedDate = data?.LastPlayedDate,
		UnplayedItemCount = data?.UnplayedItemCount,
		Likes = data?.Likes,
		Rating = data?.Rating,
	};

	/// <summary>An instant as Silo writes them: RFC 3339, UTC, milliseconds.</summary>
	internal static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

	// Home's JSON helpers (a class of their own: the other streams' parts of SiloClient have helpers of these names)
	private static class HomeJson
	{
		internal static string E(string text) => Uri.EscapeDataString(text);

		internal static IEnumerable<JsonElement> Items(JsonElement root) => List(root, "items");

		internal static IEnumerable<JsonElement> List(JsonElement root, string name) =>
			root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

		internal static string? NextCursor(JsonElement root) =>
			root.TryGetProperty("page", out var page) && page.ValueKind == JsonValueKind.Object && Flag(page, "has_more") == true ? Text(page, "next_cursor") : null;

		internal static string? Text(JsonElement e, string name) =>
			e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

		internal static bool? Flag(JsonElement e, string name) =>
			e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

		internal static bool? Flag(JsonElement e, string inner, string name) =>
			e.ValueKind == JsonValueKind.Object && e.TryGetProperty(inner, out var o) ? Flag(o, name) : null;
	}
}
