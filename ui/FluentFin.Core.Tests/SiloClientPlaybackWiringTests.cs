using System.Collections.ObjectModel;
using System.Reactive.Subjects;
using System.Text;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S10): S5's playback follows S1's native session (S5's HANDOFF: "wire one SiloPlays per native session"): it begins with
/// every native sign-in (new, restored, a profile switch) as its profile, its content ids are the catalog's, and it ends at Sign out and at
/// any other sign-in. Without it nothing plays on a native sign-in (GetMediaUrl finds no plays).
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloClientPlaybackWiringTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-s10-wiring-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly FakeNativeSilo _silo = new();
	private readonly SiloSessions _sessions;
	private readonly SiloClient _client;

	public SiloClientPlaybackWiringTests()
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
		_client = new SiloClient(_sessions, _homeCache, Path.Combine(_folder, "Data"), new CoreListLogger<SiloClient>()) { UsePictures = false };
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

	[Fact]
	public async Task Playback_BeginsWithTheNativeSignIn_AsItsProfile_WithTheCatalogsIds()
	{
		Assert.Null(_client.Plays);
		await SignIn();

		var plays = _client.Plays;
		Assert.NotNull(plays);
		Assert.Equal((Silo, "p-main"), (plays!.Playback.Transport.BaseAddress, plays.Playback.Transport.ProfileId));
		var named = _client.CatalogMap!.Ids.Remember(SiloIdKind.Item, "movie-local-7f3a"); // a name-based Guid only the catalog's map knows
		Assert.Equal("movie-local-7f3a", plays.ContentIdOf(named));

		// a profile switch: playback begins again, as the new profile
		var kid = SiloIds.ProfileUser("acct-1", "p-kid");
		await _sessions.SwitchProfileAsync(_client.SessionKey, kid, new SiloProfile("p-kid", "Kid", HasPin: false, IsPrimary: false), null);
		await _client.Initialize(Silo, new AuthenticationResult { AccessToken = "", ServerId = "srv", User = new UserDto { Id = kid, Name = "Kid" } });
		Assert.NotNull(_client.Plays);
		Assert.NotSame(plays, _client.Plays);
		Assert.Equal("p-kid", _client.Plays!.Playback.Transport.ProfileId);

		await _client.Logout();
		Assert.Null(_client.Plays);
	}

	[Fact]
	public async Task Playback_EndsAtSwitchUser_TheSessionKept()
	{
		await SignIn();
		Assert.NotNull(_client.Plays);
		_client.LeaveSession(); // Switch user from a kept native sign-in (S1: its catalog ends too)
		Assert.Null(_client.Plays);
	}

	[Fact]
	public async Task Playback_EndsWhenAnotherServerIsSignedInTo()
	{
		await SignIn();
		Assert.NotNull(_client.Plays);
		_homeCache.SignedIn("http://jellyfin.test:8096", Guid.NewGuid(), "jf", "alice"); // what a Jellyfin sign-in raises (JellyfinClient.Initialize)
		Assert.Null(_client.Plays);
	}
}
