using System.Text.Json;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (hotfix, "Match Silo"): Continue watching on a native Silo sign-in for answers shaped as Silo's home sections, through the
/// real card mapper (SiloCatalogMap) and Home's row rules (ContinueWatchingRules.Visible). Each began as a reproduction of 1.12.2's lost
/// Continue watching (a user's row of next episodes shown as Next up, a title watched again dropped, Continue Listening read instead, Silo's
/// own Next Up row never read, nothing at the log's normal level) and now holds the fix.
/// </summary>
public sealed class HotfixCwReproTests : IDisposable
{
	private readonly FakeHomeSession _silo = new();
	private readonly string _ids = Path.Combine(Path.GetTempPath(), "nixie-hotfix-cw-" + Guid.NewGuid().ToString("N"));
	private readonly SiloCatalogContext _map;
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public HotfixCwReproTests()
	{
		_map = new SiloCatalogContext(new SiloIds(_ids, "hotfix-cw"), new SiloArtwork());
		_client = new SiloClient(_log) { HomeSessionForTests = new RealMapper(_silo, _map) };
	}

	public void Dispose() => TestFolder.Delete(_ids);

	private sealed class RealMapper(FakeHomeSession inner, SiloCatalogContext map) : ISiloHomeSession
	{
		public SiloBudget Budget => inner.Budget;

		public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) => inner.SendAsync(method, pathAndQuery, body, cancellationToken);

		public BaseItemDto? Item(JsonElement card, Guid? library) => SiloCatalogMap.Item(card, map, library);

		public BaseItemDto? Collection(JsonElement card) => SiloCatalogMap.Collection(card, map);

		public string? NativeId(Guid id, SiloIdKind kind) => map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => inner.PartOfAsync(itemId, cancellationToken);

		public void Saved()
		{
		}
	}

	// a card as the QA Silo's home sections send it (2026-12-08)
	private static Dictionary<string, object?> Card(string contentId, string type, string title, string source, double? position = null, bool played = false, string? series = null)
	{
		var card = new Dictionary<string, object?>
		{
			["content_id"] = contentId,
			["type"] = type,
			["title"] = title,
			["genres"] = Array.Empty<string>(),
			["keywords"] = Array.Empty<string>(),
			["status"] = "matched",
			["item_source"] = source,
			["user_state"] = new Dictionary<string, object?> { ["played"] = played, ["is_favorite"] = false, ["in_watchlist"] = false, ["not_interested"] = false },
		};
		if (position is { } p)
		{
			card["position_seconds"] = p;
			card["duration_seconds"] = 2700;
			card["progress_updated_at"] = "2026-12-08T18:00:00.000Z";
		}

		if (series is not null)
		{
			card["series_id"] = series;
			card["series_title"] = "A Show";
			card["season_number"] = 2;
			card["episode_number"] = 3;
		}

		return card;
	}

	private const string WatchingKey = "home.section.continueWatching";

	// a section as Silo lists it and answers its items: its id, type, title key (null: none, a row renamed) and cards
	private static string Sec(string id, string type, string? key, params Dictionary<string, object?>[] cards) => JsonSerializer.Serialize(new Dictionary<string, object?>
	{
		["id"] = id, ["section_type"] = type, ["title"] = id, ["title_key"] = key, ["featured"] = false, ["item_limit"] = 20,
		["total_count"] = cards.Length, ["is_custom"] = false, ["customized"] = false, ["items"] = cards,
	});

	private static string Watching(params Dictionary<string, object?>[] cards) => Sec("cw", "continue_watching", WatchingKey, cards);

	private void Home(params (string Id, string Json)[] sections) => _silo.Answer = (_, path, _) =>
	{
		if (path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal))
		{
			return new(200, JsonSerializer.Serialize(new { sections = sections.Select(x => JsonDocument.Parse(x.Json).RootElement).ToArray() }));
		}

		foreach (var (id, json) in sections)
		{
			if (path.StartsWith($"/api/v2/home/sections/{id}/items", StringComparison.Ordinal))
			{
				return new(200, json);
			}
		}

		return new(404, "{}");
	};

	// what Home's row shows of an answer on a native Silo sign-in (Settings at their defaults: never hide, rewatching included; Silo's next
	// episodes: HomeViewModel.SilosNextEpisodes)
	private static IReadOnlyList<BaseItemDto> Row(BaseItemDtoQueryResult? answer, bool includeRewatching = true) =>
		ContinueWatchingRules.Visible(answer?.Items ?? [], DateTimeOffset.Parse("2026-12-08T19:00:00Z"), 0, includeRewatching, ContinueWatchingRules.SilosNextEpisode);

	// the count a row's line says Home shows
	private static string ShownIn(string line) => line[(line.IndexOf("; ", StringComparison.Ordinal) + 2)..line.IndexOf(" shown", StringComparison.Ordinal)];

	private static List<string?> Names(IEnumerable<BaseItemDto> items) => [.. items.Select(x => x.Name)];

	// the row's line at the log's normal level, of the last read (each read writes one per row)
	private string Line(string row) => Assert.IsType<string>(_log.Entries.LastOrDefault(x => x.Level == LogLevel.Information && x.Message.StartsWith($"[silo] Home: {row}: ", StringComparison.Ordinal)).Message);

	[Fact]
	public async Task Combined_SilosRow_IsBothRows_EachInSilosOrder_AndEachRowSaysSoAtTheNormalLevel()
	{
		// Silo's default Next Up mode (combined): its Continue Watching row holds next episodes too, in its order. 1.12.3 showed the row as it
		// is, which left Next up empty for good; 1.23.3: its next episodes are Home's Next up, read whole as the row is (1.12.2 kept 12)
		Home(("cw", Watching(
			Card("episode-tvdb-1-2-3", "episode", "E3", "next_up", series: "series-tvdb-1"),
			Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800),
			Card("episode-tvdb-3-4-1", "episode", "E1", "next_up", series: "series-tvdb-3"))));

		var continuing = await _client.GetContinueWatching();
		var nextUp = await _client.GetNextUp();

		Assert.Equal(["Film"], Names(Row(continuing)));
		Assert.Equal(["E3", "E1"], Names(nextUp!.Items!));
		var watching = Line("Continue watching");
		Assert.Contains("found by its title key", watching, StringComparison.Ordinal);
		Assert.Contains("1 shown (1 in progress, 0 up next), 0 left out", watching, StringComparison.Ordinal);
		Assert.Contains("not listed, its cards taken from Continue watching's row", Line("Next up"), StringComparison.Ordinal);
		Assert.Contains("2 shown (0 in progress, 2 up next), 0 left out", Line("Next up"), StringComparison.Ordinal);
		// no names, ids or addresses in what is logged
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("E3", StringComparison.Ordinal) || x.Message.Contains("Film", StringComparison.Ordinal)
			|| x.Message.Contains("tmdb", StringComparison.Ordinal) || x.Message.Contains("tvdb", StringComparison.Ordinal) || x.Message.Contains("http", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ARewatch_PlayedWithAResumePoint_StaysInContinueWatching_AtItsPlace()
	{
		// a title watched before and started again: Silo keeps user_state.played true and sends its resume point (1.12.2's mapper zeroed it)
		Home(("cw", Watching(
			Card("movie-tmdb-603", "movie", "Rewatched", "in_progress", position: 1800, played: true),
			Card("episode-tvdb-1-2-3", "episode", "E3", "in_progress", position: 600, played: true, series: "series-tvdb-1"))));

		var row = Row(await _client.GetContinueWatching());

		Assert.Equal(["Rewatched", "E3"], Names(row));
		Assert.Equal(TimeSpan.FromSeconds(1800).Ticks, row[0].UserData!.PlaybackPositionTicks);
		Assert.True(row[0].UserData!.Played);
		Assert.Equal(TimeSpan.FromSeconds(600).Ticks, row[1].UserData!.PlaybackPositionTicks);
	}

	[Fact]
	public async Task ContinueListening_ListedFirst_IsPassedOver_TheVideoRowIsFoundByItsTitleKey()
	{
		// Silo makes Continue Listening (and Continue Reading) rows of the same section_type; their title keys tell them apart
		Home(
			("cl", Sec("cl", "continue_watching", "home.section.continueListening", Card("audiobook-local-ab", "audiobook", "A Book", "in_progress", position: 100))),
			("cr", Sec("cr", "continue_watching", "home.section.continueReading", Card("ebook-local-eb", "ebook", "A Novel", "in_progress", position: 10))),
			("cw", Watching(Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800))));

		Assert.Equal(["Film"], Names(Row(await _client.GetContinueWatching())));
		Assert.DoesNotContain(_silo.Paths, x => x.Contains("/home/sections/cl/", StringComparison.Ordinal) || x.Contains("/home/sections/cr/", StringComparison.Ordinal));
	}

	[Fact]
	public async Task WithNoTitleKeys_TheFirstContinueRowOfVideos_IsContinueWatching()
	{
		// rows renamed (no title key): the listening and reading rows' cards aren't videos; the renamed Continue Watching row's are
		Home(
			("cl", Sec("cl", "continue_watching", null, Card("audiobook-local-ab", "audiobook", "A Book", "in_progress", position: 100))),
			("cr", Sec("cr", "continue_watching", null, Card("ebook-local-eb", "ebook", "A Novel", "in_progress", position: 10))),
			("mine", Sec("mine", "continue_watching", null, Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800))));

		Assert.Equal(["Film"], Names(Row(await _client.GetContinueWatching())));
		Assert.Contains("found by its cards", Line("Continue watching"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task ACardThatIsntAVideo_InTheRow_IsLeftOut_AndTheLogSaysWhy()
	{
		Home(("cw", Watching(
			Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800),
			Card("audiobook-local-ab", "audiobook", "A Book", "next_in_series"),
			Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800))));

		Assert.Equal(["Film"], Names(Row(await _client.GetContinueWatching())));
		Assert.Contains("1 shown (1 in progress, 0 up next), 2 left out (1 not a video, 1 repeated)", Line("Continue watching"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Separate_SilosNextUpRow_IsNextUp_AndNoTitleIsInBothRows()
	{
		// a profile whose Next Up mode is separate: Silo lists a next_up row of its own after Continue Watching
		Home(
			("cw", Watching(
				Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800),
				Card("episode-tvdb-1-2-3", "episode", "E3", "in_progress", position: 600, series: "series-tvdb-1"))),
			("system-next-up", Sec("system-next-up", "next_up", "home.section.nextUp",
				Card("episode-tvdb-1-2-4", "episode", "E4", "next_up", series: "series-tvdb-1"),
				Card("episode-tvdb-3-1-1", "episode", "E1", "next_up", series: "series-tvdb-3"),
				Card("movie-tmdb-603", "movie", "Film", "next_up"))));

		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task; // Home asks both at once: one read of each section
		var continuing = _client.GetContinueWatching();
		var nextUp = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();

		var row = Row(await continuing);
		Assert.Equal(["Film", "E3"], Names(row));
		Assert.Equal(["E4", "E1"], Names((await nextUp)!.Items!)); // the film Continue watching shows: left out here
		// and Home's row leaves out the show Continue watching has (E4's): no title in both rows. 1.12.3 (the review's Major): the line says
		// what Home shows, E4 counted as left out
		Assert.Equal(["E1"], Names(ContinueWatchingRules.NextUpWithout((await nextUp)!.Items!, row)));
		Assert.Contains("1 shown (0 in progress, 1 up next), 2 left out (1 in Continue watching, 1 a show in Continue watching)", Line("Next up"), StringComparison.Ordinal);
		Assert.Single(_silo.Paths, x => x.Contains("/home/sections/system-next-up/items", StringComparison.Ordinal));
	}

	// ---- 1.12.3, the review's Major: a next episode marked watched (a show watched again) ----

	[Fact]
	public async Task Combined_ANextEpisodeMarkedWatched_IsInNextUp_AndTheLinesCountWhatHomeShows()
	{
		// a show watched again: its next episode was watched before, so Silo's next_up card is marked watched with no resume point. a271d1a4's
		// row took it out as watched while the line counted it shown; 1.12.3 kept it in Continue watching; 1.23.3: it is Next up's, as in
		// the separate mode (below), where no watched filter applies
		Home(("cw", Watching(
			Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800),
			Card("episode-tvdb-1-2-4", "episode", "E4", "next_up", played: true, series: "series-tvdb-1"),
			Card("episode-tvdb-3-4-1", "episode", "E1", "next_up", series: "series-tvdb-3"))));

		var row = Row(await _client.GetContinueWatching());
		var shown = ContinueWatchingRules.NextUpWithout((await _client.GetNextUp())!.Items!, row);

		Assert.Equal(["Film"], Names(row));
		Assert.Equal(["E4", "E1"], Names(shown));
		var watching = Line("Continue watching");
		Assert.Contains("1 shown (1 in progress, 0 up next), 0 left out", watching, StringComparison.Ordinal);
		Assert.Equal(row.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ShownIn(watching));
		var line = Line("Next up");
		Assert.Contains("2 shown (0 in progress, 2 up next), 0 left out", line, StringComparison.Ordinal);
		Assert.Equal(shown.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ShownIn(line));
	}

	[Fact]
	public async Task Separate_ANextEpisodeMarkedWatched_IsInNextUp_AndTheLineCountsWhatHomeShows()
	{
		// Next Up mode separate: Silo's own next_up row, a show watched again among them, and a second episode of a show listed (Home keeps one)
		Home(
			("cw", Watching(Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800))),
			("system-next-up", Sec("system-next-up", "next_up", "home.section.nextUp",
				Card("episode-tvdb-1-2-4", "episode", "E4", "next_up", played: true, series: "series-tvdb-1"),
				Card("episode-tvdb-3-1-1", "episode", "E1", "next_up", series: "series-tvdb-3"),
				Card("episode-tvdb-3-1-2", "episode", "E2", "next_up", series: "series-tvdb-3"))));

		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task;
		var continuing = _client.GetContinueWatching();
		var nextUp = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();

		var shown = ContinueWatchingRules.NextUpWithout((await nextUp)!.Items!, Row(await continuing));
		Assert.Equal(["E4", "E1"], Names(shown));
		var line = Line("Next up");
		Assert.Contains("2 shown (0 in progress, 2 up next), 1 left out (1 a show listed already)", line, StringComparison.Ordinal);
		Assert.Equal(shown.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ShownIn(line));
	}

	[Fact]
	public async Task NoContinueSectionListed_IsTwoEmptyRows_AndTheLogSaysSo()
	{
		// Continue Watching off on this profile's Home, or nothing in it: Silo lists no such row
		Home(("ra", Sec("ra", "recently_added", null)));

		Assert.Empty((await _client.GetContinueWatching())!.Items!);
		Assert.Empty((await _client.GetNextUp())!.Items!);
		Assert.Contains("Silo's row not listed", Line("Continue watching"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task A429_OnTheSections_IsLoggedAsAWarning_AndTheRowsFail()
	{
		_silo.Answer = (_, path, _) => path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal)
			? new(429, "{}", TimeSpan.FromSeconds(60))
			: new(404, "{}");

		Assert.Null(await _client.GetContinueWatching());
		Assert.Contains(_log.Entries, x => x.Level == LogLevel.Warning && x.Message.Contains("Continue watching failed", StringComparison.Ordinal));
	}

	[Fact]
	public async Task TheNextUpRowFailing_KeepsItsSavedCards_AndContinueWatchingStillShows()
	{
		Home(("cw", Watching(Card("movie-tmdb-603", "movie", "Film", "in_progress", position: 1800))),
			("system-next-up", Sec("system-next-up", "next_up", "home.section.nextUp", Card("episode-tvdb-3-1-1", "episode", "E1", "next_up", series: "series-tvdb-3"))));
		var answer = _silo.Answer;
		_silo.Answer = (m, p, b) => p.StartsWith("/api/v2/home/sections/system-next-up/items", StringComparison.Ordinal) ? new(500, "{}") : answer(m, p, b);

		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task;
		var continuing = _client.GetContinueWatching();
		var nextUp = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();

		Assert.Equal(["Film"], Names((await continuing)!.Items!));
		Assert.Null(await nextUp); // null: Home keeps the row's saved cards
		Assert.Contains("not read", Line("Next up"), StringComparison.Ordinal);
	}
	[Fact]
	public void Editorial_ANextEpisodeInContinueWatching_IsANextEpisode_NotInProgress()
	{
		// Editorial's "Continue watching" list beside the hero: Silo's row holds next episodes too, which have nothing to resume
		var next = BaseItemViewModel.FromDto(new BaseItemDto { Id = Guid.NewGuid(), Name = "E4", Type = BaseItemDto_Type.Episode, SeriesName = "A Show", RunTimeTicks = TimeSpan.FromMinutes(45).Ticks, UserData = new UserItemDataDto { PlaybackPositionTicks = 0 } });
		var going = BaseItemViewModel.FromDto(new BaseItemDto { Id = Guid.NewGuid(), Name = "Film", Type = BaseItemDto_Type.Movie, RunTimeTicks = TimeSpan.FromMinutes(90).Ticks, UserData = new UserItemDataDto { PlaybackPositionTicks = TimeSpan.FromMinutes(30).Ticks, PlayedPercentage = 33 } });

		var entries = EditorialHome.UpNext([next, going], [], null);

		Assert.False(entries[0].IsResume);
		Assert.Contains("Next episode", entries[0].Detail, StringComparison.Ordinal);
		Assert.EndsWith("next episode", entries[0].Name, StringComparison.Ordinal);
		Assert.True(entries[1].IsResume);
	}
}
