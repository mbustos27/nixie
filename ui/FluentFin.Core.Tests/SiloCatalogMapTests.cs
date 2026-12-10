using System.Text.Json;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S2): Silo's catalog answers mapped into the Kiota models the pages read, on the real answers of the local Silo QA
/// server (<see cref="SiloFixtures"/>): libraries, cards, a film's, a show's, a season's and an episode's pages, seasons, a season's
/// episodes, people, filters. Each check is what a page reads.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloCatalogMapTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silocatalog-" + Guid.NewGuid().ToString("N"));
	private readonly SiloCatalogContext _cx;

	public SiloCatalogMapTests() => _cx = SiloFixtures.Context(_folder);

	public void Dispose() => TestFolder.Delete(_folder);

	private static Guid Item(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	private static string? Tag(BaseItemDto dto, string kind) => dto.ImageTags?.AdditionalData.TryGetValue(kind, out var tag) == true ? $"{tag}" : null;

	[Fact]
	public void TheLibraries_AreViews_WithTheirKinds_InTheServersOrder()
	{
		var views = SiloFixtures.Root("user-libraries").GetProperty("items").EnumerateArray().Select(x => SiloCatalogMap.Library(x, _cx)).OfType<BaseItemDto>().ToList();
		Assert.Equal(["Movies", "Shows", "Anime"], views.Select(x => x.Name));
		Assert.Equal([BaseItemDto_CollectionType.Movies, BaseItemDto_CollectionType.Tvshows, BaseItemDto_CollectionType.Tvshows], views.Select(x => x.CollectionType!.Value));
		Assert.All(views, x => Assert.Equal(BaseItemDto_Type.CollectionFolder, x.Type));
		Assert.Equal(SiloIds.Compat(SiloIdKind.Library, "1"), views[0].Id); // the layer's Guid of library 1
	}

	[Fact]
	public void ALibraryOfBooks_IsLeftOut_AndAnUnknownKind_IsAnyVideo()
	{
		using var books = JsonDocument.Parse("""{"id":"9","name":"Audiobooks","type":"audiobooks","sort_order":4,"box_sets_enabled":false}""");
		using var mixed = JsonDocument.Parse("""{"id":"10","name":"Home videos","type":"mixed","sort_order":5,"box_sets_enabled":false}""");
		Assert.Null(SiloCatalogMap.Library(books.RootElement, _cx));
		var other = SiloCatalogMap.Library(mixed.RootElement, _cx);
		Assert.NotNull(other);
		Assert.Null(other.CollectionType);
	}

	[Fact]
	public void AFilmCard_HasWhatTheLibraryPageReads()
	{
		var page = SiloFixtures.Root("catalog-movies-p1");
		var cards = page.GetProperty("items").EnumerateArray().Select(x => SiloCatalogMap.Item(x, _cx, SiloIds.Compat(SiloIdKind.Library, "1"))).OfType<BaseItemDto>().ToList();
		Assert.Equal(3, cards.Count);
		var amelie = cards[0];
		Assert.Equal(Item("movie-tmdb-194"), amelie.Id);
		Assert.Equal(BaseItemDto_Type.Movie, amelie.Type);
		Assert.Equal("Amélie", amelie.Name);
		Assert.Equal(2001, amelie.ProductionYear);
		Assert.Equal(new DateTimeOffset(2001, 4, 25, 0, 0, 0, TimeSpan.Zero), amelie.PremiereDate);
		Assert.Equal(TimeSpan.FromMinutes(122).Ticks, amelie.RunTimeTicks);
		Assert.Equal("R", amelie.OfficialRating);
		Assert.Equal(7.92f, amelie.CommunityRating);
		Assert.Equal(["Comedy", "Romance"], amelie.Genres);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Genre, "Comedy"), amelie.GenreItems![0].Id);
		Assert.Equal("194", amelie.ProviderIds!.AdditionalData["Tmdb"]);
		Assert.Equal("tt0211915", amelie.ProviderIds.AdditionalData["Imdb"]);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Library, "1"), amelie.ParentId);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Library, "1"), _cx.LibraryOf(amelie.Id!.Value)); // the library it was read in, for its ancestors
		Assert.NotNull(Tag(amelie, "Primary"));
		Assert.NotNull(Tag(amelie, "Logo"));
		Assert.Single(amelie.BackdropImageTags!);
		Assert.False(amelie.UserData!.Played);
		Assert.False(amelie.UserData.IsFavorite);
		Assert.Equal("movie-tmdb-194", _cx.PlayContentId(amelie.Id.Value));

		// the sort name Silo files it under: without a leading article (the A to Z and the order agree with Silo's pages)
		Assert.Equal("Matrix Reloaded", cards[2].SortName);
		Assert.Equal("The Matrix Reloaded", cards[2].Name);
	}

	[Fact]
	public void APicture_IsSilosSignedUrl_AsGiven_AtTheSizeAsked_AndOneTagForEverySize()
	{
		var card = SiloCatalogMap.Item(SiloFixtures.Root("catalog-movies-p1").GetProperty("items")[0], _cx)!;
		var detail = SiloCatalogMap.Item(SiloFixtures.Root("item-movie"), _cx)!;
		var id = card.Id!.Value;
		Assert.Equal(Tag(card, "Primary"), Tag(detail, "Primary")); // the list's w500 and the page's w1000: one picture, one tag
		var small = _cx.Artwork.Find(id, "Primary", Tag(card, "Primary"), 300)!;
		var large = _cx.Artwork.Find(id, "Primary", Tag(card, "Primary"), 800)!;
		Assert.Contains("/poster/w500.", small, StringComparison.Ordinal);
		Assert.Contains("/poster/w1000.", large, StringComparison.Ordinal);
		Assert.EndsWith("?sig=redacted", small, StringComparison.Ordinal); // the signature as Silo gave it: nothing added, nothing taken
		Assert.Equal(SiloFixtures.Root("catalog-movies-p1").GetProperty("items")[0].GetProperty("poster_url").GetString(), small);
		Assert.Contains("/poster/w1000.", _cx.Artwork.Find(id, "Primary", null, 0)!, StringComparison.Ordinal); // no width: the widest
		Assert.DoesNotContain("token", small, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void OnSilo_TheCardsAndPages_FindTheSignedUrl_ThroughServerImages()
	{
		var detail = SiloCatalogMap.Item(SiloFixtures.Root("item-movie"), _cx)!;
		using var _ = SessionInfo.KindForTests(ServerSessionKind.Silo);
		using var __ = ServerImages.SiloForTests(_cx.Artwork);
		var card = ServerImages.ItemImage("http://127.0.0.1:8290", detail.Id.ToString(), "Primary", fillHeight: 300, tag: Tag(detail, "Primary"));
		Assert.NotNull(card);
		Assert.Equal("127.0.0.1", card.Host);
		Assert.StartsWith("/api/v2/artwork/tmdb/movies/194/poster/", card.AbsolutePath, StringComparison.Ordinal);
		Assert.NotNull(ItemArtwork.BackdropPath(detail, 1920));
		Assert.NotNull(ItemArtwork.LogoPath(detail, 800));
	}

	[Fact]
	public void AFilmsPage_HasItsVersion_Tracks_Cast_AndTrailers()
	{
		var movie = SiloCatalogMap.Item(SiloFixtures.Root("item-movie"), _cx)!;
		Assert.Equal("Le Fabuleux Destin d'Amélie Poulain", movie.OriginalTitle);
		Assert.Equal(["She’ll change your life."], movie.Taglines);
		Assert.Equal(["France"], movie.ProductionLocations); // the country's name, as Jellyfin gives it
		Assert.Equal(TimeSpan.FromSeconds(90).Ticks, movie.RunTimeTicks); // the file's own length, not the listed 122 minutes

		var source = Assert.Single(movie.MediaSources!);
		Assert.Equal(SiloIds.Compat(SiloIdKind.MediaSource, "5").ToString("N"), source.Id);
		Assert.Equal("/silo/5.mkv", source.Path); // the layer's stand-in path: B3's markers read the file id from it
		Assert.Equal("5", SiloMarkers.FileIdOf(source.Path));
		Assert.Equal("mkv", source.Container);
		Assert.Equal(4198985, source.Size);
		Assert.Equal(373_000, source.Bitrate);
		Assert.True(ServerKind.LooksLikeSilo(movie));

		var video = Assert.Single(movie.MediaStreams!, x => x.Type == MediaStream_Type.Video);
		var audio = Assert.Single(movie.MediaStreams!, x => x.Type == MediaStream_Type.Audio);
		Assert.Equal(0, video.Index);
		Assert.Equal(1, audio.Index);
		Assert.Equal("480p H264 SDR", video.DisplayTitle);
		Assert.Equal(MediaStream_VideoRangeType.SDR, video.VideoRangeType);
		Assert.Equal("fr", audio.Language);
		Assert.Equal("French - AAC - Stereo - Default", audio.DisplayTitle);
		Assert.Equal(2, audio.Channels);
		Assert.Equal(1, source.DefaultAudioStreamIndex);
		Assert.Equal(-1, source.DefaultSubtitleStreamIndex);

		var people = movie.People!;
		Assert.Equal(20, people.Count(x => x.Type == BaseItemPerson_Type.Actor)); // the whole cast, in its order
		var lead = people[0];
		Assert.Equal("Audrey Tautou", lead.Name);
		Assert.Equal("Amélie Poulain", lead.Role);
		Assert.Equal(BaseItemPerson_Type.Actor, lead.Type);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Person, "154015672245267565"), lead.Id); // the layer's Guid of that person
		Assert.NotNull(lead.PrimaryImageTag);
		Assert.Contains("/people/2405/profile/", _cx.Artwork.Find(lead.Id!.Value, "Primary", lead.PrimaryImageTag, 0)!, StringComparison.Ordinal);
		Assert.Contains(people, x => x.Type == BaseItemPerson_Type.Director && x.Name == "Jean-Pierre Jeunet");
		Assert.Equal(people.Count, people.Select(x => (x.Id, x.Type)).Distinct().Count());

		// the trailers the server lists: its videos on YouTube, trailers first; none of its own files
		Assert.NotEmpty(movie.RemoteTrailers!);
		Assert.All(movie.RemoteTrailers!, x => Assert.StartsWith("https://www.youtube.com/watch?v=", x.Url, StringComparison.Ordinal));
		Assert.Equal(0, movie.LocalTrailerCount);
		Assert.Equal(TrailerKind.YouTube, Trailers.Choose(movie).Kind);
	}

	[Fact]
	public void APageWithNoVideos_SaysSo_ForTheTmdbLookup_AndACardDoesnt()
	{
		using var page = JsonDocument.Parse("""{"content_id":"movie-tmdb-1","type":"movie","title":"X","genres":[],"keywords":[],"status":"","cast":[],"crew":[],"versions":[],"ratings":[],"subtitles":[]}""");
		var detail = SiloCatalogMap.Item(page.RootElement, _cx)!;
		Assert.NotNull(detail.RemoteTrailers);
		Assert.Empty(detail.RemoteTrailers); // known: none (the TMDb lookup is the fallback)
		Assert.False(Trailers.TrailersUnknown(detail));
		var card = SiloCatalogMap.Item(SiloFixtures.Root("catalog-movies-p1").GetProperty("items")[0], _cx)!;
		Assert.True(Trailers.TrailersUnknown(card)); // a card doesn't say: the page asks the whole item
	}

	[Fact]
	public void AnItemsOwnTrailer_IsALocalTrailer_PlayableAsAnItem()
	{
		// built from the OpenAPI's ItemExtraInfo (the QA library has no extras)
		using var page = JsonDocument.Parse("""
			{"content_id":"movie-tmdb-603","type":"movie","title":"The Matrix","genres":[],"keywords":[],"status":"","cast":[],"crew":[],"versions":[],"ratings":[],"subtitles":[],
			 "extras":[{"content_id":"extra-603-1","kind":"trailer","title":"Trailer","duration_seconds":150,"file_id":77,"still_url":"/api/v2/artwork/extras/77/still/w500.ab.webp?sig=x"},
			           {"content_id":"extra-603-2","kind":"featurette","title":"Making of","file_id":78}]}
			""");
		var movie = SiloCatalogMap.Item(page.RootElement, _cx)!;
		Assert.Equal(1, movie.LocalTrailerCount);
		var trailer = Assert.Single(SiloCatalogMap.LocalTrailers(page.RootElement, _cx));
		Assert.Equal(BaseItemDto_Type.Trailer, trailer.Type);
		Assert.Equal("Trailer", trailer.Name);
		Assert.Equal(TimeSpan.FromSeconds(150).Ticks, trailer.RunTimeTicks);
		Assert.Equal(SiloIds.Compat(SiloIdKind.MediaSource, "77").ToString("N"), Assert.Single(trailer.MediaSources!).Id);
		Assert.Equal("extra-603-1", _cx.ContentId(trailer.Id!.Value));
		Assert.Equal(TrailerKind.Local, Trailers.Choose(movie).Kind);
	}

	[Fact]
	public void AnEpisodesPage_HasItsShow_Season_Tracks_AndResumePoint()
	{
		var episode = SiloCatalogMap.Item(SiloFixtures.Root("item-episode"), _cx)!;
		var series = Item("series-tvdb-73587");
		Assert.Equal(BaseItemDto_Type.Episode, episode.Type);
		Assert.Equal(Item("episode-tvdb-73587-1-1"), episode.Id);
		Assert.Equal(series, episode.SeriesId);
		Assert.Equal("The Twilight Zone", episode.SeriesName);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Season, "season-tvdb-73587-1"), episode.SeasonId);
		Assert.Equal(1, episode.ParentIndexNumber);
		Assert.Equal(1, episode.IndexNumber);
		Assert.Equal(episode.SeasonId, episode.ParentId);

		// its show's poster and backdrop under the show (the cards ask them there), its own still as its picture
		Assert.NotNull(episode.SeriesPrimaryImageTag);
		Assert.Contains("/series/73587/poster/", _cx.Artwork.Find(series, "Primary", episode.SeriesPrimaryImageTag, 0)!, StringComparison.Ordinal);
		Assert.Equal(series, episode.ParentBackdropItemId);
		Assert.Contains("/series/73587/backdrop/", _cx.Artwork.Find(series, "Backdrop", episode.ParentBackdropImageTags![0], 0)!, StringComparison.Ordinal);
		Assert.Contains("/episodes/1/still/", _cx.Artwork.Find(episode.Id!.Value, "Primary", Tag(episode, "Primary"), 0)!, StringComparison.Ordinal);
		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		using (ServerImages.SiloForTests(_cx.Artwork))
		{
			Assert.Contains("/series/73587/backdrop/", ItemArtwork.BackdropPath(episode, 1920)!, StringComparison.Ordinal);
		}

		// three audio tracks after the video; the subtitles at the file's own indexes
		var streams = episode.MediaStreams!;
		Assert.Equal([0], streams.Where(x => x.Type == MediaStream_Type.Video).Select(x => x.Index!.Value));
		Assert.Equal([1, 2, 3], streams.Where(x => x.Type == MediaStream_Type.Audio).Select(x => x.Index!.Value));
		var subtitles = streams.Where(x => x.Type == MediaStream_Type.Subtitle).ToList();
		Assert.Equal(4, subtitles.Count);
		Assert.Equal(4, subtitles[0].Index);
		Assert.Equal(subtitles.Count, subtitles.Select(x => x.Index).Distinct().Count());
		Assert.All(subtitles, x => Assert.True(x.IsTextSubtitleStream));
		Assert.Equal("English - SUBRIP", subtitles[0].DisplayTitle);
		Assert.Equal(streams.Count, streams.Select(x => x.Index).Distinct().Count());

		// a resume point of 3.5 s in a 60 s file
		Assert.Equal(TimeSpan.FromSeconds(3.5).Ticks, episode.UserData!.PlaybackPositionTicks);
		Assert.Equal(3.5 / 60 * 100, episode.UserData.PlayedPercentage!.Value, 3);
		Assert.Equal("/silo/13.mkv", Assert.Single(episode.MediaSources!).Path);
	}

	[Fact]
	public void AShowsSeasons_InOrder_WithWhatIsLeft_AndTheEpisodeToPlayNext()
	{
		var seasons = SiloFixtures.Root("series-seasons").GetProperty("items").EnumerateArray()
			.Select(x => SiloCatalogMap.Season(x, _cx, "series-tvdb-73587", "The Twilight Zone")).OfType<BaseItemDto>().ToList();
		Assert.Equal(0, seasons[0].IndexNumber);
		Assert.Equal("Specials", seasons[0].Name);
		Assert.True(seasons[0].UserData!.Played);
		Assert.Equal(0, seasons[0].UserData!.UnplayedItemCount);
		var first = seasons[1];
		Assert.Equal(SiloIds.Compat(SiloIdKind.Season, "season-tvdb-73587-1"), first.Id);
		Assert.Equal(Item("series-tvdb-73587"), first.SeriesId);
		Assert.Equal("The Twilight Zone", first.SeriesName);
		Assert.Equal(3, first.ChildCount);
		Assert.Equal(3, first.UserData!.UnplayedItemCount);
		Assert.False(first.UserData.Played);
		Assert.Equal("episode-tvdb-73587-1-1", _cx.PlayContentId(first.Id!.Value));
		Assert.Equal("series-tvdb-73587", _cx.SeriesIdOf("season-tvdb-73587-1"));
	}

	[Fact]
	public void ASeasonsEpisodes_CarryTheirFiles_SoB3sMarkersReadThemAsBefore()
	{
		var episodes = SiloFixtures.Root("season-episodes").GetProperty("items").EnumerateArray()
			.Select(x => SiloCatalogMap.Episode(x, _cx, "series-tvdb-73587", "The Twilight Zone", "season-tvdb-73587-1")).OfType<BaseItemDto>().ToList();
		Assert.Equal(3, episodes.Count);
		var season = SiloIds.Compat(SiloIdKind.Season, "season-tvdb-73587-1");
		Assert.All(episodes, x => Assert.Equal(season, x.SeasonId));
		Assert.Equal([1, 2, 3], episodes.Select(x => x.IndexNumber!.Value));
		Assert.Equal("Where Is Everybody?", episodes[0].Name);
		Assert.Equal(7.67f, episodes[0].CommunityRating);
		var files = SiloMarkers.Files(episodes, season);
		Assert.Equal(episodes.Count, files.Count);
		Assert.Equal("13", files[0].FileId);
		Assert.Equal(TimeSpan.FromSeconds(60).Ticks, episodes[0].RunTimeTicks); // the progress record's length, else the listed minutes
	}

	[Fact]
	public void AShowCard_ItsNetworkAmongItsStudios_EndedWithItsLastYear_AndWhatIsLeft()
	{
		var show = SiloCatalogMap.Item(SiloFixtures.Root("catalog-series-p1").GetProperty("items")[0], _cx)!;
		Assert.Equal(BaseItemDto_Type.Series, show.Type);
		Assert.Equal("Ended", show.Status);
		Assert.Equal(1964, show.EndDate!.Value.Year);
		Assert.Equal("CBS", show.Studios![0].Name);
		Assert.Equal("episode-tvdb-73587-1-1", _cx.PlayContentId(show.Id!.Value)); // its next episode, for S4's Next Up
		var history = SiloFixtures.Root("catalog-history").GetProperty("items").EnumerateArray().Select(x => SiloCatalogMap.Item(x, _cx)).OfType<BaseItemDto>().ToList();
		Assert.Equal(5, history.First(x => x.Type == BaseItemDto_Type.Series).UserData!.UnplayedItemCount);
		var film = history.First(x => x.Type == BaseItemDto_Type.Movie);
		Assert.Equal(TimeSpan.FromSeconds(7.458).Ticks, film.UserData!.PlaybackPositionTicks);
	}

	[Fact]
	public void APerson_AndAPeopleSearch()
	{
		var person = SiloCatalogMap.Person(SiloFixtures.Root("person"), _cx)!;
		Assert.Equal(BaseItemDto_Type.Person, person.Type);
		Assert.Equal("Audrey Tautou", person.Name);
		Assert.Equal(new DateTimeOffset(1976, 8, 9, 0, 0, 0, TimeSpan.Zero), person.PremiereDate);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Person, "154015672245267565"), person.Id);
		Assert.NotNull(Tag(person, "Primary"));
		var found = SiloFixtures.Root("people-search").GetProperty("items").EnumerateArray().Select(x => SiloCatalogMap.Person(x, _cx)).OfType<BaseItemDto>().ToList();
		Assert.Contains(found, x => x.Id == person.Id);
	}

	[Fact]
	public void TheFilters_AreTheGenresAndRatings()
	{
		var filters = SiloCatalogMap.Filters(SiloFixtures.Root("filters-movies"));
		Assert.Contains("Comedy", filters.Genres!);
		Assert.Equal(["G", "NR", "PG", "R"], filters.OfficialRatings);
	}

	[Fact]
	public void WhatNixieDoesntOpen_IsLeftOut()
	{
		using var book = JsonDocument.Parse("""{"content_id":"audiobook-1","type":"audiobook","title":"A book","genres":[],"keywords":[],"status":""}""");
		using var nothing = JsonDocument.Parse("""{"type":"movie","title":"No id","genres":[],"keywords":[],"status":""}""");
		Assert.Null(SiloCatalogMap.Item(book.RootElement, _cx));
		Assert.Null(SiloCatalogMap.Item(nothing.RootElement, _cx));
	}

	[Fact]
	public void NamedIds_AreKept_AndReadBackAfterARestart()
	{
		var card = SiloCatalogMap.Item(SiloFixtures.Root("catalog-movies-p1").GetProperty("items")[0], _cx)!;
		var genre = card.GenreItems![0].Id!.Value;
		Assert.Equal((SiloIdKind.Genre, "Comedy"), _cx.Ids.ToNative(genre));
		_cx.Ids.Flush();
		var again = new SiloIds(_folder, "qa-server");
		Assert.Equal((SiloIdKind.Genre, "Comedy"), again.ToNative(genre));
	}

	[Theory]
	[InlineData("fre", "French")] // a bibliographic code: the app's rule names it (.NET's cultures don't)
	[InlineData("pt-BR", "Portuguese")] // a BCP 47 tag with a region: by its language
	[InlineData("eng", "English")]
	[InlineData("en", "English")]
	public void ATracksLanguage_IsNamedByTheAppsOwnRule(string tag, string name)
	{
		using var version = JsonDocument.Parse($$"""{"file_id":"1","container":"mkv","audio_tracks":[{"language":"{{tag}}","codec":"aac","layout":"stereo","channels":2,"default":true}],"subtitle_tracks":[{"index":2,"language":"{{tag}}","codec":"subrip","forced":false,"default":false,"hearing_impaired":false,"external":false}]}""");
		var streams = SiloCatalogMap.Streams(version.RootElement);
		Assert.Equal($"{name} - AAC - Stereo - Default", streams.Single(x => x.Type == MediaStream_Type.Audio).DisplayTitle);
		Assert.Equal($"{name} - SUBRIP", streams.Single(x => x.Type == MediaStream_Type.Subtitle).DisplayTitle);
		Assert.Equal(name, streams.Single(x => x.Type == MediaStream_Type.Audio).LocalizedLanguage);
	}

	/// <summary>
	/// Nixie 1.14.4: a title's leading punctuation and signs aren't sorted by, as Silo's own order passes over them (its Postgres collation,
	/// glibc's en_US.UTF-8 on the QA server: '#1 Happy | 24 | (500) Days | Allo | ...And Justice | Andor | ¡Ay! | Ayer | ... | .hack | ... |
	/// Tabloid | 'Til Death | Wednesday | "Weird Al" | Zoo'); a title that begins with a digit stays among the numbers, and one of signs
	/// alone keeps them.
	/// </summary>
	[Theory]
	[InlineData("'Til Death", "Til Death")]
	[InlineData("\"Weird Al\" Yankovic", "Weird Al\" Yankovic")]
	[InlineData("(500) Days of Summer", "500) Days of Summer")]
	[InlineData(".hack//SIGN", "hack//SIGN")]
	[InlineData("¡Ay, Caramba!", "Ay, Caramba!")]
	[InlineData("...And Justice for All", "And Justice for All")]
	[InlineData("#1 Happy Family", "1 Happy Family")]
	[InlineData("  'The Office'  ", "The Office'")]
	[InlineData("The 'Burbs", "Burbs")]
	[InlineData("24", "24")]
	[InlineData("?!", "?!")]
	[InlineData("Élite", "Élite")]
	public void SortNames_PassOverLeadingPunctuation_AsSilosOrderDoes(string title, string sortName) =>
		Assert.Equal(sortName, SiloCatalogMap.SortNameOf(title));

	/// <summary>
	/// Nixie 1.14.4 (the review of fcb0914a): a card's own sort_title passes over its leading punctuation too (the title's rule), and is
	/// otherwise Silo's as sent (its article moved to the end, "Matrix, The"); a card without one takes the title's sort name.
	/// </summary>
	[Theory]
	[InlineData("'Til Death", "'Til Death", "Til Death")]
	[InlineData("\"Weird Al\" Yankovic", "\"Weird Al\" Yankovic", "Weird Al\" Yankovic")]
	[InlineData("...And Justice for All", " ...And Justice for All ", "And Justice for All")]
	[InlineData("The Matrix", "Matrix, The", "Matrix, The")]
	[InlineData("?!", "?!", "?!")]
	[InlineData("'Til Death", "", "Til Death")]
	public void ACardsSortTitle_PassesOverLeadingPunctuation_AsTheTitlesSortNameDoes(string title, string sortTitle, string sortName)
	{
		using var card = JsonDocument.Parse(JsonSerializer.Serialize(new { content_id = "series-1144", type = "series", title, sort_title = sortTitle }));
		Assert.Equal(sortName, SiloCatalogMap.Item(card.RootElement, _cx)!.SortName);
	}

	/// <summary>Nixie 1.14.4: the punctuation-led titles sort among their letters', and each is filed under its letter (the A to Z, the tags).</summary>
	[Fact]
	public void PunctuationLedTitles_SortAmongTheirLetter_AsSilosPagesComeIn()
	{
		// Silo's order (the QA server's Postgres, ORDER BY over these titles), the numbers first and the punctuation passed over
		string[] silo = ["#1 Happy", "24", "(500) Days", "Allo", "...And Justice", "Andor", "¡Ay!", "Ayer", ".hack", "Ice", "Tabloid", "'Til Death", "Wednesday", "\"Weird Al\"", "Zoo"];
		var items = silo.Select(t => new BaseItemViewModel { Name = t, SortName = SiloCatalogMap.SortNameOf(t) }).ToList();
		var sorted = items.OrderBy(LibraryBrowse.SortKey, StringComparer.CurrentCulture).Select(x => x.Name).ToArray();
		Assert.Equal(silo, sorted);
		Assert.Equal("T", LibraryBrowse.LetterOf(LibraryBrowse.SortKey(items.Single(x => x.Name == "'Til Death"))));
		Assert.Equal("#", LibraryBrowse.LetterOf(LibraryBrowse.SortKey(items.Single(x => x.Name == "(500) Days"))));
	}

	[Fact]
	public void SortNames_LeaveOutALeadingArticle_Only()
	{
		Assert.Equal("Matrix", SiloCatalogMap.SortNameOf("The Matrix"));
		Assert.Equal("Beautiful Mind", SiloCatalogMap.SortNameOf("A Beautiful Mind"));
		Assert.Equal("Officer and a Gentleman", SiloCatalogMap.SortNameOf("An Officer and a Gentleman"));
		Assert.Equal("Theory of Everything", SiloCatalogMap.SortNameOf("The Theory of Everything"));
		Assert.Equal("Them", SiloCatalogMap.SortNameOf("Them"));
		Assert.Equal("A", SiloCatalogMap.SortNameOf("A"));
	}
}
