using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S4): Home's rows, the user-data writes, the collections list and Home's hides on Silo's own API (SiloClient.Home.cs),
/// against answers shaped as the QA server's (8290, 2026-12-01). S1's session and S2's mappers are stood in for by
/// <see cref="FakeHomeSession"/>: it records each request and answers as scripted, counts in the account's budget and holds it after a 429,
/// as S1's session does; its mapper keeps only what these tests look at.
/// </summary>
[Collection(CollectionNamesSerial.Name)] // the collections list is remembered for tidy names (CollectionNames), as JellyfinClient's is
public sealed class SiloHomeTests
{
	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloHomeTests()
	{
		_client = new SiloClient(_log) { HomeSessionForTests = _silo, HomeTime = new FixedClock(new DateTimeOffset(2026, 12, 2, 8, 0, 0, 123, TimeSpan.Zero)) };
		_client.RewatchSettings = Moq.Mock.Of<Settings.ISettings>(x => x.LeaveOutRewatching == true); // Silo's own rows and what they cost; a rewatch's reads: SiloRewatchTests
	}

	private sealed class FixedClock(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	// ---- the QA server's shapes ----

	private const string CwSection = "154015615873494125";

	private static Dictionary<string, object?> Card(string contentId, string type, string title, string? source = null, double? position = null, string? series = null,
		string? updated = null, bool played = false, string? play = null)
	{
		var card = new Dictionary<string, object?>
		{
			["content_id"] = contentId,
			["play_content_id"] = play ?? contentId,
			["type"] = type,
			["title"] = title,
			["genres"] = Array.Empty<string>(),
			["keywords"] = Array.Empty<string>(),
			["status"] = "matched",
			["poster_url"] = "/api/v2/artwork/tmdb/movies/1/poster/w500.ab.webp?exp=1796270400&sig=SIGNED",
			["user_state"] = new Dictionary<string, object?> { ["played"] = played, ["is_favorite"] = false, ["in_watchlist"] = false, ["not_interested"] = false },
		};
		if (source is not null)
		{
			card["item_source"] = source;
		}

		if (position is { } p)
		{
			card["position_seconds"] = p;
			card["duration_seconds"] = 90;
			card["progress_updated_at"] = updated ?? "2026-12-02T07:31:04.000Z";
		}

		if (series is not null)
		{
			card["series_id"] = series;
			card["series_title"] = "The Twilight Zone";
			card["season_number"] = 1;
			card["episode_number"] = 1;
		}

		return card;
	}

	private static string Json(object value) => JsonSerializer.Serialize(value);

	private static string Section(params Dictionary<string, object?>[] cards) => Json(new Dictionary<string, object?>
	{
		["id"] = CwSection, ["section_type"] = "continue_watching", ["title"] = "Continue Watching", ["featured"] = false, ["item_limit"] = 100,
		["total_count"] = cards.Length, ["is_custom"] = false, ["customized"] = false, ["items"] = cards,
	});

	private static string Sections(bool withContinue = true) => Json(new
	{
		sections = (object[])[
			.. withContinue ? new object[] { new { id = CwSection, section_type = "continue_watching", title = "Continue Watching", title_key = SiloClient.ContinueWatchingKey, items = new[] { Card("movie-tmdb-10378", "movie", "Big Buck Bunny", "in_progress", 6) } } } : [],
			new { id = "154015615873625197", section_type = "recently_added", title = "Recently Added Movies", items = new[] { Card("movie-tmdb-603", "movie", "The Matrix") } },
		],
	});

	private static readonly Dictionary<string, object?> Bunny = Card("movie-tmdb-10378", "movie", "Big Buck Bunny", "in_progress", 6);
	private static readonly Dictionary<string, object?> ZoneE1 = Card("episode-tvdb-73587-1-1", "episode", "Where Is Everybody?", "in_progress", 3.5, "series-tvdb-73587", "2026-12-02T07:30:51.000Z");
	private static readonly Dictionary<string, object?> NextE2 = Card("episode-tvdb-405920-1-2", "episode", "Episode Two", "next_up", series: "series-tvdb-405920");

	private static Guid ItemId(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	/// <summary>The home answers: the sections list, the Continue Watching section's cards.</summary>
	private void Home(string section, bool withContinue = true) => _silo.Answer = (method, path, _) =>
		path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal) ? new(200, Sections(withContinue))
		: path.StartsWith($"/api/v2/home/sections/{CwSection}/items", StringComparison.Ordinal) ? new(200, section)
		: new(204);

	private static List<string?> Names(BaseItemDtoQueryResult? result) => [.. (result?.Items ?? []).Select(x => x.Name)];

	// ---- Continue watching and Next up ----

	[Fact]
	public async Task WithNoNextUpRowOfSilos_ItsRowsNextEpisodesAreNextUp_AndContinueWatchingKeepsTheTitlesUnderWay_InItsOrder()
	{
		// Silo's default Next Up mode (combined) puts next episodes in its Continue Watching row. 1.12.3 ("Match Silo") showed the row as it
		// is, so Next up was always empty on such a profile; 1.23.3: its next episodes are Home's Next up, from the same one read
		Home(Section(Bunny, NextE2, ZoneE1));
		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task; // Home asks both before Silo answers

		var continuing = _client.GetContinueWatching();
		var nextUp = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();

		Assert.Equal(["Big Buck Bunny", "Where Is Everybody?"], Names(await continuing));
		Assert.Equal(["Episode Two"], Names(await nextUp)); // no Next Up row listed: the row's next episode
		// asked together: one read of the section, after the list that found it
		Assert.Equal(["GET /api/v2/home/sections?image_size=small&item_limit=1", $"GET /api/v2/home/sections/{CwSection}/items?image_size=medium&backdrop_width=1920&item_limit=100"], _silo.Paths);
	}

	[Fact]
	public async Task TheSections_AreListedAtEveryRead_SoANextUpModeChangedMeanwhileShows_AndASectionGoneIsAnEmptyRow()
	{
		Home(Section(Bunny, NextE2));
		Assert.Equal(["Big Buck Bunny"], Names(await _client.GetContinueWatching()));
		Assert.Equal(["Episode Two"], Names(await _client.GetNextUp())); // 1.23.3: no Next Up row of Silo's: the row's next episode

		// the profile's Next Up mode set to separate on Silo's page while Nixie runs: Silo lists its own Next Up row, and its Continue
		// Watching row has the titles under way only
		_silo.Answer = (_, path, _) => path switch
		{
			_ when path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal) => new(200, Json(new
			{
				sections = new object[]
				{
					new { id = CwSection, section_type = "continue_watching", title = "Continue Watching", title_key = SiloClient.ContinueWatchingKey, items = new[] { Bunny } },
					new { id = "system-next-up", section_type = "next_up", title = "Next Up", title_key = "home.section.nextUp", items = new[] { NextE2 } },
				},
			})),
			_ when path.StartsWith($"/api/v2/home/sections/{CwSection}/items", StringComparison.Ordinal) => new(200, Section(Bunny)),
			_ when path.StartsWith("/api/v2/home/sections/system-next-up/items", StringComparison.Ordinal) => new(200, Section(NextE2)),
			_ => new(404, Problem("not_found")),
		};
		_silo.Sent.Clear();
		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task;
		var continuing = _client.GetContinueWatching();
		var nextUp = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();

		Assert.Equal(["Big Buck Bunny"], Names(await continuing));
		Assert.Equal(["Episode Two"], Names(await nextUp));
		Assert.Equal(["/api/v2/home/sections", $"/api/v2/home/sections/{CwSection}/items", "/api/v2/home/sections/system-next-up/items"], _silo.Sent.Select(x => x.Path[..x.Path.IndexOf('?')]));

		// a section listed, then gone at its read (the profile's Home laid out again meanwhile): an empty row this time, not a failure
		var answer = _silo.Answer;
		_silo.Answer = (m, p, b) => p.StartsWith($"/api/v2/home/sections/{CwSection}/items", StringComparison.Ordinal) ? new(404, Problem("not_found")) : answer(m, p, b);
		Assert.Empty((await _client.GetContinueWatching())!.Items!);
	}

	[Fact]
	public async Task AnotherSignIn_FindsItsOwnSection_AndAsksItemLimitAgain()
	{
		Home(Section(Bunny));
		var answer = _silo.Answer;
		_silo.Answer = (m, p, b) => p.Contains("item_limit=", StringComparison.Ordinal) && _client.UserId == Guid.Empty ? new(422, Problem("validation_failed")) : answer(m, p, b);
		await _client.GetContinueWatching(); // the first sign-in: its server refuses item_limit, its section found
		_silo.Sent.Clear();

		await _client.Initialize("http://127.0.0.1:8290", new AuthenticationResult { User = new UserDto { Id = Guid.NewGuid() } }); // another profile
		await _client.GetContinueWatching();

		Assert.Equal(["/api/v2/home/sections?image_size=small&item_limit=1", $"/api/v2/home/sections/{CwSection}/items?image_size=medium&backdrop_width=1920&item_limit=100"],
			_silo.Sent.Select(x => x.Path));
	}

	[Fact]
	public async Task NoContinueSection_IsTwoEmptyRows_NotAFailure()
	{
		Home(Section(), withContinue: false);

		var continuing = await _client.GetContinueWatching();
		var nextUp = await _client.GetNextUp();

		Assert.NotNull(continuing);
		Assert.Empty(continuing.Items!);
		Assert.NotNull(nextUp);
		Assert.Empty(nextUp.Items!);
	}

	[Fact]
	public async Task EachRow_HasItsOwnMost_SoANextEpisodeTakesNoneOfContinueWatchingsPlaces()
	{
		var cards = Enumerable.Range(1, 40).Select(i => Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5))
			.Concat(Enumerable.Range(1, 40).Select(i => Card($"episode-tvdb-7{i:000}-1-1", "episode", $"Episode {i}", "next_up", series: $"series-tvdb-7{i:000}"))).ToArray();
		Home(Section(cards));
		Assert.Equal(40, (await _client.GetContinueWatching())!.Items!.Count); // as Silo's row is (1.12.2 kept 12 of it), less its next episodes
		Assert.Equal(40, (await _client.GetNextUp())!.Items!.Count);

		// 1.23.3: 80 under way after 40 next episodes: all 80 show (1.12.3's one row of 100 cut 20 of them "past the row's most")
		Home(Section([.. cards, .. Enumerable.Range(41, 40).Select(i => Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5))]));
		Assert.Equal(80, (await _client.GetContinueWatching())!.Items!.Count);
		Assert.Equal(40, (await _client.GetNextUp())!.Items!.Count);
		Assert.Contains("80 shown (80 in progress, 0 up next), 0 left out", RowLine("Continue watching"), StringComparison.Ordinal);

		// and each row stops at its own most: 110 under way and 105 next episodes are 100 of each, the rest counted
		Home(Section([
			.. Enumerable.Range(1, 110).Select(i => Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5)),
			.. Enumerable.Range(1, 105).Select(i => Card($"episode-tvdb-7{i:000}-1-1", "episode", $"Episode {i}", "next_up", series: $"series-tvdb-7{i:000}"))]));
		Assert.Equal(SiloClient.SectionCards, (await _client.GetContinueWatching())!.Items!.Count);
		Assert.Equal(SiloClient.SectionCards, (await _client.GetNextUp())!.Items!.Count);
		Assert.Contains("100 shown (100 in progress, 0 up next), 10 left out (10 past the row's most)", RowLine("Continue watching"), StringComparison.Ordinal);
		Assert.Contains("100 shown (0 in progress, 100 up next), 5 left out (5 past the row's most)", RowLine("Next up"), StringComparison.Ordinal);
	}

	// a row's line at the log's normal level, of the last read (each read writes one per row)
	private string RowLine(string row) =>
		Assert.IsType<string>(_log.Entries.LastOrDefault(x => x.Level == LogLevel.Information && x.Message.StartsWith($"[silo] Home: {row}: ", StringComparison.Ordinal)).Message);

	// ---- 1.23.3: a profile whose next episodes are in Silo's Continue Watching row (no Next Up row listed) ----

	[Fact]
	public async Task TheNextUpLine_SaysItsCardsCameFromContinueWatchingsRow_CountsOnly()
	{
		Home(Section(Bunny, NextE2, ZoneE1));

		await _client.GetNextUp();

		var nextUp = RowLine("Next up");
		Assert.Contains("Silo's row not listed, its cards taken from Continue watching's row (Silo lists no separate one); 1 shown (0 in progress, 1 up next), 0 left out", nextUp, StringComparison.Ordinal);
		Assert.Contains("found by its title key; 2 shown (2 in progress, 0 up next), 0 left out", RowLine("Continue watching"), StringComparison.Ordinal);
		// one line a row, and no name, id or address in either
		Assert.Equal(2, _log.Entries.Count(x => x.Message.StartsWith("[silo] Home: ", StringComparison.Ordinal) && x.Message.Contains("Silo's row", StringComparison.Ordinal)));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("Episode Two", StringComparison.Ordinal) || x.Message.Contains("tvdb", StringComparison.Ordinal) || x.Message.Contains("http", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ARowOfTitlesUnderWayOnly_LeavesNextUpEmpty_AndTheLineSaysNoneShown()
	{
		Home(Section(Bunny, ZoneE1));

		Assert.Equal(["Big Buck Bunny", "Where Is Everybody?"], Names(await _client.GetContinueWatching()));
		var nextUp = await _client.GetNextUp();

		Assert.NotNull(nextUp); // read, and empty: Drive-in's sign may say "Nothing up next"
		Assert.Empty(nextUp.Items!);
		Assert.Contains("taken from Continue watching's row (Silo lists no separate one); 0 shown (0 in progress, 0 up next), 0 left out", RowLine("Next up"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task AShowUnderWay_WhoseNextEpisodeTheRowHoldsToo_IsOnceOnHome_AndTheLineCountsItLeftOut()
	{
		// the show's next episode comes first in Silo's row, its episode under way after it
		var zoneNext = Card("episode-tvdb-73587-1-2", "episode", "The Show's Next", "next_up", series: "series-tvdb-73587");
		Home(Section(zoneNext, NextE2, ZoneE1));

		var continuing = (await _client.GetContinueWatching())!.Items!;
		var nextUp = (await _client.GetNextUp())!.Items!;

		Assert.Equal(["Where Is Everybody?"], continuing.Select(x => x.Name));
		Assert.Equal(["The Show's Next", "Episode Two"], nextUp.Select(x => x.Name)); // returned (a change of Continue watching can bring it back)
		// Home's own rule leaves out the show Continue watching has: the line counts what Home shows
		Assert.Equal(["Episode Two"], ContinueWatchingRules.NextUpWithout(nextUp, continuing).Select(x => x.Name));
		Assert.Contains("1 shown (0 in progress, 1 up next), 1 left out (1 a show in Continue watching)", RowLine("Next up"), StringComparison.Ordinal);
	}

	[Fact]
	public async Task ACardWithNoItemSource_IsANextEpisode_WhenItHasNoPosition()
	{
		// an older Silo names no item_source: a card with a position is under way, one with none a next episode
		Home(Section(Card("movie-tmdb-10378", "movie", "Big Buck Bunny", position: 6), Card("episode-tvdb-405920-1-2", "episode", "Episode Two", series: "series-tvdb-405920")));

		Assert.Equal(["Big Buck Bunny"], Names(await _client.GetContinueWatching()));
		Assert.Equal(["Episode Two"], Names(await _client.GetNextUp()));
	}

	[Fact]
	public async Task TheRowsReadFailing_LeavesBothRowsUnread_SoHomeKeepsItsSavedNextUpToo()
	{
		Home(Section(Bunny, NextE2));
		var answer = _silo.Answer;
		_silo.Answer = (m, p, b) => p.StartsWith($"/api/v2/home/sections/{CwSection}/items", StringComparison.Ordinal) ? new(500, Problem("internal")) : answer(m, p, b);

		Assert.Null(await _client.GetContinueWatching());
		Assert.Null(await _client.GetNextUp()); // never an empty Next up over a read that failed
	}

	[Fact]
	public async Task AServerThatRefusesItemLimit_IsAskedWithoutIt_FromThenOn()
	{
		Home(Section(Bunny));
		var answer = _silo.Answer;
		_silo.Answer = (m, p, b) => p.Contains("item_limit=", StringComparison.Ordinal) ? new(422, Problem("validation_failed")) : answer(m, p, b);

		Assert.Equal(["Big Buck Bunny"], Names(await _client.GetContinueWatching()));
		Assert.Equal(["/api/v2/home/sections?image_size=small&item_limit=1", "/api/v2/home/sections?image_size=small",
			$"/api/v2/home/sections/{CwSection}/items?image_size=medium&backdrop_width=1920"], _silo.Sent.Select(x => x.Path));
	}

	[Fact]
	public async Task AServerWithNoHomeSections_ListsContinueWatching_FromItsProgress()
	{
		_silo.Answer = (method, path, _) => path switch
		{
			_ when path.StartsWith("/api/v2/home/", StringComparison.Ordinal) => new(404, Problem("not_found")),
			_ when path.StartsWith("/api/v2/progress?status=in_progress", StringComparison.Ordinal) => new(200, Json(new
			{
				items = new object[]
				{
					new { media_item_id = "movie-tmdb-10378", position_seconds = 6, duration_seconds = 90, completed = false, updated_at = "2026-12-02T07:31:04.000Z" },
					new { media_item_id = "movie-tmdb-404", position_seconds = 6, duration_seconds = 90, completed = false, updated_at = "2026-12-02T07:31:00.000Z" },
				},
				page = new { has_more = false },
			})),
			_ when path.StartsWith("/api/v2/catalog/items/movie-tmdb-10378?", StringComparison.Ordinal) => new(200, Json(Bunny)),
			_ => new(404, Problem("not_found")),
		};

		Assert.Equal(["Big Buck Bunny"], Names(await _client.GetContinueWatching())); // a title gone since is left out
		Assert.Empty((await _client.GetNextUp())!.Items!);
	}

	[Fact]
	public async Task AFailedRead_IsNull_SoHomeKeepsItsSavedCards()
	{
		_silo.Answer = (_, _, _) => new(500, Problem("internal"));

		Assert.Null(await _client.GetContinueWatching());
		Assert.Null(await _client.GetNextUp());
		Assert.Null(await _client.GetLatestItems(Library()));
	}

	[Fact]
	public async Task AWriteSinceARead_IsNotAnsweredByThatRead()
	{
		Home(Section(Bunny));
		await _client.GetContinueWatching(); // the section is known
		var held = new TaskCompletionSource();
		_silo.Hold = held.Task;
		var before = _client.GetContinueWatching(); // asked, not answered
		_silo.Hold = null;

		await _client.SetIsFavorite(Dto("movie-tmdb-10378"), true);
		var after = _client.GetContinueWatching();
		held.SetResult();
		await Task.WhenAll(before, after);

		// the first read, the one asked before the write, and one of its own after it (not the one before's answer)
		Assert.Equal(3, _silo.Sent.Count(x => x.Path.Contains($"/sections/{CwSection}/items", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task ASectionWithMore_IsPagedOn_UntilTheRowHoldsSilosRow()
	{
		// the review's Minor 5: a section with more than its first read (has_more) is paged on; 1.12.3: into the one row, in Silo's order
		var underWay = Enumerable.Range(1, 20).Select(i => Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5)).ToArray();
		var first = JsonSerializer.Deserialize<Dictionary<string, object?>>(Section(underWay))!;
		first["has_more"] = true;
		var more = Enumerable.Range(1, 30).Select(i => Card($"episode-tvdb-7{i:000}-1-2", "episode", $"Episode {i}", "next_up", series: $"series-tvdb-7{i:000}")).ToArray();
		_silo.Answer = (_, path, _) => path switch
		{
			_ when path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal) => new(200, Sections()),
			_ when path.StartsWith($"/api/v2/home/sections/{CwSection}/items", StringComparison.Ordinal) => new(200, Json(first)),
			_ when path.Contains("&seek=20", StringComparison.Ordinal) => new(200, Json(new { window_cursor = "w", total = 0, total_exact = false, items = more[..10], page = new { has_more = true, next_cursor = "c2" } })),
			_ when path.Contains("&cursor=c2", StringComparison.Ordinal) => new(200, Json(new { window_cursor = "w", total = 0, total_exact = false, items = more[10..], page = new { has_more = false } })),
			_ => new(404, Problem("not_found")),
		};

		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task; // Home asks both rows before Silo answers: one read
		var continuing = _client.GetContinueWatching();
		var asking = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();
		var nextUp = await asking;

		// 1.23.3: the pages' next episodes are Next up (Silo lists no Next Up row), the first read's 20 under way Continue watching
		var row = (await continuing)!.Items!;
		Assert.Equal(20, row.Count);
		Assert.Equal(("Film 1", "Film 20"), (row[0].Name, row[19].Name));
		Assert.Equal(30, nextUp!.Items!.Count);
		Assert.Equal(("Episode 1", "Episode 30"), (nextUp.Items[0].Name, nextUp.Items[29].Name));
		var pages = _silo.Paths.Where(x => x.Contains("source=section", StringComparison.Ordinal)).ToList();
		Assert.Equal(2, pages.Count);
		Assert.Contains($"/api/v2/catalog?source=section&scope=home&section_id={CwSection}&limit=100&skip_total=true&image_size=medium&backdrop_width=1920&seek=20", pages[0], StringComparison.Ordinal);
		Assert.EndsWith("&cursor=c2", pages[1], StringComparison.Ordinal);
	}

	[Fact]
	public async Task ASectionWithMore_WhoseRowIsFull_IsNotPagedOn()
	{
		var cards = Enumerable.Range(1, SiloClient.SectionCards).Select(i => Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5)).ToArray();
		var first = JsonSerializer.Deserialize<Dictionary<string, object?>>(Section(cards))!;
		first["has_more"] = true;
		Home(Json(first));

		Assert.Equal(SiloClient.SectionCards, (await _client.GetContinueWatching())!.Items!.Count);
		Assert.DoesNotContain(_silo.Paths, x => x.Contains("source=section", StringComparison.Ordinal));
	}

	/// <summary>
	/// 1.12.3 (has_more): the section and its catalog pages as the QA server answers them (2026-12-08). The section's own item_limit (a
	/// setting) caps its cards and total_count and sends no has_more; the request's item_limit only lowers it, and has_more says it did;
	/// the catalog's source=section pages go past the own limit.
	/// </summary>
	private void QaSection(Dictionary<string, object?>[] all, int own) => _silo.Answer = (_, path, _) =>
	{
		if (path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal))
		{
			return new(200, Sections());
		}

		if (path.StartsWith($"/api/v2/home/sections/{CwSection}/items", StringComparison.Ordinal))
		{
			var most = Math.Min(own, Query(path, "item_limit") ?? own);
			var shown = all.Take(most).ToArray();
			var total = Math.Min(all.Length, own);
			var body = JsonSerializer.Deserialize<Dictionary<string, object?>>(Section(shown))!;
			body["item_limit"] = most;
			body["total_count"] = total;
			if (total > shown.Length)
			{
				body["has_more"] = true;
			}

			return new(200, Json(body));
		}

		if (path.StartsWith($"/api/v2/catalog?source=section&scope=home&section_id={CwSection}&", StringComparison.Ordinal))
		{
			var start = Query(path, "seek") ?? Query(path, "cursor") ?? 0;
			var limit = Query(path, "limit") ?? 50;
			var more = start + limit < all.Length;
			return new(200, Json(new
			{
				window_cursor = "w", total = 0, total_exact = false, items = all.Skip(start).Take(limit).ToArray(),
				page = more ? (object)new { has_more = true, next_cursor = (start + limit).ToString(CultureInfo.InvariantCulture) } : new { has_more = false },
			}));
		}

		return new(404, Problem("not_found"));
	};

	private static int? Query(string path, string name) =>
		System.Text.RegularExpressions.Regex.Match(path, $"[?&]{name}=(\\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

	[Fact]
	public async Task ASectionCutAtItsOwnLimit_IsReadOn_SoTheRowHoldsSilosWholeRow()
	{
		// 1.12.3 (has_more): the owner's Silo sets Continue watching's own limit at 20, so its read sends 20 cards, item_limit 20,
		// total_count 20 and no has_more. Read on only on has_more, Home showed those 20 and stopped (Google TV's 34 to 20). 1.12.5 (the
		// merge with the 1.12.3 hotfix's "Match Silo"): the one row reads on past the own limit, all 64 in Silo's order, and no Next up
		// (Silo lists no Next Up row of its own)
		var started = Enumerable.Range(1, 34).Select(i => i % 2 == 0
			? Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5)
			: Card($"episode-tvdb-6{i:000}-1-1", "episode", $"Started {i}", "in_progress", 5, $"series-tvdb-6{i:000}"));
		var nextEpisodes = Enumerable.Range(1, 30).Select(i => Card($"episode-tvdb-7{i:000}-1-2", "episode", $"Next {i}", "next_up", series: $"series-tvdb-7{i:000}"));
		QaSection([.. started, .. nextEpisodes], own: 20);

		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task; // Home asks both rows before Silo answers: one read
		var continuing = _client.GetContinueWatching();
		var asking = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();
		var nextUp = await asking;

		// 1.23.3: all 64 still read; the 34 under way are Continue watching and the 30 next episodes Next up, each in Silo's order
		var row = Names(await continuing);
		Assert.Equal(34, row.Count);
		Assert.Equal(("Started 1", "Film 20", "Film 34"), (row[0], row[19], row[33]));
		var next = Names(nextUp);
		Assert.Equal(30, next.Count);
		Assert.Equal(("Next 1", "Next 30"), (next[0], next[29]));
		// the section once (item_limit=100, answered 20), then the catalog from where its 20 ended: one page holds the rest
		Assert.Single(_silo.Paths, x => x.Contains($"/home/sections/{CwSection}/items", StringComparison.Ordinal) && x.EndsWith("&item_limit=100", StringComparison.Ordinal));
		Assert.EndsWith("&seek=20", Assert.Single(_silo.Paths, x => x.Contains("source=section", StringComparison.Ordinal)), StringComparison.Ordinal);
	}

	// ---- 1.23.4 (the 1.23.3 review's m7): how many requests a combined row costs when it has few titles under way and very many next episodes ----

	// a profile whose Next Up mode is combined (no Next Up row listed): `underWay` titles under way, then `next` next episodes, one a show
	private void FewUnderWayAndManyNext(int underWay, int next) => QaSection([
		.. Enumerable.Range(1, underWay).Select(i => Card($"movie-tmdb-{i}", "movie", $"Film {i}", "in_progress", 5)),
		.. Enumerable.Range(1, next).Select(i => Card($"episode-tvdb-{70000 + i}-1-2", "episode", $"Next {i}", "next_up", series: $"series-tvdb-{70000 + i}"))], own: SiloClient.SectionCards);

	// Home asks both rows before Silo answers: one read
	private async Task<(int Continuing, int NextUp)> BothRows()
	{
		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task;
		var continuing = _client.GetContinueWatching();
		var asking = _client.GetNextUp();
		_silo.Hold = null;
		answering.SetResult();
		return ((await continuing)!.Items!.Count, (await asking)!.Items!.Count);
	}

	private int PagesAsked => _silo.Paths.Count(x => x.Contains("source=section", StringComparison.Ordinal));

	[Theory]
	[InlineData(3, 10_000)]
	[InlineData(0, 10_000)]
	[InlineData(1, 601)]
	public async Task ACombinedRowOfFewUnderWayAndVeryManyNextEpisodes_CostsItsFivePagesMoreAtMost(int underWay, int next)
	{
		// Continue watching never fills (few titles under way), so nothing but the pages' most ends the reading: Next up is full after the
		// first page, and Silo still says there is more after every one
		FewUnderWayAndManyNext(underWay, next);

		var (continuing, nextUp) = await BothRows();

		Assert.Equal((underWay, SiloClient.SectionCards), (continuing, nextUp));
		Assert.Equal(SiloClient.SectionPagesMost, PagesAsked); // by request count: no more, however many Silo holds
		Assert.Equal(2 + SiloClient.SectionPagesMost, _silo.Sent.Count); // the list, the section, its pages: nothing else
		Assert.Equal(_silo.Sent.Count, _silo.Budget.ThisHour); // each counted in the hour's reads
		var read = (1 + SiloClient.SectionPagesMost) * SiloClient.SectionCards - underWay; // the next episodes read, of which the row keeps its most
		Assert.Contains($"{SiloClient.SectionCards} shown (0 in progress, {SiloClient.SectionCards} up next), {read - SiloClient.SectionCards} left out ({read - SiloClient.SectionCards} past the row's most)",
			RowLine("Next up"), StringComparison.Ordinal);

		// asked again (the next Home load): the same most again, never the pages where the last read stopped
		_silo.Sent.Clear();
		Assert.Equal((underWay, SiloClient.SectionCards), await BothRows());
		Assert.Equal(SiloClient.SectionPagesMost, PagesAsked);
		Assert.Equal(2 + SiloClient.SectionPagesMost, _silo.Sent.Count);
	}

	[Fact]
	public async Task ACombinedRowOfVeryManyNextEpisodes_AsksForNoPageOnceTheHoursReadsAreSpent_AndShowsWhatItsOneReadGave()
	{
		FewUnderWayAndManyNext(3, 10_000);
		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			_silo.Budget.Count();
		}

		var (continuing, nextUp) = await BothRows();

		Assert.Equal(0, PagesAsked); // a page is what Home can do without
		Assert.Equal(2, _silo.Sent.Count); // the list and the section: the rows are still read
		Assert.Equal((3, SiloClient.SectionCards - 3), (continuing, nextUp));
	}

	[Fact]
	public async Task ACombinedRowOfVeryManyNextEpisodes_StopsPagingWhenTheHoursReadsRunOutOnTheWay()
	{
		FewUnderWayAndManyNext(3, 10_000);
		for (var i = 0; i < SiloBudget.HourlyMost - 4; i++)
		{
			_silo.Budget.Count();
		}

		var (continuing, nextUp) = await BothRows();

		Assert.Equal(2, PagesAsked); // the list, the section and two pages spend the four reads left: the third page isn't asked
		Assert.Equal(4, _silo.Sent.Count);
		Assert.Equal(SiloBudget.HourlyMost, _silo.Budget.ThisHour);
		Assert.Equal((3, SiloClient.SectionCards), (continuing, nextUp)); // what was read before stands
	}

	[Fact]
	public async Task OnceTheHoursReadsAreSpent_WhatAPageCanDoWithout_IsntAsked_ButTheRowsAre()
	{
		// the review's Minor 6: as S2's reads: pages first
		Home(Section(Bunny));
		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			_silo.Budget.Count();
		}

		Assert.Equal(["Big Buck Bunny"], Names(await _client.GetContinueWatching())); // the row: still read
		_silo.Sent.Clear();
		SeriesDetail(played: false, inProgress: 0);

		Assert.Null(await _client.GetNextUp(Series())); // a series page's Next up: not asked
		Assert.Null(await _client.GetUserDataAsync(ItemId("movie-tmdb-949"))); // the Journal's read: not asked
		Assert.Empty(_silo.Sent);
	}

	// ---- not sent: its own words (the review's Minor 2) ----

	[Fact]
	public async Task ATitleWithNoSiloId_IsNotSent_AndTheWordsSaySo()
	{
		var trace = AnswerTrace.Begin();
		Assert.Null(await _client.SetIsFavorite(new BaseItemDto { Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), Name = "Heat" }, true));

		Assert.Equal(AnswerWithheld.NotKnown, trace.Withheld);
		Assert.Empty(_silo.Sent);
		var words = ItemUserData.RefusedText("Couldn't add Heat to your favourites", trace);
		Assert.Contains("couldn't find this title on", words, StringComparison.Ordinal);
		Assert.DoesNotContain("connection", words, StringComparison.Ordinal);
	}

	[Fact]
	public async Task NoNativeSession_IsNotSent_AndTheWordsSaySo()
	{
		var trace = AnswerTrace.Begin();
		Assert.Null(await new SiloClient().SetPlayed(Dto("movie-tmdb-949"), true));

		Assert.Equal(AnswerWithheld.SignedOut, trace.Withheld);
		Assert.Contains("isn't signed in to", LoadMessages.NotAsked(AnswerWithheld.SignedOut), StringComparison.Ordinal);
	}

	[Fact]
	public async Task SilosSessionGone_AtTheRequest_IsSignedOut_NotNoAnswer()
	{
		_silo.Answer = (_, _, _) => throw new SiloException(SiloFailure.Refused, 0, code: "no_session"); // S1's SendAsync with no session
		var trace = AnswerTrace.Begin();

		Assert.Null(await _client.SetIsFavorite(Dto("movie-tmdb-949"), true));

		Assert.Equal(AnswerWithheld.SignedOut, trace.Withheld);
		Assert.False(trace.SawNoAnswer);
	}

	[Fact]
	public async Task ALongPause_IsNotSent_AndTheWordsSayToWait()
	{
		_silo.Budget.HoldFor(TimeSpan.FromMinutes(5));
		var trace = AnswerTrace.Begin();

		Assert.False(await _client.SetResumePosition(ItemId("movie-tmdb-949"), 0));

		Assert.Equal(AnswerWithheld.Paused, trace.Withheld);
		Assert.Empty(_silo.Sent);
		Assert.Contains("asked Nixie to wait", LoadMessages.NotAsked(AnswerWithheld.Paused), StringComparison.Ordinal);
		Assert.All(Enum.GetValues<AnswerWithheld>(), why => Assert.DoesNotContain("Jellyfin", LoadMessages.NotAsked(why), StringComparison.OrdinalIgnoreCase));
	}

	// ---- Latest and a series' next episode ----

	private static BaseItemDto Library() => new() { Id = SiloIds.Compat(SiloIdKind.Library, "1"), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	[Fact]
	public async Task Latest_IsTheLibrarysCatalog_ByWhenAdded()
	{
		_silo.Answer = (_, _, _) => new(200, Json(new { window_cursor = "w", total = 0, total_exact = false, items = new[] { Card("movie-tmdb-603", "movie", "The Matrix"), Card("movie-tmdb-604", "movie", "The Matrix Reloaded") } }));

		var latest = await _client.GetLatestItems(Library());

		Assert.Equal(["The Matrix", "The Matrix Reloaded"], latest!.Select(x => x.Name));
		Assert.All(latest!, x => Assert.Equal(Library().Id, x.ParentId));
		Assert.Equal(["GET /api/v2/catalog?library_id=1&sort=-added_at&limit=16&skip_total=true&image_size=medium&backdrop_width=1920"], _silo.Paths);
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m2): New films' See all past the row's 16: the same catalog by when added, in pages of 100 by its cursor, until
	/// the last page; a page that fails ends it with what came before.
	/// </summary>
	[Fact]
	public async Task NewestAll_IsTheLibrarysCatalog_ByWhenAdded_PageByPage()
	{
		_silo.Answer = (_, path, _) => path.Contains("cursor=c3", StringComparison.Ordinal)
			? new(500, Problem("internal"))
			: new(200, Json(new
			{
				window_cursor = "w", total = 0, total_exact = false,
				items = new[] { Card(path.Contains("cursor=c2", StringComparison.Ordinal) ? "movie-tmdb-604" : "movie-tmdb-603", "movie", path.Contains("cursor=c2", StringComparison.Ordinal) ? "The Matrix Reloaded" : "The Matrix") },
				page = new { has_more = true, next_cursor = path.Contains("cursor=c2", StringComparison.Ordinal) ? "c3" : "c2" },
			}));

		var newest = await _client.GetNewestAll(Library());

		Assert.Equal(["The Matrix", "The Matrix Reloaded"], newest!.Select(x => x.Name));
		Assert.Equal(["GET /api/v2/catalog?library_id=1&sort=-added_at&limit=100&skip_total=true&image_size=medium&backdrop_width=1920",
			"GET /api/v2/catalog?library_id=1&sort=-added_at&limit=100&skip_total=true&image_size=medium&backdrop_width=1920&cursor=c2",
			"GET /api/v2/catalog?library_id=1&sort=-added_at&limit=100&skip_total=true&image_size=medium&backdrop_width=1920&cursor=c3"], _silo.Paths);
	}

	private static BaseItemDto Series(string contentId = "series-tvdb-73587") => new() { Id = ItemId(contentId), Name = "The Twilight Zone", Type = BaseItemDto_Type.Series };

	private void SeriesDetail(bool played, int inProgress, string play = "episode-tvdb-73587-1-2") => _silo.Answer = (_, path, _) => path switch
	{
		_ when path.StartsWith("/api/v2/catalog/items/series-tvdb-73587?", StringComparison.Ordinal) => new(200, Json(new Dictionary<string, object?>
		{
			["content_id"] = "series-tvdb-73587", ["play_content_id"] = play, ["type"] = "series", ["title"] = "The Twilight Zone",
			["user_state"] = new { played, is_favorite = false, in_watchlist = false, not_interested = false },
			["user_data"] = new { watched_count = 1, unplayed_count = played ? 0 : 5, in_progress_count = inProgress, played },
		})),
		_ when path.StartsWith($"/api/v2/catalog/items/{play}?", StringComparison.Ordinal) => new(200, Json(Card(play, "episode", "The Lonely", series: "series-tvdb-73587"))),
		_ => new(404, Problem("not_found")),
	};

	[Fact]
	public async Task ASeriesNextUp_IsItsPlayContentId()
	{
		SeriesDetail(played: false, inProgress: 0);

		Assert.Equal(["The Lonely"], Names(await _client.GetNextUp(Series())));
		Assert.Equal(["GET /api/v2/catalog/items/series-tvdb-73587?image_size=small", "GET /api/v2/catalog/items/episode-tvdb-73587-1-2?image_size=medium"], _silo.Paths);
	}

	[Fact]
	public async Task ASeriesNextUp_IsAFreshRead_EveryTime()
	{
		// the review's Minor 4: the page's card (or what an earlier read named) can be older than a play: the series is read each time
		SeriesDetail(played: false, inProgress: 0, play: "episode-tvdb-73587-1-2");
		await _client.GetNextUp(Series());
		SeriesDetail(played: false, inProgress: 0, play: "episode-tvdb-73587-1-3");
		_silo.Sent.Clear();

		Assert.Equal(["The Lonely"], Names(await _client.GetNextUp(Series())));
		Assert.Equal(["GET /api/v2/catalog/items/series-tvdb-73587?image_size=small", "GET /api/v2/catalog/items/episode-tvdb-73587-1-3?image_size=medium"], _silo.Paths);
	}

	[Fact]
	public async Task AShowWatchedToTheEnd_HasNoNextUp_UnlessItsWatchedAgain()
	{
		SeriesDetail(played: true, inProgress: 0);
		Assert.Empty((await _client.GetNextUp(Series()))!.Items!);
		Assert.Single(_silo.Sent);

		SeriesDetail(played: true, inProgress: 1);
		Assert.Equal(["The Lonely"], Names(await _client.GetNextUp(Series())));
	}

	// ---- writes ----

	private static BaseItemDto Dto(string contentId, string type = "movie", long position = 0, bool played = false, bool favorite = false, Guid? series = null, DateTimeOffset? lastPlayed = null) => new()
	{
		Id = type == "season" ? SiloIds.Compat(SiloIdKind.Season, contentId) : ItemId(contentId),
		Name = contentId,
		Type = type switch { "episode" => BaseItemDto_Type.Episode, "series" => BaseItemDto_Type.Series, "season" => BaseItemDto_Type.Season, _ => BaseItemDto_Type.Movie },
		SeriesId = series,
		UserData = new UserItemDataDto { PlaybackPositionTicks = position, Played = played, IsFavorite = favorite, LastPlayedDate = lastPlayed, PlayCount = played ? 1 : 0 },
	};

	[Fact]
	public async Task AFavourite_IsPutOrDeleted_AndTheAnswerIsTheItemWithIt()
	{
		_silo.Answer = (_, _, _) => new(204);
		var heat = Dto("movie-tmdb-949", position: 50_000_000);

		var on = await _client.SetIsFavorite(heat, true);
		var off = await _client.SetIsFavorite(heat, false);

		Assert.Equal(["PUT /api/v2/favorites/movie-tmdb-949", "DELETE /api/v2/favorites/movie-tmdb-949"], _silo.Paths);
		Assert.True(on!.IsFavorite);
		Assert.Equal(50_000_000, on.PlaybackPositionTicks); // the rest as it was
		Assert.False(off!.IsFavorite);
		Assert.NotSame(heat.UserData, on); // never the item's own copy
	}

	[Fact]
	public async Task AWatchedMark_IsPostedOrDeleted_AndClearsTheResumePoint()
	{
		_silo.Answer = (_, _, _) => new(204);
		var episode = Dto("episode-tvdb-73587-1-1", "episode", position: 35_000_000);

		var played = await _client.SetPlayed(episode, true);
		var unplayed = await _client.SetPlayed(episode, false);

		Assert.Equal(["POST /api/v2/watched/episode-tvdb-73587-1-1", "DELETE /api/v2/watched/episode-tvdb-73587-1-1"], _silo.Paths);
		Assert.True(played!.Played);
		Assert.Equal(0, played.PlaybackPositionTicks);
		Assert.Equal(1, played.PlayCount);
		Assert.False(unplayed!.Played);
	}

	[Fact]
	public async Task ASeasonsMark_UsesItsSeasonId_AndCountsNothingLeft()
	{
		_silo.Answer = (_, _, _) => new(204);
		var season = Dto("season-tvdb-73587-1", "season");
		season.RecursiveItemCount = 6;

		Assert.Equal(0, (await _client.SetPlayed(season, true))!.UnplayedItemCount);
		Assert.Equal(6, (await _client.SetPlayed(season, false))!.UnplayedItemCount);
		Assert.Equal(["POST /api/v2/watched/season-tvdb-73587-1", "DELETE /api/v2/watched/season-tvdb-73587-1"], _silo.Paths);
	}

	[Fact]
	public async Task NoResumePoint_IsTheDelete_AndOneIsAPositionInMilliseconds()
	{
		_silo.Answer = (_, path, _) => path == "/api/v2/sync/progress" ? new(200, SyncOk("movie-tmdb-949")) : new(204);
		var heat = ItemId("movie-tmdb-949");

		Assert.True(await _client.SetResumePosition(heat, 0));
		await _client.ResetProgress(heat);
		Assert.True(await _client.SetResumePosition(heat, 77_770_000));

		Assert.Equal(["DELETE /api/v2/progress/movie-tmdb-949/position", "DELETE /api/v2/progress/movie-tmdb-949/position", "POST /api/v2/sync/progress"], _silo.Paths);
		using var body = JsonDocument.Parse(_silo.Sent[2].Body!);
		var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray().ToList());
		Assert.Equal("movie-tmdb-949", item.GetProperty("media_item_id").GetString());
		Assert.Equal(7_777, item.GetProperty("position_ms").GetInt64());
		Assert.Equal(0, item.GetProperty("duration_ms").GetInt64());
		Assert.True(item.GetProperty("force_overwrite").GetBoolean()); // an Undo puts the old point back as it was
		Assert.Equal(["items"], body.RootElement.EnumerateObject().Select(x => x.Name)); // the contract's keys only (S8's fake refuses others)
		// a write made now carries no updated_at: Silo dates it, so a server clock ahead of this PC's can't order it before the removal it undoes
		Assert.Equal(["duration_ms", "force_overwrite", "media_item_id", "position_ms"], item.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal));
	}

	private static string SyncOk(string id, bool ok = true) => Json(new
	{
		items = new object[] { ok ? new { media_item_id = id, status = "success", index = 0 } : new { media_item_id = id, status = "failure", index = 0, failure = new { type = "https://siloserver.org/docs/api/v2/problems/not_found", status = 404 } } },
		summary = new { total = 1, succeeded = ok ? 1 : 0, failed = ok ? 0 : 1 },
	});

	[Fact]
	public async Task APositionSilosItemResultRefused_IsNotTaken()
	{
		_silo.Answer = (_, _, _) => new(200, SyncOk("movie-tmdb-949", ok: false));

		Assert.False(await _client.SetResumePosition(ItemId("movie-tmdb-949"), 10_000_000));
	}

	[Fact]
	public async Task AnEpisodePutBack_IsItsWatchedState_ThenItsResumePoint()
	{
		_silo.Answer = (_, path, _) => path == "/api/v2/sync/progress" ? new(200, SyncOk("episode-tvdb-73587-1-3")) : new(204);
		var id = ItemId("episode-tvdb-73587-1-3");

		var unwatched = await _client.SetUserData(id, played: false, 12_340_000);
		var watched = await _client.SetUserData(id, played: true, 0);

		Assert.Equal(["DELETE /api/v2/watched/episode-tvdb-73587-1-3", "POST /api/v2/sync/progress", "POST /api/v2/watched/episode-tvdb-73587-1-3"], _silo.Paths);
		Assert.Equal((false, 12_340_000L), (unwatched!.Played, unwatched.PlaybackPositionTicks));
		Assert.Equal((true, 0L), (watched!.Played, watched.PlaybackPositionTicks));
	}

	[Fact]
	public async Task APlaysPlace_IsSentWithTheTimeItStopped_AndNeverOverwritesANewerPlay()
	{
		_silo.Answer = (_, path, _) => path == "/api/v2/sync/progress" ? new(200, SyncOk("movie-tmdb-949")) : new(204);
		var id = ItemId("movie-tmdb-949");
		var at = new DateTimeOffset(2026, 12, 1, 22, 15, 3, 456, TimeSpan.FromHours(-8));

		await _client.SetPlace(id, played: false, 300_000_000, at);
		await _client.SetPlace(id, played: false, 0, at);
		await _client.SetPlace(id, played: true, 0, at);

		Assert.Equal(["POST /api/v2/sync/progress", "DELETE /api/v2/progress/movie-tmdb-949/position", "POST /api/v2/watched/movie-tmdb-949"], _silo.Paths);
		using var body = JsonDocument.Parse(_silo.Sent[0].Body!);
		var item = body.RootElement.GetProperty("items")[0];
		Assert.Equal("2026-12-02T06:15:03.456Z", item.GetProperty("updated_at").GetString());
		Assert.False(item.GetProperty("force_overwrite").GetBoolean()); // Silo's last write wins on updated_at
	}

	[Fact]
	public async Task TheJournal_ReadsAnItemsUserData_AndMarksItWatched()
	{
		_silo.Answer = (_, path, _) => path.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal) ? new(200, Json(Card("movie-tmdb-949", "movie", "Heat", played: true))) : new(204);
		var id = ItemId("movie-tmdb-949");

		var data = await _client.GetUserDataAsync(id);
		var marked = await _client.MarkPlayedAsync(id, DateTimeOffset.UnixEpoch);

		Assert.True(data!.Played);
		Assert.True(marked);
		Assert.Equal(["GET /api/v2/catalog/items/movie-tmdb-949?image_size=small", "POST /api/v2/watched/movie-tmdb-949"], _silo.Paths);
	}

	[Fact]
	public async Task AnIdThatIsntSilos_SendsNothing()
	{
		_silo.Answer = (_, _, _) => new(204);
		var stranger = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

		Assert.Null(await _client.SetIsFavorite(new BaseItemDto { Id = stranger }, true));
		Assert.False(await _client.SetResumePosition(stranger, 0));
		Assert.Empty(_silo.Sent);
	}

	// ---- the budget: Retry-After ----

	[Fact]
	public async Task AShortPause_IsWaitedOut_AndARead_AskedOnceMore()
	{
		Home(Section(Bunny));
		var first = true;
		var answer = _silo.Answer;
		_silo.Answer = (m, p, b) =>
		{
			if (first)
			{
				first = false;
				return new(429, Problem("rate_limited"), TimeSpan.FromSeconds(3));
			}

			return answer(m, p, b);
		};

		Assert.Equal(["Big Buck Bunny"], Names(await _client.GetContinueWatching()));
		Assert.Contains(TimeSpan.FromSeconds(3) + SiloBudget.Slack, _silo.Waits); // 1.12.2: and the slack
		Assert.Equal(_silo.Sent.Count, _silo.Budget.ThisHour); // every request counted
	}

	[Fact]
	public async Task AWriteSiloSaysIsntRepeatable_IsSentOnce_EvenAfterAShortPause()
	{
		_silo.Answer = (_, _, _) => new(429, Problem("rate_limited"), TimeSpan.FromSeconds(2));

		Assert.Null(await _client.SetPlayed(Dto("movie-tmdb-949"), true));
		Assert.False(await _client.SetResumePosition(ItemId("movie-tmdb-949"), 0));
		Assert.False(await _client.SetResumePosition(ItemId("movie-tmdb-949"), 10_000_000));

		Assert.Equal(["POST /api/v2/watched/movie-tmdb-949", "DELETE /api/v2/progress/movie-tmdb-949/position", "POST /api/v2/sync/progress"], _silo.Paths);
	}

	[Fact]
	public async Task AFavouriteOrAHide_IsAskedOnceMore_AfterAShortPause()
	{
		var busy = 0;
		_silo.Answer = (_, _, _) => busy++ % 2 == 0 ? new(503, Problem("unavailable"), TimeSpan.FromSeconds(1)) : new(204);

		Assert.NotNull(await _client.SetIsFavorite(Dto("movie-tmdb-949"), true));
		Assert.True(await _client.DismissAsync(Dto("movie-tmdb-949", lastPlayed: DateTimeOffset.UnixEpoch), HomeSurface.ContinueWatching));
		Assert.Equal(4, _silo.Sent.Count);
	}

	[Fact]
	public async Task ALongPause_SendsNothing_UntilItIsOver()
	{
		_silo.Answer = (_, _, _) => new(429, Problem("rate_limited"), TimeSpan.FromMinutes(5));

		Assert.Null(await _client.GetLatestItems(Library()));
		Assert.Single(_silo.Sent);

		// held: nothing more is sent, every member answers its failure at once
		Assert.Null(await _client.GetContinueWatching());
		Assert.Null(await _client.SetIsFavorite(Dto("movie-tmdb-949"), true));
		Assert.False(await _client.DismissAsync(Dto("movie-tmdb-949"), HomeSurface.ContinueWatching));
		Assert.Single(_silo.Sent);
		Assert.Empty(_silo.Waits);

		_silo.Clock += (long)TimeSpan.FromMinutes(5).TotalMilliseconds;
		_silo.Answer = (_, _, _) => new(204);
		Assert.NotNull(await _client.SetIsFavorite(Dto("movie-tmdb-949"), true));
	}

	[Fact]
	public async Task SilosOwnError_OnAToggle_IsTheServersFault_ForItsWords()
	{
		_silo.Answer = (_, _, _) => new(503, Problem("internal"), TimeSpan.FromMinutes(1));
		var trace = AnswerTrace.Begin();
		await _client.SetIsFavorite(Dto("movie-tmdb-949"), true);
		Assert.True(trace.ServersFault);

		var down = AnswerTrace.Begin();
		_silo.Clock += 120_000;
		_silo.Answer = (_, _, _) => throw new SiloException(SiloFailure.Unreachable);
		await _client.SetIsFavorite(Dto("movie-tmdb-949"), true);
		Assert.False(down.ServersFault);
		Assert.True(down.SawNoAnswer);
	}

	// ---- Home's hides (B8) ----

	[Fact]
	public async Task HidingFromContinueWatching_IsSilosDismissal_UntilTheCardsLastPlay()
	{
		_silo.Answer = (_, _, _) => new(204);
		var card = Dto("episode-tvdb-73587-1-1", "episode", position: 35_000_000, series: ItemId("series-tvdb-73587"),
			lastPlayed: DateTimeOffset.Parse("2026-12-02T07:30:51.000Z", CultureInfo.InvariantCulture));

		Assert.True(await _client.DismissAsync(card, HomeSurface.ContinueWatching));
		Assert.True(await _client.UndismissAsync(card, HomeSurface.ContinueWatching));

		Assert.Equal(["PUT /api/v2/home/dismissals/continue_watching/episode-tvdb-73587-1-1", "DELETE /api/v2/home/dismissals/continue_watching/episode-tvdb-73587-1-1"], _silo.Paths);
		Assert.Equal("""{"progress_updated_at":"2026-12-02T07:30:51.000Z"}""", _silo.Sent[0].Body);
		Assert.Null(_silo.Sent[1].Body);
	}

	[Fact]
	public async Task HidingFromNextUp_NamesTheSeries()
	{
		_silo.Answer = (_, _, _) => new(204);
		var card = Dto("episode-tvdb-405920-1-2", "episode", series: ItemId("series-tvdb-405920"));

		Assert.True(await _client.DismissAsync(card, HomeSurface.NextUp));

		Assert.Equal(["PUT /api/v2/home/dismissals/next_up/episode-tvdb-405920-1-2"], _silo.Paths);
		Assert.Equal("""{"series_id":"series-tvdb-405920"}""", _silo.Sent[0].Body);

		// a Next up card with no series is no card of Silo's: nothing sent
		Assert.False(await _client.DismissAsync(Dto("movie-tmdb-949"), HomeSurface.NextUp));
		Assert.Single(_silo.Sent);
	}

	[Fact]
	public async Task AHideWithNoLastPlay_HoldsFromNow()
	{
		_silo.Answer = (_, _, _) => new(204);

		await _client.DismissAsync(Dto("movie-tmdb-949"), HomeSurface.ContinueWatching);

		Assert.Equal("""{"progress_updated_at":"2026-12-02T08:00:00.123Z"}""", _silo.Sent[0].Body);
	}

	[Fact]
	public void TheDismissals_AreTheSiloClients_ThroughTheRouter_AndNoneOnJellyfin()
	{
		var jellyfin = new Moq.Mock<IJellyfinClient>().Object;
		var router = new ServerClient(jellyfin, _client);

		Assert.Null(HomeDismissals.Of(router)); // until a sign-in: the Jellyfin client
		Assert.Null(HomeDismissals.Of(jellyfin));
		Assert.Same(_client, HomeDismissals.Of(_client));
	}

	// ---- collections ----

	[Fact]
	public async Task TheCollectionsList_IsTheServersAndTheProfiles_InSilosOwnOrder()
	{
		_silo.Answer = (_, path, _) => path switch
		{
			"/api/v2/collections/server" => new(200, Json(new
			{
				libraries = new[]
				{
					new { library_id = "1", library_name = "Movies", total_count = 1, collections = new[] { new { id = "77", title = "Zombie Classics", poster_url = "", item_count = 4, poster_is_collage = true } } },
				},
			})),
			"/api/v2/collections" => new(200, Json(new
			{
				groups = Array.Empty<object>(),
				items = new[] { new { id = "c-1", name = "Weekend Films", item_count = 12, poster_url = "", poster_is_collage = true }, new { id = "c-2", name = "Anime Nights", item_count = 3, poster_url = "", poster_is_collage = true } },
			})),
			_ => new(404, Problem("not_found")),
		};

		var sets = await _client.GetBoxSets();

		Assert.Equal(["Zombie Classics", "Weekend Films", "Anime Nights"], sets!.Items!.Select(x => x.Name)); // 1.12 (silo, B5): Silo's order, not the names
		Assert.All(sets.Items!, x => Assert.Equal(BaseItemDto_Type.BoxSet, x.Type));
		Assert.Equal(["library", "user", "user"], _silo.Collections.Select(x => x.GetProperty("source").GetString()).Order());
		Assert.Equal("1", _silo.Collections.Single(x => x.GetProperty("id").GetString() == "77").GetProperty("library_id").GetString());
		Assert.Equal(["GET /api/v2/collections/server", "GET /api/v2/collections"], _silo.Paths); // the review's Minor 7: no cursor
	}

	[Fact]
	public async Task OneCollectionsListUnread_LeavesTheOther_AndBothIsNull()
	{
		_silo.Answer = (_, path, _) => path == "/api/v2/collections" ? new(200, Json(new { groups = Array.Empty<object>(), items = new[] { new { id = "c-1", name = "Weekend Films", item_count = 12, poster_url = "", poster_is_collage = true } } })) : new(500, Problem("internal"));
		Assert.Equal(["Weekend Films"], (await _client.GetBoxSets())!.Items!.Select(x => x.Name));

		_silo.Answer = (_, _, _) => new(500, Problem("internal"));
		// (1.23.10: read as the Collections page reads it, which always asks; GetBoxSets keeps a list that wasn't read whole a while)
		Assert.Null((await ((IBoxSetsReads)_client).ReadBoxSets()).Sets);
		Assert.Null(await _client.GetBoxSets()); // and what the others get is that read's
	}

	// 1.23.9 (the shipped-feature review's 3): the list says when one of its two reads was refused; an empty answer beside a refused one
	// came as an empty list, a success, and the Collections page said "No collections yet"
	[Theory]
	[InlineData("/api/v2/collections/server", 500)]
	[InlineData("/api/v2/collections/server", 403)]
	[InlineData("/api/v2/collections", 403)]
	public async Task TheCollectionsList_SaysWhenOneOfItsListsWasRefused(string refused, int status)
	{
		FakeHomeSession.Reply Lists(string path) =>
			path == "/api/v2/collections" ? new(200, Json(new { groups = Array.Empty<object>(), items = Array.Empty<object>() })) : new(200, Json(new { libraries = Array.Empty<object>() }));
		_silo.Answer = (_, path, _) => path == refused ? new(status, Problem("refused")) : Lists(path);

		var read = await ((IBoxSetsReads)_client).ReadBoxSets();

		Assert.True(read.InPart);
		Assert.False(read.Whole);
		Assert.Empty(read.Sets!.Items!); // what came, which is not "none"

		_silo.Answer = (_, path, _) => Lists(path);
		var whole = await BoxSetsReads.ReadAsync(_client);
		Assert.True(whole.Whole); // both read: none, truly
		Assert.Empty(whole.Sets!.Items!);

		var none = await BoxSetsReads.ReadAsync(new SiloClient()); // no session: nothing read
		Assert.Equal((null, false), (none.Sets, none.InPart));
	}

	// 1.23.10 (asked many times at the start): Home's rows, the libraries' page, the For you tab and the shell each read the collections
	// for themselves, and a refused list was kept nowhere: an off-screen run counted 8 requests of it within two seconds of the start
	[Fact]
	public async Task ARefusedCollectionsList_IsAskedOnceByTheStartsReads_AndAgainOnlyByThePage_ALaterTime_OrAChange()
	{
		const string server = "/api/v2/collections/server";
		FakeHomeSession.Reply Lists(string path) =>
			path == "/api/v2/collections" ? new(200, Json(new { groups = Array.Empty<object>(), items = Array.Empty<object>() })) : new(200, Json(new { libraries = Array.Empty<object>() }));
		_silo.Answer = (_, path, _) => path == server ? new(403, Problem("refused")) : Lists(path);
		int Asked() => _silo.Sent.Count(x => x.Path == server);

		// the start: eight reads at once, before Silo has answered the first
		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task;
		var atOnce = Enumerable.Range(0, 8).Select(_ => _client.GetBoxSets()).ToList();
		_silo.Hold = null;
		answering.SetResult();
		var results = await Task.WhenAll(atOnce);
		Assert.Equal(1, Asked());
		Assert.All(results, x => Assert.Empty(x!.Items!)); // each got what came: the profile's own list, read and empty

		// and the ones after it, with the refusal known
		Assert.NotNull(await _client.GetBoxSets());
		Assert.NotNull(await _client.GetBoxSets());
		Assert.Equal(1, Asked());

		// the Collections page asks for itself: opened, Back, and each Try again
		Assert.True((await BoxSetsReads.ReadAsync(_client)).InPart);
		Assert.Equal(2, Asked());
		Assert.True((await BoxSetsReads.ReadAsync(_client)).InPart);
		Assert.Equal(3, Asked());
		await _client.GetBoxSets(); // the page's read is the one now kept: still not asked by the others
		Assert.Equal(3, Asked());

		// a save into a collection is a change: asked again, once
		_client.ForgetBoxSetsUnread(); // (what SaveCollectionAsync calls once its titles are in)
		await _client.GetBoxSets();
		await _client.GetBoxSets();
		Assert.Equal(4, Asked());

		// later: asked again, once
		_client.HomeTime = new FixedClock(_client.HomeTime.GetUtcNow() + SiloClient.BoxSetsUnreadKept);
		await _client.GetBoxSets();
		await _client.GetBoxSets();
		Assert.Equal(5, Asked());

		// Silo answers again and the page reads the list whole: nothing is kept as unread, and the others read it as before
		_silo.Answer = (_, path, _) => Lists(path);
		Assert.True((await BoxSetsReads.ReadAsync(_client)).Whole);
		Assert.Equal(6, Asked());
		await _client.GetBoxSets();
		Assert.Equal(7, Asked());
	}

	// the whole list unread (both refused): kept the same way, and never as "none"
	[Fact]
	public async Task ACollectionsListWithNeitherListRead_IsAskedOnceByTheStartsReads_AndStaysUnread()
	{
		_silo.Answer = (_, _, _) => new(403, Problem("refused"));

		Assert.Null(await _client.GetBoxSets());
		Assert.Null(await _client.GetBoxSets());
		Assert.Null(await _client.GetBoxSets());

		Assert.Equal(1, _silo.Sent.Count(x => x.Path == "/api/v2/collections/server"));
		Assert.Equal(1, _silo.Sent.Count(x => x.Path == "/api/v2/collections"));
	}

	// another sign-in is asked its own collections: nothing of the last one's refusal is kept
	[Fact]
	public async Task ARefusedCollectionsList_IsNotKeptForAnotherSignIn()
	{
		_silo.Answer = (_, _, _) => new(403, Problem("refused"));
		Assert.Null(await _client.GetBoxSets());
		var before = _silo.Sent.Count;

		_client.EndCatalog(); // the session ends (a sign-out, another sign-in begins the next)
		Assert.Null(await _client.GetBoxSets());

		Assert.True(_silo.Sent.Count > before);
	}

	// 1.23.10 (the review's Minor 1): Switch profile begins the next catalog while the last profile's read is still under way. That read
	// then fails, and its failure was kept under the new profile's key: the new profile's list read as unread for 5 minutes, unasked
	[Fact]
	public async Task ACollectionsReadUnderWayWhenAnotherSignInBegins_IsNotKeptAsTheNewOnes_WhichAsksItsOwn()
	{
		const string server = "/api/v2/collections/server";
		_silo.Answer = (_, _, _) => new(403, Problem("refused"));
		int Asked() => _silo.Sent.Count(x => x.Path == server);

		var answering = new TaskCompletionSource();
		_silo.Hold = answering.Task;
		var last = _client.GetBoxSets(); // the last profile's read, not answered yet
		_silo.Hold = null;

		_client.EndCatalog(); // the next profile's catalog begins (BeginCatalog and EndCatalog both forget what was kept)
		_silo.Answer = (_, path, _) => path == "/api/v2/collections" ? new(200, Json(new { groups = Array.Empty<object>(), items = Array.Empty<object>() }))
			: new(200, Json(new { libraries = Array.Empty<object>() }));
		var next = _client.GetBoxSets(); // the new profile's read: its own request, not the last one's answer

		answering.SetResult();
		await last;
		Assert.NotNull(await next);
		Assert.Equal(2, Asked());

		Assert.NotNull(await _client.GetBoxSets()); // and nothing of the last profile's failure is kept: the list was read whole, so it is asked
		Assert.Equal(3, Asked());
	}

	// 1.23.10 (the review's Minor 2): Silo refused the list because it asked for the profile's PIN. The PIN entered, the session is the
	// same one (no catalog begins again), and the kept failure answered Home's reads for up to 5 minutes more
	[Fact]
	public async Task ACollectionsListRefusedForThePin_IsAskedAgain_OnceThePinIsEntered()
	{
		var sessions = new SiloSessions(null, null, null);
		var client = new SiloClient(sessions, null, (string?)null, _log) { HomeSessionForTests = _silo, HomeTime = _client.HomeTime };
		_silo.Answer = (_, _, _) => new(403, Problem("refused"));
		Assert.Null(await client.GetBoxSets());
		Assert.Null(await client.GetBoxSets());
		var before = _silo.Sent.Count;

		sessions.TellProofRenewed("the session's key"); // what RenewProofAsync tells once the new proof is in use

		_silo.Answer = (_, path, _) => path == "/api/v2/collections" ? new(200, Json(new { groups = Array.Empty<object>(), items = Array.Empty<object>() }))
			: new(200, Json(new { libraries = Array.Empty<object>() }));
		Assert.NotNull(await client.GetBoxSets());
		Assert.True(_silo.Sent.Count > before);
	}

	// ---- 1.23.9 (the shipped-feature review's 2): a collection's page offers only what Silo takes ----

	// Silo keeps a watched mark and a favorite for catalog titles only. A collection's page offered both: a press sent nothing and the
	// notice said to open the page again and try again, which gave the same result every time
	[Fact]
	public async Task ASiloCollectionsPage_OffersNoWatchedOrFavorite_AndAPressSendsNothing()
	{
		_silo.Answer = (_, _, _) => new(204);
		var set = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Collection, "77"), Name = "Zombie Classics", Type = BaseItemDto_Type.BoxSet, UserData = new UserItemDataDto() };
		var said = new List<string>();
		void Refused(object? s, string text) { lock (said) { said.Add(text); } }
		ItemUserData.Refused += Refused;
		try
		{
			var vm = new CollectionViewModel(_client, new GlobalCommands(Moq.Mock.Of<INavigationServiceCore>(), _client, Moq.Mock.Of<INavigationViewServiceCore>(), Moq.Mock.Of<FluentFin.Core.Settings.ISettings>()));
			await vm.OnNavigatedTo(set);
			var before = _silo.Sent.Count;

			// every button the page offers sends a request
			if (vm.CanMarkWatched)
			{
				await vm.SetWatched(true);
				Assert.Contains(_silo.Sent.Skip(before), x => x.Path.Contains("/watched/", StringComparison.Ordinal));
			}

			if (vm.CanFavorite)
			{
				await vm.SetFavorite(true);
				Assert.Contains(_silo.Sent.Skip(before), x => x.Path.Contains("/favorites/", StringComparison.Ordinal));
			}

			Assert.False(vm.CanMarkWatched);
			Assert.False(vm.CanFavorite);

			// and a call from anywhere else sends nothing and says nothing
			await vm.SetWatched(true);
			await vm.SetFavorite(true);
			Assert.DoesNotContain(_silo.Sent.Skip(before), x => x.Path.Contains("/watched/", StringComparison.Ordinal) || x.Path.Contains("/favorites/", StringComparison.Ordinal));
			Assert.Empty(said);
			Assert.False(vm.IsFavorite);
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}
	}

	// what the pages ask (ItemMarks.Taken) and what a write does agree for every kind of Silo id: a kind forgotten on one side shows here
	[Theory]
	[InlineData(SiloIdKind.Library)]
	[InlineData(SiloIdKind.Item)]
	[InlineData(SiloIdKind.MediaSource)]
	[InlineData(SiloIdKind.Season)]
	[InlineData(SiloIdKind.PlaySession)]
	[InlineData(SiloIdKind.Genre)]
	[InlineData(SiloIdKind.Studio)]
	[InlineData(SiloIdKind.Person)]
	[InlineData(SiloIdKind.ImageProxy)]
	[InlineData(SiloIdKind.Collection)]
	[InlineData(SiloIdKind.ThemeSong)]
	public async Task WhatSiloTakesAMarkFor_IsWhatAWriteIsSentFor(SiloIdKind kind)
	{
		_silo.Answer = (_, _, _) => new(204);
		var dto = new BaseItemDto { Id = SiloIds.Compat(kind, "77"), Name = "Seventy-seven" };

		var offered = ItemMarks.Taken(_client, dto);
		var watched = await _client.SetPlayed(dto, true);
		var favorite = await _client.SetIsFavorite(dto, true);

		Assert.Equal(offered, watched is not null);
		Assert.Equal(offered, favorite is not null);
		Assert.Equal(offered ? 2 : 0, _silo.Sent.Count);
		Assert.Equal(kind is SiloIdKind.Item or SiloIdKind.Season, offered);
	}

	[Fact]
	public void EveryKindOfSiloId_IsInTheMarksCheck()
	{
		var checkedKinds = typeof(SiloHomeTests).GetMethod(nameof(WhatSiloTakesAMarkFor_IsWhatAWriteIsSentFor))!
			.GetCustomAttributesData().Where(x => x.AttributeType == typeof(InlineDataAttribute))
			.Select(x => (SiloIdKind)(byte)((System.Collections.ObjectModel.ReadOnlyCollection<System.Reflection.CustomAttributeTypedArgument>)x.ConstructorArguments[0].Value!)[0].Value!);
		Assert.Equal(Enum.GetValues<SiloIdKind>().Order(), checkedKinds.Order());
	}

	[Fact]
	public void AJellyfinServer_TakesAMarkForACollection_AsBefore()
	{
		var set = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.BoxSet };
		Assert.True(ItemMarks.Taken(Moq.Mock.Of<IJellyfinClient>(), set));
		Assert.True(ItemMarks.Taken(null, set));
	}

	[Fact]
	public async Task PartOf_IsTheCatalogsRead()
	{
		var set = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Collection, "77"), Name = "Zombie Classics", Type = BaseItemDto_Type.BoxSet };
		_silo.PartOf = [set];

		Assert.Same(set, Assert.Single(await _client.GetItemCollections(ItemId("movie-tmdb-949"))));
	}

	// ---- no session, and the logs ----

	[Fact]
	public async Task WithNoNativeSession_EveryMemberAnswersItsFailure_WithNoRequest()
	{
		var client = new SiloClient();

		Assert.Null(await client.GetContinueWatching());
		Assert.Null(await client.GetNextUp());
		Assert.Null(await client.GetNextUp(Series()));
		Assert.Null(await client.GetLatestItems(Library()));
		Assert.Null(await client.SetIsFavorite(Dto("movie-tmdb-949"), true));
		Assert.Null(await client.SetPlayed(Dto("movie-tmdb-949"), true));
		Assert.False(await client.SetResumePosition(ItemId("movie-tmdb-949"), 0));
		Assert.Null(await client.GetBoxSets());
		Assert.Empty(await client.GetItemCollections(ItemId("movie-tmdb-949")));
		Assert.False(await client.DismissAsync(Dto("movie-tmdb-949"), HomeSurface.ContinueWatching));
	}

	[Fact]
	public async Task TheLogs_NeverHoldAPicturesAddress()
	{
		Home(Section(Bunny, NextE2));
		await _client.GetContinueWatching();
		_silo.Answer = (_, _, _) => new(500, Problem("internal"));
		await _client.SetIsFavorite(Dto("movie-tmdb-949"), true);

		Assert.NotEmpty(_log.Entries);
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("sig=", StringComparison.Ordinal) || x.Message.Contains("artwork", StringComparison.Ordinal));
	}

	private static string Problem(string code) => Json(new { type = "https://siloserver.org/docs/api/v2/problems/" + code, title = code, status = 0 });
}

/// <summary>
/// S1's session and S2's catalog, stood in for (<see cref="ISiloHomeSession"/>): each request recorded ("METHOD path", its JSON body) and
/// answered by <see cref="Answer"/>; counted in the account's budget, and a 429 or 503 holds it for its Retry-After, as S1's session (SiloApi)
/// does. Its mapper is not S2's: it keeps the ids, names, kinds and user data these tests look at.
/// </summary>
internal sealed class FakeHomeSession : ISiloHomeSession
{
	internal readonly record struct Reply(int Status, string Json = "{}", TimeSpan? RetryAfter = null);

	public FakeHomeSession()
	{
		Budget = SiloBudget.Fresh();
		Budget.Ticks = () => Clock;
		Budget.Delay = (wait, _) =>
		{
			Waits.Add(wait);
			Clock += (long)wait.TotalMilliseconds;
			return Task.CompletedTask;
		};
	}

	private readonly Lock _sentLock = new();

	private static readonly JsonSerializerOptions Wire = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

	public long Clock { get; set; } = 1_000_000;

	public List<TimeSpan> Waits { get; } = [];

	public List<(string Method, string Path, string? Body)> Sent { get; } = [];

	public List<string> Paths => [.. Sent.Select(x => $"{x.Method} {x.Path}")];

	public Func<HttpMethod, string, string?, Reply> Answer { get; set; } = (_, _, _) => new(404, "{}");

	/// <summary>Set: the requests asked meanwhile wait for it.</summary>
	public Task? Hold { get; set; }

	public List<JsonElement> Collections { get; } = [];

	public IReadOnlyList<BaseItemDto> PartOf { get; set; } = [];

	public SiloBudget Budget { get; }

	public async Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
	{
		var json = body is null ? null : JsonSerializer.Serialize(body, Wire); // as SiloApi writes a body: no nulls
		var hold = Hold;
		lock (_sentLock)
		{
			Sent.Add((method.Method, pathAndQuery, json));
		}

		await Task.Yield(); // an answer comes later, as over the network: two rows asked together share a read
		if (hold is not null)
		{
			await hold;
		}

		Budget.Count();
		var reply = Answer(method, pathAndQuery, json);
		if (reply.Status is 429 or 503)
		{
			Budget.HoldFor(reply.RetryAfter ?? TimeSpan.FromSeconds(5));
			throw new SiloException(SiloFailure.Busy, reply.Status, reply.RetryAfter);
		}

		if (reply.Status >= 400)
		{
			using var problem = JsonDocument.Parse(reply.Json);
			throw new SiloException(reply.Status == 401 ? SiloFailure.Refused : SiloFailure.Other, reply.Status, code: SiloApi.ProblemCodeOf(problem.RootElement));
		}

		return JsonDocument.Parse(reply.Status == 204 ? "{}" : reply.Json);
	}

	public BaseItemDto? Item(JsonElement card, Guid? library)
	{
		var contentId = card.GetProperty("content_id").GetString()!;
		var type = card.GetProperty("type").GetString();
		var state = card.TryGetProperty("user_state", out var s) ? s : default;
		return new BaseItemDto
		{
			Id = SiloIds.Compat(type == "season" ? SiloIdKind.Season : SiloIdKind.Item, contentId),
			Name = card.GetProperty("title").GetString(),
			Type = type switch { "episode" => BaseItemDto_Type.Episode, "series" => BaseItemDto_Type.Series, "season" => BaseItemDto_Type.Season, _ => BaseItemDto_Type.Movie },
			ParentId = library,
			SeriesId = card.TryGetProperty("series_id", out var series) ? SiloIds.Compat(SiloIdKind.Item, series.GetString()!) : null,
			SeriesName = card.TryGetProperty("series_title", out var seriesTitle) ? seriesTitle.GetString() : null,
			ParentIndexNumber = card.TryGetProperty("season_number", out var season) ? season.GetInt32() : null,
			IndexNumber = card.TryGetProperty("episode_number", out var number) ? number.GetInt32() : null,
			UserData = new UserItemDataDto
			{
				Played = state.ValueKind == JsonValueKind.Object && state.GetProperty("played").GetBoolean(),
				PlaybackPositionTicks = card.TryGetProperty("position_seconds", out var p) ? TimeSpan.FromSeconds(p.GetDouble()).Ticks : 0,
				LastPlayedDate = card.TryGetProperty("progress_updated_at", out var at) ? DateTimeOffset.Parse(at.GetString()!, CultureInfo.InvariantCulture) : null,
			},
		};
	}

	public BaseItemDto? Collection(JsonElement card)
	{
		Collections.Add(card.Clone());
		var title = card.GetProperty("title").GetString();
		return new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Collection, card.GetProperty("id").GetString()!), Name = title, SortName = title, Type = BaseItemDto_Type.BoxSet };
	}

	public string? NativeId(Guid id, SiloIdKind kind) => SiloIds.Decode(id) is { } decoded && decoded.Kind == kind ? decoded.NativeId : null;

	public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => Task.FromResult(PartOf);

	public int SavedTimes { get; private set; }

	public void Saved() => SavedTimes++;
}
