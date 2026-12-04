using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.UI.Core.Contracts.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): the app's one client is the router (<see cref="Core.Services.ServerClient"/>), and every sign-in names its kind
/// before the client takes it, so a Jellyfin sign-in after a native Silo one never reaches the Silo client (docs\SILO-NATIVE.md).
/// </summary>
public sealed class ServerRouterTests
{
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly JellyfinAuthenticationService _service;
	private readonly Jellyfin.Sdk.Generated.Models.AuthenticationResult _auth = new()
	{
		AccessToken = "fake-token-0123456789",
		ServerId = "fake-server",
		User = new Jellyfin.Sdk.Generated.Models.UserDto { Id = Guid.NewGuid(), Name = "alice" },
	};

	public ServerRouterTests()
	{
		_service = new JellyfinAuthenticationService(_client.Object, Mock.Of<ITitleBarViewModel>(), Mock.Of<ILocalSettingsService>(), Mock.Of<INavigationService>(),
			NullLogger<JellyfinAuthenticationService>.Instance);
	}

	[Fact]
	public async Task ASignIn_SetsItsKind_BeforeTheClientTakesIt()
	{
		var seen = new List<ServerSessionKind>();
		_client.Setup(x => x.Initialize(It.IsAny<string>(), It.IsAny<Jellyfin.Sdk.Generated.Models.AuthenticationResult>()))
			.Callback(() => seen.Add(SessionInfo.Kind)).Returns(Task.CompletedTask);

		// the last sign-in was a native Silo one: this one is Jellyfin's (every sign-in of the auth service until S1's)
		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			await _service.FinishSignIn("http://jf:8096", _auth);
			Assert.Equal(ServerSessionKind.Jellyfin, SessionInfo.Kind);

			await _service.FinishSignIn("http://127.0.0.1:8290", _auth, ServerSessionKind.Silo);
			Assert.Equal(ServerSessionKind.Silo, SessionInfo.Kind);
		}

		Assert.Equal([ServerSessionKind.Jellyfin, ServerSessionKind.Silo], seen);
	}

	[Fact]
	public void TheAppsClient_IsTheRouter_OverTheUntouchedJellyfinClient()
	{
		var app = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "App.xaml.cs"));
		Assert.DoesNotContain("AddSingleton<IJellyfinClient, JellyfinClient>", app, StringComparison.Ordinal);
		Assert.Contains("services.AddSingleton<JellyfinClient>();", app, StringComparison.Ordinal);
		Assert.Contains("services.AddSingleton<Core.Services.SiloClient>();", app, StringComparison.Ordinal);
		Assert.Contains("services.AddSingleton<IJellyfinClient>(sp => new Core.Services.ServerClient(sp.GetRequiredService<JellyfinClient>(), sp.GetRequiredService<Core.Services.SiloClient>()));", app, StringComparison.Ordinal);
	}
}
