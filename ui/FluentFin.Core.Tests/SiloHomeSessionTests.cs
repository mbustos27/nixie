using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Subjects;
using System.Text;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S4; the review's test ask): Home's writes through S1's real native session (<see cref="SiloSessions"/> over
/// <see cref="SiloApi"/>), not a stand-in: each one as the signed-in profile (its bearer, <c>X-Profile-Id</c>, and <c>X-Profile-Token</c> for a
/// PIN profile), never as another profile and never without the profile's headers; after a profile switch, as the new one.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloHomeSessionTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-s4-session-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly HomeWrites _silo = new();
	private readonly SiloSessions _sessions;
	private readonly SiloClient _client;
	private readonly CoreListLogger<SiloClient> _log = new();

	/// <summary>S1's fake Silo, with the writes Home adds answered (and every request's headers kept).</summary>
	private sealed class HomeWrites : DelegatingHandler
	{
		private readonly Lock _lock = new();

		public HomeWrites() => InnerHandler = Native;

		public FakeNativeSilo Native { get; } = new();

		public List<(string Method, string Path, string? Bearer, string? Profile, string? ProfileToken)> Writes { get; } = [];

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (request.Method != HttpMethod.Get && !path.StartsWith("/api/v2/auth/", StringComparison.Ordinal))
			{
				lock (_lock)
				{
					Writes.Add((request.Method.Method, path, request.Headers.Authorization?.Parameter,
						request.Headers.TryGetValues("X-Profile-Id", out var p) ? p.Single() : null, request.Headers.TryGetValues("X-Profile-Token", out var t) ? t.Single() : null));
				}
			}

			if (path == "/api/v2/sync/progress")
			{
				return new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent("""{"items":[{"media_item_id":"movie-tmdb-603","status":"success","index":0}],"summary":{"total":1,"succeeded":1,"failed":0}}""", Encoding.UTF8, "application/json"),
				};
			}

			if (path.StartsWith("/api/v2/progress/", StringComparison.Ordinal) || path.StartsWith("/api/v2/home/dismissals/", StringComparison.Ordinal))
			{
				return new HttpResponseMessage(HttpStatusCode.NoContent);
			}

			return await base.SendAsync(request, cancellationToken);
		}
	}

	public SiloHomeSessionTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(new ObservableCollection<SavedServer>());
		_sessions = new SiloSessions(settings.Object, null, _homeCache, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		};
		_client = new SiloClient(_sessions, _homeCache, Path.Combine(_folder, "Data"), _log) { UsePictures = false };
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private async Task SignIn()
	{
		var kept = SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 28_800) { AccountId = "acct-1" }, "p-main", null, null, DateTimeOffset.UtcNow);
		_sessions.UseNative(Silo, Main, kept, "qa", remembered: false);
		await _client.Initialize(Silo, new AuthenticationResult { AccessToken = "", ServerId = "srv", User = new UserDto { Id = Main, Name = "Main", ServerId = "srv" } });
	}

	private static readonly Guid Film = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-603");

	// every write Home makes, once each
	private async Task WriteAll()
	{
		var film = new BaseItemDto { Id = Film, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto() };
		Assert.NotNull(await _client.SetIsFavorite(film, true));
		Assert.NotNull(await _client.SetPlayed(film, true));
		Assert.Equal(["[mark] favorite: taken (Movie)", "[mark] watched: taken (Movie)"], _log.Entries.Select(x => x.Message).Where(x => x.StartsWith("[mark]", StringComparison.Ordinal))); // 1.25.3
		Assert.True(await _client.SetResumePosition(Film, 0));
		Assert.True(await _client.SetResumePosition(Film, 120_000_000));
		Assert.NotNull(await _client.SetUserData(Film, played: false, 50_000_000));
		Assert.NotNull(await _client.SetPlace(Film, played: false, 0, DateTimeOffset.UtcNow));
		Assert.True(await _client.MarkPlayedAsync(Film, DateTimeOffset.UtcNow));
	}

	[Fact]
	public async Task EveryWrite_GoesAsTheSignedInProfile_WithItsHeaders()
	{
		await SignIn();

		await WriteAll();

		Assert.Equal(8, _silo.Writes.Count);
		Assert.All(_silo.Writes, x => Assert.Equal(("access-1", "p-main", (string?)null), (x.Bearer, x.Profile, x.ProfileToken)));
	}

	[Fact]
	public async Task AfterAProfileSwitch_EveryWrite_GoesAsTheNewProfile_WithItsPinProof()
	{
		await SignIn();
		await _sessions.SwitchProfileAsync(_client.SessionKey, Kid, new SiloProfile("p-kid", "Kid", HasPin: true, IsPrimary: false), "pin-proof");
		await _client.Initialize(Silo, new AuthenticationResult { AccessToken = "", ServerId = "srv", User = new UserDto { Id = Kid, Name = "Kid", ServerId = "srv" } });

		await WriteAll();

		Assert.NotEmpty(_silo.Writes);
		Assert.All(_silo.Writes, x => Assert.Equal(("p-kid", "pin-proof"), (x.Profile, x.ProfileToken))); // never as the main profile
	}

	[Fact]
	public async Task WithNoSession_NoWriteGoesOut()
	{
		var film = new BaseItemDto { Id = Film, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto() };
		Assert.Null(await _client.SetIsFavorite(film, true)); // each answers its failure; none goes without a profile's headers
		Assert.Null(await _client.SetPlayed(film, true));
		Assert.False(await _client.SetResumePosition(Film, 0));
		Assert.False(await _client.SetResumePosition(Film, 120_000_000));
		Assert.False(await _client.MarkPlayedAsync(Film, DateTimeOffset.UtcNow));
		Assert.Empty(_silo.Writes);
	}
}
