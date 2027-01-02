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

/// <summary>
/// Nixie 1.23.11 (the Home rows hunt, M3): a client whose Home rows share a read under way (Silo's Continue watching and Next up are one
/// read). What the server has just changed without a write of this client's (a play was reported, a watch state came over the socket):
/// a read begun before that isn't handed to an ask made after it.
/// </summary>
public interface IHomeReads
{
	/// <summary>The next ask for Home's rows starts a read of its own.</summary>
	void StartAfterNow();

	/// <summary>1.26: this was finished, or marked watched, in Nixie.</summary>
	void FinishedHere(BaseItemDto item);

	/// <summary>1.26.1: a season or show marked watched in Nixie was put back by its Undo, all of it.</summary>
	void UndoneHere(BaseItemDto item);
}

/// <summary>Nixie 1.23.11 (M3): through the app's router; nothing to do on a Jellyfin server (each ask there is a request of its own).</summary>
public static class HomeReads
{
	public static void StartAfterNow(IJellyfinClient? client) => ((client is ServerClient router ? router.Active : client) as IHomeReads)?.StartAfterNow();

	/// <summary>1.25.3: a lookup that came in after Home's rows were answered has other cards for them: the profile's key (<see cref="HomeCache.FileKey"/>).</summary>
	public static event Action<string>? Late;

	internal static void SayLate(string home) => Late?.Invoke(home);

	/// <summary>1.26: what a show's Play goes on with came in after its episodes were answered; they say it now (<see cref="ItemPlay"/>): the show.</summary>
	public static event Action<Guid>? PlayLate;

	internal static void SayPlayLate(Guid series) => PlayLate?.Invoke(series);

	/// <summary>1.26: a play finished in Nixie, as the server has it now.</summary>
	internal static void FinishedHere(IJellyfinClient? client, BaseItemDto item) => ((client is ServerClient router ? router.Active : client) as IHomeReads)?.FinishedHere(item);

	internal static void UndoneHere(IJellyfinClient? client, BaseItemDto item) => ((client is ServerClient router ? router.Active : client) as IHomeReads)?.UndoneHere(item);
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
/// Nixie 1.23.9 (the shipped-feature review's 2): a server that keeps a watched mark and a favorite for some of what the pages show, not
/// all of it. Silo keeps them for catalog titles (a film, a show, a season, an episode) and has no route for a collection, so a
/// collection's page there offers neither button (they sent nothing, and the notice's advice couldn't help).
/// </summary>
public interface IItemMarks
{
	/// <summary>Whether a watched mark or a favorite of <paramref name="item"/> can be sent (what <c>SetPlayed</c> and <c>SetIsFavorite</c> would send).</summary>
	bool TakesMarks(BaseItemDto item);
}

/// <summary>Nixie 1.23.9: whether the client in use takes a mark for an item, through the app's router; a Jellyfin server takes one for anything.</summary>
public static class ItemMarks
{
	public static bool Taken(IJellyfinClient? client, BaseItemDto? item) =>
		item is null || (client is ServerClient router ? router.Active : client) is not IItemMarks marks || marks.TakesMarks(item);
}

/// <summary>
/// Nixie 1.23.9 (the shipped-feature review's 3): the collections list as it was read. <paramref name="Sets"/> is null when nothing could
/// be read; <paramref name="InPart"/>: one of the lists behind it couldn't be (Silo reads the server's collections and the profile's own
/// apart), so what is missing from <paramref name="Sets"/> is not known to be absent, and an empty one is not "none".
/// </summary>
public sealed record BoxSetsRead(BaseItemDtoQueryResult? Sets, bool InPart)
{
	/// <summary>Nothing is missing: every list behind it was read.</summary>
	public bool Whole => Sets is not null && !InPart;
}

/// <summary>Nixie 1.23.9: a client whose collections list can be read in part (<see cref="SiloClient"/>).</summary>
public interface IBoxSetsReads
{
	Task<BoxSetsRead> ReadBoxSets(CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.23.9: the collections list of the client in use, with whether it is whole; a Jellyfin server's is one read, whole or not at all.</summary>
public static class BoxSetsReads
{
	public static async Task<BoxSetsRead> ReadAsync(IJellyfinClient client, CancellationToken cancellationToken = default) =>
		(client is ServerClient router ? router.Active : client) is IBoxSetsReads reads
			? await reads.ReadBoxSets(cancellationToken) ?? new BoxSetsRead(null, false)
			: new BoxSetsRead(await client.GetBoxSets(cancellationToken), false);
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
/// <item><b>Continue watching and Next up</b> are one read (1.12.3, "Match Silo"): Home's sections are listed (<c>home/sections</c>), then
/// Continue watching is the profile's own video Continue Watching row (<c>home/sections/{id}/items</c>) as Silo sends it, in its order: titles
/// under way (<c>in_progress</c>, a title watched again too) and next episodes (<c>next_up</c>: Silo's default Next Up mode, "combined",
/// puts them there). Next up is Silo's own Next Up row, listed only when the profile keeps it separate; a title Continue watching shows is
/// left out of it. 1.23.3: when Silo lists no Next Up row, the Continue Watching row's <c>next_up</c> cards are Home's Next up (in Silo's
/// order, each row with its own most) and Continue watching keeps the rest. The video row is the one whose <c>title_key</c> is Continue
/// Watching's (Continue Listening and Continue Reading share its <c>section_type</c>), else the first other <c>continue_watching</c> row whose card is a video. Cards Nixie doesn't show (an audiobook, a
/// book) are left out. A row is at most <see cref="SectionCards"/> cards, paged on (<c>catalog?source=section</c>, <c>has_more</c>, or full at
/// its own <c>item_limit</c>: <see cref="HoldsMore"/>) when cards left out or the section's own limit leave it short. One line at the
/// log's normal level per row says what was found, shown and left out (no names, no addresses). Asked together (Home asks both at once), they share the read; a write since starts a new one. A server with no home sections
/// lists Continue watching from <c>progress?status=in_progress</c> (at most <see cref="ContinueMost"/>).</item>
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
public sealed partial class SiloClient : IHomeDismissals, IItemMarks, IBoxSetsReads, IHomeReads
{
	/// <summary>
	/// 1.23.9: a mark goes to a title with a content id only (<see cref="ContentIdOf"/>, the same lookup the writes use). With no native
	/// session nothing is known of the id: true, and the write says the sign-in has ended.
	/// </summary>
	public bool TakesMarks(BaseItemDto item) => item?.Id is not { } id || HomeSession is not { } session || ContentIdOf(session, id) is not null;

	/// <summary>The most Continue watching cards a server with no home sections lists from its progress (Jellyfin's resume list asks 12).</summary>
	public const int ContinueMost = 12;

	/// <summary>The most cards a home section is asked for (the contract's most), and the most a Home row of a section holds (1.12.3).</summary>
	public const int SectionCards = 100;

	/// <summary>1.12.3: the <c>title_key</c> of Silo's video Continue Watching row.</summary>
	internal const string ContinueWatchingKey = "home.section.continueWatching";

	// 1.12.3: the title keys of Silo's other continue_watching rows, never Continue watching's
	private static readonly string[] OtherContinueKeys = ["home.section.continueListening", "home.section.continueReading"];

	/// <summary>A library's latest titles on Home (as <see cref="JellyfinClient"/> asks).</summary>
	public const int LatestMost = 16;

	/// <summary>The most collections the list reads (pages of the profile's own, every library's server collections).</summary>
	public const int CollectionsMost = 5_000;

	/// <summary>A pause Silo asked for up to this long is waited out and the request asked once more (when Silo lets it be repeated).</summary>
	public static readonly TimeSpan HomeWaitMost = TimeSpan.FromSeconds(10);

	// Home's pictures: posters at the list size, backdrops wide enough for the hero
	private const string HomePictures = "image_size=medium&backdrop_width=1920";

	// what Home keeps between reads, for one sign-in only (its server and profile: HomeKey): the read the two rows share, and whether the
	// server refused item_limit. 1.12.3: the sections are listed at every read (1.11 kept the section's id), as Silo's own page does: the
	// profile's Next Up mode, its rows and their order can change while Nixie runs, and an empty row isn't listed
	private readonly Lock _homeLock = new();
	private (string Key, Task<HomeCards?> Read)? _continueRead;
	private volatile string? _noItemLimit;

	private string HomeKey => HomeCache.FileKey(BaseUrl, UserId);

	// the two rows' cards; null: that row couldn't be read (Home keeps its saved cards)
	private sealed record HomeCards(List<BaseItemDto>? Continue, List<BaseItemDto>? NextUp);

	/// <summary>
	/// 1.12.3: one Home row read from Silo's section: the cards it shows, and for its log line what Silo sent of it, what was left out and why
	/// (counts only: never a name, an id or an address).
	/// </summary>
	private sealed class HomeRow(string name)
	{
		public string Name { get; } = name;

		public List<BaseItemDto> Cards { get; } = [];

		/// <summary>How the row's section was found ("not listed" until it is).</summary>
		public string Found { get; set; } = "not listed";

		/// <summary>The cards Silo sent of the section, read so far: where a next page starts.</summary>
		public int Read { get; set; }

		// each title once (Silo's content id)
		public HashSet<string> Seen { get; } = new(StringComparer.Ordinal);

		// the titles the row shows, which the other row leaves out (Home leaves out their shows too: ContinueWatchingRules.NextUpWithout)
		public HashSet<Guid> Shown { get; } = [];

		// 1.12.3 (the review's Major: the log says what Home shows): the shows the row shows. Home's Next up leaves out a show Continue
		// watching has and keeps one episode of a show (ContinueWatchingRules.NextUpWithout); those cards are returned all the same (a change
		// of Continue watching can bring one back) and counted as Home shows them
		public HashSet<Guid> Shows { get; } = [];

		public int InProgress { get; set; }

		public int UpNext { get; set; }

		public int OtherKind { get; set; }

		public int NotVideo { get; set; }

		public int Repeated { get; set; }

		public int NoId { get; set; }

		public int InOtherRow { get; set; }

		public int PastMost { get; set; }

		// 1.12.3: cards returned that Home's Next up leaves out: their show is in Continue watching, or an episode of it is listed already
		public int ShowInOtherRow { get; set; }

		public int ShowListed { get; set; }

		/// <summary>1.25.3: shows watched again, at the episode they go on with (<see cref="FollowRewatchesAsync"/>).</summary>
		public int Followed { get; set; }

		public bool Full => Cards.Count >= SectionCards;

		/// <summary>What Home's row shows of the cards returned (Settings at their defaults).</summary>
		public int ShownOnHome => Cards.Count - ShowInOtherRow - ShowListed;

		public int LeftOut => NotVideo + Repeated + NoId + InOtherRow + PastMost + ShowInOtherRow + ShowListed;

		/// <summary>Why cards were left out, in words with their counts ("" for none).</summary>
		public string Why => string.Join(", ", new[]
		{
			(NotVideo, "not a video"), (InOtherRow, "in Continue watching"), (ShowInOtherRow, "a show in Continue watching"), (Repeated, "repeated"),
			(ShowListed, "a show listed already"), (NoId, "no id"), (PastMost, "past the row's most"),
		}.Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}"));
	}

	/// <summary>Tests: S1's session and S2's catalog as a test gives them.</summary>
	internal ISiloHomeSession? HomeSessionForTests { get; set; }

	/// <summary>Tests: the libraries' answer (null: unread), where no catalog session reads them (<see cref="HomeSessionForTests"/>). Nixie 1.23.11.</summary>
	internal Func<IReadOnlyList<BaseItemDto>?>? ViewsForTests { get; set; }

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
		HomeSession is { } session && await ContinueCardsAsync(session) is { Continue: { } cards } ? HomeResult(cards) : null;

	public async Task<BaseItemDtoQueryResult?> GetNextUp() =>
		HomeSession is { } session && await ContinueCardsAsync(session) is { NextUp: { } cards } ? HomeResult(cards) : null;

	// Nixie 1.13 (F5): See all past the row: Silo's rows are read whole already (each section to SectionCards, its more pages followed), so
	// nothing more is asked; the grid shows the row
	public Task<IReadOnlyList<BaseItemDto>?> GetContinueWatchingAll(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BaseItemDto>?>(null);

	public Task<IReadOnlyList<BaseItemDto>?> GetNextUpAll(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BaseItemDto>?>(null);

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m2): New films' and New shows' See all past the row's <see cref="LatestMost"/>: the library's catalog by
	/// <c>-added_at</c>, as the row reads it, in pages of <see cref="SectionCards"/> (its cursor), at most <see cref="JellyfinClient.SeeAllMost"/>;
	/// it stops when the hour's reads are spent. A page that fails ends it with what came before (null: nothing came).
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>?> GetNewestAll(BaseItemDto library, CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session || library?.Id is not { } id || session.NativeId(id, SiloIdKind.Library) is not { } native)
		{
			return null;
		}

		var watch = Stopwatch.StartNew();
		var query = $"/api/v2/catalog?library_id={HomeJson.E(native)}&sort=-added_at&limit={SectionCards.ToString(CultureInfo.InvariantCulture)}&skip_total=true&{HomePictures}";
		var items = new List<BaseItemDto>();
		var seen = new HashSet<Guid>();
		var pages = 0;
		string? cursor = null;
		try
		{
			while (pages < JellyfinClient.SeeAllMost / SectionCards && items.Count < JellyfinClient.SeeAllMost && !session.Budget.Spent)
			{
				using var page = await AskAsync(session, HttpMethod.Get, cursor is null ? query : query + "&cursor=" + HomeJson.E(cursor), null, repeatable: true, cancellationToken);
				pages++;
				foreach (var item in HomeJson.Items(page.RootElement).Select(x => session.Item(x, id)).OfType<BaseItemDto>())
				{
					if (item.Id is { } itemId && seen.Add(itemId) && items.Count < JellyfinClient.SeeAllMost)
					{
						items.Add(item);
					}
				}

				if ((cursor = HomeJson.NextCursor(page.RootElement)) is null)
				{
					break;
				}
			}
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("a library's newest titles", ex);
			if (items.Count == 0)
			{
				return null;
			}
		}

		session.Saved();
		_logger.LogDebug("[silo] See all of a library's newest: {Count} titles in {Pages} pages, {Ms} ms", items.Count, pages, watch.ElapsedMilliseconds);
		return items;
	}

	/// <summary>
	/// A series' page: its next episode (the series' <c>play_content_id</c>; 1.25.3: a show watched again goes on where it is,
	/// <see cref="RewatchCardAsync"/>); none for a show watched to the end. Not a series: Home's.
	/// </summary>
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
			bool underWay;
			using (var detail = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(series)}?image_size=small", null, repeatable: true, CancellationToken.None, optional: true))
			{
				next = NextOf(detail.RootElement);
				underWay = UnderWay(detail.RootElement);
				session.Item(detail.RootElement, null);
			}

			if (next is null)
			{
				return HomeResult(await RewatchCardAsync(session, series, null) is { } again ? [again] : []);
			}

			using var episode = await AskAsync(session, HttpMethod.Get, $"/api/v2/catalog/items/{HomeJson.E(next)}?image_size=medium", null, repeatable: true, CancellationToken.None, optional: true);
			var item = session.Item(episode.RootElement, null);
			if (!underWay && await RewatchCardAsync(session, series, next) is { } rewatch)
			{
				item = rewatch; // 1.25.3: watched again: where that is, not the first one never watched
			}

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
		return finished && !UnderWay(series) ? null : next;
	}

	// whether an episode of the series is under way
	private static bool UnderWay(JsonElement series) => series.TryGetProperty("user_data", out var data) && data.ValueKind == JsonValueKind.Object
		&& data.TryGetProperty("in_progress_count", out var going) && going.ValueKind == JsonValueKind.Number && going.TryGetInt32(out var n) && n > 0;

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

			var read = ReadContinueAsync(session);
			_continueRead = (key, read);
			return read;
		}
	}

	/// <summary>Nixie 1.23.11 (M3): a play was reported, or a watch state came: as after a write (<see cref="ForgetHome"/>).</summary>
	void IHomeReads.StartAfterNow() => ForgetHome();

	/// <summary>A write changed what the rows show: a read begun before it isn't shared with a later ask.</summary>
	private void ForgetHome()
	{
		lock (_homeLock)
		{
			_continueRead = null;
		}
	}

	private async Task<HomeCards?> ReadContinueAsync(ISiloHomeSession session)
	{
		var watch = Stopwatch.StartNew();
		HomeSections found;
		try
		{
			// 1.12.3: listed at every read (Silo's own page does): the profile's rows, their order and its Next Up mode as they are now
			using var all = await HomeReadAsync(session, "/api/v2/home/sections?image_size=small", 1);
			found = HomeSections.Of(all.RootElement);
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

		// 1.12.3 ("Match Silo"): Next up is Silo's own Next Up row when the profile keeps it separate, without what Continue watching shows.
		// 1.23.3: when Silo lists none (its Next Up mode "combined" puts the next episodes in Continue Watching), Home's Next up is those
		// cards of Continue Watching's row, in Silo's order, and Continue watching keeps the titles under way: 1.12.3 showed the row as it
		// was and Next up was empty for good (Drive-in's sign said "Nothing up next", Classic had no Next up row)
		var continuing = new HomeRow("Continue watching") { Found = found.ContinueFound };
		var nextUp = new HomeRow("Next up")
		{
			Found = found.NextUp is not null ? "found"
				: found.Continue is null ? "not listed, and no Continue watching row to take next episodes from"
				: "not listed, its cards taken from Continue watching's row (Silo lists no separate one)",
		};
		var taken = found.NextUp is null ? nextUp : null;
		var continueCards = found.Continue is { } continueId ? await ReadRowAsync(session, continueId, continuing, null, taken) : continuing.Cards;
		List<BaseItemDto>? nextUpCards;
		if (found.NextUp is { } nextUpId)
		{
			nextUpCards = await ReadRowAsync(session, nextUpId, nextUp, continuing, null);
		}
		else
		{
			// the one read gave both rows: unread, both keep their saved cards (never an empty Next up over a read that failed)
			nextUpCards = continueCards is null ? null : nextUp.Cards;
			CountTaken(nextUp, continuing);
		}

		if (nextUpCards is not null)
		{
			// 1.25.3: a show watched again goes on where it is, in either mode; both rows are in hand by now (SiloClient.Rewatch.cs)
			await FollowRewatchesAsync(session, nextUp, continuing, adds: found.NextUp is not null);
		}

		session.Saved();
		Logged(continuing, continueCards is not null, watch);
		Logged(nextUp, nextUpCards is not null, watch);
		return new HomeCards(continueCards, nextUpCards);
	}

	/// <summary>
	/// 1.12.3: Home's two rows among the sections Silo lists (<c>home/sections</c>, which leaves out a row with no cards). Continue watching is
	/// the <c>continue_watching</c> row whose <c>title_key</c> is Continue Watching's, else the first other one (no key of Continue Listening
	/// or Continue Reading) whose card is a video: those rows share its <c>section_type</c>, and the setting that tells them apart isn't sent.
	/// Next up is the <c>next_up</c> row, listed only when the profile's Next Up mode is "separate".
	/// </summary>
	internal sealed record HomeSections(string? Continue, string ContinueFound, string? NextUp)
	{
		internal static HomeSections Of(JsonElement listing)
		{
			if (!listing.TryGetProperty("sections", out var sections) || sections.ValueKind != JsonValueKind.Array)
			{
				throw new SiloException(SiloFailure.Malformed, 200);
			}

			var all = sections.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && HomeJson.Text(x, "id") is { Length: > 0 }).ToList();
			var continues = all.Where(x => HomeJson.Text(x, "section_type") == "continue_watching").ToList();
			var nextUp = all.Where(x => HomeJson.Text(x, "section_type") == "next_up").Select(x => HomeJson.Text(x, "id")).FirstOrDefault();
			if (continues.FirstOrDefault(x => HomeJson.Text(x, "title_key") == ContinueWatchingKey) is { ValueKind: JsonValueKind.Object } byKey)
			{
				return new(HomeJson.Text(byKey, "id"), "found by its title key", nextUp);
			}

			// a row renamed (no title key of Continue Watching's): the first other continue row whose listed cards are videos (a row listed with
			// none is taken too: its cards Nixie doesn't show are left out at its read)
			if (continues.FirstOrDefault(x => !OtherContinueKeys.Contains(HomeJson.Text(x, "title_key"))
				&& HomeJson.Items(x).All(card => SiloCatalogMap.TypeOf(HomeJson.Text(card, "type")) is not null)) is { ValueKind: JsonValueKind.Object } byCards)
			{
				return new(HomeJson.Text(byCards, "id"), "found by its cards (no title key)", nextUp);
			}

			return new(null, continues.Count > 0 ? $"not listed ({continues.Count} other continue rows passed over)" : "not listed (off on this profile's Home, or no cards)", nextUp);
		}
	}

	// a row's section: its cards, and more of them (HoldsMore: has_more, or full at its own item_limit) while the row is short; null when it
	// couldn't be read. A section listed and gone at its read (the profile's Home laid out again meanwhile) is an empty row this time
	// 1.23.3: taken: Next up's row when Silo lists none of its own; the section's next episodes go there (Add)
	private async Task<List<BaseItemDto>?> ReadRowAsync(ISiloHomeSession session, string sectionId, HomeRow row, HomeRow? elsewhere, HomeRow? taken)
	{
		try
		{
			bool more;
			using (var section = await HomeReadAsync(session, $"/api/v2/home/sections/{HomeJson.E(sectionId)}/items?{HomePictures}", SectionCards))
			{
				Add(session, section.RootElement, row, elsewhere, taken);
				more = HoldsMore(section.RootElement); // 1.12.5 (the merge): 1.12.3's own-limit rule in the hotfix's row read
			}

			if (more && !row.Full)
			{
				await MoreOfSectionAsync(session, sectionId, row, elsewhere, taken);
			}

			return row.Cards;
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			row.Found = "listed, then gone at its read";
			return row.Cards;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed(row.Name, ex);
			return null;
		}
	}

	// 1.12.3: one line at the log's normal level per Home row: how its section was found, what it shows of which kind, what was left out and why
	// (counts only: no names, no ids, no addresses)
	private void Logged(HomeRow row, bool read, Stopwatch watch) =>
		_logger.LogInformation("[silo] Home: {Row:l}: Silo's row {Found:l}; {Shown} shown ({InProgress} in progress, {UpNext} up next{Other:l}), {LeftOut} left out{Why:l}{Followed:l}{Unread:l}; {Ms} ms",
			row.Name, row.Found, row.ShownOnHome, row.InProgress, row.UpNext, row.OtherKind > 0 ? $", {row.OtherKind} other" : "", row.LeftOut,
			row.LeftOut > 0 ? $" ({row.Why})" : "", row.Followed > 0 ? $"; watched again, gone on where they are: {row.Followed}" : "", read ? "" : "; not read, its saved cards kept", watch.ElapsedMilliseconds);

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

	/// <summary>The most more pages of a section read for its row (the review's Minor 5: <c>has_more</c> followed).</summary>
	public const int SectionPagesMost = 5;

	/// <summary>
	/// 1.12.3 (has_more): whether the section may hold more than it sent. <c>has_more</c> says so only when the request's
	/// <c>item_limit</c> cut it; a section cut at its own limit (a setting on the server or the profile, 20 on some) sends no
	/// <c>has_more</c> and a <c>total_count</c> no bigger than its cards (the QA server, 2026-12-08), so one that came back full at its
	/// <c>item_limit</c> is read on too, as Nixie TV 1.2 does. Without it Continue watching stopped at that limit.
	/// </summary>
	internal static bool HoldsMore(JsonElement section) =>
		HomeJson.Flag(section, "has_more") == true
		|| (section.ValueKind == JsonValueKind.Object && section.TryGetProperty("item_limit", out var own) && own.ValueKind == JsonValueKind.Number
			&& own.TryGetInt32(out var limit) && limit >= 1 && limit <= HomeJson.Items(section).Count());

	// a page of a section's cards into its row, in Silo's order, each title once. 1.12.3: left out and counted: a card Nixie doesn't show (not a
	// film or an episode: an audiobook, a book), a title the other row shows (elsewhere: Continue watching's) and those past the row's most.
	// Next up's cards whose show Home leaves out (NextUpWithout) are kept and counted as left out on Home.
	// 1.23.3: with no Next Up row of Silo's own (taken: Home's Next up), the section's next episodes go to Next up, each row in Silo's order
	// and each with its own most: a next episode takes none of Continue watching's places (they are counted once the section is read: CountTaken)
	private static void Add(ISiloHomeSession session, JsonElement page, HomeRow row, HomeRow? elsewhere, HomeRow? taken)
	{
		foreach (var card in HomeJson.Items(page))
		{
			row.Read++;
			if (HomeJson.Text(card, "content_id") is not { } contentId)
			{
				row.NoId++;
				continue;
			}

			if (!row.Seen.Add(contentId))
			{
				row.Repeated++;
				continue;
			}

			var kind = HomeJson.Text(card, "item_source") ?? (card.TryGetProperty("position_seconds", out _) ? "in_progress" : "next_up");
			var into = row;
			var item = default(BaseItemDto);
			var mapped = false;
			if (taken is not null && kind == "next_up")
			{
				// 1.23.3 (the review's m2): a card Silo calls next_up that has a resume point is under way: it stays in Continue watching, so its
				// press resumes, its menu has Remove and its hide names continue_watching, as in 1.23.2. Only where the rows are split here
				item = session.Item(card, null);
				mapped = true;
				if (item?.UserData?.PlaybackPositionTicks is > 0)
				{
					kind = "in_progress";
				}
				else
				{
					into = taken;
				}
			}

			if (into.Full)
			{
				into.PastMost++;
				continue;
			}

			if ((mapped ? item : session.Item(card, null)) is not { } dto)
			{
				row.NotVideo++;
				continue;
			}

			if (elsewhere is not null && dto.Id is { } id && elsewhere.Shown.Contains(id))
			{
				row.InOtherRow++;
				continue;
			}

			into.Cards.Add(dto);
			if (dto.Id is { } shown)
			{
				into.Shown.Add(shown);
			}

			if (!ReferenceEquals(into, row))
			{
				continue;
			}

			// 1.12.3: as Home's Next up shows it (ContinueWatchingRules.NextUpWithout): not a show Continue watching has, one episode of a show
			if (dto.SeriesId is { } series)
			{
				if (elsewhere is not null && elsewhere.Shows.Contains(series))
				{
					row.ShowInOtherRow++;
					continue;
				}

				if (!row.Shows.Add(series) && elsewhere is not null)
				{
					row.ShowListed++;
					continue;
				}
			}

			switch (kind)
			{
				case "in_progress":
					row.InProgress++;
					break;
				case "next_up":
					row.UpNext++;
					break;
				default:
					row.OtherKind++;
					break;
			}
		}
	}

	// 1.23.3: the log's counts of a Next up taken from Continue watching's row, once the whole section is read (a show's next episode can come
	// before its episode under way): as Home's Next up shows it (ContinueWatchingRules.NextUpWithout: not a show Continue watching has, one
	// episode of a show). Those cards are returned all the same, as a separate row's are (a change of Continue watching can bring one back)
	private static void CountTaken(HomeRow nextUp, HomeRow continuing)
	{
		foreach (var dto in nextUp.Cards)
		{
			if (dto.SeriesId is { } series)
			{
				if (continuing.Shows.Contains(series))
				{
					nextUp.ShowInOtherRow++;
					continue;
				}

				if (!nextUp.Shows.Add(series))
				{
					nextUp.ShowListed++;
					continue;
				}
			}

			nextUp.UpNext++;
		}
	}

	// the rest of a section that has more than one read gives (HoldsMore: has_more, or full at its own item_limit): the catalog pages it
	// (source=section, scope=home) from where the read ended, until the row is full; what came before a page that fails stands
	private async Task MoreOfSectionAsync(ISiloHomeSession session, string sectionId, HomeRow row, HomeRow? elsewhere, HomeRow? taken)
	{
		var query = $"/api/v2/catalog?source=section&scope=home&section_id={HomeJson.E(sectionId)}&limit={SectionCards}&skip_total=true&{HomePictures}";
		string? cursor = null;
		try
		{
			for (var pages = 0; pages < SectionPagesMost && !row.Full; pages++)
			{
				using var page = await AskAsync(session, HttpMethod.Get, cursor is null ? query + "&seek=" + row.Read.ToString(CultureInfo.InvariantCulture) : query + "&cursor=" + HomeJson.E(cursor),
					null, repeatable: true, CancellationToken.None, optional: true);
				Add(session, page.RootElement, row, elsewhere, taken);
				if ((cursor = HomeJson.NextCursor(page.RootElement)) is null)
				{
					break;
				}
			}
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			HomeFailed("more of " + row.Name, ex);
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
			_logger.LogInformation("[silo] Home: Continue watching: from the progress list; {Shown} shown, {LeftOut} left out (gone, not a video or not read)", items.Count, ids.Count - items.Count); // 1.12.3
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
	/// <remarks>
	/// 1.23.10 (asked many times at the start): this is the read of everything but the Collections page (Home's rows, the libraries'
	/// landing page, the For you tab, the shell's read for the tidy names): each asked by itself, and a list Silo refused was kept
	/// nowhere, so every one of them asked again: 8 requests of a refused list within two seconds of the start. They now share one
	/// request while it is under way, and a list that couldn't be read whole is not asked again for <see cref="BoxSetsUnreadKept"/>:
	/// they get what that read gave. It is asked again by the Collections page (opened, Back, its Try again:
	/// <see cref="ReadBoxSets"/> always asks), after another sign-in, and after a save into a collection.
	/// </remarks>
	public async Task<BaseItemDtoQueryResult?> GetBoxSets(CancellationToken cancellationToken = default)
	{
		Task<BoxSetsRead> asking;
		TaskCompletionSource<BoxSetsRead>? mine = null;
		lock (_boxSetsLock)
		{
			if (_boxSetsUnread is { } unread && unread.Key == HomeKey
				&& HomeTime.GetUtcNow() - unread.At is var age && age >= TimeSpan.Zero && age < BoxSetsUnreadKept)
			{
				return unread.Read.Sets;
			}

			if (_boxSetsAsking is { IsCompleted: false } underWay)
			{
				asking = underWay;
			}
			else
			{
				mine = new(TaskCreationOptions.RunContinuationsAsynchronously);
				asking = _boxSetsAsking = mine.Task;
			}
		}

		if (mine is not null)
		{
			_ = AskFor(mine);
		}

		return (await asking.WaitAsync(cancellationToken)).Sets;

		// not under the first caller's token: the others wait for the same answer (each leaves at its own)
		async Task AskFor(TaskCompletionSource<BoxSetsRead> shared)
		{
			try
			{
				shared.SetResult(await ReadBoxSets(CancellationToken.None));
			}
			catch (Exception)
			{
				shared.SetResult(new BoxSetsRead(null, false)); // the session ended under it: nothing read, nothing kept
			}
		}
	}

	/// <summary>1.23.10: how long a collections list that couldn't be read whole is not asked again by <see cref="GetBoxSets"/>.</summary>
	internal static readonly TimeSpan BoxSetsUnreadKept = TimeSpan.FromMinutes(5);

	private readonly Lock _boxSetsLock = new();
	private Task<BoxSetsRead>? _boxSetsAsking;
	private (string Key, DateTimeOffset At, BoxSetsRead Read)? _boxSetsUnread;

	// 1.23.10 (the review's Minor 1): counts each time what was kept is forgotten (ForgetBoxSetsUnread). A read says whose it is and
	// which count it began under (BoxSetsBegan); what it gave is kept only while both still hold
	private long _boxSetsForgotten;

	/// <summary>Whose list a read is about to ask for, taken as it begins: the sign-in's key and the count of what was forgotten.</summary>
	private (string Key, long Forgotten) BoxSetsBegan()
	{
		lock (_boxSetsLock)
		{
			return (HomeKey, _boxSetsForgotten);
		}
	}

	// what the last read of the list gave: kept when a list behind it wasn't read, forgotten when both were. 1.23.10 (the review's
	// Minor 1): only for the sign-in the read began as. Switch profile begins the next catalog with the last profile's read still under
	// way; that read's failure was kept under the key as it was when the read ended, the new profile's
	private BoxSetsRead NoteBoxSets(BoxSetsRead read, (string Key, long Forgotten) began)
	{
		lock (_boxSetsLock)
		{
			if (began.Key == HomeKey && began.Forgotten == _boxSetsForgotten)
			{
				_boxSetsUnread = read.Whole ? null : (began.Key, HomeTime.GetUtcNow(), read);
			}
		}

		return read;
	}

	/// <summary>
	/// 1.23.10: the collections may have changed, or may be readable now (another sign-in, a save into one, the PIN entered again): the
	/// next <see cref="GetBoxSets"/> asks, with a request of its own (one under way is the last sign-in's: nobody joins it, and what it
	/// gives is not kept).
	/// </summary>
	internal void ForgetBoxSetsUnread()
	{
		lock (_boxSetsLock)
		{
			_boxSetsUnread = null;
			_boxSetsAsking = null;
			_boxSetsForgotten++;
		}
	}

	/// <summary>
	/// 1.23.10 (the review's Minor 2): the profile's PIN was entered again (<see cref="SiloSessions.ProofRenewed"/>). The session is the
	/// same one, so no catalog begins and nothing else forgets a list Silo refused for the PIN: it answered the reads outside the
	/// Collections page for up to <see cref="BoxSetsUnreadKept"/> more.
	/// </summary>
	internal void OnProofRenewed(object? sender, string key) => ForgetBoxSetsUnread();

	/// <summary>
	/// 1.23.9 (the shipped-feature review's 3): <see cref="GetBoxSets"/>, saying when one of its two lists couldn't be read
	/// (<see cref="BoxSetsRead.InPart"/>): the Collections page showed what came as the whole list, and an empty one as "No collections yet".
	/// </summary>
	public async Task<BoxSetsRead> ReadBoxSets(CancellationToken cancellationToken = default)
	{
		if (HomeSession is not { } session)
		{
			return new BoxSetsRead(null, false);
		}

		var began = BoxSetsBegan(); // 1.23.10 (the review's Minor 1): whose list this is, before anything is asked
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
			return NoteBoxSets(new BoxSetsRead(null, false), began); // 1.23.10: kept, so that the other pages' reads don't each ask again
		}

		session.Saved();
		// 1.12 (silo, B5): in Silo's own order, as its apps show them: each library's server collections in the order the server's owner
		// set (the QA server, 2026-12-04: collections/server follows the library's manual order, not the names), then the profile's own
		// and shared ones in the profile's order (listCollections). It was by name
		List<BaseItemDto> named = [.. sets.DistinctBy(x => x.Id)];
		ViewModels.CollectionNames.RememberBoxSets(named); // as JellyfinClient's: tidy names stay unique against the list read
		_logger.LogDebug("[silo] the collections list read in {Ms} ms ({Count}{Part})", watch.ElapsedMilliseconds, named.Count, read < 2 ? ", one list unread" : "");
		return NoteBoxSets(new BoxSetsRead(new BaseItemDtoQueryResult { Items = named, TotalRecordCount = named.Count, StartIndex = 0 }, InPart: read < 2), began);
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
		if (!await WriteAsync(session, isFavorite ? HttpMethod.Put : HttpMethod.Delete, $"/api/v2/favorites/{HomeJson.E(contentId)}", null, repeatable: true, isFavorite ? "the mark favorite" : "the mark no favorite"))
		{
			return null;
		}

		ItemUserData.LogMark(_logger, isFavorite ? "favorite" : "no favorite", dto);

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
		if (!await WriteAsync(session, played ? HttpMethod.Post : HttpMethod.Delete, $"/api/v2/watched/{HomeJson.E(contentId)}", null, repeatable: false, played ? "the mark watched" : "the mark unwatched"))
		{
			return null;
		}

		ItemUserData.LogMark(_logger, played ? "watched" : "unwatched", dto);
		if (played)
		{
			((IHomeReads)this).FinishedHere(dto); // 1.26
		}
		else
		{
			TakenBack(dto); // 1.26.1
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
			var answer = await request;
			AnswerTrace.Current?.AnswerRead(); // 1.23.4: Silo answered this work (Home's banner: a part unread is not "Can't reach the server")
			return answer;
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
