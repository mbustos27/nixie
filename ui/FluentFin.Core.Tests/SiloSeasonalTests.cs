using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B7): Silo's seasonal picks fill Nixie's holiday rows on a library with no tags. The holidays Silo offers
/// (<c>/sections/seasonal-themes</c>), the profile's Seasonal Picks rows (<c>/profile/sections/settings</c>) and each row's cards
/// (<c>/home/sections/{id}/items</c>) are read into the index at most once a local day while one of Nixie's windows is open, tied to its
/// titles by provider ids, and kept a season; the rows keep Nixie's windows (Christmas from 20 November, before Silo's 1 December) and
/// Nixie's order (not started first, best first).
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloSeasonalTests : IDisposable
{
	private static readonly Guid MoviesId = Guid.Parse("aaaaaaaa-1111-0000-0000-000000000b07");
	private static readonly DateTimeOffset December4 = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silo112b7-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly FakeSeasonal _silo = new();

	static SiloSeasonalTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloSeasonalTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_client.SetupGet(x => x.BaseUrl).Returns("http://silo-layer");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000b07"));
		List<BaseItemDto> titles = [.. Enumerable.Range(0, 40).Select(FilmDto)];
		var movies = new BaseItemDto { Id = MoviesId, Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync("40:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto _, int start, int limit, bool total, CancellationToken _) =>
				new BaseItemDtoQueryResult { Items = [.. titles.Skip(start).Take(limit)], TotalRecordCount = total ? titles.Count : null });
		_client.Setup(x => x.GetPlayedEpisodesPage(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		_client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetPlaylists(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private static Guid FilmId(int i) => Guid.Parse($"{i:D8}-0b07-0000-0000-000000000000");

	// no tags at all, as the owner's library: the keyword rows have nothing
	private static BaseItemDto FilmDto(int i) => new()
	{
		Id = FilmId(i),
		Name = $"Film {i:D3}",
		Type = BaseItemDto_Type.Movie,
		ProductionYear = 1980 + i,
		Genres = ["Comedy"],
		Tags = [],
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = $"{7000 + i}" } },
		UserData = new UserItemDataDto { Played = false },
	};

	private static JsonObject Card(int film) => new()
	{
		["content_id"] = $"movie-tmdb-{7000 + film}",
		["type"] = "movie",
		["title"] = $"Film {film:D3}",
		["status"] = "matched",
	};

	/// <summary>Silo's own API for this stream: the catalog (the whole native read) and the three seasonal routes, each counted.</summary>
	internal sealed class FakeSeasonal
	{
		private readonly Lock _lock = new();
		public readonly Dictionary<string, int> Asked = new(StringComparer.Ordinal);
		public Func<string, SiloException?>? Fail;

		/// <summary>What the Seasonal Picks row is on: its title key (null: an admin's own title), its title, its films.</summary>
		public (string? Key, string Title, int[] Films) Row = ("home.section.seasonal.christmas.favorites", "Christmas Favorites", [12, 3, 25, 999, 8]);

		public bool OfferThemes = true;

		/// <summary>The profile's Seasonal Picks rows in its settings: their ids, whether it hid them, and their enabled holidays (null: no config).</summary>
		public (string Id, bool Hidden, string[]? Enabled)[] SeasonalRows = [(RowId, false, ["halloween", "christmas", "thanksgiving"])];

		/// <summary>The rows whose cards were asked for, in order.</summary>
		public readonly List<string> SectionsAsked = [];

		public const string RowId = "154015615874083949";

		public int Seasonal
		{
			get
			{
				lock (_lock)
				{
					return Asked.Where(x => x.Key is "themes" or "settings" or "section").Sum(x => x.Value);
				}
			}
		}

		public int Of(string route)
		{
			lock (_lock)
			{
				return Asked.GetValueOrDefault(route);
			}
		}

		public Task<JsonDocument> Get(string path, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var route = path.StartsWith("/api/v2/catalog?", StringComparison.Ordinal) ? "catalog"
				: path == "/api/v2/sections/seasonal-themes" ? "themes"
				: path == "/api/v2/profile/sections/settings" ? "settings"
				: path.StartsWith("/api/v2/home/sections/", StringComparison.Ordinal) ? "section"
				: "other";
			lock (_lock)
			{
				Asked[route] = Asked.GetValueOrDefault(route) + 1;
			}

			if (Fail?.Invoke(route) is { } failure)
			{
				throw failure;
			}

			JsonNode body;
			switch (route)
			{
				case "catalog":
					body = new JsonObject { ["items"] = new JsonArray([.. Enumerable.Range(0, 40).Select(i => (JsonNode)Card(i))]), ["page"] = new JsonObject { ["has_more"] = false } };
					break;
				case "themes" when !OfferThemes:
					throw new SiloException(SiloFailure.Other, 404);
				case "themes":
					body = Themes();
					break;
				case "settings":
					body = new JsonObject
					{
						["items"] = new JsonArray([
							new JsonObject { ["id"] = "154015615873494125", ["section_type"] = "continue_watching", ["title"] = "Continue Watching", ["hidden"] = false },
							.. SeasonalRows.Select(x =>
							{
								var row = new JsonObject { ["id"] = x.Id, ["section_type"] = "seasonal_themed", ["title"] = "Seasonal Picks", ["hidden"] = x.Hidden };
								if (x.Enabled is { } enabled)
								{
									row["config"] = new JsonObject { ["enabled_themes"] = new JsonArray([.. enabled.Select(t => (JsonNode)t)]) };
								}

								return (JsonNode)row;
							})]),
					};
					break;
				case "section":
					var id = path["/api/v2/home/sections/".Length..].Split('/')[0];
					Assert.Equal($"/api/v2/home/sections/{id}/items?image_size=small", path);
					lock (_lock)
					{
						SectionsAsked.Add(id);
					}

					var section = new JsonObject
					{
						["id"] = id,
						["section_type"] = "seasonal_themed",
						["title"] = Row.Title,
						["featured"] = false,
						["item_limit"] = 100,
						["total_count"] = Row.Films.Length,
						["is_custom"] = false,
						["customized"] = false,
						["items"] = new JsonArray([.. Row.Films.Select(i => (JsonNode)Card(i))]),
					};
					if (Row.Key is { } key)
					{
						section["title_key"] = key;
					}

					body = section;
					break;
				default:
					throw new SiloException(SiloFailure.Other, 404);
			}

			return Task.FromResult(JsonDocument.Parse(body.ToJsonString()));
		}

		// the QA server's catalog, in its shape (the three of Nixie's holidays and one it has no row for)
		internal static JsonObject Themes() => new()
		{
			["max_custom_holidays"] = 12,
			["themes"] = new JsonArray(
				Theme("valentines", "Valentine's Day", "02-07", "02-14", ("romcoms", "Valentine's Rom-Coms")),
				Theme("halloween", "Halloween", "10-01", "10-31", ("favorites", "Halloween Favorites"), ("family", "Family Halloween")),
				Theme("thanksgiving", "Thanksgiving", "11-22", "11-30", ("favorites", "Thanksgiving Movies")),
				Theme("christmas", "Christmas", "12-01", "12-31", ("favorites", "Christmas Favorites"), ("family", "Family Christmas"))),
		};

		private static JsonObject Theme(string key, string name, string start, string end, params (string Key, string Title)[] vibes) => new()
		{
			["key"] = key,
			["name"] = name,
			["when"] = name,
			["start"] = start,
			["end"] = end,
			["dates_editable"] = true,
			["vibes"] = new JsonArray([.. vibes.Select(v => (JsonNode)new JsonObject
			{
				["key"] = v.Key,
				["name"] = v.Title,
				["title"] = v.Title,
				["description"] = "",
				["list_url"] = "https://mdblist.com/lists/example/" + v.Key,
			})]),
		};
	}

	private LibraryIndex Index(TimeProvider time, bool wanted = true, bool? profile = true, CoreListLogger<LibraryIndex>? log = null, Func<bool>? wantedNow = null) =>
		new(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, log ?? new CoreListLogger<LibraryIndex>(), time)
		{
			PeopleWanted = () => false,
			NativeReader = _ => _silo.Get,
			NativeBudget = _ => SiloBudget.Fresh(),
			NativePause = (_, _) => Task.CompletedTask,
			RecsWanted = () => false,
			RecsProfile = _ => profile,
			SeasonalWanted = wantedNow ?? (() => wanted),
		};

	/// <summary>A clock on a PC whose time zone isn't UTC (the review's Minor 4): a fixed offset, no daylight saving.</summary>
	internal sealed class ZonedTime(DateTimeOffset utc, int offsetHours) : TimeProvider
	{
		private readonly TimeZoneInfo _zone = TimeZoneInfo.CreateCustomTimeZone($"Nixie test {offsetHours:+0;-0}", TimeSpan.FromHours(offsetHours), $"UTC{offsetHours:+0;-0}", $"UTC{offsetHours:+0;-0}");

		public DateTimeOffset Now { get; set; } = utc;

		public override DateTimeOffset GetUtcNow() => Now;

		public override TimeZoneInfo LocalTimeZone => _zone;

		/// <summary>The PC's own time now, as the app gives the pages (its offset's date).</summary>
		public DateTimeOffset Local => TimeZoneInfo.ConvertTime(Now, _zone);
	}

	private async Task Visit(LibraryIndex index)
	{
		await index.GetAsync();
		await index.Checking;
		await index.Settled;
	}

	// ---- the read, into the index

	[Fact]
	public async Task InChristmasWeek_SilosSeasonalPicks_AreReadIntoTheIndex_TiedToItsTitles_InSilosOrder()
	{
		using var index = Index(new SiloRecsReadTests.ManualTime(December4));

		await index.GetAsync();
		await index.Settled;
		var seasonal = index.Current!.Silo!.Seasonal!;

		var christmas = Assert.Single(seasonal.Holidays);
		Assert.Equal("christmas", christmas.Key);
		Assert.Equal([FilmId(12), FilmId(3), FilmId(25), FilmId(8)], christmas.Value.Titles); // the card the library hasn't is left out
		Assert.Equal("Christmas Favorites", christmas.Value.Label);
		Assert.Equal(December4, christmas.Value.ReadAt);
		Assert.Equal(December4, seasonal.ReadAt);
		Assert.Equal((1, 1, 1), (_silo.Of("themes"), _silo.Of("settings"), _silo.Of("section"))); // three requests, each once
	}

	[Fact]
	public async Task TheIndexsChristmasRow_OnALibraryWithNoTags_IsSilosPicks_InNixiesOrder_WithSilosPicksSaid()
	{
		using var index = Index(new SiloRecsReadTests.ManualTime(December4));
		await index.GetAsync();
		await index.Settled;

		var row = Assert.Single(new SeasonalBuilder().Build(BuildContext.For(index.Current!, December4)));

		Assert.Equal("seasonal:christmas", row.Id);
		Assert.Equal("Christmas", row.Title);
		Assert.Equal([FilmId(3), FilmId(8), FilmId(12), FilmId(25)], row.ItemIds.Order()); // Silo's four, and nothing else
		Assert.Equal(SeasonalBuilder.WithSiloPicks, row.Reason!.Facts[1]);
	}

	[Fact]
	public async Task ThePicks_AreReadOnceALocalDay_NotAtEachVisitNorARestart()
	{
		var time = new SiloRecsReadTests.ManualTime(December4);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
			for (var visit = 0; visit < 4; visit++)
			{
				time.Now += TimeSpan.FromMinutes(40);
				await first.GetAsync();
				await first.Checking;
				await first.Settled;
			}

			Assert.Equal(3, _silo.Seasonal); // four visits over more than two hours: none asked again
		}

		time.Now += TimeSpan.FromHours(2); // a restart the same day: the saved index's
		using (var second = Index(time))
		{
			await second.GetAsync();
			await second.Checking;
			await second.Settled;
			Assert.Equal(3, _silo.Seasonal);
			Assert.NotNull(second.Current!.Silo!.Seasonal);
		}

		time.Now += TimeSpan.FromDays(1); // the next day: read again
		using var third = Index(time);
		await third.GetAsync();
		await third.Checking;
		await third.Settled;
		Assert.Equal(6, _silo.Seasonal);
	}

	[Fact]
	public async Task OutsideNixiesHolidayWindows_SiloIsNotAsked()
	{
		using var index = Index(new SiloRecsReadTests.ManualTime(new DateTimeOffset(2027, 2, 10, 9, 0, 0, TimeSpan.Zero)));

		await index.GetAsync();
		await index.Settled;

		Assert.Equal(0, _silo.Seasonal); // February: no holiday row of Nixie's is open, so no request
		Assert.Null(index.Current!.Silo?.Seasonal);
	}

	// the review's Minor 5: off asks nothing; what was read stays saved, unused while the In season rows are off
	[Fact]
	public async Task InSeasonSwitchedOff_NothingIsAsked_AndTheDaysPicksStaySaved()
	{
		var time = new SiloRecsReadTests.ManualTime(December4);
		SiloSeasonal read;
		using (var on = Index(time))
		{
			await on.GetAsync();
			await on.Settled;
			read = on.Current!.Silo!.Seasonal!;
		}

		var asked = _silo.Seasonal;
		time.Now += TimeSpan.FromDays(1); // another day: due, were it on
		using var off = Index(time, wanted: false);
		await Visit(off);

		Assert.Equal(asked, _silo.Seasonal);
		Assert.True(read.SamePicks(off.Current!.Silo!.Seasonal));
		Assert.Equal(read.ReadAt, off.Current!.Silo!.Seasonal!.ReadAt);
	}

	// rule 9: switched off while it reads, the read stops between its requests and nothing it began lands
	[Fact]
	public async Task InSeasonSwitchedOff_WhileItReads_StopsIt_AndNothingLands()
	{
		var wanted = true;
		_silo.Fail = route =>
		{
			wanted &= route != "settings"; // turned off as the Home rows are asked for
			return null;
		};
		using var index = Index(new SiloRecsReadTests.ManualTime(December4), wantedNow: () => wanted);

		await index.GetAsync();
		await index.Settled;

		Assert.Equal((1, 1, 0), (_silo.Of("themes"), _silo.Of("settings"), _silo.Of("section")));
		Assert.Null(index.Current!.Silo?.Seasonal); // not even its try's time
	}

	// Settings > Collections' In season switch (the review's Minor 5): once a day holds across it. Off asks nothing and keeps the
	// day's picks; on the same day uses them and asks nothing; on, on another day, reads at once (no visit needed)
	[Fact]
	public async Task TheInSeasonSwitch_OffAndOnTheSameDay_ReusesThatDaysPicks_AndOnAnotherDay_ReadsAtOnce()
	{
		var settings = new MemorySettings();
		var time = new SiloRecsReadTests.ManualTime(December4);
		using var index = new LibraryIndex(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), time)
		{
			PeopleWanted = () => false,
			NativeReader = _ => _silo.Get,
			NativeBudget = _ => SiloBudget.Fresh(),
			NativePause = (_, _) => Task.CompletedTask,
			RecsWanted = () => false,
			SeasonalWanted = () => !CollectionSettings.KindsOff(settings).Contains(SmartCollectionKind.Seasonal),
		};
		var was = FluentFin.Core.ViewModels.SmartCollectionServices.Index;
		FluentFin.Core.ViewModels.SmartCollectionServices.Index = index;
		try
		{
			await index.GetAsync();
			await index.Settled;
			Assert.NotNull(index.Current!.Silo!.Seasonal);
			var asked = _silo.Seasonal;

			var read = index.Current!.Silo!.Seasonal!;

			var season = Assert.Single(new CollectionsSettingsViewModel(settings).Kinds, x => x.Name == "In season");
			season.IsOn = false;
			await index.Settled;
			Assert.True(read.SamePicks(index.Current!.Silo!.Seasonal)); // kept, unused while the rows are off
			Assert.Equal(read.ReadAt, index.Current!.Silo!.Seasonal!.ReadAt);
			Assert.Equal(asked, _silo.Seasonal);

			time.Now += TimeSpan.FromHours(2);
			season.IsOn = true;
			await index.Settled;
			Assert.Equal(asked, _silo.Seasonal); // the same day: nothing asked
			Assert.True(read.SamePicks(index.Current!.Silo!.Seasonal));
			Assert.Equal(read.ReadAt, index.Current!.Silo!.Seasonal!.ReadAt);
			Assert.Equal(4, read.Holidays["christmas"].Titles.Length);

			season.IsOn = false;
			await index.Settled;
			time.Now += TimeSpan.FromDays(1);
			season.IsOn = true;
			await index.Settled;
			Assert.Equal(asked + 3, _silo.Seasonal); // another day: read at the switch
			Assert.Equal(time.Now, index.Current!.Silo!.Seasonal!.ReadAt);
		}
		finally
		{
			FluentFin.Core.ViewModels.SmartCollectionServices.Index = was;
		}
	}

	private sealed class MemorySettings : ILocalSettingsService
	{
		private readonly Dictionary<string, JsonNode?> _values = [];

		public JsonNode? ReadSettingRaw(string key) => _values.GetValueOrDefault(key);

		public T ReadSetting<T>(string key, T defaultValue) => _values.TryGetValue(key, out var v) && v is not null ? v.Deserialize<T>()! : defaultValue;

		public void SaveSetting<T>(string key, T value) => _values[key] = JsonNode.Parse(JsonSerializer.Serialize(value));

		public void RemoveSetting(string key) => _values.Remove(key);

		public byte[] GetEntropyBytes() => [];
	}

	[Fact]
	public async Task ASessionOfAnotherProfile_AsksNothing_ItsPicksArentThisUsers()
	{
		using var index = Index(new SiloRecsReadTests.ManualTime(December4), profile: false);

		await index.GetAsync();
		await index.Settled;

		Assert.Equal(0, _silo.Seasonal);
		Assert.Null(index.Current!.Silo?.Seasonal);
	}

	[Fact]
	public async Task ARefusedSession_StopsTheRead_TheIndexIsKept_AndNotAskedAgainWithinHalfAnHour()
	{
		var time = new SiloRecsReadTests.ManualTime(December4);
		_silo.Fail = route => route == "settings" ? new SiloException(SiloFailure.Refused, 401, code: "no_session") : null;
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
			var seasonal = first.Current!.Silo!.Seasonal!;
			Assert.Equal(default, seasonal.ReadAt);
			Assert.Empty(seasonal.Holidays);
			Assert.Equal(0, _silo.Of("section"));
		}

		_silo.Fail = null;
		time.Now += TimeSpan.FromMinutes(10);
		using (var second = Index(time))
		{
			await second.GetAsync();
			await second.Checking;
			await second.Settled;
			Assert.Equal(1, _silo.Of("settings")); // not within the half hour
		}

		time.Now += TimeSpan.FromMinutes(25);
		using var third = Index(time);
		await third.GetAsync();
		await third.Checking;
		await third.Settled;
		Assert.Equal(4, third.Current!.Silo!.Seasonal!.Holidays["christmas"].Titles.Length);
	}

	// ---- the PC's own days (the review's Minors 1 and 4)

	// 1 December at 1 AM on Pacific time is 9 AM UTC: Silo's row is still on Thanksgiving (its days are its server's, and Thanksgiving
	// runs to the 30th), while Nixie's Christmas row is open. That read leaves the day open: the next comes 3 h later, not before, and
	// finds Christmas; then the day is done, on the PC's date (5 PM is already 2 December in UTC), and the next local day reads again
	[Fact]
	public async Task OnPacificTime_AReadBeforeSilosRowMovesOnToChristmas_LeavesTheDayOpen_AndTheNextComesThreeHoursLater()
	{
		var time = new ZonedTime(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), -8);
		_silo.Row = ("home.section.seasonal.thanksgiving.favorites", "Thanksgiving Movies", [1, 2, 3]);
		using (var first = Index(time))
		{
			await Visit(first);
			var seasonal = first.Current!.Silo!.Seasonal!;
			Assert.Equal(["thanksgiving"], seasonal.Holidays.Keys);
			Assert.False(seasonal.DayDone);
			Assert.Empty(new SeasonalBuilder().Build(BuildContext.For(first.Current!, time.Local))); // no Christmas picks yet, no tags: no row
		}

		Assert.Equal(3, _silo.Seasonal);
		_silo.Row = ("home.section.seasonal.christmas.favorites", "Christmas Favorites", [12, 3, 25, 8]);
		time.Now += TimeSpan.FromHours(2) + TimeSpan.FromMinutes(59);
		using (var early = Index(time))
		{
			await Visit(early);
			Assert.Equal(3, _silo.Seasonal); // within the 3 h
		}

		time.Now += TimeSpan.FromMinutes(1);
		using (var later = Index(time))
		{
			await Visit(later);
			Assert.Equal(6, _silo.Seasonal);
			Assert.True(later.Current!.Silo!.Seasonal!.DayDone);
			var row = Assert.Single(new SeasonalBuilder().Build(BuildContext.For(later.Current!, time.Local)));
			Assert.Equal("seasonal:christmas", row.Id);
			Assert.Equal([FilmId(3), FilmId(8), FilmId(12), FilmId(25)], row.ItemIds.Order());
		}

		time.Now = new DateTimeOffset(2026, 12, 2, 1, 0, 0, TimeSpan.Zero); // 5 PM on 1 December here
		using (var evening = Index(time))
		{
			await Visit(evening);
			Assert.Equal(6, _silo.Seasonal);
		}

		time.Now = new DateTimeOffset(2026, 12, 2, 8, 30, 0, TimeSpan.Zero); // 12:30 AM on 2 December here
		using var nextDay = Index(time);
		await Visit(nextDay);
		Assert.Equal(9, _silo.Seasonal);
	}

	// Nixie's windows are the PC's dates: 8 PM on 31 December on Pacific time is 1 January in UTC (Christmas open here, closed in UTC);
	// 1 AM on 1 January in Tokyo is still 31 December in UTC (closed here, open in UTC)
	[Theory]
	[InlineData(-8, "2027-01-01T04:00:00Z", true)]
	[InlineData(-8, "2027-01-01T09:00:00Z", false)]
	[InlineData(9, "2026-12-31T16:00:00Z", false)]
	[InlineData(9, "2026-12-31T14:00:00Z", true)]
	public async Task AcrossNewYear_SiloIsAskedOnThePCsDate_NotUtcs(int offsetHours, string utc, bool open)
	{
		var time = new ZonedTime(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), offsetHours);
		using var index = Index(time);

		await Visit(index);

		Assert.Equal(open ? 3 : 0, _silo.Seasonal);
		string[] expected = open ? ["seasonal:christmas"] : [];
		Assert.Equal(expected, new SeasonalBuilder().Build(BuildContext.For(index.Current!, time.Local)).Select(x => x.Id));
	}

	// the review's Minor 4: picks read for this user's profile go when the native session is another profile's, and nothing is asked
	[Fact]
	public async Task PicksSavedForOneProfile_GoWhenTheSessionIsAnotherProfiles_AndNothingIsAsked()
	{
		var time = new SiloRecsReadTests.ManualTime(December4);
		using (var mine = Index(time))
		{
			await Visit(mine);
			Assert.Equal(4, mine.Current!.Silo!.Seasonal!.Holidays["christmas"].Titles.Length);
		}

		var asked = _silo.Seasonal;
		time.Now += TimeSpan.FromMinutes(5);
		using var another = Index(time, profile: false);
		await Visit(another);

		Assert.Equal(asked, _silo.Seasonal);
		Assert.Null(another.Current!.Silo!.Seasonal);
		Assert.Empty(new SeasonalBuilder().Build(BuildContext.For(another.Current!, time.Now))); // no tags, and no picks
	}

	// the review's Minor 3, through the index: Silo's row stops following Christmas the next day, so the picks go and Nixie's row is its
	// own again (here, with no tags, none)
	[Fact]
	public async Task WhenSilosRowStopsFollowingChristmas_ItsPicksGo_AndNixiesRowIsItsOwnAgain()
	{
		var time = new SiloRecsReadTests.ManualTime(December4);
		using (var first = Index(time))
		{
			await Visit(first);
			Assert.Single(new SeasonalBuilder().Build(BuildContext.For(first.Current!, time.Now)));
		}

		_silo.SeasonalRows = [(FakeSeasonal.RowId, false, ["halloween"])];
		_silo.Row = ("home.section.seasonalPicks", "Seasonal Picks", []); // out of season for the holidays it follows
		time.Now += TimeSpan.FromDays(1);
		using var next = Index(time);
		await Visit(next);

		Assert.Equal(6, _silo.Seasonal);
		Assert.Empty(next.Current!.Silo!.Seasonal!.Holidays);
		Assert.Empty(new SeasonalBuilder().Build(BuildContext.For(next.Current!, time.Now)));
	}

	// ---- the read alone

	private static IndexSnapshot Library(SiloSeasonal? had = null) =>
		new IndexSnapshot([], [.. Enumerable.Range(0, 40).Select(i => IndexEntry.From(FilmDto(i), MoviesId)!)], new Dictionary<Guid, SeriesPlays>(), false, December4)
		{
			Silo = had is null ? null : SiloIndex.Empty with { Seasonal = had },
		};

	private async Task<(SiloSeasonal Seasonal, bool Complete, int Requests)> Read(IndexSnapshot index, DateTimeOffset now, Func<bool>? wanted = null)
	{
		var read = new SiloSeasonalRead(_silo.Get, SiloBudget.Fresh(), new SiloRecsReadTests.ManualTime(now), null) { Pause = (_, _) => Task.CompletedTask, Wanted = wanted ?? (() => true) };
		var (seasonal, complete, _) = await read.ReadAsync(index, CancellationToken.None);
		return (seasonal, complete, read.Requests);
	}

	[Fact]
	public async Task ARowAnAdminTitled_IsPlacedByItsTitle_AVibesTitleOrTheHolidaysName()
	{
		_silo.Row = (null, "Family Halloween", [5, 6, 7]);
		var (seasonal, complete, _) = await Read(Library(), new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero));
		Assert.True(complete);
		Assert.Equal([FilmId(5), FilmId(6), FilmId(7)], seasonal.Holidays["halloween"].Titles);

		_silo.Row = (null, "thanksgiving", [1, 2, 3]); // the holiday's name, case aside
		(seasonal, _, _) = await Read(Library(), new DateTimeOffset(2026, 11, 24, 9, 0, 0, TimeSpan.Zero));
		Assert.Equal([FilmId(1), FilmId(2), FilmId(3)], seasonal.Holidays["thanksgiving"].Titles);

		_silo.Row = (null, "Cosy nights", [1, 2, 3]); // a title Nixie can't place: none
		(seasonal, complete, _) = await Read(Library(), December4);
		Assert.True(complete);
		Assert.Empty(seasonal.Holidays);
	}

	[Fact]
	public async Task ARowOnAHolidayNixieHasNoRowFor_OrOutOfSeason_IsPassedBy_AndLastSeasonsPicksStay()
	{
		var lastYear = new SiloSeasonal { Holidays = new Dictionary<string, SiloHolidayPicks> { ["christmas"] = new() { Titles = [FilmId(1)], ReadAt = December4.AddYears(-1) } } };

		_silo.Row = ("home.section.seasonal.new_year.party", "New Year's Party", [1, 2, 3]);
		var (seasonal, _, _) = await Read(Library(lastYear), December4);
		Assert.Equal(["christmas"], seasonal.Holidays.Keys);
		Assert.Equal([FilmId(1)], seasonal.Holidays["christmas"].Titles);

		_silo.Row = ("home.section.seasonalPicks", "Seasonal Picks", []); // out of season: no cards (the QA server in December)
		(seasonal, _, _) = await Read(Library(lastYear), December4);
		Assert.Equal([FilmId(1)], seasonal.Holidays["christmas"].Titles);
	}

	[Fact]
	public async Task PicksOlderThanASeason_Go()
	{
		var old = new SiloSeasonal { Holidays = new Dictionary<string, SiloHolidayPicks> { ["halloween"] = new() { Titles = [FilmId(1)], ReadAt = December4 - SiloSeasonalRead.KeptFor - TimeSpan.FromDays(1) } } };

		var (seasonal, _, _) = await Read(Library(old), December4);

		Assert.Equal(["christmas"], seasonal.Holidays.Keys);
	}

	[Fact]
	public async Task ASilo_WithoutTheHolidaysRoute_IsAskedOnce_AndTheReadFinishes()
	{
		_silo.OfferThemes = false;

		var (seasonal, complete, requests) = await Read(Library(), December4);

		Assert.True(complete); // waits a day, not half an hour
		Assert.Equal(1, requests);
		Assert.Empty(seasonal.Holidays);
		Assert.Equal(December4, seasonal.ReadAt);
		Assert.True(seasonal.DayDone); // no row can follow a holiday: nothing to wait for (not 3 h)
	}

	[Fact]
	public async Task AReadNoLongerWanted_AsksNothingMore()
	{
		var asked = 0;
		var (_, complete, requests) = await Read(Library(), December4, wanted: () => asked++ < 1); // switched off after the first request

		Assert.False(complete);
		Assert.Equal(1, requests);
	}

	// the review's Minor 2: a Seasonal Picks row the profile hid isn't read; the one it shows is
	[Fact]
	public async Task ARowTheProfileHid_IsNotRead()
	{
		_silo.SeasonalRows = [("hidden-row", true, ["christmas"]), (FakeSeasonal.RowId, false, ["christmas"])];

		var (seasonal, complete, _) = await Read(Library(), December4);

		Assert.True(complete);
		Assert.Equal([FakeSeasonal.RowId], _silo.SectionsAsked);
		Assert.Equal(4, seasonal.Holidays["christmas"].Titles.Length);
	}

	private static SiloSeasonal Kept(params string[] holidays) => new()
	{
		ReadAt = December4.AddDays(-2),
		TriedAt = December4.AddDays(-2),
		DayDone = true,
		Holidays = holidays.ToDictionary(x => x, x => new SiloHolidayPicks { Titles = [FilmId(1), FilmId(2), FilmId(3)], ReadAt = December4.AddDays(-30) }),
	};

	// the review's Minor 3: Silo's whole answer takes away the picks of a holiday no row it shows follows any longer: not enabled, the row
	// hidden or removed, a route this Silo hasn't (404). The rest stay; so does everything when the read stopped (no answer, a 5xx)
	[Theory]
	[InlineData("not enabled", "halloween")]
	[InlineData("hidden", "")]
	[InlineData("removed", "")]
	[InlineData("no themes route", "")]
	[InlineData("no settings route", "")]
	[InlineData("no row route", "")]
	[InlineData("no config", "christmas,halloween")]
	[InlineData("unreachable", "christmas,halloween")]
	[InlineData("5xx", "christmas,halloween")]
	public async Task APicksHolidayNoRowFollowsAnyLonger_LosesThem_AFailureKeepsThem(string what, string left)
	{
		_silo.Row = ("home.section.seasonalPicks", "Seasonal Picks", []); // Silo's row out of season: no picks found today
		switch (what)
		{
			case "not enabled":
				_silo.SeasonalRows = [(FakeSeasonal.RowId, false, ["halloween", "thanksgiving"])];
				break;
			case "hidden":
				_silo.SeasonalRows = [(FakeSeasonal.RowId, true, ["halloween", "christmas", "thanksgiving"])];
				break;
			case "removed":
				_silo.SeasonalRows = [];
				break;
			case "no themes route":
				_silo.OfferThemes = false;
				break;
			case "no settings route":
				_silo.Fail = route => route == "settings" ? new SiloException(SiloFailure.Other, 404) : null;
				break;
			case "no row route":
				_silo.Fail = route => route == "section" ? new SiloException(SiloFailure.Other, 404) : null;
				break;
			case "no config":
				_silo.SeasonalRows = [(FakeSeasonal.RowId, false, null)];
				break;
			case "unreachable":
				_silo.Fail = route => route == "section" ? new SiloException(SiloFailure.Unreachable) : null;
				break;
			case "5xx":
				_silo.Fail = route => route == "settings" ? new SiloException(SiloFailure.Other, 500) : null;
				break;
		}

		var (seasonal, complete, _) = await Read(Library(Kept("christmas", "halloween")), December4);

		Assert.Equal(what is not ("unreachable" or "5xx"), complete);
		Assert.Equal(left.Split(',', StringSplitOptions.RemoveEmptyEntries), seasonal.Holidays.Keys.Order());
	}

	// the review's Minor 1, alone: the day is done when the row was on a holiday whose window is open on the PC's date, or when no row
	// Silo shows follows one (nothing to wait for); not when the row is out of season or on a holiday whose window closed
	[Theory]
	[InlineData("home.section.seasonal.christmas.favorites", "christmas", true)]
	[InlineData("home.section.seasonal.thanksgiving.favorites", "christmas,thanksgiving", false)]
	[InlineData("home.section.seasonalPicks", "christmas,thanksgiving", false)]
	[InlineData("home.section.seasonalPicks", "halloween", true)]
	public async Task TheDayIsDone_OnlyWhenTheRowIsOnAnOpenHoliday_OrNoRowCouldBe(string titleKey, string enabled, bool done)
	{
		_silo.Row = (titleKey, "Seasonal Picks", titleKey.EndsWith("seasonalPicks", StringComparison.Ordinal) ? [] : [1, 2, 3]);
		_silo.SeasonalRows = [(FakeSeasonal.RowId, false, enabled.Split(','))];

		var (seasonal, complete, _) = await Read(Library(), December4);

		Assert.True(complete);
		Assert.Equal(done, seasonal.DayDone);
		Assert.Equal(December4, seasonal.ReadAt);
	}

	// ---- the rows: Nixie's windows and order

	private static IndexEntry Entry(int i, double rating, bool played = false, string[]? tags = null) =>
		IndexEntry.From(FilmDto(i), MoviesId)! with { Rating = rating, Played = played, Tags = tags ?? [] };

	private static IReadOnlyList<SmartCollection> Rows(IEnumerable<IndexEntry> entries, DateTimeOffset now, params (string Holiday, int[] Films, DateTimeOffset At)[] picks) =>
		[.. new SeasonalBuilder().Build(BuildContext.For(new IndexSnapshot([], [.. entries], new Dictionary<Guid, SeriesPlays>(), false, now)
		{
			Silo = SiloIndex.Empty with
			{
				Seasonal = new SiloSeasonal { Holidays = picks.ToDictionary(x => x.Holiday, x => new SiloHolidayPicks { Titles = [.. x.Films.Select(FilmId)], ReadAt = x.At }) },
			},
		}, now))];

	[Fact]
	public void OnTwentyNovember_NixiesChristmasRowOpens_WithLastSeasonsPicks_BeforeSilosOwnWindow()
	{
		var entries = Enumerable.Range(0, 10).Select(i => Entry(i, 6 + (i * 0.1))).ToList();
		var now = new DateTimeOffset(2027, 11, 20, 10, 0, 0, TimeSpan.Zero);

		var rows = Rows(entries, now, ("christmas", [1, 2, 3, 4], December4));

		var row = Assert.Single(rows);
		Assert.Equal("seasonal:christmas", row.Id);
		Assert.Equal(4, row.ItemIds.Count);
		Assert.Empty(Rows(entries, new DateTimeOffset(2027, 11, 19, 10, 0, 0, TimeSpan.Zero), ("christmas", [1, 2, 3, 4], December4))); // the day before: closed
		Assert.Empty(Rows(entries, new DateTimeOffset(2028, 1, 2, 10, 0, 0, TimeSpan.Zero), ("christmas", [1, 2, 3, 4], December4))); // after the 31st: closed
	}

	[Fact]
	public void TheRowsOrder_IsNixies_NotStartedFirst_BestFirst_NotSilos()
	{
		var entries = new List<IndexEntry> { Entry(1, 5.0), Entry(2, 8.5), Entry(3, 7.0, played: true), Entry(4, 7.5) };

		var row = Assert.Single(Rows(entries, December4, ("christmas", [1, 2, 3, 4], December4)));

		Assert.Equal([FilmId(2), FilmId(4), FilmId(1), FilmId(3)], row.ItemIds); // the unwatched best first, then the watched one
	}

	[Fact]
	public void TaggedTitles_AndSilosPicks_AreOneRow_EachTitleOnce_AndSilosPicksAreSaidOnlyWhenTheyAddTitles()
	{
		var entries = new List<IndexEntry> { Entry(1, 7, tags: ["christmas"]), Entry(2, 7, tags: ["santa claus"]), Entry(3, 7, tags: ["christmas"]), Entry(4, 6), Entry(5, 6) };

		var both = Assert.Single(Rows(entries, December4, ("christmas", [3, 4, 5], December4)));
		Assert.Equal(5, both.ItemIds.Count);
		Assert.Equal(["Christmas films and shows", SeasonalBuilder.WithSiloPicks], both.Reason!.Facts);
		Assert.Contains("Silo's seasonal picks", both.Why, StringComparison.Ordinal);

		var same = Assert.Single(Rows(entries, December4, ("christmas", [1, 3], December4))); // Silo picked only titles the keywords had
		Assert.Equal(["Christmas films and shows"], same.Reason!.Facts);
		Assert.Equal("Christmas films and shows, for the holidays", same.Why);
	}

	[Fact]
	public void ThanksgivingAndHalloween_AreFilledTheSameWay_InTheirOwnWindows()
	{
		var entries = Enumerable.Range(0, 8).Select(i => Entry(i, 7)).ToList();

		var thanksgiving = Rows(entries, new DateTimeOffset(2026, 11, 10, 10, 0, 0, TimeSpan.Zero), ("thanksgiving", [1, 2, 3], December4.AddYears(-1)), ("christmas", [4, 5, 6], December4.AddYears(-1)));
		Assert.Equal(["seasonal:thanksgiving"], thanksgiving.Select(x => x.Id)); // 10 November: Christmas isn't open yet

		var halloween = Rows(entries, new DateTimeOffset(2026, 10, 20, 10, 0, 0, TimeSpan.Zero), ("halloween", [5, 6, 7], new DateTimeOffset(2025, 10, 20, 0, 0, 0, TimeSpan.Zero)));
		Assert.Equal([FilmId(5), FilmId(6), FilmId(7)], Assert.Single(halloween).ItemIds.Order());
	}

	[Fact]
	public void PicksPastTheirSeason_OrTooFew_MakeNoRow()
	{
		var entries = Enumerable.Range(0, 8).Select(i => Entry(i, 7)).ToList();

		Assert.Empty(Rows(entries, December4, ("christmas", [1, 2, 3], December4 - SiloSeasonalRead.KeptFor - TimeSpan.FromDays(1))));
		Assert.Empty(Rows(entries, December4, ("christmas", [1, 2], December4))); // fewer than SeasonalBuilder.Fewest
		Assert.Empty(Rows(entries, December4)); // no picks and no tags: no row, as before
	}

	[Fact]
	public void TheHolidaysParsing_TakesOnlyNixiesThree_AndTheRowsByType()
	{
		using var themes = JsonDocument.Parse(FakeSeasonal.Themes().ToJsonString());
		var titles = SiloSeasonalRead.TitlesOf(themes.RootElement);
		Assert.Equal("christmas", titles["family christmas"]);
		Assert.Equal("halloween", titles["Halloween"]);
		Assert.DoesNotContain("Valentine's Rom-Coms", titles.Keys);

		using var settings = JsonDocument.Parse("""
			{"items":[{"id":"1","section_type":"continue_watching"},
			{"id":"2","section_type":"seasonal_themed","config":{"enabled_themes":["christmas","new_year"]}},
			{"id":"3","section_type":"seasonal_themed","hidden":true,"config":{"enabled_themes":["christmas"]}},
			{"id":"2","section_type":"seasonal_themed"},
			{"id":"4","section_type":"seasonal_themed","hidden":false,"config":{"theme":"halloween","mode":"auto"}},
			{"id":"5","section_type":"seasonal_themed","config":{}},
			{"id":"6","section_type":"seasonal_themed"}]}
			""");
		var rows = SiloSeasonalRead.SeasonalRows(settings.RootElement);
		Assert.Equal(["2", "4", "5", "6"], rows.Select(x => x.Id)); // each once, the hidden one passed by
		Assert.Equal(["christmas", "new_year"], rows[0].Follows!.Order());
		Assert.Equal(["halloween"], rows[1].Follows!); // Silo's older single theme
		Assert.Empty(rows[2].Follows!); // a config that names none follows none
		Assert.Null(rows[3].Follows); // no config given: not known
	}

	[Fact]
	public async Task AtMostFourSeasonalPicksRows_AreRead()
	{
		_silo.SeasonalRows = [.. Enumerable.Range(1, 6).Select(i => ($"row-{i}", false, (string[]?)["christmas"]))];

		var (_, complete, _) = await Read(Library(), December4);

		Assert.True(complete);
		Assert.Equal(["row-1", "row-2", "row-3", "row-4"], _silo.SectionsAsked);
	}
}
