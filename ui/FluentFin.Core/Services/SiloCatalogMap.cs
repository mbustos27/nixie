using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S2): what the catalog's mappers keep of one server's answers between reads: its ids (<see cref="SiloIds"/>), its
/// pictures (<see cref="SiloArtwork"/>), the library each title was read in (Silo's lists name none), the series' names (a seasons answer
/// names none) and local series' season ids. Bounded; thread-safe.
/// </summary>
public sealed class SiloCatalogContext(SiloIds ids, SiloArtwork artwork)
{
	/// <summary>The most titles whose library, or series whose name, is kept (past it the oldest are let go: read again with their page).</summary>
	public const int Most = 300_000;

	private readonly ConcurrentDictionary<Guid, Guid> _libraryOf = new();
	private readonly ConcurrentDictionary<Guid, string> _names = new();
	private readonly ConcurrentDictionary<(Guid Series, int Number), string> _seasons = new();

	public SiloIds Ids { get; } = ids;

	// what an item can't carry (this SDK's BaseItemDto has no AdditionalData): kept here by the item's Guid for the other streams
	private readonly ConcurrentDictionary<Guid, string> _play = new();
	private readonly ConcurrentDictionary<Guid, string> _source = new();
	private readonly ConcurrentDictionary<Guid, (string Source, string? Library)> _collections = new();

	/// <summary>An item's own content id (<c>movie-tmdb-603</c>, <c>season-tvdb-73587-1</c>): decoded from the Guid, else from the map.</summary>
	public string? ContentId(Guid id) => Ids.ToNative(id) is { Kind: SiloIdKind.Item or SiloIdKind.Season } native ? native.NativeId : null;

	/// <summary>
	/// A series' or season's <c>play_content_id</c> as the last read named it: the episode to play next (S4's Next Up); a film's or an
	/// episode's own. Null when no read named one.
	/// </summary>
	public string? PlayContentId(Guid id) => _play.TryGetValue(id, out var play) ? play : null;

	/// <summary>A continue-watching card's <c>item_source</c> (<c>in_progress</c>, <c>next_up</c>) as the last read named it (S4).</summary>
	public string? ItemSource(Guid id) => _source.TryGetValue(id, out var source) ? source : null;

	/// <summary>A collection's source (<c>library</c>, <c>user</c>, <c>boxset</c>) and library, which list its titles; null when not read.</summary>
	public (string Source, string? Library)? CollectionOf(Guid id) => _collections.TryGetValue(id, out var of) ? of : null;

	internal void Noted(Guid id, string? playContentId, string? itemSource)
	{
		if (_play.Count >= Most)
		{
			_play.Clear();
			_source.Clear();
		}

		if (!string.IsNullOrEmpty(playContentId))
		{
			_play[id] = playContentId;
		}
		else
		{
			_play.TryRemove(id, out _); // 1.11 (S4's review, Minor 4): a read that names none clears the one kept (never a stale Next up)
		}

		if (!string.IsNullOrEmpty(itemSource))
		{
			_source[id] = itemSource;
		}
	}

	internal void CollectionIs(Guid id, string source, string? library)
	{
		if (_collections.Count >= Most)
		{
			_collections.Clear();
		}

		_collections[id] = (source, string.IsNullOrEmpty(library) ? null : library);
	}

	public SiloArtwork Artwork { get; } = artwork;

	/// <summary>Nixie 1.12 (B6): the profile's watchlist marks, as this sign-in's cards said them (<c>user_state.in_watchlist</c>).</summary>
	public SiloWatchlistMarks Watchlist { get; } = new();

	/// <summary>
	/// Nixie 1.13 (silo2, #1): the profile's Not interested marks, as this sign-in's cards said them (<c>user_state.not_interested</c>), so a
	/// card's menu offers Not interested before the library index and Silo's recommendations are read (a sign-out takes them with the session).
	/// </summary>
	public SiloNotInterestedMarks NotInterested { get; } = new();

	/// <summary>The title was read in this library.</summary>
	public void InLibrary(Guid item, Guid library)
	{
		if (_libraryOf.Count >= Most)
		{
			_libraryOf.Clear();
		}

		_libraryOf[item] = library;
	}

	/// <summary>The library a title was read in; null when none read it in one.</summary>
	public Guid? LibraryOf(Guid item) => _libraryOf.TryGetValue(item, out var library) ? library : null;

	public void NameOf(Guid id, string? name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return;
		}

		if (_names.Count >= Most)
		{
			_names.Clear();
		}

		_names[id] = name;
	}

	public string? Name(Guid id) => _names.TryGetValue(id, out var name) ? name : null;

	public void SeasonOf(Guid series, int number, string contentId)
	{
		if (_seasons.Count >= Most)
		{
			_seasons.Clear();
			_seriesOf.Clear();
		}

		_seasons[(series, number)] = contentId;
		_seriesOf[contentId] = series;
	}

	private readonly ConcurrentDictionary<string, Guid> _seriesOf = new(StringComparer.Ordinal);

	/// <summary>
	/// The content id of a season's series: a provider season's is its own without the number (<c>season-tvdb-73587-1</c> →
	/// <c>series-tvdb-73587</c>); any other's as a seasons answer named it (through the map); null when not known.
	/// </summary>
	public string? SeriesIdOf(string seasonContentId)
	{
		if (seasonContentId.StartsWith("season-", StringComparison.Ordinal) && seasonContentId.LastIndexOf('-') is var dash && dash > "season-".Length
			&& seasonContentId[(dash + 1)..].All(char.IsAsciiDigit) && seasonContentId.Length > dash + 1)
		{
			return "series-" + seasonContentId["season-".Length..dash];
		}

		return _seriesOf.TryGetValue(seasonContentId, out var series) && Ids.ToNative(series, SiloIdKind.Item) is { } native ? native : null;
	}

	/// <summary>
	/// A season's content id: a provider series' is its own with <c>season-</c> and the number (<c>series-tvdb-73587</c> →
	/// <c>season-tvdb-73587-1</c>, as Silo names them); any other's as a seasons answer named it; null when not known.
	/// </summary>
	public string? SeasonId(string? seriesContentId, Guid series, int? number)
	{
		if (number is not { } n || n < 0)
		{
			return null;
		}

		if (seriesContentId is { Length: > 7 } sid && sid.StartsWith("series-", StringComparison.Ordinal) && !sid.StartsWith("series-local", StringComparison.Ordinal))
		{
			return string.Create(CultureInfo.InvariantCulture, $"season-{sid["series-".Length..]}-{n}");
		}

		return _seasons.TryGetValue((series, n), out var known) ? known : null;
	}
}

/// <summary>
/// Nixie 1.11 (silo, S2): Silo's catalog answers (<c>/api/v2</c>, the OpenAPI's <c>CatalogItem</c>, <c>CatalogItemDetail</c>,
/// <c>Season</c>, <c>Episode</c>, <c>Person</c>, <c>UserLibrary</c>, <c>SectionCollectionCard</c>, <c>CatalogFilters</c>) mapped into the
/// Kiota models the pages read, as Silo's Jellyfin layer would have filled them. The rules (docs\SILO-NATIVE.md "The catalog"):
/// <list type="bullet">
/// <item><b>Ids</b> by <see cref="SiloIds"/>: films, shows and episodes as items, seasons as seasons, people and files by number, genres,
/// studios and collections by name (kept in the server's map). What an item can't carry (a show's next episode, a collection's source) is
/// kept on the context by the item's Guid (<see cref="SiloCatalogContext.PlayContentId"/>).</item>
/// <item><b>Pictures:</b> each signed URL noted in <see cref="SiloArtwork"/> under its owner (an episode's series poster and backdrop under
/// the series, as the cards ask for them); the tags are the store's. Silo's ThumbHashes aren't BlurHashes: none is set.</item>
/// <item><b>Only video:</b> films, shows, seasons and episodes; audiobooks, books, manga and podcasts are left out (nothing in Nixie
/// opens them).</item>
/// <item><b>User data:</b> played and favourite from <c>user_state</c> (else the <c>user_data</c> roll-up), the resume point from
/// <c>position_seconds</c>, what is left of a show from <c>unplayed_count</c>, and when it was last played.</item>
/// <item><b>Versions</b> as media sources (the file's id, the stand-in path <c>/silo/{file id}.{container}</c> the layer gave, so B3's
/// markers read them as before), with their tracks and chapters. Stream indexes: the video tracks from 0, then the audio tracks, then
/// the subtitle tracks at the file index Silo names (else the next free one).</item>
/// </list>
/// </summary>
public static class SiloCatalogMap
{
	// ---- items: films, shows, seasons and episodes (cards and details) ----

	/// <summary>
	/// A catalog card or an item's detail; null when it isn't one Nixie shows (no content id, or not video). Read in a library:
	/// <paramref name="library"/> is its parent.
	/// </summary>
	public static BaseItemDto? Item(JsonElement e, SiloCatalogContext cx, Guid? library = null)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "content_id") is not { Length: > 0 } contentId || TypeOf(Text(e, "type")) is not { } type)
		{
			return null;
		}

		var id = cx.Ids.Remember(type == BaseItemDto_Type.Season ? SiloIdKind.Season : SiloIdKind.Item, contentId);
		var title = Text(e, "title") ?? "";
		var dto = new BaseItemDto
		{
			Id = id,
			Type = type,
			Name = title,
			SortName = Text(e, "sort_title") is { Length: > 0 } sortTitle ? SortTitleOf(sortTitle) : SortNameOf(title),
			OriginalTitle = Text(e, "original_title"),
			Overview = Text(e, "overview"),
			ProductionYear = Int(e, "year"),
			PremiereDate = Day(e, "release_date") ?? Day(e, "first_air_date") ?? Day(e, "air_date"),
			DateCreated = Instant(e, "added_at"),
			OfficialRating = Text(e, "content_rating") is { Length: > 0 } rated ? rated : null,
			CommunityRating = Rating(e, "rating_tmdb"),
			CriticRating = Int(e, "rating_rt_critic") is { } critic and >= 0 and <= 100 ? critic : null,
			Genres = Strings(e, "genres"),
			GenreItems = [.. Strings(e, "genres").Select(g => new NameGuidPair { Name = g, Id = cx.Ids.Remember(SiloIdKind.Genre, g) })],
			Studios = [.. Studios(e, type).Select(s => new NameGuidPair { Name = s, Id = cx.Ids.Remember(SiloIdKind.Studio, s) })],
			ProviderIds = Providers(e),
			IsFolder = type is BaseItemDto_Type.Series or BaseItemDto_Type.Season,
			MediaType = type is BaseItemDto_Type.Movie or BaseItemDto_Type.Episode ? BaseItemDto_MediaType.Video : null,
			Tags = [],
		};

		cx.Noted(id, Text(e, "play_content_id"), Text(e, "item_source"));

		if (Text(e, "tagline") is { Length: > 0 } tagline)
		{
			dto.Taglines = [tagline];
		}

		if (Strings(e, "countries") is { Count: > 0 } countries)
		{
			dto.ProductionLocations = [.. countries.Select(CountryName)];
		}

		var minutes = Int(e, "runtime");
		dto.RunTimeTicks = minutes is > 0 ? TimeSpan.FromMinutes(minutes.Value).Ticks : null;

		switch (type)
		{
			case BaseItemDto_Type.Series:
				dto.Status = Text(e, "show_status") is { } status ? ShowStatus(status) : null;
				dto.EndDate = dto.Status == "Ended" ? Day(e, "last_air_date") : null;
				dto.ChildCount = Int(e, "season_count");
				dto.RecursiveItemCount = Int(e, "episode_count");
				cx.NameOf(id, title);
				break;
			case BaseItemDto_Type.Season:
				Seasonal(dto, e, cx, Text(e, "series_id"), Int(e, "season_number"));
				dto.IndexNumber = Int(e, "season_number");
				dto.ChildCount = Int(e, "episode_count");
				if (dto.SeriesId is { } of && dto.IndexNumber is { } number)
				{
					cx.SeasonOf(of, number, contentId);
				}

				break;
			case BaseItemDto_Type.Episode:
				Seasonal(dto, e, cx, Text(e, "series_id"), Int(e, "season_number"));
				dto.IndexNumber = Int(e, "episode_number");
				dto.ParentIndexNumber = Int(e, "season_number");
				break;
		}

		if (library is { } lib && type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series)
		{
			cx.InLibrary(id, lib);
		}

		dto.ParentId = type switch
		{
			BaseItemDto_Type.Episode => dto.SeasonId ?? dto.SeriesId,
			BaseItemDto_Type.Season => dto.SeriesId,
			_ => library ?? cx.LibraryOf(id),
		};

		Pictures(dto, e, cx);
		dto.UserData = UserData(e, id, contentId, leaf: type is BaseItemDto_Type.Movie or BaseItemDto_Type.Episode, RuntimeSeconds(e));
		if (Object(e, "user_state") is { } listed && Bool(listed, "in_watchlist") is { } onWatchlist)
		{
			cx.Watchlist.Seen(id, onWatchlist); // 1.12 (B6): the card's "On your watchlist"
		}

		if (type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series && Object(e, "user_state") is { } state && Bool(state, "not_interested") is { } notInterested)
		{
			cx.NotInterested.Seen(id, notInterested); // 1.13 (silo2, #1): the card's Not interested, before the index knows the title
		}

		Detail(dto, e, cx);
		return dto;
	}

	/// <summary>
	/// The review's Minor 4: a card of a list read by offset (a library's pages, a person's episodes): <see cref="Item"/>, else a plain video
	/// in its place (a kind Nixie doesn't open, a card with no content id), never left out. The library page takes the cards it gets back as
	/// the server's offsets, so a card left out would start its next page one card early, and a title would show twice.
	/// </summary>
	public static BaseItemDto Card(JsonElement e, SiloCatalogContext cx, Guid? library = null)
	{
		if (Item(e, cx, library) is { } item)
		{
			return item;
		}

		var title = Text(e, "title") ?? "";
		var id = Text(e, "content_id") is { Length: > 0 } contentId
			? cx.Ids.Remember(SiloIdKind.Item, contentId)
			: SiloIds.Compat(SiloIdKind.Item, "card:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(e.GetRawText())))[..32]);
		return new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.Video,
			MediaType = BaseItemDto_MediaType.Video,
			Name = title,
			SortName = SortNameOf(title),
			ProductionYear = Int(e, "year"),
			ParentId = library,
			IsFolder = false,
			Genres = [],
			Tags = [],
			UserData = new UserItemDataDto { ItemId = id, Played = false, IsFavorite = false, PlaybackPositionTicks = 0 },
		};
	}

	// an episode's or season's series, season and the series' pictures
	private static void Seasonal(BaseItemDto dto, JsonElement e, SiloCatalogContext cx, string? seriesContentId, int? seasonNumber)
	{
		if (seriesContentId is not { Length: > 0 })
		{
			return;
		}

		var series = cx.Ids.Remember(SiloIdKind.Item, seriesContentId);
		dto.SeriesId = series;
		dto.SeriesName = Text(e, "series_title") is { Length: > 0 } seriesTitle ? seriesTitle : cx.Name(series);
		cx.NameOf(series, dto.SeriesName);
		if (dto.Type == BaseItemDto_Type.Episode && cx.SeasonId(seriesContentId, series, seasonNumber) is { } season)
		{
			dto.SeasonId = cx.Ids.Remember(SiloIdKind.Season, season);
			dto.SeasonName = seasonNumber == 0 ? "Specials" : string.Create(CultureInfo.InvariantCulture, $"Season {seasonNumber}");
		}

		if (cx.LibraryOf(series) is { } library && dto.Id is { } own)
		{
			cx.InLibrary(own, library);
		}
	}

	/// <summary>
	/// One season of a seasons answer (<c>catalog/series/{id}/seasons</c>), of the series <paramref name="seriesContentId"/>
	/// (<paramref name="seriesName"/>: a seasons answer names no series).
	/// </summary>
	public static BaseItemDto? Season(JsonElement e, SiloCatalogContext cx, string seriesContentId, string? seriesName)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "content_id") is not { Length: > 0 } contentId)
		{
			return null;
		}

		var series = cx.Ids.Remember(SiloIdKind.Item, seriesContentId);
		var id = cx.Ids.Remember(SiloIdKind.Season, contentId);
		var number = Int(e, "season_number");
		var name = seriesName ?? cx.Name(series);
		cx.NameOf(series, name);
		if (number is { } n)
		{
			cx.SeasonOf(series, n, contentId);
		}

		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.Season,
			Name = Text(e, "title") is { Length: > 0 } title ? title : number == 0 ? "Specials" : string.Create(CultureInfo.InvariantCulture, $"Season {number}"),
			IndexNumber = number,
			SeriesId = series,
			SeriesName = name,
			ParentId = series,
			Overview = Text(e, "overview"),
			PremiereDate = Day(e, "air_date"),
			ProductionYear = Day(e, "air_date")?.Year,
			ChildCount = Int(e, "episode_count"),
			IsFolder = true,
		};

		cx.Noted(id, Text(e, "play_content_id"), null);
		if (cx.LibraryOf(series) is { } library)
		{
			cx.InLibrary(id, library);
		}

		Pictures(dto, e, cx);
		dto.UserData = UserData(e, id, contentId, leaf: false, null);
		return dto;
	}

	/// <summary>
	/// One episode of an episodes answer (<c>catalog/items/{season}/episodes</c>), of the season <paramref name="seasonContentId"/> of the
	/// series <paramref name="seriesContentId"/>.
	/// </summary>
	public static BaseItemDto? Episode(JsonElement e, SiloCatalogContext cx, string seriesContentId, string? seriesName, string? seasonContentId)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "content_id") is not { Length: > 0 } contentId)
		{
			return null;
		}

		var series = cx.Ids.Remember(SiloIdKind.Item, seriesContentId);
		var id = cx.Ids.Remember(SiloIdKind.Item, contentId);
		var number = Int(e, "season_number");
		var season = seasonContentId ?? cx.SeasonId(seriesContentId, series, number);
		var name = seriesName ?? cx.Name(series);
		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.Episode,
			MediaType = BaseItemDto_MediaType.Video,
			Name = Text(e, "title") ?? "",
			IndexNumber = Int(e, "episode_number"),
			ParentIndexNumber = number,
			SeriesId = series,
			SeriesName = name,
			SeasonId = season is null ? null : cx.Ids.Remember(SiloIdKind.Season, season),
			SeasonName = number == 0 ? "Specials" : number is { } n ? string.Create(CultureInfo.InvariantCulture, $"Season {n}") : null,
			Overview = Text(e, "overview"),
			PremiereDate = Day(e, "air_date"),
			ProductionYear = Day(e, "air_date")?.Year,
			ProviderIds = Providers(e),
			CommunityRating = Score(e, "tmdb"),
			Tags = [],
		};

		dto.ParentId = dto.SeasonId ?? series;
		var minutes = Int(e, "runtime");
		var seconds = RuntimeSeconds(e);
		dto.RunTimeTicks = seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value).Ticks : minutes is > 0 ? TimeSpan.FromMinutes(minutes.Value).Ticks : null;
		if (cx.LibraryOf(series) is { } library)
		{
			cx.InLibrary(id, library);
		}

		if (Array(e, "files") is { } files)
		{
			dto.MediaSources = [.. files.EnumerateArray().Select(f => FileSource(f, cx, dto.RunTimeTicks)).OfType<MediaSourceInfo>()];
			dto.MediaSourceCount = dto.MediaSources.Count;
		}

		Pictures(dto, e, cx);
		dto.UserData = UserData(e, id, contentId, leaf: true, seconds);
		return dto;
	}

	// ---- people, libraries, collections, filters ----

	/// <summary>A person (<c>people/{id}</c>, a people search's): their page's item.</summary>
	public static BaseItemDto? Person(JsonElement e, SiloCatalogContext cx)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "id") is not { Length: > 0 } native)
		{
			return null;
		}

		var id = cx.Ids.Remember(SiloIdKind.Person, native);
		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.Person,
			Name = Text(e, "name") ?? "",
			Overview = Text(e, "bio"),
			PremiereDate = Day(e, "birth_date"),
			EndDate = Day(e, "death_date"),
			ProductionLocations = Text(e, "birthplace") is { Length: > 0 } place ? [place] : null,
			ProviderIds = Providers(e),
		};

		if (cx.Artwork.Note(id, "Primary", Text(e, "photo_url")) is { } tag)
		{
			dto.ImageTags = Tags(("Primary", tag));
		}

		return dto;
	}

	/// <summary>A credit of an item's cast or crew; null for one with no name, or a job Nixie doesn't list.</summary>
	public static BaseItemPerson? Credit(JsonElement e, SiloCatalogContext cx, bool cast)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "name") is not { Length: > 0 } name)
		{
			return null;
		}

		BaseItemPerson_Type? kind = cast ? BaseItemPerson_Type.Actor : Job(Text(e, "job"));
		if (kind is null)
		{
			return null;
		}

		// a credit with no person id (a name only) gets a name-based id: it opens no page, but it isn't another person's
		var id = Text(e, "person_id") is { Length: > 0 } native ? cx.Ids.Remember(SiloIdKind.Person, native) : SiloIds.Compat(SiloIdKind.Person, "name:" + name);
		return new BaseItemPerson
		{
			Id = id,
			Name = name,
			Role = cast ? Text(e, "character") : Text(e, "job"),
			Type = kind,
			PrimaryImageTag = cx.Artwork.Note(id, "Primary", Text(e, "photo_url")),
		};
	}

	/// <summary>
	/// A library of <c>user/libraries</c> as a view (a collection folder): films, shows, or other videos; null for one of books, audiobooks,
	/// manga or podcasts (nothing in Nixie opens them).
	/// </summary>
	public static BaseItemDto? Library(JsonElement e, SiloCatalogContext cx)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "id") is not { Length: > 0 } native || LibraryKind(Text(e, "type")) is not (true, var kind))
		{
			return null;
		}

		var id = cx.Ids.Remember(SiloIdKind.Library, native);
		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.CollectionFolder,
			CollectionType = kind,
			Name = Text(e, "name") ?? "",
			IsFolder = true,
		};

		if (cx.Artwork.Note(id, "Primary", Text(e, "poster_url")) is { } tag)
		{
			dto.ImageTags = Tags(("Primary", tag));
		}

		return dto;
	}

	/// <summary>A collection card (an item's "Part of", a library's collections) as a box set.</summary>
	public static BaseItemDto? Collection(JsonElement e, SiloCatalogContext cx)
	{
		if (e.ValueKind != JsonValueKind.Object || Text(e, "id") is not { Length: > 0 } native)
		{
			return null;
		}

		var id = cx.Ids.Remember(SiloIdKind.Collection, native);
		var name = Text(e, "title") ?? Text(e, "name") ?? ""; // a card's title; a personal collection's (collections/{id}) name
		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.BoxSet,
			Name = name,
			SortName = SortNameOf(name),
			ChildCount = Int(e, "item_count"),
			IsFolder = true,
		};

		cx.CollectionIs(id, Text(e, "source") ?? "library", Text(e, "library_id"));

		var tags = new List<(string, string)>();
		if (cx.Artwork.Note(id, "Primary", Text(e, "poster_url")) is { } poster)
		{
			tags.Add(("Primary", poster));
		}

		if (cx.Artwork.Note(id, "Backdrop", Text(e, "backdrop_url")) is { } backdrop)
		{
			dto.BackdropImageTags = [backdrop];
		}

		dto.ImageTags = Tags([.. tags]);
		return dto;
	}

	/// <summary><c>catalog/filters</c> as the legacy filters (genres and ratings; Silo names no years).</summary>
	public static QueryFiltersLegacy Filters(JsonElement e) => new()
	{
		Genres = Strings(e, "genres"),
		OfficialRatings = Strings(e, "content_ratings"),
		Tags = [],
	};

	// ---- a detail's versions, tracks, chapters, cast, trailers ----

	private static void Detail(BaseItemDto dto, JsonElement e, SiloCatalogContext cx)
	{
		if (Array(e, "cast") is not null || Array(e, "crew") is not null)
		{
			var people = new List<BaseItemPerson>();
			if (Array(e, "cast") is { } actors)
			{
				people.AddRange(actors.EnumerateArray().OrderBy(x => Int(x, "order") ?? int.MaxValue).Select(x => Credit(x, cx, cast: true)).OfType<BaseItemPerson>());
			}

			if (Array(e, "crew") is { } crew)
			{
				people.AddRange(crew.EnumerateArray().Select(x => Credit(x, cx, cast: false)).OfType<BaseItemPerson>()
					.DistinctBy(x => (x.Id, x.Type)));
			}

			dto.People = people;
		}

		if (Array(e, "versions") is { } versions)
		{
			var sources = versions.EnumerateArray().Select(v => Version(v, cx)).OfType<MediaSourceInfo>().ToList();
			dto.MediaSources = sources;
			dto.MediaSourceCount = sources.Count;
			if (sources.Count > 0)
			{
				dto.MediaStreams = sources[0].MediaStreams;
				dto.RunTimeTicks = sources[0].RunTimeTicks ?? dto.RunTimeTicks;
				dto.Chapters = Chapters(versions.EnumerateArray().First());
				dto.Container = sources[0].Container;
			}
		}

		if (e.TryGetProperty("versions", out _) || e.TryGetProperty("videos", out _) || e.TryGetProperty("extras", out _))
		{
			// a detail: what trailers the server lists is known (none: the TMDb lookup is the fallback)
			dto.RemoteTrailers = RemoteTrailers(e);
			dto.LocalTrailerCount = Trailers(e).Count();
		}
	}

	/// <summary>The item's own trailers (<c>extras</c> of kind trailer), playable as items.</summary>
	public static List<BaseItemDto> LocalTrailers(JsonElement e, SiloCatalogContext cx) =>
		[.. Trailers(e).Select(x => Extra(x, cx)).OfType<BaseItemDto>()];

	private static IEnumerable<JsonElement> Trailers(JsonElement e) =>
		Array(e, "extras") is { } extras ? extras.EnumerateArray().Where(x => string.Equals(Text(x, "kind"), "trailer", StringComparison.OrdinalIgnoreCase)) : [];

	private static BaseItemDto? Extra(JsonElement e, SiloCatalogContext cx)
	{
		if (Text(e, "content_id") is not { Length: > 0 } contentId)
		{
			return null;
		}

		var id = cx.Ids.Remember(SiloIdKind.Item, contentId);
		var seconds = Int(e, "duration_seconds");
		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.Trailer,
			MediaType = BaseItemDto_MediaType.Video,
			Name = Text(e, "title") ?? "Trailer",
			RunTimeTicks = seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value).Ticks : null,
		};

		if (e.TryGetProperty("file_id", out var file) && file.ValueKind is JsonValueKind.Number or JsonValueKind.String)
		{
			var fileId = file.ValueKind == JsonValueKind.Number ? file.GetRawText() : file.GetString() ?? "";
			if (fileId.Length > 0)
			{
				dto.MediaSources = [new MediaSourceInfo { Id = cx.Ids.Remember(SiloIdKind.MediaSource, fileId).ToString("N"), Path = $"/silo/{fileId}", RunTimeTicks = dto.RunTimeTicks, Type = MediaSourceInfo_Type.Default }];
			}
		}

		if (cx.Artwork.Note(id, "Primary", Text(e, "still_url")) is { } still)
		{
			dto.ImageTags = Tags(("Primary", still));
		}

		return dto;
	}

	/// <summary>
	/// The item's <c>videos</c> (trailers and teasers on a video site) as web addresses, trailers first and the official ones first; empty
	/// when it has none. Only the sites whose watch address is known (YouTube, Vimeo).
	/// </summary>
	public static List<MediaUrl> RemoteTrailers(JsonElement e)
	{
		if (Array(e, "videos") is not { } videos)
		{
			return [];
		}

		return [.. videos.EnumerateArray()
			.Select(v => (Video: v, Kind: (Text(v, "kind") ?? "").ToLowerInvariant(), Url: WatchUrl(Text(v, "site"), Text(v, "site_key"))))
			.Where(x => x.Url is not null && x.Kind is "trailer" or "teaser")
			.OrderBy(x => x.Kind == "trailer" ? 0 : 1)
			.ThenBy(x => Bool(x.Video, "is_official") == true ? 0 : 1)
			.Select(x => new MediaUrl { Name = Text(x.Video, "name"), Url = x.Url })];
	}

	private static string? WatchUrl(string? site, string? key)
	{
		if (string.IsNullOrWhiteSpace(key) || key.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
		{
			return null;
		}

		return site?.ToLowerInvariant() switch
		{
			"youtube" => "https://www.youtube.com/watch?v=" + key,
			"vimeo" when key.All(char.IsAsciiDigit) => "https://vimeo.com/" + key,
			_ => null,
		};
	}

	/// <summary>A version (<c>FileVersion</c>) as a media source with its tracks.</summary>
	public static MediaSourceInfo? Version(JsonElement v, SiloCatalogContext cx)
	{
		if (v.ValueKind != JsonValueKind.Object || IdText(v, "file_id") is not { Length: > 0 } file)
		{
			return null;
		}

		var container = Text(v, "container") ?? "";
		var streams = Streams(v);
		var seconds = Double(v, "duration");
		var audioOrdinal = Int(v, "effective_audio_track_index");
		var audio = streams.Where(x => x.Type == MediaStream_Type.Audio).ToList();
		var subtitleDefault = streams.FirstOrDefault(x => x.Type == MediaStream_Type.Subtitle && (x.IsDefault == true || x.IsForced == true));
		return new MediaSourceInfo
		{
			Id = cx.Ids.Remember(SiloIdKind.MediaSource, file).ToString("N"),
			Name = Text(v, "edition_raw") is { Length: > 0 } edition ? edition : VersionName(v),
			Path = container.Length > 0 ? $"/silo/{file}.{container}" : $"/silo/{file}",
			Container = container.Length > 0 ? container : null,
			Size = Long(v, "file_size"),
			Bitrate = Int(v, "bitrate") is { } kbps and > 0 ? (int)Math.Min(int.MaxValue, kbps * 1000L) : null,
			RunTimeTicks = seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value).Ticks : null,
			Protocol = MediaSourceInfo_Protocol.File,
			Type = MediaSourceInfo_Type.Default,
			IsRemote = false,
			SupportsDirectPlay = true,
			SupportsDirectStream = true,
			SupportsTranscoding = true,
			MediaStreams = streams,
			DefaultAudioStreamIndex = AudioNames.Start(audio, audioOrdinal is { } o && o >= 0 && o < audio.Count ? audio[o].Index : null)?.Index, // 1.25.3: not a commentary
			DefaultSubtitleStreamIndex = subtitleDefault?.Index ?? -1,
		};
	}

	private static string VersionName(JsonElement v)
	{
		var parts = new List<string>();
		if (Text(v, "resolution") is { Length: > 0 } resolution)
		{
			parts.Add(resolution);
		}

		if (Bool(v, "hdr") == true)
		{
			parts.Add("HDR");
		}

		if (Text(v, "codec_video") is { Length: > 0 } codec)
		{
			parts.Add(codec.ToUpperInvariant());
		}

		return parts.Count > 0 ? string.Join(' ', parts) : "Version";
	}

	// an episode list's file (no tracks): its id, stand-in path, size and the episode's length
	private static MediaSourceInfo? FileSource(JsonElement f, SiloCatalogContext cx, long? runTimeTicks)
	{
		if (f.ValueKind != JsonValueKind.Object || IdText(f, "file_id") is not { Length: > 0 } file || Bool(f, "unreadable") == true)
		{
			return null;
		}

		var container = Text(f, "container") ?? "";
		return new MediaSourceInfo
		{
			Id = cx.Ids.Remember(SiloIdKind.MediaSource, file).ToString("N"),
			Name = Text(f, "resolution"),
			Path = container.Length > 0 ? $"/silo/{file}.{container}" : $"/silo/{file}",
			Container = container.Length > 0 ? container : null,
			Size = Long(f, "file_size"),
			RunTimeTicks = runTimeTicks,
			Protocol = MediaSourceInfo_Protocol.File,
			Type = MediaSourceInfo_Type.Default,
		};
	}

	/// <summary>
	/// A version's tracks as streams: the video tracks from index 0, the audio tracks after them, then the subtitle tracks at the file index
	/// Silo names (<c>index</c>) when it is past the audio and free, else the next free one. S5 turns them back into Silo's ordinals.
	/// </summary>
	public static List<MediaStream> Streams(JsonElement v)
	{
		var streams = new List<MediaStream>();
		var resolution = Text(v, "resolution");
		var next = 0;
		foreach (var t in Array(v, "video_tracks")?.EnumerateArray() ?? [])
		{
			var height = Int(t, "height");
			var range = Text(t, "video_range_type");
			var codec = Text(t, "codec");
			streams.Add(new MediaStream
			{
				Index = next++,
				Type = MediaStream_Type.Video,
				Codec = codec,
				Title = Text(t, "title"),
				Width = Int(t, "width"),
				Height = height,
				BitDepth = Int(t, "bit_depth"),
				BitRate = Int(t, "bitrate"),
				Profile = Text(t, "profile"),
				AspectRatio = Text(t, "aspect_ratio"),
				IsInterlaced = Bool(t, "interlaced") ?? false,
				PixelFormat = Text(t, "pixel_format"),
				ColorPrimaries = Text(t, "color_primaries"),
				ColorTransfer = Text(t, "color_transfer"),
				ColorSpace = Text(t, "color_space"),
				ColorRange = Text(t, "color_range"),
				RealFrameRate = float.TryParse(Text(t, "frame_rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) && fps > 0 ? fps : null,
				IsDefault = true,
			}.With(nameof(MediaStream.DisplayTitle), string.Join(' ', new[] { resolution ?? (height is > 0 ? $"{height}p" : null), codec?.ToUpperInvariant(), range }.Where(x => !string.IsNullOrEmpty(x))))
			 .With(nameof(MediaStream.VideoRangeType), Enum.TryParse<MediaStream_VideoRangeType>(range, ignoreCase: true, out var rangeType) ? rangeType : null));
		}

		next = Math.Max(next, 1); // 1.25.3: a file listed without its picture counts as SiloTrackMap does, or every audio pick was one off
		foreach (var t in Array(v, "audio_tracks")?.EnumerateArray() ?? [])
		{
			var language = Text(t, "language");
			var name = LanguageName(language);
			var codec = Text(t, "codec");
			var layout = Text(t, "layout");
			var isDefault = Bool(t, "default") ?? false;
			streams.Add(new MediaStream
			{
				Index = next++,
				Type = MediaStream_Type.Audio,
				Codec = codec,
				Language = language,
				LocalizedLanguage = name,
				Title = Text(t, "embedded_title") is { Length: > 0 } own ? own : Text(t, "title"), // 1.25.3: the name in the file first, as the player has it
				Channels = Int(t, "channels"),
				ChannelLayout = layout,
				SampleRate = Int(t, "sample_rate"),
				BitRate = Int(t, "bitrate"),
				BitDepth = Int(t, "bit_depth"),
				Profile = Text(t, "profile"),
				IsDefault = isDefault,
			}.With(nameof(MediaStream.DisplayTitle), string.Join(" - ", new[] { name ?? Text(t, "title"), codec?.ToUpperInvariant(), Capital(layout), isDefault ? "Default" : null }.Where(x => !string.IsNullOrEmpty(x)))));
		}

		var used = streams.Select(x => x.Index ?? -1).ToHashSet();
		foreach (var t in Array(v, "subtitle_tracks")?.EnumerateArray() ?? [])
		{
			var language = Text(t, "language");
			var name = LanguageName(language);
			var codec = Text(t, "codec");
			var forced = Bool(t, "forced") ?? false;
			var isDefault = Bool(t, "default") ?? false;
			var external = Bool(t, "external") ?? false;
			var index = Int(t, "index") is { } own && own >= next && !used.Contains(own) ? own : NextFree(used, next);
			used.Add(index);
			streams.Add(new MediaStream
			{
				Index = index,
				Type = MediaStream_Type.Subtitle,
				Codec = codec,
				Language = language,
				LocalizedLanguage = name,
				Title = Text(t, "title"),
				IsForced = forced,
				IsDefault = isDefault,
				IsExternal = external,
				IsHearingImpaired = Bool(t, "hearing_impaired") ?? false,
				SupportsExternalStream = true,
			}.With(nameof(MediaStream.DisplayTitle), string.Join(" - ", new[] { name ?? Text(t, "title"), isDefault ? "Default" : null, forced ? "Forced" : null, codec?.ToUpperInvariant(), external ? "External" : null }.Where(x => !string.IsNullOrEmpty(x))))
			 .With(nameof(MediaStream.IsTextSubtitleStream), codec?.ToLowerInvariant() is "subrip" or "srt" or "ass" or "ssa" or "webvtt" or "vtt" or "mov_text" or "text"));
		}

		return streams;
	}

	private static int NextFree(HashSet<int> used, int from)
	{
		var i = from;
		while (used.Contains(i))
		{
			i++;
		}

		return i;
	}

	/// <summary>A version's chapters.</summary>
	public static List<ChapterInfo> Chapters(JsonElement v) =>
		[.. (Array(v, "chapters")?.EnumerateArray() ?? [])
			.Select(c => (Name: Text(c, "title"), Start: Double(c, "start_seconds"), Index: Int(c, "index") ?? 0))
			.Where(c => c.Start is >= 0)
			.OrderBy(c => c.Start)
			.Select(c => new ChapterInfo { Name = c.Name, StartPositionTicks = TimeSpan.FromSeconds(c.Start!.Value).Ticks })];

	// ---- user data ----

	/// <summary>
	/// The profile's user data on an item: played and favourite (<c>user_state</c>, else the <c>user_data</c> roll-up), the resume point
	/// of a film or an episode (<c>position_seconds</c>, the roll-up's while in progress), what is left of a show or season, when last played.
	/// </summary>
	public static UserItemDataDto UserData(JsonElement e, Guid id, string key, bool leaf, double? runtimeSeconds)
	{
		var state = Object(e, "user_state");
		var rollup = Object(e, "user_data");
		var played = (state is { } s ? Bool(s, "played") : null) ?? (rollup is { } r ? Bool(r, "played") : null) ?? false;
		var data = new UserItemDataDto
		{
			ItemId = id,
			Key = key,
			Played = played,
			IsFavorite = (state is { } f ? Bool(f, "is_favorite") : null) ?? false,
			PlayCount = played ? 1 : 0,
			LastPlayedDate = Instant(e, "progress_updated_at") ?? (Object(e, "sort_metrics") is { } metrics ? Instant(metrics, "viewed_at") : null),
		};

		if (leaf)
		{
			var position = Double(e, "position_seconds")
				?? (rollup is { } p && (Bool(p, "is_in_progress") == true) ? Double(p, "position_seconds") : null);
			var duration = Double(e, "duration_seconds") ?? (rollup is { } d ? Double(d, "duration_seconds") : null) ?? runtimeSeconds;
			// 1.12.3: kept when the title is marked watched too: a title watched again (Silo keeps played, and sends the resume point it is
			// at; a browse card leaves position_seconds out while played) is under way, and stays in Continue watching, as on Jellyfin 12
			if (position is > 0)
			{
				data.PlaybackPositionTicks = TimeSpan.FromSeconds(position.Value).Ticks;
				if (duration is > 0)
				{
					data.PlayedPercentage = Math.Clamp(position.Value / duration.Value * 100, 0, 100);
				}
			}
			else
			{
				data.PlaybackPositionTicks = 0;
			}
		}
		else
		{
			var left = (state is { } u ? Int(u, "unplayed_count") : null) ?? (rollup is { } w ? Int(w, "unplayed_count") : null);
			data.UnplayedItemCount = played ? 0 : left;
		}

		return data;
	}

	// ---- pictures ----

	private static void Pictures(BaseItemDto dto, JsonElement e, SiloCatalogContext cx)
	{
		var id = dto.Id!.Value;
		var art = cx.Artwork;
		var tags = new List<(string, string)>();
		void Own(string kind, string? url)
		{
			if (art.Note(id, kind, url) is { } tag)
			{
				tags.Add((kind, tag));
			}
		}

		var episode = dto.Type == BaseItemDto_Type.Episode;
		Own("Primary", episode ? Text(e, "still_url") ?? Text(e, "poster_url") : Text(e, "poster_url"));
		Own("Logo", Text(e, "logo_url"));
		Own("Thumb", Text(e, "thumb_url"));
		Own("Banner", Text(e, "banner_url"));

		if (dto.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series)
		{
			var backdrops = Strings(e, "backdrop_urls");
			if (backdrops.Count == 0 && Text(e, "backdrop_url") is { Length: > 0 } one)
			{
				backdrops = [one];
			}

			// every backdrop under the owner: the first is the newest noted, so Find without a tag answers it
			var backdropTags = backdrops.AsEnumerable().Reverse().Select(url => art.Note(id, "Backdrop", url)).OfType<string>().Reverse().Distinct().ToList();
			if (backdropTags.Count > 0)
			{
				dto.BackdropImageTags = backdropTags;
			}
		}

		dto.ImageTags = Tags([.. tags]);

		// a season's or episode's series pictures, under the series (the cards ask for them there)
		if (dto.SeriesId is { } series && dto.Type is BaseItemDto_Type.Season or BaseItemDto_Type.Episode)
		{
			if (art.Note(series, "Primary", Text(e, "series_poster_url")) is { } poster)
			{
				dto.SeriesPrimaryImageTag = poster;
			}

			var seriesBackdrop = Text(e, "series_backdrop_url")
				?? (Bool(e, "backdrop_is_episode_still") == false || dto.Type == BaseItemDto_Type.Season ? Text(e, "backdrop_url") : null);
			if (art.Note(series, "Backdrop", seriesBackdrop) is { } backdrop)
			{
				dto.ParentBackdropItemId = series;
				dto.ParentBackdropImageTags = [backdrop];
			}
			else if (art.TagOf(series, "Backdrop") is { } known)
			{
				dto.ParentBackdropItemId = series;
				dto.ParentBackdropImageTags = [known];
			}

			if (art.TagOf(series, "Logo") is { } logo)
			{
				dto.ParentLogoItemId = series;
				dto.ParentLogoImageTag = logo;
			}

			if (dto.SeriesPrimaryImageTag is null && art.TagOf(series, "Primary") is { } seriesPoster)
			{
				dto.SeriesPrimaryImageTag = seriesPoster;
			}

			if (dto.SeasonId is { } season && art.Note(season, "Primary", Text(e, "season_poster_url")) is { } seasonPoster)
			{
				dto.ParentPrimaryImageItemId = season;
				dto.ParentPrimaryImageTag = seasonPoster;
			}
		}
	}

	private static BaseItemDto_ImageTags Tags(params (string Kind, string Tag)[] tags) =>
		new() { AdditionalData = tags.ToDictionary(x => x.Kind, x => (object)x.Tag) };

	// ---- small rules ----

	internal static BaseItemDto_Type? TypeOf(string? type) => type switch
	{
		"movie" => BaseItemDto_Type.Movie,
		"series" => BaseItemDto_Type.Series,
		"season" => BaseItemDto_Type.Season,
		"episode" => BaseItemDto_Type.Episode,
		_ => null,
	};

	/// <summary>A library's kind: whether it holds video, and the collection type its page reads (null: any video).</summary>
	internal static (bool Video, BaseItemDto_CollectionType? Kind) LibraryKind(string? type) => type?.ToLowerInvariant() switch
	{
		"movies" or "movie" => (true, BaseItemDto_CollectionType.Movies),
		"series" or "shows" or "show" or "tv" or "tvshows" => (true, BaseItemDto_CollectionType.Tvshows),
		"audiobooks" or "audiobook" or "ebooks" or "ebook" or "books" or "manga" or "comics" or "podcasts" or "podcast" or "music" or "photos" => (false, null),
		_ => (true, null),
	};

	/// <summary>
	/// The sort name Silo files a title under when it names none: the title without a leading "The", "A" or "An". Nixie 1.14.4: and without
	/// the punctuation and signs it begins with ('Til Death, "Weird Al", (500) Days, .hack, ¡Ay!, ...And, #1): Silo sorts its titles in
	/// its database's collation (Postgres on glibc's en_US.UTF-8, the QA server's, 2026-12-10), which passes over punctuation, so '"Weird Al"'
	/// comes among the W titles. Nixie filed them first, among the numbers and signs: every page of a big library had some, each went in at
	/// the grid's start, and the rows in view were made anew after every page (an owner's 12,500 shows held the window 278 to 565 ms a page).
	/// A title of signs alone keeps them.
	/// </summary>
	public static string SortNameOf(string title)
	{
		var t = title.Trim();
		foreach (var article in (string[])["The ", "A ", "An "])
		{
			if (t.Length > article.Length && t.StartsWith(article, StringComparison.OrdinalIgnoreCase))
			{
				t = t[article.Length..].TrimStart();
				break;
			}
		}

		// 1.14.4: then the punctuation (Silo moves a leading article only, "Matrix, The": 'The Office' stays among the T titles, The 'Burbs
		// goes among the B)
		return WithoutLeadingSigns(t);
	}

	/// <summary>
	/// Nixie 1.14.4 (the review of fcb0914a): the sort title Silo sends with a title ("Matrix, The"), without the punctuation it begins with,
	/// as Silo's order passes over it: a sort title of "'Til Death" kept it and went among the grid's first titles, as the title did.
	/// </summary>
	public static string SortTitleOf(string sortTitle) => WithoutLeadingSigns(sortTitle.Trim());

	private static string WithoutLeadingSigns(string t)
	{
		var lead = 0;
		while (lead < t.Length && !char.IsLetterOrDigit(t, lead))
		{
			lead++;
		}

		return lead > 0 && lead < t.Length ? t[lead..] : t;
	}

	private static IEnumerable<string> Studios(JsonElement e, BaseItemDto_Type type)
	{
		var studios = Strings(e, "studios");
		return type == BaseItemDto_Type.Series ? Strings(e, "networks").Concat(studios).Distinct(StringComparer.OrdinalIgnoreCase) : studios;
	}

	private static string ShowStatus(string status) => status.ToLowerInvariant() switch
	{
		"ended" or "canceled" or "cancelled" => "Ended",
		_ => "Continuing",
	};

	private static BaseItemPerson_Type? Job(string? job) => job?.Trim().ToLowerInvariant() switch
	{
		"director" => BaseItemPerson_Type.Director,
		"writer" or "screenplay" or "story" or "novel" or "teleplay" or "author" or "characters" => BaseItemPerson_Type.Writer,
		"producer" or "executive producer" => BaseItemPerson_Type.Producer,
		"creator" => BaseItemPerson_Type.Creator,
		"original music composer" or "composer" or "music" => BaseItemPerson_Type.Composer,
		_ => null,
	};

	private static BaseItemDto_ProviderIds? Providers(JsonElement e)
	{
		var ids = new Dictionary<string, object>();
		if (Text(e, "tmdb_id") is { Length: > 0 } tmdb)
		{
			ids["Tmdb"] = tmdb;
		}

		if (Text(e, "imdb_id") is { Length: > 0 } imdb)
		{
			ids["Imdb"] = imdb;
		}

		if (Text(e, "tvdb_id") is { Length: > 0 } tvdb)
		{
			ids["Tvdb"] = tvdb;
		}

		return ids.Count > 0 ? new BaseItemDto_ProviderIds { AdditionalData = ids } : null;
	}

	private static string CountryName(string code)
	{
		if (code.Length == 2 && code.All(char.IsAsciiLetter))
		{
			try
			{
				return new RegionInfo(code.ToUpperInvariant()).EnglishName;
			}
			catch (ArgumentException)
			{
				// not a region .NET knows: the code as it is
			}
		}

		return code;
	}

	// a track's language by the app's own rule (TrackLabels: "en", "fre", "eng"…), and a BCP 47 tag with a region ("pt-BR") by its language
	// ("pt"), which that rule names; null for none, undetermined, or a code it doesn't know
	private static string? LanguageName(string? tag)
	{
		if (string.IsNullOrWhiteSpace(tag))
		{
			return null;
		}

		var code = tag.Trim();
		foreach (var candidate in code.IndexOf('-') is > 0 and var dash ? [code, code[..dash]] : new[] { code })
		{
			if (TrackLabels.LanguageName(null, candidate) is { } name && !string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
			{
				return name;
			}
		}

		return null;
	}

	private static string? Capital(string? text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];

	// an item's exact length in seconds: its first version's (a detail), else the progress record's (a card's, an episode list's roll-up)
	private static double? RuntimeSeconds(JsonElement e) =>
		(Array(e, "versions") is { } versions && versions.GetArrayLength() > 0 ? Double(versions[0], "duration") : null)
			?? Double(e, "duration_seconds")
			?? (Object(e, "user_data") is { } rollup ? Double(rollup, "duration_seconds") : null);

	// a 0-10 score; null for none (0 is "none")
	private static float? Rating(JsonElement e, string name) => Double(e, name) is { } n && n is > 0 and <= 10 ? (float)Math.Round(n, 2) : null;

	// a ratings list's score of one source, on 0-10
	private static float? Score(JsonElement e, string source) =>
		Array(e, "ratings") is { } ratings && ratings.EnumerateArray().FirstOrDefault(r => Text(r, "source") == source) is { ValueKind: JsonValueKind.Object } found
			&& Double(found, "score") is { } score && score is > 0 and <= 100 ? (float)Math.Round(score / 10, 2) : null;

	internal static string? Text(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	// an id Silo writes as text or as a number
	private static string? IdText(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
		{
			JsonValueKind.String => v.GetString(),
			JsonValueKind.Number => v.GetRawText(),
			_ => null,
		} : null;

	internal static int? Int(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

	private static long? Long(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

	private static double? Double(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;

	internal static bool? Bool(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;

	private static JsonElement? Object(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

	internal static JsonElement? Array(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v : null;

	private static List<string> Strings(JsonElement e, string name) =>
		Array(e, name) is { } list ? [.. list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0)] : [];

	private static DateTimeOffset? Day(JsonElement e, string name) =>
		Text(e, name) is { Length: >= 10 } text && DateTime.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
			? new DateTimeOffset(day.Year, day.Month, day.Day, 0, 0, 0, TimeSpan.Zero)
			: null;

	private static DateTimeOffset? Instant(JsonElement e, string name) =>
		Text(e, name) is { Length: > 0 } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

	/// <summary>
	/// A stream member the SDK makes read-only (the server works it out: <c>DisplayTitle</c>, <c>VideoRangeType</c>,
	/// <c>IsTextSubtitleStream</c>) set as Jellyfin's answer would have it, through its setter (as MovieViewModel sets its "None").
	/// </summary>
	private static MediaStream With(this MediaStream stream, string member, object? value)
	{
		s_streamSetters.GetOrAdd(member, name => typeof(MediaStream).GetProperty(name)!).SetValue(stream, value);
		return stream;
	}

	private static readonly ConcurrentDictionary<string, System.Reflection.PropertyInfo> s_streamSetters = new(StringComparer.Ordinal);
}
