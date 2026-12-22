using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Linq;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Helpers;
using FluentFin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// 1.22 (the security review's Major 1): removing a server ends its kept Silo sessions, and ending one posts its token to
/// Silo's address. Both Remove commands (the server list's row, Settings) take the server off the saved list first, so the
/// rule that looked the server up by its address in that list found nothing, held nothing, and the token went to whatever
/// device has that home address on this network. Run with the real commands, the real sign-in service (which gives the Silo
/// sessions the rule) and the real Silo sessions over a fake of Silo's API that records every request.
/// </summary>
public sealed class SignInRemoveAway122Tests : IDisposable
{
	private const string SiloAddress = "http://192.168.1.30:8290";
	private const string LayerAddress = "http://192.168.1.30:8096";
	private static readonly NetworkFacts Home = new(true, ["HomeWifi"]);
	private static readonly NetworkFacts Cafe = new(true, ["CafeWifi"]);
	private static readonly Guid Alice = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000122");

	private readonly ObservableCollection<SavedServer> _servers = [];
	private readonly Mock<ISettings> _settings = new();
	private readonly Recorder _silo = new();
	private readonly SiloSessions _sessions;
	private readonly JellyfinAuthenticationService _auth;
	private readonly HomeCache _cache = TestHomeCache.Unused();

	// this class's own server id: the person's yes is kept per id for the whole process, and other classes' tests run beside these
	private readonly string _id = "den-" + Guid.NewGuid().ToString("N");

	static SignInRemoveAway122Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SignInRemoveAway122Tests()
	{
		_settings.SetupGet(x => x.Servers).Returns(_servers);
		_sessions = new SiloSessions(_settings.Object, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Protect = text => Encoding.UTF8.GetBytes(text),
			Unprotect = bytes => Encoding.UTF8.GetString(bytes),
		};
		// the app's wiring: the service gives the Silo sessions the address rule (HeldAt)
		_auth = new JellyfinAuthenticationService(Mock.Of<IJellyfinClient>(), Mock.Of<ITitleBarViewModel>(), Mock.Of<ILocalSettingsService>(), Mock.Of<INavigationService>(),
			NullLogger<JellyfinAuthenticationService>.Instance, _settings.Object, _sessions);
	}

	public void Dispose()
	{
		SavedServerExtensions.NetworkForTests.Value = null;
		ServerAddressChoice.Forget(_id);
		_cache.Dispose();
	}

	/// <summary>Whatever answers at the address: every request is kept, with the token it carried.</summary>
	private sealed class Recorder : HttpMessageHandler
	{
		private readonly Lock _lock = new();
		private readonly List<(string Url, string? Bearer)> _requests = [];

		public List<(string Url, string? Bearer)> Requests
		{
			get
			{
				lock (_lock)
				{
					return [.. _requests];
				}
			}
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			lock (_lock)
			{
				_requests.Add((request.RequestUri!.GetLeftPart(UriPartial.Path), request.Headers.Authorization?.Parameter));
			}

			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}
	}

	private static SiloKept Kept(string access) => new() { SiloUrl = SiloAddress, AccessToken = access, RefreshToken = "r-" + access, ProfileId = "p1" };

	private static byte[] Saved(SiloKept kept) => Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(kept));

	/// <summary>
	/// The server, saved at home on plain http. <paramref name="native"/>: a Silo server (its own address is Silo's), two saved
	/// sign-ins. Else one added in 1.10 by its Jellyfin address, with a Silo session kept beside the sign-in in use and no
	/// Silo address of its own.
	/// </summary>
	private async Task<SavedServer> Den(bool native)
	{
		SavedServer server;
		if (native)
		{
			server = new SavedServer
			{
				Id = _id, DisplayName = "Den", LocalUrl = SiloAddress, LocalNetworkNames = ["HomeWifi"], SiloUrl = SiloAddress, LastUser = "sam",
				Users =
				[
					new SavedUser { Username = "sam", Kind = ServerSessionKind.Silo, Silo = Saved(Kept("sam-token")) },
					new SavedUser { Username = "kit", Kind = ServerSessionKind.Silo, Silo = Saved(Kept("kit-token")) },
				],
			};
			_servers.Add(server);
			return server;
		}

		server = new SavedServer
		{
			Id = _id, DisplayName = "Den", LocalUrl = LayerAddress, LocalNetworkNames = ["HomeWifi"], LastUser = "alice",
			Users = [new SavedUser { Username = "alice", Password = [1, 2, 3] }],
		};
		_servers.Add(server);
		await _sessions.KeepAsync(LayerAddress, Alice, Kept("alice-token"), "alice", remember: true);
		Assert.NotEmpty(server.Users[0].Silo);
		Assert.True(_sessions.Has(HomeCache.FileKey(LayerAddress, Alice)));
		return server;
	}

	private Task Remove(bool fromSettings, SavedServer server)
	{
		if (fromSettings)
		{
			var backend = new Mock<IMpvBackend>();
			backend.SetupGet(x => x.StatusChanged).Returns(Observable.Never<MpvBackendStatus>());
			var settings = new SettingsViewModel(_settings.Object, backend.Object, Mock.Of<IJellyfinClient>(), _cache, sessions: _auth, silo: _sessions)
			{
				Confirm = _ => Task.FromResult(true),
			};
			return settings.DeleteServerCommand.ExecuteAsync(server);
		}

		var list = new SelectServerViewModel(_settings.Object, Mock.Of<INavigationService>(), _cache, _auth, null, _sessions)
		{
			Confirm = _ => Task.FromResult(true),
		};
		return list.RemoveServerCommand.ExecuteAsync(server);
	}

	private List<string?> LogoutTokens()
	{
		return [.. _silo.Requests.Where(x => x.Url.EndsWith("/api/v2/auth/logout", StringComparison.Ordinal)).Select(x => x.Bearer).Order()];
	}

	private void AssertForgottenHere(SavedServer server)
	{
		Assert.Empty(_servers);
		Assert.All(server.Users, user => Assert.Empty(user.Silo));
		Assert.False(_sessions.Has(HomeCache.FileKey(LayerAddress, Alice)));
	}

	[Theory]
	[InlineData(false, true)]   // the server list's Remove, a Silo server
	[InlineData(false, false)]  // the server list's Remove, a server with a Silo session kept beside its Jellyfin sign-in
	[InlineData(true, true)]    // Settings' Remove server
	[InlineData(true, false)]
	public async Task RemovingAServer_AwayFromItsNetwork_PostsNoToken_AndForgetsTheSignInsHere(bool fromSettings, bool native)
	{
		var server = await Den(native);
		SavedServerExtensions.NetworkForTests.Value = Cafe;

		await Remove(fromSettings, server);

		Assert.Empty(_silo.Requests); // nothing at all left for the address: no logout, no token
		AssertForgottenHere(server);
	}

	/// <summary>The other side: on the server's own network the sessions are ended on Silo as before (and the test above would see a post).</summary>
	[Theory]
	[InlineData(false, true)]
	[InlineData(false, false)]
	[InlineData(true, true)]
	[InlineData(true, false)]
	public async Task RemovingAServer_OnItsOwnNetwork_EndsItsSessionsOnSilo(bool fromSettings, bool native)
	{
		var server = await Den(native);
		SavedServerExtensions.NetworkForTests.Value = Home;

		await Remove(fromSettings, server);

		Assert.Equal(native ? ["kit-token", "sam-token"] : ["alice-token"], LogoutTokens());
		Assert.All(_silo.Requests, x => Assert.StartsWith(SiloAddress, x.Url, StringComparison.Ordinal));
		AssertForgottenHere(server);
	}

	/// <summary>
	/// The person's yes on this network (the row's second press) covers ending the sessions there too, and goes with the
	/// server: the same server added again in this run is asked about again.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AfterThePersonsYesHere_TheSessionsAreEnded_AndTheYesGoesWithTheServer(bool fromSettings)
	{
		var server = await Den(native: true);
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		ServerAddressChoice.Allow(server.AddressKey(), Cafe);

		await Remove(fromSettings, server);

		Assert.Equal(["kit-token", "sam-token"], LogoutTokens());
		AssertForgottenHere(server);
		Assert.False(ServerAddressChoice.Allowed(_id, Cafe));
	}

	/// <summary>The rule itself, asked of the server: any address of it, whether it is on the saved list or not.</summary>
	[Fact]
	public void TheRule_IsAskedOfTheServerItself()
	{
		var den = new SavedServer { Id = _id, LocalUrl = LayerAddress, LocalNetworkNames = ["HomeWifi"] };

		Assert.True(den.HoldsSecretAt(SiloAddress, Cafe));
		Assert.True(den.HoldsSecretAt(SiloAddress, Cafe with { InternetAvailable = false }));
		Assert.True(den.HoldsSecretAt(SiloAddress, new NetworkFacts(true, [])));   // no network name proves nothing
		Assert.False(den.HoldsSecretAt(SiloAddress, Home));
		Assert.False(den.HoldsSecretAt("https://192.168.1.30:8290", Cafe));        // checked by its certificate
		Assert.False(den.HoldsSecretAt("http://127.0.0.1:8290", Cafe));            // this PC itself
		Assert.False(den.HoldsSecretAt("", Cafe));

		// Silo beside the server's public address (the same host): as that address is
		var open = new SavedServer { Id = "open", PublicUrl = "http://media.example.org:8296" };
		Assert.False(open.HoldsSecretAt("http://media.example.org:8290", Cafe));
		Assert.True(open.HoldsSecretAt("http://192.168.1.30:8290", Cafe));

		// with no server given, the saved one is found by Silo's address, else by its host; none: nothing is known of it
		_servers.Add(den);
		Assert.Same(den, JellyfinAuthenticationService.SavedServerAt(_settings.Object, SiloAddress + "/"));
		den.SiloUrl = SiloAddress;
		Assert.Same(den, JellyfinAuthenticationService.SavedServerAt(_settings.Object, "HTTP://192.168.1.30:8290"));
		Assert.Null(JellyfinAuthenticationService.SavedServerAt(_settings.Object, "http://192.168.1.99:8290"));
		Assert.Null(JellyfinAuthenticationService.SavedServerAt(_settings.Object, "not an address"));
	}
}
