using System.Collections.Concurrent;
using System.Net;
using System.Reactive.Linq;
using FluentFin.Core.Services;
using FluentFin.Core.Tests.Outside;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S9): Silo's signed, expiring pictures in Nixie's caches (<see cref="SiloArtKeeper"/>). A picture is kept under its
/// stable address, never its signature; a saved page's picture is drawn from the disk, or signed again by one read of its item; an expired
/// or refused URL is signed again once per item and expiry, within the budget; no token goes with a picture and no log line has a signature.
/// The fake server here is Silo's artwork rule (the fake server's <c>silonative_play.artwork</c>, the QA server's): a URL is good until its
/// <c>exp</c> on the server's clock, then 404.
/// </summary>
public sealed class SiloArtKeeperTests : IDisposable
{
	private const string Server = "http://localhost:8290";
	private static readonly Guid User = Guid.Parse("11111111-2222-3333-4444-555555555555");
	private static readonly Guid Film = Guid.Parse("02c00103-0000-0000-0000-000000000603");
	private static readonly Guid Show = Guid.Parse("02c10303-0000-0000-0000-000000073587");

	private readonly ITestOutputHelper output;
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-siloart-test-" + Guid.NewGuid().ToString("N"));

	// the clocks: this PC's and the server's (the same unless a test moves one)
	private DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
	private DateTimeOffset _serverNow;

	public SiloArtKeeperTests(ITestOutputHelper output) => (this.output, _serverNow) = (output, _now);

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (Exception ex) when (ex is DirectoryNotFoundException or IOException)
		{
		}
	}

	// ---- the fake server and the store ----

	private static string Path_(Guid owner, string what, int width) => $"/api/v2/artwork/tmdb/{owner:N}/{what}/w{width}.abc.webp";

	private string Signed(Guid owner, string what, int width, int liveSeconds = 3600, string sig = "S1") =>
		$"{Path_(owner, what, width)}?exp={(_serverNow + TimeSpan.FromSeconds(liveSeconds)).ToUnixTimeSeconds()}&sig={sig}";

	private sealed class Store : ISiloArtwork
	{
		public ConcurrentDictionary<(Guid, string), string> Urls { get; } = new();

		public string? Find(Guid owner, string kind, string? tag, int width) => Urls.GetValueOrDefault((owner, kind));
	}

	private sealed record Seen(string Url, string? Authorization, IReadOnlyList<string> Headers, string? Agent = null);

	private sealed class Fake
	{
		public ConcurrentQueue<Seen> Requests { get; } = new();
		public Func<string, HttpResponseMessage?>? Override { get; set; }
	}

	private (SiloArtKeeper Keeper, Store Store, Fake Fake, List<Guid> Rereads, CoreListLogger<SiloArtKeeper> Log) Make(
		HomeCache? homeCache = null, Store? store = null, Action<Guid, Store>? reread = null, SiloBudget? budget = null, ISiloArtwork? artwork = null)
	{
		store ??= new Store();
		var fake = new Fake();
		var rereads = new List<Guid>();
		var log = new CoreListLogger<SiloArtKeeper>();
		var http = new HttpClient(new FuncHandler(request =>
		{
			var url = request.RequestUri!.OriginalString;
			fake.Requests.Enqueue(new Seen(url, request.Headers.Authorization?.ToString(), [.. request.Headers.Select(h => h.Key)],
				request.Headers.TryGetValues("User-Agent", out var agent) ? string.Join(" ", agent) : null));
			if (fake.Override?.Invoke(url) is { } answer)
			{
				return answer;
			}

			// Silo's artwork: good until exp on the server's clock, then 404 not_found
			var exp = SiloArtKeeper.ExpiryOf(url);
			if (exp is null || !url.Contains("sig=", StringComparison.Ordinal) || DateTimeOffset.FromUnixTimeSeconds(exp.Value) <= _serverNow)
			{
				return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"type":"about:blank#not_found","title":"Artwork not found."}""") };
			}

			return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("picture:" + request.RequestUri.AbsolutePath)) };
		}));
		var keeper = new SiloArtKeeper(_folder, homeCache, http, ownsHttp: true, () => artwork ?? store,
			(owner, _) =>
			{
				lock (rereads)
				{
					rereads.Add(owner);
				}

				reread?.Invoke(owner, store);
				return Task.CompletedTask;
			},
			() => budget, () => (Server, User), () => _now, log);
		return (keeper, store, fake, rereads, log);
	}

	private HomeCache NewHomeCache(string? folder = null) =>
		new(folder ?? Path.Combine(_folder, "HomeCache"), Observable.Never<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);

	private static Uri At(string url) => ServerImages.Resolve(Server, url)!;

	private static string Text(byte[]? bytes) => bytes is null ? "(none)" : System.Text.Encoding.UTF8.GetString(bytes);

	private int PicturesOnDisk() => Directory.Exists(Path.Combine(_folder, "Pictures")) ? Directory.GetFiles(Path.Combine(_folder, "Pictures")).Length : 0;

	// ---- keys ----

	[Fact]
	public void AKey_IsThePicturesAddress_NeverItsSignature()
	{
		var a = At("/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp?exp=1796270400&sig=N-9GS9mM5PZA");
		var b = At("/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp?exp=1796299999&sig=other");
		Assert.Equal(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(b));
		Assert.Equal(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(new Uri("HTTP://LOCALHOST:8290/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp")));
		Assert.Equal(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(Server + "/", "/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp?sig=x&exp=1"));

		// another size, another path (paths are case-sensitive), another server, another parameter that isn't the signature: another picture
		Assert.NotEqual(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(At("/api/v2/artwork/tmdb/movies/603/poster/w780.abc.webp?exp=1&sig=x")));
		Assert.NotEqual(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(At("/api/v2/artwork/tmdb/movies/603/Poster/w500.abc.webp?exp=1&sig=x")));
		Assert.NotEqual(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(new Uri("http://localhost:8291/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp")));
		Assert.NotEqual(SiloArtKeeper.KeyOf(a), SiloArtKeeper.KeyOf(At("/api/v2/artwork/tmdb/movies/603/poster/w500.abc.webp?fmt=avif&exp=1&sig=x")));
		Assert.Null(SiloArtKeeper.KeyOf(new Uri("file:///C:/a.webp")));

		Assert.Equal("/api/v2/artwork/a/w500.webp?fmt=avif", SiloArtKeeper.Unsigned("/api/v2/artwork/a/w500.webp?exp=1&fmt=avif&sig=x#f"));
		Assert.Equal("https://cdn.example/a.webp", SiloArtKeeper.Unsigned("https://cdn.example/a.webp?Expires=1&Signature=x&Key-Pair-Id=k&X-Amz-Date=d"));
		Assert.Equal(1796270400L, SiloArtKeeper.ExpiryOf("/a?sig=x&exp=1796270400"));
		Assert.Null(SiloArtKeeper.ExpiryOf("/a?sig=x"));
	}

	// ---- 1: a rotated signature finds the same file; the cache doesn't grow with signatures ----

	[Fact]
	public async Task ARotatedSignature_FindsTheSameFile_WithNoRequest()
	{
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, sig: "S1");
		var first = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		Assert.Equal("picture:" + Path_(Film, "poster", 500), Text(await keeper.GetBytesAsync(At(first))));
		Assert.Single(fake.Requests);

		for (var i = 2; i < 6; i++)
		{
			store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 3600 + i, sig: "S" + i);
			var again = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
			Assert.NotEqual(first, again);
			Assert.True(keeper.Knows(At(again)));
			Assert.Equal("picture:" + Path_(Film, "poster", 500), Text(await keeper.GetBytesAsync(At(again))));
		}

		Assert.Single(fake.Requests); // drawn from the disk every time
		Assert.Equal(1, PicturesOnDisk());
		Assert.Empty(rereads);
	}

	// 1.21.1 (the review): a poster changed on Silo since it was saved here is asked for; its old file isn't taken for it
	[Fact]
	public async Task AChangedPoster_WhoseOldOneIsSaved_IsAskedFor()
	{
		using var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		using var _k = keeper;
		await keeper.ListLoaded();
		var silo = new FakeSilo().WithFilms(2);
		var client = await SiloIndexReadsTests.Client(silo);
		var index = await SiloIndexReadsTests.IndexOf(client, 2);
		var (same, changed) = (SiloIndexReadsTests.Film(0), SiloIndexReadsTests.Film(1));
		foreach (var (film, tag) in new[] { (same, index[same].PrimaryTag), (changed, "old") }) // drawn, and so saved, the last time
		{
			store.Urls[(film, "Primary")] = Signed(film, "poster", 500);
			Assert.NotNull(await keeper.GetBytesAsync(ServerImages.Resolve(client.BaseUrl, keeper.Find(store, client.BaseUrl, film, "Primary", tag, 302)!)!));
		}

		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(_folder, "ids"), "test"), usePictures: false);
		using var art = ServerImages.SiloForTests(client.Artwork!); // a new session: no address known
		using var scope = ServerImages.KeeperForTests(keeper);

		Assert.False(client.LacksPicture(index[same].ToDto()));
		Assert.True(client.LacksPicture(index[changed].ToDto()));
		Assert.Equal([changed], await client.ReadPicturesAsync([.. index.Values.Select(x => x.ToDto())]));
		Assert.Equal(1, silo.DetailRequests);
		Assert.False(client.LacksPicture(index[changed].ToDto()));
	}

	// 1.21.1 (the review): a page of 5,000 cards looked for a file per card on the page's thread, and again after each 12 posters
	[Fact]
	public async Task APageOf5000_LooksForItsSavedPosters_Once_AndNeverOnThePagesThread()
	{
		const int Count = 5000;
		using var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		using var _k = keeper;
		await keeper.ListLoaded();
		var silo = new FakeSilo().WithFilms(Count);
		var client = await SiloIndexReadsTests.Client(silo);
		var cards = Enumerable.Range(0, Count).Select(i => new BaseItemDto
		{
			Id = SiloIndexReadsTests.Film(i), Type = BaseItemDto_Type.Movie,
			ImageTags = new() { AdditionalData = new Dictionary<string, object> { ["Primary"] = SiloArtwork.TagOf(silo.PosterOf(i))! } },
		}).ToList();
		var index = await SiloIndexReadsTests.IndexOf(client, Count); // (the ids Silo knows them by)
		foreach (var card in cards) // every one in the saved list, its file gone: the longest look
		{
			store.Urls[(card.Id!.Value, "Primary")] = Signed(card.Id.Value, "poster", 500);
			keeper.Find(store, Server, card.Id.Value, "Primary", $"{card.ImageTags!.AdditionalData["Primary"]}", 302);
		}

		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(_folder, "ids"), "test"), usePictures: false);
		client.IndexLookup = ids => ids.Where(index.ContainsKey).ToDictionary(x => x, x => index[x]);
		using var page = new PageThread();
		var looks = new Looks(keeper);
		var drawn = 0;
		var (pictures, start) = await page.Run(() =>
		{
			ServerImages.SiloForTests(client.Artwork!);
			ServerImages.KeeperForTests(looks);
			var made = new SiloRowPictures(() => client, () => cards, came => drawn += came.Count);
			var watch = System.Diagnostics.Stopwatch.StartNew();
			made.Again();
			return (made, watch.Elapsed);
		});
		await pictures.Read;

		var all = await page.Run(() =>
		{
			using var art = ServerImages.SiloForTests(client.Artwork!);
			using var scope = ServerImages.KeeperForTests(keeper);
			var watch = System.Diagnostics.Stopwatch.StartNew();
			_ = cards.Count(client.LacksPicture);
			return watch.Elapsed;
		});
		output.WriteLine($"[ms] {Count} cards: {start.TotalMilliseconds:0.0} ms on the page's thread at the start; a look for every file {all.TotalMilliseconds:0.0} ms; {looks.Threads.Count} looks");

		Assert.Equal(SiloRowPictures.MostAVisit, silo.DetailRequests);
		Assert.Equal(SiloRowPictures.MostAVisit, drawn);
		Assert.DoesNotContain(page.Id, looks.Threads);
		Assert.InRange(looks.Threads.Count, Count, Count + SiloRowPictures.MostAVisit); // each card once, and each asked once more by the client
	}

	private sealed class Looks(ISiloArtworkKeeper keeper) : ISiloArtworkKeeper
	{
		public ConcurrentBag<int> Threads { get; } = [];

		public string? Find(ISiloArtwork store, string? baseUrl, Guid owner, string kind, string? tag, int width) => keeper.Find(store, baseUrl, owner, kind, tag, width);

		public bool HasSaved(string? baseUrl, Guid owner, string kind, string? tag)
		{
			Threads.Add(Environment.CurrentManagedThreadId);
			return keeper.HasSaved(baseUrl, owner, kind, tag);
		}
	}

	// ---- 2: saved pages ----

	[Fact]
	public async Task ASavedPage_AfterARestart_ShowsItsPicture_FromTheDisk_WithNoRequest_AndNoSignatureSaved()
	{
		var homeFolder = Path.Combine(_folder, "HomeCache");
		using (var home = NewHomeCache(homeFolder))
		{
			var (keeper, store, fake, _, _) = Make(home);
			using var _k = keeper;
			await keeper.ListLoaded();
			store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
			store.Urls[(Show, "Backdrop")] = Signed(Show, "backdrop", 1920);
			Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!)));
			Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Show, "Backdrop", "b1", 1920)!)));
			await keeper.Save();
			Assert.Equal(2, fake.Requests.Count);
		}

		// the saved list has no signature in it, only the pictures' addresses
		var saved = Directory.GetFiles(Path.Combine(_folder, "Index"));
		var text = await File.ReadAllTextAsync(Assert.Single(saved));
		Assert.DoesNotContain("sig=", text);
		Assert.DoesNotContain("exp=", text);
		Assert.Contains(Path_(Film, "poster", 500), text);

		// a day later, a new run: the store knows nothing, every signature Home was given has expired
		_now += TimeSpan.FromDays(1);
		_serverNow = _now;
		using var home2 = NewHomeCache(homeFolder);
		var (keeper2, store2, fake2, rereads2, _) = Make(home2);
		using var _k2 = keeper2;
		await keeper2.ListLoaded();
		Assert.True(keeper2.HasSaved(Server, Film, "Primary", "t1")); // 1.21.1: no card asks Silo for it
		Assert.False(keeper2.HasSaved(Server, Show, "Primary", "t1"));
		Assert.False(keeper2.HasSaved(Server, Film, "Primary", "t2")); // changed on Silo since: the one saved is the old picture
		var poster = keeper2.Find(store2, Server, Film, "Primary", "t1", 302);
		Assert.Equal(Path_(Film, "poster", 500), poster); // its unsigned address
		keeper2.Forget(At(poster!)); // its file gone: it lacks one again
		Assert.False(keeper2.HasSaved(Server, Film, "Primary", "t1"));
		Assert.True(keeper2.HasSaved(Server, Show, "Backdrop", "b1"));
		File.WriteAllText(Path.Combine(_folder, "Pictures", SiloArtKeeper.KeyOf(At(poster!))!), "picture:" + Path_(Film, "poster", 500));
		Assert.Equal("picture:" + Path_(Film, "poster", 500), Text(await keeper2.GetBytesAsync(At(poster!))));
		Assert.Equal(Path_(Show, "backdrop", 1920), keeper2.Find(store2, Server, Show, "Backdrop", "b1", 1920));
		Assert.Null(keeper2.Find(store2, Server, Show, "Logo", null, 600)); // never seen: nothing, as before
		Assert.Empty(fake2.Requests);
		Assert.Empty(rereads2);
	}

	[Fact]
	public async Task ASavedPage_WhosePictureIsNotOnDisk_IsSignedAgain_ByOneReadOfItsItem()
	{
		var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		using (keeper)
		{
			await keeper.ListLoaded();
			store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
			_ = keeper.Find(store, Server, Film, "Primary", "t1", 302);
			await keeper.Save();
		}

		_now += TimeSpan.FromDays(1);
		_serverNow = _now;
		var (keeper2, store2, fake2, rereads2, _) = Make(home, reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k2 = keeper2;
		await keeper2.ListLoaded();
		var saved = keeper2.Find(store2, Server, Film, "Primary", "t1", 302)!;
		Assert.Equal("picture:" + Path_(Film, "poster", 500), Text(await keeper2.GetBytesAsync(At(saved))));
		Assert.Equal([Film], rereads2);
		var request = Assert.Single(fake2.Requests); // only the fresh URL: the unsigned address is never asked
		Assert.Contains("sig=fresh", request.Url);
	}

	[Fact]
	public async Task HomeCache_ReadsTheSavedPicturesList_BeforeItsSavedPage()
	{
		using var silo = SessionInfo.KindForTests(ServerSessionKind.Silo);
		var homeFolder = Path.Combine(_folder, "HomeCache");
		var snapshot = new HomeSnapshot([new BaseItemDto { Id = Film, Name = "A film" }], [], [], []);
		using (var home = NewHomeCache(homeFolder))
		{
			var (keeper, store, _, _, _) = Make(home);
			using var _k = keeper;
			await keeper.ListLoaded();
			store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
			_ = keeper.Find(store, Server, Film, "Primary", "t1", 302);
			await keeper.Save();
			await home.Save(Server, User, snapshot, (await home.Get(Server, User)).ChangesSeen);
		}

		using var home2 = NewHomeCache(homeFolder);
		var (keeper2, store2, _, _, _) = Make(home2);
		using var _k2 = keeper2;
		var cached = await home2.Get(Server, User); // the saved page, read from the disk at a start
		Assert.NotNull(cached.Snapshot);
		// the moment the saved page is shown, its cards find their pictures (no wait for the list in the background)
		Assert.Equal(Path_(Film, "poster", 500), keeper2.Find(store2, Server, Film, "Primary", "t1", 302));
	}

	[Fact]
	public async Task ASignOut_TakesTheSavedPicturesList_WithIt()
	{
		var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		using var _k = keeper;
		await keeper.ListLoaded();
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
		_ = keeper.Find(store, Server, Film, "Primary", "t1", 302);
		await keeper.Save();
		Assert.Single(Directory.GetFiles(Path.Combine(_folder, "Index")));

		await home.Forget(Server, User);
		// UserFiles deletes off the caller's thread, then the list in memory goes
		var gone = false;
		for (var i = 0; i < 100 && !gone; i++)
		{
			await keeper.ListLoaded();
			gone = Directory.GetFiles(Path.Combine(_folder, "Index")).Length == 0 && keeper.Find(new Store(), Server, Film, "Primary", "t1", 302) is null;
			if (!gone)
			{
				await Task.Delay(50);
			}
		}

		Assert.True(gone, "the saved list and its copy in memory went with the sign-out");
	}

	// ---- 3: signed again, rarely ----

	[Fact]
	public async Task AnExpiredUrl_IsSignedAgainBeforeItIsAsked_ByOneReread()
	{
		var (keeper, store, fake, rereads, _) = Make(reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now; // the page sat there five minutes: its picture's URL expired before it was drawn

		Assert.NotNull(await keeper.GetBytesAsync(At(handed)));
		Assert.Equal([Film], rereads);
		var request = Assert.Single(fake.Requests); // the expired URL was never asked
		Assert.Contains("sig=fresh", request.Url);
	}

	[Fact]
	public async Task OnS2sStore_AListPictureSignedAgainByAnItemPage_IsDrawnFromThePagesSize()
	{
		// S2's SiloArtwork: a list notes the medium picture (w500); the item's page, read again, notes the large one (w780). The store
		// still answers the list's expired w500 for a card's width: the keeper takes the fresh size, never asks the expired one
		var art = new SiloArtwork();
		var (keeper, _, fake, rereads, _) = Make(artwork: art, reread: (owner, _) => art.Note(owner, "Primary", Signed(owner, "poster", 780, sig: "page")));
		using var _k = keeper;
		var tag = art.Note(Film, "Primary", Signed(Film, "poster", 500, liveSeconds: 60, sig: "list"));
		var handed = keeper.Find(art, Server, Film, "Primary", tag, 302)!;
		Assert.Contains("/w500.", handed);
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;

		Assert.Equal("picture:" + Path_(Film, "poster", 780), Text(await keeper.GetBytesAsync(At(handed))));
		Assert.Equal([Film], rereads);
		Assert.Contains("sig=page", Assert.Single(fake.Requests).Url);

		// the card drawn again (its list's address), and the page's size: both from the disk
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(art, Server, Film, "Primary", tag, 302)!)));
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(art, Server, Film, "Primary", tag, 780)!)));
		Assert.Single(fake.Requests);
	}

	[Fact]
	public async Task ANewerUrlTheStoreHas_IsTaken_WithNoReread()
	{
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, sig: "page"); // the page's own read noted a newer one

		Assert.NotNull(await keeper.GetBytesAsync(At(handed)));
		Assert.Empty(rereads);
		Assert.Contains("sig=page", Assert.Single(fake.Requests).Url);
	}

	[Fact]
	public async Task ReadsAgain_OncePerItemAndExpiry_NeverInALoop()
	{
		// the item's read brings nothing newer (the store keeps the expired URL): the placeholder stays, and asking again reads nothing more
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		store.Urls[(Film, "Backdrop")] = Signed(Film, "backdrop", 1920, liveSeconds: 60);
		var poster = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		var backdrop = keeper.Find(store, Server, Film, "Backdrop", "b1", 1920)!;
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;

		// the poster and the backdrop at once (one expiry): one read of the item
		var both = await Task.WhenAll(keeper.GetBytesAsync(At(poster)), keeper.GetBytesAsync(At(backdrop)));
		for (var i = 0; i < 5; i++)
		{
			Assert.Null(await keeper.GetBytesAsync(At(poster)));
		}

		Assert.All(both, Assert.Null);
		Assert.Equal([Film], rereads);
		Assert.Equal(1, keeper.RereadsThisHour);
	}

	[Fact]
	public async Task ARefusal_MidWay_IsSignedAgain_AndTriedOnce()
	{
		// the URL looked good on this PC's clock, but its signature expired at the server before the picture was asked (mid-way)
		var (keeper, store, fake, rereads, _) = Make(reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, liveSeconds: 7200, sig: "fresh"));
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		_serverNow += TimeSpan.FromMinutes(2);

		Assert.NotNull(await keeper.GetBytesAsync(At(handed)));
		Assert.Equal([Film], rereads);
		Assert.Equal(2, fake.Requests.Count); // the refused one, then the fresh one
	}

	[Fact]
	public async Task ACutOffAnswer_IsTriedOnceMore_ThenThePlaceholderStays()
	{
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		var cut = 0;
		fake.Override = _ => Interlocked.Increment(ref cut) <= 1 ? CutOff() : null;
		Assert.NotNull(await keeper.GetBytesAsync(At(handed))); // cut off, then whole
		Assert.Equal(2, fake.Requests.Count);

		// a picture that never comes: two asks, then nothing more (no loop), nothing written
		store.Urls[(Show, "Primary")] = Signed(Show, "poster", 500);
		var never = keeper.Find(store, Server, Show, "Primary", "t2", 302)!;
		fake.Override = url => url.Contains(Show.ToString("N"), StringComparison.Ordinal) ? CutOff() : null;
		Assert.Null(await keeper.GetBytesAsync(At(never)));
		Assert.Equal(4, fake.Requests.Count);
		Assert.Empty(rereads);
		Assert.Equal(1, PicturesOnDisk());

		static HttpResponseMessage CutOff()
		{
			var content = new ByteArrayContent([1, 2, 3]);
			content.Headers.ContentLength = 1000;
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
		}
	}

	/// <summary>1.22: a 429 that names its wait isn't asked again at once, and the wait is there for the card's next try (a minute at most).</summary>
	[Theory]
	[InlineData(20, 1, 20)]
	[InlineData(900, 1, 60)]
	[InlineData(null, 2, null)] // no wait named: once more at once, as before
	public async Task ABusyServersWait_IsKept(int? asks, int requests, int? left)
	{
		var (keeper, store, fake, _, _) = Make();
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
		var url = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		fake.Override = _ =>
		{
			var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
			busy.Headers.RetryAfter = asks is { } seconds ? new(TimeSpan.FromSeconds(seconds)) : null;
			return busy;
		};

		Assert.Null(await keeper.GetBytesAsync(At(url)));
		Assert.Equal(requests, fake.Requests.Count);
		Assert.Equal(left, (int?)keeper.PauseLeft(At(url))?.TotalSeconds);

		_now += TimeSpan.FromSeconds(61);
		Assert.Null(keeper.PauseLeft(At(url)));
		fake.Override = null;
		Assert.NotNull(await keeper.GetBytesAsync(At(url)));
	}

	[Fact]
	public async Task ASpentBudget_ReadsNothingAgain()
	{
		var budget = SiloBudget.Fresh();
		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			budget.Count();
		}

		var (keeper, store, fake, rereads, _) = Make(budget: budget, reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;

		Assert.Null(await keeper.GetBytesAsync(At(handed)));
		Assert.Empty(rereads);
	}

	[Fact]
	public async Task ReadsAgain_AtMostTheHourlyMost()
	{
		var (keeper, store, _, rereads, _) = Make(reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k = keeper;
		var handed = new List<string>();
		for (var i = 0; i < SiloArtKeeper.RereadsHourlyMost + 20; i++)
		{
			var owner = Guid.NewGuid();
			store.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, liveSeconds: 60);
			handed.Add(keeper.Find(store, Server, owner, "Primary", null, 302)!);
		}

		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;
		var got = await Task.WhenAll(handed.Select(url => keeper.GetBytesAsync(At(url))));
		Assert.Equal(SiloArtKeeper.RereadsHourlyMost, rereads.Count);
		Assert.Equal(SiloArtKeeper.RereadsHourlyMost, got.Count(x => x is not null));

		// the next hour reads again, and an item not read in the last one is read now (a read not made is not remembered: review m2)
		_now += TimeSpan.FromHours(1);
		var notRead = handed[Array.FindIndex(got, x => x is null)];
		Assert.NotNull(await keeper.GetBytesAsync(At(notRead)));
		Assert.Equal(SiloArtKeeper.RereadsHourlyMost + 1, rereads.Count);
	}

	[Fact]
	public async Task AReadThatFailed_IsAskedAgainByTheNextLoad_NotRememberedForTheRun()
	{
		// the item's read fails once (a dropped connection): the next time the picture is drawn, it is read again and the picture comes
		var fails = 1;
		var (keeper, store, _, rereads, _) = Make(reread: (owner, s) =>
		{
			if (Interlocked.Decrement(ref fails) >= 0)
			{
				throw new HttpRequestException("dropped");
			}

			s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh");
		});
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;

		Assert.Null(await keeper.GetBytesAsync(At(handed)));
		Assert.NotNull(await keeper.GetBytesAsync(At(handed)));
		Assert.Equal([Film, Film], rereads);
	}

	[Fact]
	public async Task APictureThatIsReallyGone_CostsOneReadOfItsItem_ThenNoneForTheRun()
	{
		// the server refuses every link of this picture, the freshly signed one too (the artwork was removed): one read in the first
		// load (not one before the ask and one after the refusal), and none in the next
		var (keeper, store, fake, rereads, _) = Make(reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k = keeper;
		fake.Override = url => url.Contains(Film.ToString("N"), StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.NotFound) : null;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var handed = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		_now += TimeSpan.FromMinutes(5);
		_serverNow = _now;

		Assert.Null(await keeper.GetBytesAsync(At(handed)));
		Assert.Single(rereads);
		_now += TimeSpan.FromHours(2); // its fresh link expired too: still no read
		_serverNow = _now;
		Assert.Null(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!)));
		Assert.Single(rereads);
	}

	[Fact]
	public async Task TheClose_WritesWhatWasNotedInItsLastSeconds()
	{
		// noted a second before the close: Dispose writes the list (the timer's write waits SaveAfter)
		var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		await keeper.ListLoaded();
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
		_ = keeper.Find(store, Server, Film, "Primary", "t1", 302);
		keeper.Dispose();

		var saved = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "Index")));
		Assert.Contains(Path_(Film, "poster", 500), await File.ReadAllTextAsync(saved));
	}

	[Fact]
	public async Task AClockAheadOfTheServers_StillDrawsThePicture()
	{
		// this PC's clock runs two hours ahead: every URL looks expired here; the server is the judge
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 3600);
		_now += TimeSpan.FromHours(2);
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!)));
		Assert.Single(fake.Requests);
		Assert.True(rereads.Count <= 1);
	}

	// ---- the UI thread: a load started there does its work elsewhere (review, Major 1) ----

	// one thread and its queue, as the UI's DispatcherQueue context is: whatever is posted to it runs on that thread
	private sealed class OneThread : SynchronizationContext, IDisposable
	{
		private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

		public OneThread()
		{
			Thread = new Thread(() =>
			{
				SetSynchronizationContext(this);
				foreach (var (callback, state) in _queue.GetConsumingEnumerable())
				{
					callback(state);
				}
			}) { IsBackground = true };
			Thread.Start();
		}

		public Thread Thread { get; }

		public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

		public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

		public Task<T> Run<T>(Func<T> work)
		{
			var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
			Post(_ =>
			{
				try
				{
					done.SetResult(work());
				}
				catch (Exception ex)
				{
					done.SetException(ex);
				}
			}, null);
			return done.Task;
		}

		public void Dispose() => _queue.CompleteAdding();
	}

	private sealed class Watched(Store inner) : ISiloArtwork
	{
		public ConcurrentBag<int> Threads { get; } = [];

		public string? Find(Guid owner, string kind, string? tag, int width)
		{
			Threads.Add(Environment.CurrentManagedThreadId);
			return inner.Find(owner, kind, tag, width);
		}
	}

	[Fact]
	public async Task ALoadStartedOnTheUiThread_ReadsTheStoreDiskAndServer_OffIt()
	{
		var store = new Store();
		var watched = new Watched(store);
		var (keeper, _, fake, _, _) = Make(store: store, artwork: watched);
		using var _k = keeper;
		var handlerThreads = new ConcurrentBag<int>();
		fake.Override = _ =>
		{
			handlerThreads.Add(Environment.CurrentManagedThreadId);
			return null;
		};
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
		using var ui = new OneThread();

		// the card's binding (on the UI thread, as ServerImages asks), then its picture asked from there
		var load = await ui.Run(() =>
		{
			var handed = keeper.Find(watched, Server, Film, "Primary", "t1", 302)!;
			watched.Threads.Clear();
			return keeper.GetBytesAsync(At(handed));
		});

		Assert.NotNull(await load);
		Assert.NotEmpty(watched.Threads); // the load asked the store (the URL's newest) and the server
		Assert.NotEmpty(handlerThreads);
		Assert.DoesNotContain(ui.Thread.ManagedThreadId, watched.Threads);
		Assert.DoesNotContain(ui.Thread.ManagedThreadId, handlerThreads);
	}

	// ---- 5: no token, no signature in a log ----

	[Fact]
	public async Task APicture_GoesWithNoToken_ExactlyAsSigned_AndNoLogLineHasASignature()
	{
		var (keeper, store, fake, _, log) = Make(reread: (_, _) => throw new HttpRequestException("down"));
		using var _k = keeper;
		var signed = Signed(Film, "poster", 500, sig: "SECRET-SIG");
		store.Urls[(Film, "Primary")] = signed;
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!)));
		var request = Assert.Single(fake.Requests);
		Assert.Equal(Server + signed, request.Url);
		Assert.Null(request.Authorization);
		Assert.DoesNotContain(request.Headers, h => h.StartsWith("X-", StringComparison.OrdinalIgnoreCase) || h.Equals("Cookie", StringComparison.OrdinalIgnoreCase));

		// failures: a refusal (expired at the server), then a re-read that fails
		store.Urls[(Show, "Primary")] = Signed(Show, "poster", 500, sig: "SECRET-SIG");
		_serverNow += TimeSpan.FromDays(2);
		Assert.Null(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Show, "Primary", "t2", 302)!)));
		Assert.NotEmpty(log.Entries);
		Assert.All(log.Entries, e =>
		{
			Assert.DoesNotContain("SECRET-SIG", e.Message);
			Assert.DoesNotContain("sig=", e.Message);
			Assert.DoesNotContain("exp=", e.Message);
			Assert.DoesNotContain("/api/v2/artwork", e.Message);
		});
	}

	// ---- 6: 1.12.1, pictures Silo hands out with no signature (TMDb's and TVDB's own addresses, its static pictures) ----
	// The owner's real server (1.12.0, 2026-12-04) gave its posters as image.tmdb.org and TVDB banner URLs, unsigned: none was ever asked,
	// each cost a read of its item "to sign it again", and every card stayed blank. The QA server and the fake sign everything.

	private const string Outside = "https://posters.example.test";

	private static string OutsidePoster(Guid owner, int width = 300) => $"{Outside}/t/p/w{width}/{owner:N}.jpg";

	// the outside host: a public picture is there for anyone (no signature, no token); a path under /gone/ is refused
	private static HttpResponseMessage? OutsideHost(string url) =>
		!url.StartsWith(Outside + "/", StringComparison.Ordinal) ? null
		: url.Contains("/gone/", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Forbidden)
		: new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("picture:" + new Uri(url).AbsolutePath)) };

	[Fact]
	public async Task APictureWithNoSignature_OnAnotherHost_IsAskedAsItIs_WithNoReadOfItsItem_AndNoToken()
	{
		using var silo = SessionInfo.KindForTests(ServerSessionKind.Silo);
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		using var _s = ServerImages.SiloForTests(store);
		using var _h = ServerImages.KeeperForTests(keeper);
		fake.Override = OutsideHost;
		var poster = OutsidePoster(Film);
		store.Urls[(Film, "Primary")] = poster;

		// the card's address is the outside one as Silo gave it, and the keeper draws it
		var handed = ServerImages.ItemImage(Server, Film.ToString(), "Primary", fillHeight: 302, tag: "t1")!;
		Assert.Equal(poster, handed.OriginalString);
		Assert.True(keeper.Knows(handed));

		Assert.Equal($"picture:/t/p/w300/{Film:N}.jpg", Text(await keeper.GetBytesAsync(handed)));
		var request = Assert.Single(fake.Requests);
		Assert.Equal(poster, request.Url); // as it is: nothing added
		Assert.Null(request.Authorization);
		Assert.DoesNotContain(request.Headers, h => h.StartsWith("X-", StringComparison.OrdinalIgnoreCase) || h.Equals("Cookie", StringComparison.OrdinalIgnoreCase));
		Assert.Empty(rereads);

		// drawn again: from the disk
		Assert.NotNull(await keeper.GetBytesAsync(handed));
		Assert.Single(fake.Requests);

		// a root-relative one with no signature (Silo's static pictures) is asked as it is on the server's address
		fake.Override = url => url == Server + "/images/collection-templates/a.webp"
			? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([7, 7, 7]) }
			: null;
		store.Urls[(Show, "Primary")] = "/images/collection-templates/a.webp";
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Show, "Primary", "t2", 252)!)));
		Assert.Empty(rereads);
		Assert.Equal(0, keeper.RereadsThisHour);
	}

	[Fact]
	public async Task AFirstSignIn_WithHundredsOfOutsidePictures_ShowsThemAll_AndReadsNoItemAgain()
	{
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		fake.Override = OutsideHost;
		var handed = new List<string>();
		for (var i = 0; i < SiloArtKeeper.RereadsHourlyMost + 50; i++)
		{
			var owner = Guid.NewGuid();
			store.Urls[(owner, "Primary")] = OutsidePoster(owner, i % 2 == 0 ? 300 : 500);
			handed.Add(keeper.Find(store, Server, owner, "Primary", null, 302)!);
		}

		var got = await Task.WhenAll(handed.Select(url => keeper.GetBytesAsync(At(url))));
		Assert.All(got, Assert.NotNull);
		Assert.Empty(rereads);
		Assert.Equal(0, keeper.RereadsThisHour);
		Assert.Equal(handed.Count, fake.Requests.Count);
	}

	[Fact]
	public async Task ASavedPictureWithNoSignature_AfterARestart_NotOnDisk_IsAskedAsItIs()
	{
		var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		using (keeper)
		{
			await keeper.ListLoaded();
			store.Urls[(Film, "Primary")] = OutsidePoster(Film);
			_ = keeper.Find(store, Server, Film, "Primary", "t1", 302); // shown, never drawn (the app closed first)
			await keeper.Save();
		}

		_now += TimeSpan.FromDays(1);
		_serverNow = _now;
		var (keeper2, store2, fake2, rereads2, _) = Make(home);
		using var _k2 = keeper2;
		fake2.Override = OutsideHost;
		await keeper2.ListLoaded();
		var saved = keeper2.Find(store2, Server, Film, "Primary", "t1", 302)!;
		Assert.Equal(OutsidePoster(Film), saved);
		Assert.NotNull(await keeper2.GetBytesAsync(At(saved)));
		Assert.Equal(OutsidePoster(Film), Assert.Single(fake2.Requests).Url);
		Assert.Empty(rereads2);
	}

	[Fact]
	public async Task AListSavedBefore1121_ItsAddressesAreAskedAsTheyAreFirst_ThenSignedAgainWhenRefused()
	{
		// 1.11 and 1.12.0 saved every address without saying whether it had been signed (the owner's list): an outside poster is asked as it
		// is; a signed picture's stripped address is refused by the server, then signed again by one read of its item
		var home = NewHomeCache();
		var (keeper, store, _, _, _) = Make(home);
		using (keeper)
		{
			await keeper.ListLoaded();
			store.Urls[(Film, "Primary")] = OutsidePoster(Film);
			store.Urls[(Show, "Primary")] = Signed(Show, "poster", 500);
			_ = keeper.Find(store, Server, Film, "Primary", "t1", 302);
			_ = keeper.Find(store, Server, Show, "Primary", "t2", 302);
			await keeper.Save();
		}

		var file = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "Index")));
		var text = await File.ReadAllTextAsync(file);
		var before = System.Text.RegularExpressions.Regex.Replace(text, ",\"p\":(true|false)", "");
		Assert.NotEqual(text, before); // the new list says which were signed
		await File.WriteAllTextAsync(file, before);

		_now += TimeSpan.FromDays(1);
		_serverNow = _now;
		var (keeper2, store2, fake2, rereads2, _) = Make(home, reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k2 = keeper2;
		fake2.Override = OutsideHost;
		await keeper2.ListLoaded();
		Assert.NotNull(await keeper2.GetBytesAsync(At(keeper2.Find(store2, Server, Film, "Primary", "t1", 302)!)));
		Assert.Empty(rereads2);
		Assert.Equal("picture:" + Path_(Show, "poster", 500), Text(await keeper2.GetBytesAsync(At(keeper2.Find(store2, Server, Show, "Primary", "t2", 302)!))));
		Assert.Equal([Show], rereads2);
		Assert.Equal(3, fake2.Requests.Count); // the poster; the stripped address (refused), then the fresh one
	}

	[Fact]
	public async Task APictureWithNoSignature_ThatIsRefusedOrUnreachable_ReadsNoItemAgain_AndTheLogSaysTheHostAndWhy()
	{
		var (keeper, store, fake, rereads, log) = Make();
		using var _k = keeper;
		fake.Override = OutsideHost;
		var gone = $"{Outside}/t/p/w300/gone/{Film:N}.jpg?x-id=SECRET-QUERY";
		store.Urls[(Film, "Primary")] = gone;
		Assert.Null(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!)));
		Assert.Empty(rereads); // a read of the item can't sign a public picture
		Assert.Single(fake.Requests);

		fake.Override = url => url.StartsWith(Outside, StringComparison.Ordinal) ? throw new HttpRequestException("no route") : null;
		store.Urls[(Show, "Primary")] = OutsidePoster(Show);
		Assert.Null(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Show, "Primary", "t2", 302)!)));
		Assert.Empty(rereads);

		var lines = log.Entries.Select(e => e.Message).ToList();
		Assert.Contains(lines, l => l.Contains("posters.example.test", StringComparison.Ordinal) && l.Contains("403", StringComparison.Ordinal));
		Assert.Contains(lines, l => l.Contains("posters.example.test", StringComparison.Ordinal) && l.Contains(nameof(HttpRequestException), StringComparison.Ordinal));
		Assert.All(lines, l =>
		{
			Assert.DoesNotContain("SECRET-QUERY", l);
			Assert.DoesNotContain("/t/p/", l);
			Assert.DoesNotContain(Film.ToString("N"), l);
		});
	}

	// ---- 7: 1.12.2, the 1.12.1 review's Minors and nits ----

	// the first run: each picture noted under the tag "t1" (shown, never drawn: the app closed first) and the saved list written
	private async Task FirstRun(HomeCache home, params (Guid Owner, string Url)[] pictures)
	{
		var (keeper, store, _, _, _) = Make(home);
		using (keeper)
		{
			await keeper.ListLoaded();
			foreach (var (owner, url) in pictures)
			{
				store.Urls[(owner, "Primary")] = url;
				_ = keeper.Find(store, Server, owner, "Primary", "t1", 302);
			}

			await keeper.Save();
		}

		_now += TimeSpan.FromDays(1);
		_serverNow = _now;
	}

	// the saved list as 1.11 and 1.12.0 wrote it: the same, without saying which addresses were signed
	private async Task AsWrittenBefore1121()
	{
		var file = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "Index")));
		var text = await File.ReadAllTextAsync(file);
		var before = System.Text.RegularExpressions.Regex.Replace(text, ",\"p\":(true|false)", "");
		Assert.NotEqual(text, before);
		await File.WriteAllTextAsync(file, before);
	}

	private static string OutsideGone(Guid owner) => $"{Outside}/t/p/w300/gone/{owner:N}.jpg";

	[Theory]
	[InlineData(HttpStatusCode.BadRequest, true)]
	[InlineData(HttpStatusCode.UnprocessableEntity, true)]
	[InlineData(HttpStatusCode.Conflict, true)]
	[InlineData(HttpStatusCode.RequestTimeout, false)] // a timeout says nothing about the address
	[InlineData(HttpStatusCode.TooManyRequests, false)] // nor does a pause
	public async Task AnAddressSavedBefore1121_RefusedByAny4xx_IsSignedAgain(HttpStatusCode answer, bool signedAgain)
	{
		// (a) Silo's answer to its own picture's address without the signature need not be 401, 403, 404 or 410: 1.12.1 counted only those,
		// so any other left the card blank until its page was read again
		var home = NewHomeCache();
		await FirstRun(home, (Film, Signed(Film, "poster", 500)));
		await AsWrittenBefore1121();
		var (keeper, store, fake, rereads, _) = Make(home, reread: (owner, s) => s.Urls[(owner, "Primary")] = Signed(owner, "poster", 500, sig: "fresh"));
		using var _k = keeper;
		fake.Override = url => url.StartsWith(Server, StringComparison.Ordinal) && !url.Contains("sig=", StringComparison.Ordinal) ? new HttpResponseMessage(answer) : null;
		await keeper.ListLoaded();
		var saved = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		Assert.Equal(Path_(Film, "poster", 500), saved);

		var got = await keeper.GetBytesAsync(At(saved));

		Assert.Equal(2, fake.Requests.Count); // the saved address; then the fresh one, or the same once more
		if (signedAgain)
		{
			Assert.Equal("picture:" + Path_(Film, "poster", 500), Text(got));
			Assert.Equal([Film], rereads);
			Assert.Contains("sig=fresh", fake.Requests.Last().Url);
		}
		else
		{
			Assert.Null(got);
			Assert.Empty(rereads);
		}
	}

	[Fact]
	public async Task Newer_TakesAnAddressWithNoSignature_ASavedSignedPictureSiloNowHandsOutPublic_IsDrawnFromIt_WithNoReadOfItsItem()
	{
		// (c) Newer()'s unsigned path: a picture saved signed (1.12.1's list says so), and this run a page's read noted its item's picture
		// as Silo hands it out now, public on another host. 1.12.0's Newer took a signed URL only: the saved address was signed again by a
		// read of its item, which brought the same public one, and the card stayed blank
		var home = NewHomeCache();
		await FirstRun(home, (Film, Signed(Film, "poster", 500)));
		var (keeper, store, fake, rereads, _) = Make(home);
		using var _k = keeper;
		fake.Override = OutsideHost;
		await keeper.ListLoaded();
		var saved = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		Assert.Equal(Path_(Film, "poster", 500), saved);
		store.Urls[(Film, "Primary")] = OutsidePoster(Film); // the page's read

		Assert.Equal($"picture:/t/p/w300/{Film:N}.jpg", Text(await keeper.GetBytesAsync(At(saved))));
		Assert.Equal(OutsidePoster(Film), Assert.Single(fake.Requests).Url);
		Assert.Empty(rereads);
		Assert.NotNull(await keeper.GetBytesAsync(At(saved))); // kept: drawn again from the disk
		Assert.Single(fake.Requests);
	}

	[Fact]
	public async Task ARefusedOutsideAddressSavedBefore1121_CostsOneReadOfItsItem_ThenNoRequestUntilANewerAddress()
	{
		// (c) the owner's 1.12.0 list held TMDb's addresses without saying they were public; one TMDb no longer has: asked as it is,
		// refused, its item read once (its picture may have moved); the same address back, the card stays blank, and drawn again it asks
		// nothing (the nit: 1.12.1 asked it again at every load); a newer address from a page's read is drawn at once
		var home = NewHomeCache();
		await FirstRun(home, (Film, OutsideGone(Film)));
		await AsWrittenBefore1121();
		var (keeper, store, fake, rereads, _) = Make(home, reread: (owner, s) => s.Urls[(owner, "Primary")] = OutsideGone(owner));
		using var _k = keeper;
		fake.Override = OutsideHost;
		await keeper.ListLoaded();
		var saved = keeper.Find(store, Server, Film, "Primary", "t1", 302)!;
		Assert.Equal(OutsideGone(Film), saved);

		Assert.Null(await keeper.GetBytesAsync(At(saved)));
		Assert.Single(fake.Requests);
		Assert.Equal([Film], rereads);

		for (var i = 0; i < 3; i++)
		{
			Assert.Null(await keeper.GetBytesAsync(At(saved))); // the card drawn again (a page shown again)
		}

		Assert.Single(fake.Requests);
		Assert.Equal([Film], rereads);

		store.Urls[(Film, "Primary")] = OutsidePoster(Film);
		Assert.Equal($"picture:/t/p/w300/{Film:N}.jpg", Text(await keeper.GetBytesAsync(At(saved))));
		Assert.Equal(2, fake.Requests.Count);
		Assert.Equal([Film], rereads);
	}

	[Fact]
	public async Task ARefusedPublicAddress_IsNotAskedAgain_ForTheHold_ThenOnceMore()
	{
		// the nit: a refused public address was asked again at every load (one GET each, no item read)
		var (keeper, store, fake, rereads, _) = Make();
		using var _k = keeper;
		fake.Override = OutsideHost;
		store.Urls[(Film, "Primary")] = OutsideGone(Film);
		var card = At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!);

		for (var i = 0; i < 4; i++)
		{
			Assert.Null(await keeper.GetBytesAsync(card));
		}

		Assert.Single(fake.Requests);
		_now += SiloArtKeeper.RefusedHold - TimeSpan.FromSeconds(1);
		Assert.Null(await keeper.GetBytesAsync(card));
		Assert.Single(fake.Requests);

		_now += TimeSpan.FromSeconds(1); // the hold is over: asked once more, and held again
		Assert.Null(await keeper.GetBytesAsync(card));
		Assert.Null(await keeper.GetBytesAsync(card));
		Assert.Equal(2, fake.Requests.Count);

		_now -= TimeSpan.FromHours(2); // this PC's clock set back past the refusal: asked again (never held for longer than the hold)
		Assert.Null(await keeper.GetBytesAsync(card));
		Assert.Equal(3, fake.Requests.Count);
		Assert.Empty(rereads);
	}

	// a store whose first two answers for an owner are none, then the address a page's read noted while the card's load ran
	private sealed class NotedMidLoad(Guid owner, string url) : ISiloArtwork
	{
		private int _asked;

		public string? Find(Guid o, string kind, string? tag, int width) => o == owner && Interlocked.Increment(ref _asked) > 2 ? url : null;
	}

	[Fact]
	public async Task AnAddressThatChangesMidLoad_IsJudgedByItsOwnKind_APublicOnesRefusalReadsNoItem()
	{
		// (d) open was worked out once, for the address the load began with: a saved signed picture whose item's public address a page's
		// read noted while the load ran took that address for a signed one, and its refusal cost a read of its item
		var home = NewHomeCache();
		await FirstRun(home, (Film, Signed(Film, "poster", 500)));
		var noted = new NotedMidLoad(Film, OutsideGone(Film));
		var (keeper, store, fake, rereads, _) = Make(home, artwork: noted);
		using var _k = keeper;
		fake.Override = OutsideHost;
		await keeper.ListLoaded();
		var saved = keeper.Find(store, Server, Film, "Primary", "t1", 302)!; // the store this run knows nothing yet
		Assert.Equal(Path_(Film, "poster", 500), saved);

		Assert.Null(await keeper.GetBytesAsync(At(saved)));

		Assert.Equal(OutsideGone(Film), Assert.Single(fake.Requests).Url); // the saved address never asked: the noted one, refused
		Assert.Empty(rereads);
	}

	[Fact]
	public async Task AnAddressChangedForTheSecondTry_IsJudgedByItsOwnKind_APublicOnesHiccupIsNoRefusal()
	{
		// (d), the second try (the 1.12.2 review): a signed picture refused at the server, its item read again, and the read brought the
		// address Silo hands it out at now, public on another host, which answered a 400 (a hiccup: no refusal of a public address).
		// Judged as the signed one it replaced, the 400 was a refusal right after a read: the picture was gone for the run
		var hiccupAt = $"{Outside}/t/p/w300/hiccup/{Film:N}.jpg";
		var (keeper, store, fake, rereads, _) = Make(reread: (owner, s) => s.Urls[(owner, "Primary")] = hiccupAt);
		using var _k = keeper;
		var hiccup = true;
		fake.Override = url => url != hiccupAt ? null
			: hiccup ? new HttpResponseMessage(HttpStatusCode.BadRequest)
			: new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("picture:public")) };
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500, liveSeconds: 60);
		var card = At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!);
		_serverNow += TimeSpan.FromMinutes(2); // its signature expired at the server

		Assert.Null(await keeper.GetBytesAsync(card));
		Assert.Equal([Film], rereads);
		Assert.Equal(2, fake.Requests.Count); // the signed one refused, then the public one's 400
		Assert.Equal(hiccupAt, fake.Requests.Last().Url);

		hiccup = false; // the other host answers again: the card drawn again asks the public address, and shows it
		Assert.Equal("picture:public", Text(await keeper.GetBytesAsync(card)));
		Assert.Equal(3, fake.Requests.Count);
		Assert.Equal(hiccupAt, fake.Requests.Last().Url);
		Assert.Equal([Film], rereads);
	}

	[Fact]
	public async Task APictureRequest_SaysNixiesOwnUserAgent_OnSiloAndOnAnotherHost()
	{
		var (keeper, store, fake, _, _) = Make();
		using var _k = keeper;
		fake.Override = OutsideHost;
		store.Urls[(Film, "Primary")] = Signed(Film, "poster", 500);
		store.Urls[(Show, "Primary")] = OutsidePoster(Show);
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Film, "Primary", "t1", 302)!)));
		Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, Show, "Primary", "t2", 302)!)));

		Assert.Equal(2, fake.Requests.Count);
		Assert.All(fake.Requests, r =>
		{
			Assert.Equal(SiloArtKeeper.UserAgent, r.Agent);
			Assert.StartsWith(AppIdentity.Name + "/", r.Agent, StringComparison.Ordinal);
			Assert.Null(r.Authorization);
		});
	}

	// ---- disk ----

	[Fact]
	public async Task ThePicturesOnDisk_StayUnderTheirMost()
	{
		var (keeper, store, _, _, _) = Make();
		using var _k = keeper;
		keeper.DiskLimit = 200;
		for (var i = 0; i < 12; i++)
		{
			var owner = Guid.NewGuid();
			store.Urls[(owner, "Primary")] = Signed(owner, "poster", 500);
			Assert.NotNull(await keeper.GetBytesAsync(At(keeper.Find(store, Server, owner, "Primary", null, 302)!)));
		}

		// the first write starts a trim of its own; while it runs, one asked for here does nothing
		long Total() => new DirectoryInfo(Path.Combine(_folder, "Pictures")).EnumerateFiles().Sum(f => f.Length);
		for (var tries = 0; tries < 200; tries++)
		{
			keeper.Trim();
			if (Total() <= 200)
			{
				break;
			}

			await Task.Delay(10);
		}

		Assert.InRange(Total(), 1, 200);
	}

	// ---- ServerImages asks the keeper on Silo only ----

	private sealed class Asked : ISiloArtworkKeeper
	{
		public int Calls { get; private set; }

		public string? Find(ISiloArtwork store, string? baseUrl, Guid owner, string kind, string? tag, int width)
		{
			Calls++;
			return "/api/v2/artwork/kept/w500.k.webp";
		}
	}

	[Fact]
	public void ServerImages_AsksTheKeeper_OnSiloOnly()
	{
		using var silo = SessionInfo.KindForTests(ServerSessionKind.Silo);
		var asked = new Asked();
		using var keeper = ServerImages.KeeperForTests(asked);
		Assert.Equal(Server + "/api/v2/artwork/kept/w500.k.webp", ServerImages.ItemImage(Server, Film.ToString(), "Primary", fillHeight: 302, tag: "t")!.OriginalString);
		Assert.Equal("/api/v2/artwork/kept/w500.k.webp", ServerImages.ItemImagePath(Film, "Backdrop", "b", 1920));
		Assert.Equal(2, asked.Calls);

		using var jellyfin = SessionInfo.KindForTests(ServerSessionKind.Jellyfin);
		Assert.Equal($"{Server}/Items/{Film}/Images/Primary?fillHeight=302&tag=t", ServerImages.ItemImage(Server, Film.ToString(), "Primary", fillHeight: 302, tag: "t")!.OriginalString);
		Assert.Equal(2, asked.Calls);
	}
}
