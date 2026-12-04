using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.UI.Core;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S1; the coordinator's rule): on a native Silo session Nixie never contacts Silo's Jellyfin layer, not even once. Run
/// against S8's fake server (its silo-native profile: Silo's own address is the listener reached as localhost, its layer the same one as
/// 127.0.0.1) and its zero-Jellyfin counter (<c>/__harness/silo-compat</c>: every request to the layer, every call whose only use is the
/// layer, every Jellyfin path asked of Silo's own address). A fresh native sign-in and a 1.10 user's move-over each leave it at zero. The
/// fake is this test's own process (started here, ended by its Process object); its accounts are its generated test ones, never printed.
/// </summary>
[Collection(SavedSignInCollection.Name)] // SessionInfo is static
public sealed class Silo111ZeroLayerTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-111-zero-layer", Guid.NewGuid().ToString("N"));
	private readonly FakeSiloServer _server;
	private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
	private readonly IDisposable _kind = SessionInfo.KindForTests(ServerSessionKind.Jellyfin);
	private readonly string _native;
	private readonly string _layer;
	private readonly string _user;
	private readonly string _password;

	static Silo111ZeroLayerTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public Silo111ZeroLayerTests()
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, KnownFolders.SettingsFileName), """{ "Servers": [] }""");
		_server = new FakeSiloServer(Path.Combine(_folder, "fake"));
		(_native, _layer, _user, _password) = (_server.Native, _server.Layer, _server.User, _server.Password);
	}

	public void Dispose()
	{
		_kind.Dispose();
		SessionInfo.CurrentUserCrendentials = null!;
		_server.Dispose();
		_http.Dispose();
		try
		{
			Directory.Delete(_folder, true);
		}
		catch (IOException)
		{
		}
	}

	private Task ResetCounter() => _server.ResetCounterAsync();

	private Task<(int Layer, int Handoff, int Probe, string Paths)> Counter() => _server.CounterAsync();

	private sealed record Run(LocalSettingsService LocalSettings, FluentFin.Core.Settings.Settings Settings, SiloSessions Silo, ServerClient Client, Mock<IJellyfinClient> Jellyfin,
		Mock<INavigationService> Setup, JellyfinAuthenticationService Auth);

	/// <summary>One run of the app on the data folder, with the real HTTP clients (the fake's two addresses).</summary>
	private Run Start()
	{
		SessionInfo.CurrentUserCrendentials = null!;
		var local = new LocalSettingsService(new KnownFolders(_folder));
		var settings = new FluentFin.Core.Settings.Settings(local);
		settings.ListenToChanges();
		var homeCache = TestHomeCache.In(Path.Combine(_folder, "HomeCache"));
		var silo = new SiloSessions(settings, local, homeCache);
		var jellyfin = new Mock<IJellyfinClient>();
		jellyfin.Setup(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>())).Throws(new InvalidOperationException("no Jellyfin sign-in on the Silo path"));
		var client = new ServerClient(jellyfin.Object, new SiloClient(silo, homeCache, _folder) { UsePictures = false });
		var titleBar = new Mock<ITitleBarViewModel>();
		titleBar.SetupAllProperties();
		var setup = new Mock<INavigationService>();
		var auth = new JellyfinAuthenticationService(client, titleBar.Object, local, setup.Object, NullLogger<JellyfinAuthenticationService>.Instance, settings, silo);
		return new Run(local, settings, silo, client, jellyfin, setup, auth);
	}

	private sealed class StartSignIn(Run run)
		: FluentFin.Activation.DefaultActivationHandler(run.Setup.Object, Mock.Of<INavigationService>(), run.Settings, Mock.Of<ILocalSettingsService>(),
			Mock.Of<IPluginManager>(), run.Auth, Mock.Of<IMainWindowViewModel>(), NullLogger<FluentFin.Activation.DefaultActivationHandler>.Instance)
	{
		public Task Go() => HandleInternalAsync(null!);
	}

	private static string LastPage(Run run) => (string)run.Setup.Invocations.Last(i => i.Method.Name == "NavigateTo").Arguments[0]!;

	[Fact]
	public async Task AFreshNativeSignIn_AndItsFirstReads_AskTheLayerNothing()
	{
		await ResetCounter();
		var run = Start();
		var panel = new SiloSignInViewModel(run.Auth)
		{
			BuildServer = (url, id, name) => new SavedServer { Id = id ?? "", DisplayName = name, LocalUrl = url },
			CommitServer = (server, silo) => server.SiloUrl = silo,
		};
		panel.Begin(_native);
		panel.Username = _user;
		panel.Password = _password;
		panel.RememberMe = true;

		await panel.SignInCommand.ExecuteAsync(null);
		if (panel.ChoosingProfile)
		{
			panel.SelectedProfile = panel.Profiles.First(x => !x.HasPin);
			await panel.ContinueCommand.ExecuteAsync(null);
		}

		Assert.True(!panel.HasError, panel.ErrorMessage);
		Assert.Equal(ServerSessionKind.Silo, run.Client.Kind);
		Assert.Equal("FluentFin.ViewModels.ShellViewModel", LastPage(run));
		Assert.NotNull(await run.Client.GetCurrentUser());
		_ = await run.Client.GetUserViews();

		var (layer, handoff, probe, paths) = await Counter();
		Assert.True(layer == 0 && handoff == 0 && probe == 0, $"layer {layer}, handoff {handoff}, probe {probe}: {paths}");
		run.Jellyfin.Verify(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>()), Times.Never);
	}

	[Fact]
	public async Task A110UsersMoveOver_AtTheStart_AsksTheLayerNothing()
	{
		// a 1.10 sign-in through the layer, with B0's native session kept beside it (made here through Silo's own API)
		var api = new SiloApi(_http, _native);
		var pair = await api.LoginAsync(_user, _password);
		var primary = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
		var first = Start();
		var entropy = first.LocalSettings.GetEntropyBytes();
		var b0 = new SiloKept { SiloUrl = _native, AccessToken = pair.AccessToken, RefreshToken = pair.RefreshToken, AccessExpires = DateTimeOffset.UtcNow.AddSeconds(pair.ExpiresIn), ProfileId = primary.Id };
		first.Settings.Servers.Add(new SavedServer
		{
			Id = "layer-server-id",
			DisplayName = "Den",
			LocalUrl = _layer,
			LocalNetworkNames = [.. CommunityToolkit.WinUI.Helpers.NetworkHelper.Instance.ConnectionInformation.NetworkNames],
			SiloUrl = _native,
			Users = [new SavedUser { Username = _user, Password = "a-layer-password".Protect(entropy), Token = "a-layer-token".Protect(entropy), Silo = JsonSerializer.Serialize(b0).Protect(entropy) }],
			LastUser = _user,
			LastSignIn = DateTimeOffset.UtcNow,
		});
		first.Settings.SaveServerDetails();
		await ResetCounter();

		var next = Start();
		await new StartSignIn(next).Go().WaitAsync(TimeSpan.FromSeconds(30));
		await Task.Delay(700); // anything sent in the background would have arrived

		Assert.Equal("FluentFin.ViewModels.ShellViewModel", LastPage(next));
		Assert.Equal(ServerSessionKind.Silo, next.Client.Kind);
		var (layer, handoff, probe, paths) = await Counter();
		Assert.True(layer == 0 && handoff == 0 && probe == 0, $"layer {layer}, handoff {handoff}, probe {probe}: {paths}");
		var moved = Assert.Single(Assert.Single(Start().Settings.Servers).Users);
		Assert.Equal(ServerSessionKind.Silo, moved.Kind);
		Assert.Empty(moved.Token); // dropped on this PC, never sent
	}
}
