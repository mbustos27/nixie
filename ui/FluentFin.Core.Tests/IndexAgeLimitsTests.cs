using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11.2: an age limit added to a Silo profile whose library index was saved. Silo hides the titles over it, but the saved index kept
/// them, so Made by Nixie's rows, the categories and Collections 2 showed their cards until the day's read. The index keeps the limits it
/// was read under; at a sign-in, restore or profile switch, stricter ones drop it (and Home's saved Made by Nixie rows) and read every title
/// again at once. Each "start" here is a new <see cref="HomeCache"/> and <see cref="LibraryIndex"/> on the same folder.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class IndexAgeLimitsTests : IDisposable
{
	private const string Url = "http://silo.test:8290";
	private static readonly Guid User = Guid.Parse("aaaaaaaa-0000-0000-0000-000000001112");
	private static readonly Guid MoviesId = Guid.Parse("aaaaaaaa-1111-0000-0000-000000001112");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-agelimits-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly List<BaseItemDto> _films = [.. Enumerable.Range(0, 3).Select(Film)];
	private SiloProfileLimits? _limits = SiloProfileLimits.None;
	private int _pages;
	private readonly System.Collections.Concurrent.ConcurrentQueue<(int Start, int Limit)> _asked = new();

	/// <summary>1.12: the server's pages wait for this (a test holds a read back to look before it can land).</summary>
	private Task _pagesGate = Task.CompletedTask;

	public IndexAgeLimitsTests()
	{
		CollectionNames.RememberBoxSets([]);
		_client.SetupGet(x => x.BaseUrl).Returns(Url);
		_client.SetupGet(x => x.UserId).Returns(User);
		var movies = new BaseItemDto { Id = MoviesId, Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync(() => $"{_films.Count}:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns(async (BaseItemDto _, int start, int limit, bool total, CancellationToken cancellationToken) =>
			{
				await Volatile.Read(ref _pagesGate).WaitAsync(cancellationToken);
				Interlocked.Increment(ref _pages);
				_asked.Enqueue((start, limit));
				return new BaseItemDtoQueryResult { Items = [.. _films.Skip(start).Take(limit)], TotalRecordCount = total ? _films.Count : null };
			});
		_client.Setup(x => x.GetLibraryPeoplePage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
	}

	public void Dispose()
	{
		CollectionNames.ForgetBoxSets();
		TestFolder.Delete(_folder);
	}

	private static BaseItemDto Film(int i) => new()
	{
		Id = Guid.Parse($"{i:D8}-1112-0000-0000-000000000000"),
		Name = $"Film {i}",
		SortName = $"film {i}",
		Type = BaseItemDto_Type.Movie,
		ProductionYear = 2000 + i,
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = $"{i}" } },
	};

	private sealed record Start(HomeCache Home, LibraryIndex Index) : IDisposable
	{
		public void Dispose()
		{
			Index.Dispose();
			Home.Dispose();
		}
	}

	// a start: Home's cache and the index on the same folders, the profile signed in (as Initialize does)
	private async Task<Start> SignedIn(bool waitForCheck = true, Func<CancellationToken, Task<SiloProfileLimits?>>? limits = null, bool native = true)
	{
		var home = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var index = new LibraryIndex(_client.Object, home, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System)
		{
			ProfileLimits = limits ?? (_ => Task.FromResult(_limits)),
			NativeSignIn = () => native,
		};
		home.SignedIn(Url, User, "srv", "qa");
		if (waitForCheck)
		{
			await index.LimitsChecked(HomeCache.FileKey(Url, User)).WaitAsync(TimeSpan.FromSeconds(10));
		}

		return new Start(home, index);
	}

	private static async Task Settle(LibraryIndex index)
	{
		for (var i = 0; i < 3; i++)
		{
			await index.Settled.WaitAsync(TimeSpan.FromSeconds(20));
			await Task.Delay(50);
		}
	}

	[Fact]
	public async Task AStricterAgeLimit_DropsTheSavedIndexAndHomesSavedRows_AndReadsEveryTitleAgainAtOnce()
	{
		var hidden = _films[2];
		using (var first = await SignedIn())
		{
			Assert.Equal(3, (await first.Index.GetAsync())!.Entries.Count);
			await Settle(first.Index);
			// Home saved a Made by Nixie row with the film the limit will hide
			var row = new SmartCollection("pick:highly-rated", SmartCollectionKind.HighlyRated, "Highly rated", "", false, [hidden.Id!.Value]);
			await first.Home.Save(Url, User, new HomeSnapshot([], [], [], []) { NixieRows = [new HomeSnapshotNixieRow(row, [hidden])] }, 0);
		}

		// the account's owner gives the profile an age limit: Silo hides the R-rated film from it
		_limits = new SiloProfileLimits("PG-13", null, false);
		_films.Remove(hidden);
		var pagesBefore = _pages;
		// 1.12: the read again is held until the look below: on a busy run it could land first, and an index read under the limit may
		// show (it isn't the one read under no limit, which is what this looks for)
		var readAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		Volatile.Write(ref _pagesGate, readAgain.Task);
		using (var second = await SignedIn())
		{
			Assert.Null(await second.Index.SavedAsync()); // the index read under no limit is never shown
			Assert.Empty((await second.Home.Get(Url, User)).Snapshot?.NixieRows ?? []); // nor Home's saved Made by Nixie rows
			readAgain.SetResult();
			await Settle(second.Index);
			var now = second.Index.Current;
			Assert.NotNull(now);
			Assert.Equal(2, now!.Entries.Count); // read again at once
			Assert.DoesNotContain(now.Entries, e => e.Id == hidden.Id);
			Assert.True(_pages > pagesBefore);
		}

		// the next start under the same limits: the saved index at once, no read again for the limits
		var pagesAfter = _pages;
		using (var third = await SignedIn())
		{
			var saved = await third.Index.SavedAsync();
			Assert.Equal(2, saved!.Entries.Count);
			await Settle(third.Index);
			Assert.Equal(pagesAfter, _pages);
		}
	}

	// the review's Major: Home's saved page never waits for the check: Continue watching at once, its Made by Nixie rows after it
	[Fact]
	public async Task WhileTheCheckIsUnderWay_TheSavedHomeShowsAtOnce_ContinueWatchingToo_WithoutItsMadeByNixieRows()
	{
		using (var first = await SignedIn())
		{
			await first.Index.GetAsync();
			await Settle(first.Index);
			var row = new SmartCollection("pick:highly-rated", SmartCollectionKind.HighlyRated, "Highly rated", "", false, [_films[1].Id!.Value]);
			await first.Home.Save(Url, User, new HomeSnapshot([_films[0]], [], [], []) { NixieRows = [new HomeSnapshotNixieRow(row, [_films[1]])] }, 0);
		}

		var answer = new TaskCompletionSource<SiloProfileLimits?>(TaskCreationOptions.RunContinuationsAsynchronously); // packets dropped: no answer yet
		using var second = await SignedIn(waitForCheck: false, limits: _ => answer.Task);
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var saved = (await second.Home.Get(Url, User)).Snapshot!;
		Assert.True(watch.ElapsedMilliseconds < 1000, $"{watch.ElapsedMilliseconds} ms"); // never the check's 3 s
		Assert.Equal(_films[0].Id, Assert.Single(saved.ContinueItems).Id);
		Assert.Empty(saved.NixieRows); // they wait for Home's own fill
		Assert.False(second.Index.LimitsChecked(HomeCache.FileKey(Url, User)).IsCompleted);

		answer.SetResult(SiloProfileLimits.None); // the same limits: the index is kept, and Home's fill shows its rows
		Assert.Equal(3, (await second.Index.SavedAsync())!.Entries.Count);
	}

	// the review's Minor 2: a check that throws is "can't tell": the saved index and Home show, never an error
	[Fact]
	public async Task ACheckThatThrows_ShowsTheSavedIndexAndHome()
	{
		using (var first = await SignedIn())
		{
			await first.Index.GetAsync();
			await Settle(first.Index);
		}

		using var second = await SignedIn(limits: _ => Task.FromException<SiloProfileLimits?>(new HttpRequestException("the network went away")));
		Assert.Equal(3, (await second.Index.SavedAsync())!.Entries.Count);
		Assert.True(await second.Index.LimitsChecked(HomeCache.FileKey(Url, User)));
		using var third = await SignedIn(waitForCheck: false, limits: _ => throw new InvalidCastException("a bug of its own"));
		Assert.Equal(3, (await third.Index.SavedAsync())!.Entries.Count);
	}

	// the review's Minor 3: the limits are read as each read of every title begins, so a check that failed at the start still leaves the
	// read kept with the limits it ran under, and the next start reads nothing again
	[Fact]
	public async Task ACheckThatFailedAtTheStart_StillKeepsTheLimitsItsReadRanUnder_SoTheNextStartReadsNothingAgain()
	{
		_limits = new SiloProfileLimits("PG-13", null, false);
		var asked = 0;
		using (var first = await SignedIn(limits: _ => Interlocked.Increment(ref asked) == 1
			? Task.FromException<SiloProfileLimits?>(new HttpRequestException("no answer at the start"))
			: Task.FromResult(_limits)))
		{
			await first.Index.GetAsync();
			await Settle(first.Index);
		}

		Assert.Equal(2, asked); // the start's check, then the read's own
		var pages = _pages;
		using var second = await SignedIn();
		Assert.Equal(3, (await second.Index.SavedAsync())!.Entries.Count);
		await Settle(second.Index);
		Assert.Equal(pages, _pages);
	}

	// the review's item 6: the saved index waits for the check at most LimitsWait (3 s), then shows: it can't tell
	[Fact]
	public async Task ACheckThatNeverAnswers_HoldsTheSavedIndexThreeSecondsAtMost()
	{
		using (var first = await SignedIn())
		{
			await first.Index.GetAsync();
			await Settle(first.Index);
		}

		var never = new TaskCompletionSource<SiloProfileLimits?>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var second = await SignedIn(waitForCheck: false, limits: _ => never.Task);
		var watch = System.Diagnostics.Stopwatch.StartNew();
		Assert.Equal(3, (await second.Index.SavedAsync())!.Entries.Count);
		Assert.InRange(watch.Elapsed.TotalSeconds, 2.8, 6);
		never.SetResult(null);
	}

	// the review's item 6: a Jellyfin sign-in asks no limits, at the start or at a read, and keeps none
	[Fact]
	public async Task AJellyfinSignIn_AsksNoLimits_AndKeepsNone()
	{
		var asked = 0;
		using var jellyfin = await SignedIn(native: false, limits: _ => { Interlocked.Increment(ref asked); return Task.FromResult(_limits); });
		Assert.True(jellyfin.Index.LimitsChecked(HomeCache.FileKey(Url, User)).IsCompletedSuccessfully);
		Assert.Equal(3, (await jellyfin.Index.GetAsync())!.Entries.Count);
		await Settle(jellyfin.Index);
		Assert.Equal(0, asked);
		Assert.False(Directory.Exists(Path.Combine(_folder, "LibraryIndex", "Limits")) && Directory.EnumerateFiles(Path.Combine(_folder, "LibraryIndex", "Limits")).Any());
	}

	// the review's Minor 4: the read again starts at the page size a slow server taught the reads before (the drop forgot every note)
	[Fact]
	public async Task TheReadAgainForStricterLimits_KeepsThePageSizeSlowPagesTaught()
	{
		_films.AddRange(Enumerable.Range(3, 247).Select(Film)); // 250: a first page of 200, then pages of the learned size
		using (var first = await SignedIn())
		{
			await first.Index.GetAsync();
			await Settle(first.Index);
		}

		// a slow server taught it 300 titles a page (the note the reads keep on this PC; the default is 1,000, the least carried 250)
		var note = Path.Combine(_folder, "LibraryIndex", "Reads", HomeCache.FileKey(Url, User) + ".json");
		var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(note))!;
		json["TitlesPage"] = 300;
		File.WriteAllText(note, json.ToJsonString());

		_limits = new SiloProfileLimits("PG-13", null, false);
		_asked.Clear();
		using var second = await SignedIn();
		await Settle(second.Index);
		Assert.Equal(250, second.Index.Current!.Entries.Count);
		var later = _asked.Where(x => x.Start > 0).ToList();
		Assert.NotEmpty(later);
		Assert.All(later, x => Assert.Equal(300, x.Limit));
	}

	[Fact]
	public async Task TheSameOrLooserLimits_OrNoneToRead_KeepTheSavedIndex()
	{
		_limits = new SiloProfileLimits("R", 16, false);
		using (var first = await SignedIn())
		{
			await first.Index.GetAsync();
			await Settle(first.Index);
		}

		foreach (var limits in new SiloProfileLimits?[] { new("R", 16, false), new("NC-17", null, false), null })
		{
			_limits = limits; // the same, looser, or not read (a failed read, a Jellyfin server)
			var pages = _pages;
			using var again = await SignedIn();
			Assert.Equal(3, (await again.Index.SavedAsync())!.Entries.Count);
			await Settle(again.Index);
			Assert.Equal(pages, _pages);
		}
	}

	[Theory]
	[InlineData(null, null, false, "PG-13", null, false, true)]   // a limit added
	[InlineData("R", null, false, "PG-13", null, false, true)]    // a lower rating
	[InlineData("PG-13", null, false, "R", null, false, false)]   // a higher one
	[InlineData("PG-13", null, false, "PG-13", 12, false, true)]  // an advisory age added
	[InlineData("PG-13", 12, false, "PG-13", 10, false, true)]    // a lower advisory age
	[InlineData("PG-13", 10, false, "PG-13", 12, false, false)]   // a higher one
	[InlineData("PG-13", 12, false, "PG-13", 12, true, true)]     // advisory ages now required
	[InlineData("PG-13", 12, true, "PG-13", 12, false, false)]    // no longer required
	[InlineData("FSK 12", null, false, "FSK 16", null, false, true)] // a rating of unknown age, changed: taken as stricter
	[InlineData("PG", null, false, null, null, false, false)]     // the limit removed
	public void Stricter_IsAnyLimitThatMayHideATitleTheOldOnesShowed(string? rating, int? age, bool require, string? nowRating, int? nowAge, bool nowRequire, bool stricter) =>
		Assert.Equal(stricter, new SiloProfileLimits(nowRating, nowAge, nowRequire).StricterThan(new SiloProfileLimits(rating, age, require)));

	[Fact]
	public void TheLimits_AreReadFromSilosProfile()
	{
		using var set = System.Text.Json.JsonDocument.Parse("""{"id":"p","max_content_rating":"PG-13","max_advisory_age":12,"require_advisory_age":true}""");
		using var none = System.Text.Json.JsonDocument.Parse("""{"id":"p","max_content_rating":"","max_advisory_age":null,"require_advisory_age":false}""");
		Assert.Equal(new SiloProfileLimits("PG-13", 12, true), SiloProfileLimits.Of(set.RootElement));
		Assert.Equal(SiloProfileLimits.None, SiloProfileLimits.Of(none.RootElement)); // Silo's "empty means none"
	}

	[Fact]
	public void AnIndexReadBefore1112_CountsAsReadUnderNoLimit() =>
		Assert.Equal((true, false), (new SiloProfileLimits("PG", null, false).StricterThan(null), SiloProfileLimits.None.StricterThan(null)));
}
