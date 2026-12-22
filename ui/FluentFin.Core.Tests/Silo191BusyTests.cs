using System.Diagnostics;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, audit-desktop.md section 4, item 3): what the app's client does with a 429 and a 503 that carry
/// Retry-After (jellycompat-api.md 1006-1008), against a fake that answers them. From the contract, not yet a live Silo.
/// </summary>
[Collection(SessionInfoCollection.Name)] // (signs in through SiloFake.SignIn, which sets SessionInfo's statics: one at a time with the other tests that do, or its token turns up in theirs)
public sealed class Silo191BusyTests : IDisposable
{
	private readonly FakeJellyfin _server = new();
	private int _asked;

	public void Dispose() => _server.Dispose();

	private static readonly BaseItemDto Library = new() { Id = Guid.Parse("cccccccc-0000-0000-0000-000000000191"), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies };

	private void Busy(int status, int times, int retryAfter = 1) =>
		_server.Respond("/Items", request =>
		{
			var n = Interlocked.Increment(ref _asked);
			return n <= times
				? (status, """{"Error":"TooManyRequests","Message":"slow down"}""", new Dictionary<string, string> { ["Retry-After"] = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture) })
				: (200, """{"Items":[{"Id":"00000000000000000000000000000001","Type":"Movie","Name":"A"}],"TotalRecordCount":1}""", null);
		});

	[Theory]
	[InlineData(429)]
	[InlineData(503)]
	public async Task AShortAsk_IsStillWaitedOutByTheClientItself_AtTheSameSize(int status)
	{
		var client = await SiloFake.SignIn(_server);
		Busy(status, 2, retryAfter: 1);

		var page = await client.GetLibraryIndexPage(Library, 0, 1000, true, CancellationToken.None);

		Assert.Equal(1, page!.Items!.Count);
		Assert.Equal(3, _asked);
		Assert.All(_server.ApiRequests.Where(x => x.Path.Equals("/Items", StringComparison.OrdinalIgnoreCase)), x => Assert.Equal("1000", x.Query["limit"]));
	}

	// the review's Major 2: Kiota's retry handler waited a long Retry-After out three times (a 45 s page timeout, a 100 s HTTP timeout)
	// before the app saw the answer: a long ask now goes straight to the app, through the real client
	// 1.9.1 leftovers (the Silo re-review's m2): the <= 5 s rule is the index's and the sign-in's alone. Any other read (an item's
	// children here) keeps Kiota's own waits: a proxy's "Retry-After: 30" is waited out, not failed at once
	[Fact]
	public async Task ALongAsk_IsWaitedOutByKiota_ForAReadThatIsNotTheIndexs()
	{
		var client = await SiloFake.SignIn(_server);
		Busy(503, 1, retryAfter: 30);

		var read = client.GetItems(Library);
		var finished = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(2)));

		Assert.NotSame(read, finished); // still waiting (it used to give up at once: null)
		Assert.Equal(1, _asked);
	}

	[Fact]
	public async Task ALongAsk_ReachesTheIndexAtOnce_WithTheWait_AndOneRequest()
	{
		var client = await SiloFake.SignIn(_server);
		Busy(429, 100, retryAfter: 30);
		var clock = System.Diagnostics.Stopwatch.StartNew();

		var busy = await Assert.ThrowsAsync<IndexBusyException>(() => client.GetLibraryIndexPage(Library, 0, 1000, true, CancellationToken.None));

		Assert.Equal((429, TimeSpan.FromSeconds(30)), (busy.Status, busy.RetryAfter));
		Assert.Equal(1, _asked);
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"took {clock.Elapsed.TotalSeconds:0.0} s");
	}

	// the sign-in's client (JellyfinAuthenticationService.GetClient makes its HTTP client with RetryAfterHeader.CreateClient): a locked
	// name's 900 s reaches the words in a moment, not after Kiota's three waits and the 100 s HTTP timeout
	[Fact]
	public async Task ALockedName_AnsweredWith900Seconds_ReachesTheSignInAtOnce_ThroughTheRealClient()
	{
		_server.Start();
		var hits = 0;
		_server.Respond("/Users/AuthenticateByName", _ =>
		{
			Interlocked.Increment(ref hits);
			return (429, """{"Error":"TooManyRequests","Message":"locked"}""", new Dictionary<string, string> { ["Retry-After"] = "900" });
		});
		var settings = new Jellyfin.Sdk.JellyfinSdkSettings();
		settings.SetServerUrl(_server.BaseUrl);
		settings.Initialize("Nixie", "1.9.1", "pc", "dev-1");
		var api = new Jellyfin.Sdk.JellyfinApiClient(new Jellyfin.Sdk.JellyfinRequestAdapter(new Jellyfin.Sdk.JellyfinAuthenticationProvider(settings), settings, RetryAfterHeader.CreateClient()));
		var clock = System.Diagnostics.Stopwatch.StartNew();

		var ex = await Record.ExceptionAsync(() => api.Users.AuthenticateByName.PostAsync(new Jellyfin.Sdk.Generated.Models.AuthenticateUserByName { Username = "u", Pw = "p" }));

		var busy = RetryAfterHeader.Busy(ex!, _server.BaseUrl);
		Assert.Equal((429, (TimeSpan?)TimeSpan.FromSeconds(900)), busy);
		Assert.Equal(1, hits);
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"took {clock.Elapsed.TotalSeconds:0.0} s");
	}

	[Fact]
	public async Task ALongAskedPage_KeepsItsSize_WhenTheIndexWaitsItOut()
	{
		var client = await SiloFake.SignIn(_server);
		Busy(503, 1, retryAfter: 30); // busy once, then fine
		var waited = new System.Collections.Concurrent.ConcurrentQueue<TimeSpan>();
		var pages = new IndexPages([Library], (library, start, limit, total, token) => client.GetLibraryIndexPage(library, start, limit, total, token), "titles")
		{
			Wait = (span, _) => { waited.Enqueue(span); return Task.CompletedTask; },
			Pause = (_, _) => throw new InvalidOperationException("a busy answer is a wait, not a pause for a smaller page"),
		};

		Assert.True(await pages.ReadAsync(CancellationToken.None));

		Assert.Single(pages.Items());
		Assert.Contains(waited, w => w == TimeSpan.FromSeconds(30));
		var sizes = _server.ApiRequests.Where(x => x.Path.Equals("/Items", StringComparison.OrdinalIgnoreCase)).Select(x => x.Query["limit"]).Distinct().ToList();
		Assert.Single(sizes); // asked again at the size it was asked
	}

	[Fact]
	public async Task ABusyAnswerThatNamedNoWait_IsNotTheIndexsToWaitFor_AsBefore()
	{
		var plain503 = new Microsoft.Kiota.Abstractions.ApiException("x") { ResponseStatusCode = 503 };
		var plain429 = new Microsoft.Kiota.Abstractions.ApiException("x") { ResponseStatusCode = 429 };
		var asked = new Microsoft.Kiota.Abstractions.ApiException("x") { ResponseStatusCode = 503, ResponseHeaders = new Dictionary<string, IEnumerable<string>> { ["Retry-After"] = ["20"] } };

		Assert.Null(RetryAfterHeader.BusyWait(plain503, "http://silo"));
		Assert.Null(RetryAfterHeader.BusyWait(plain429, "http://silo"));
		Assert.Null(RetryAfterHeader.BusyWait(new InvalidOperationException("Too many retries performed (TooManyRequests)"), "http://silo")); // none noted for it
		Assert.Equal(TimeSpan.FromSeconds(20), RetryAfterHeader.BusyWait(asked, "http://silo"));
		await Task.CompletedTask;
	}

	[Theory]
	[InlineData("30", 30)]
	[InlineData("0", 0)]
	[InlineData("99999999999999999999", 86400)] // a day, not an overflow
	[InlineData("9223372036854775807", 86400)]
	public void RetryAfterValues_AreReadSafely_AndAtMostADay(string value, int seconds) =>
		Assert.Equal(TimeSpan.FromSeconds(seconds), RetryAfterHeader.Parse(value));

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("soon")]
	[InlineData("-5")]
	public void RetryAfterValues_ThatAreNotOnes_AreNone(string? value) => Assert.Null(RetryAfterHeader.Parse(value));

	[Fact]
	public void TheNotedWait_IsPerServer_AndForgotten()
	{
		RetryAfterHeader.Forget();
		var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests) { RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://silo-a:8296/x") };
		response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
		RetryAfterHeader.Note(response);

		Assert.Equal(TimeSpan.FromSeconds(7), RetryAfterHeader.Recent("http://silo-a:8296"));
		Assert.Null(RetryAfterHeader.Recent("http://silo-b:8296"));
		RetryAfterHeader.Forget();
		Assert.Null(RetryAfterHeader.Recent("http://silo-a:8296"));
	}

	private static BaseItemDtoQueryResult Rows(int start, int limit, int held) => new()
	{
		Items = [.. Enumerable.Range(start, Math.Max(0, Math.Min(limit, held - start))).Select(i => new BaseItemDto { Id = SiloFake.Id(i), Type = BaseItemDto_Type.Movie, Name = $"Film {i}" })],
		TotalRecordCount = held,
	};

	[Fact]
	public async Task TheIndexRead_OnABusyServer_WaitsWhatItAsked_KeepsThePageSize_AndStillReadsEveryTitle()
	{
		var asked = new System.Collections.Concurrent.ConcurrentQueue<(int Start, int Limit)>();
		var busy = 2;
		IndexPages.Ask ask = (_, start, limit, withTotal, _) =>
		{
			asked.Enqueue((start, limit));
			if (start > 0 && Interlocked.Decrement(ref busy) >= 0)
			{
				throw new IndexBusyException(429, TimeSpan.FromSeconds(30));
			}

			return Task.FromResult<BaseItemDtoQueryResult?>(Rows(start, limit, 2500));
		};
		var waits = new System.Collections.Concurrent.ConcurrentQueue<TimeSpan>();
		var pages = new IndexPages([Library], ask, "titles") { Wait = (span, _) => { waits.Enqueue(span); return Task.CompletedTask; }, Pause = (_, _) => throw new InvalidOperationException("a busy answer is a wait, not a pause for a smaller page") };

		Assert.True(await pages.ReadAsync(CancellationToken.None));

		Assert.Equal(2500, pages.Items().Count);
		Assert.Equal(2500, pages.Items().Select(x => x.Item.Id).Distinct().Count());
		Assert.NotEmpty(waits);
		Assert.All(waits, w => Assert.InRange(w, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30)));
		Assert.All(asked.Where(x => x.Start > 0), x => Assert.Equal(IndexPages.PageSize, x.Limit)); // never halved
		Assert.Equal(IndexPages.PageSize, pages.PageSizeNow);
	}

	[Fact]
	public async Task TheIndexRead_OnAServerThatStaysBusy_StopsAfterTheTries_NotForever()
	{
		var count = 0;
		IndexPages.Ask ask = (_, start, limit, _, _) =>
		{
			Interlocked.Increment(ref count);
			throw new IndexBusyException(503, TimeSpan.FromSeconds(1));
		};
		var pages = new IndexPages([Library], ask, "titles") { Wait = (_, _) => Task.CompletedTask };

		Assert.False(await pages.ReadAsync(CancellationToken.None));
		Assert.InRange(count, 3, 3 * IndexPages.AtOnce);
	}
}
