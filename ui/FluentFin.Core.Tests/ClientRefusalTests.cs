using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Seaglass 1.1.4 (review): the server's refusals reach the user, through the real client against a fake Jellyfin. A server
/// with Quick Connect off answers 403 (it read as "That code didn't work"); a SyncPlay "New group" an account may not start
/// is refused (the refusal was swallowed, so the button did nothing).
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class ClientRefusalTests : IAsyncLifetime
{
	private readonly FakeJellyfin _server = new();
	private JellyfinClient _client = null!;

	public async Task InitializeAsync()
	{
		_server.Start();
		_client = new JellyfinClient(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused());
		await _client.Initialize(_server.BaseUrl, new AuthenticationResult
		{
			AccessToken = "fake-token-0123456789",
			ServerId = "fake-server",
			User = new UserDto { Id = Guid.NewGuid(), Name = "alice" },
		});
	}

	public Task DisposeAsync()
	{
		// first: a client left connected kept reconnecting, and could reach the next test's fake server on the same port
		_client.StopWebSocket();
		_server.Dispose();
		return Task.CompletedTask;
	}

	/// <summary>Nixie 1.23.12: a delete the server refused said nothing: the card stayed, with no word why. One it took says nothing.</summary>
	[Theory]
	[InlineData(403, true)]
	[InlineData(500, true)]
	[InlineData(204, false)]
	public async Task ADeleteTheServerRefused_SaysSo(int status, bool words)
	{
		var id = Guid.NewGuid();
		_server.Respond($"/Items/{id}", status, "");
		var said = new List<string>();
		void Hear(object? s, string text) => said.Add(text);
		ItemUserData.Refused += Hear;
		try
		{
			await _client.DeleteItem(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie, Name = "Delete 12312", CanDelete = true });
		}
		finally
		{
			ItemUserData.Refused -= Hear;
		}

		var mine = said.Where(x => x.Contains("Delete 12312", StringComparison.Ordinal)).ToList();
		Assert.Equal(words ? 1 : 0, mine.Count);
		Assert.All(mine, x => Assert.StartsWith("Couldn't delete Delete 12312: ", x, StringComparison.Ordinal));
	}

	[Theory]
	[InlineData(200, "true", "true", QuickConnectApproval.Approved)]
	[InlineData(200, "false", "true", QuickConnectApproval.NoSuchCode)]
	[InlineData(404, "", "true", QuickConnectApproval.NoSuchCode)]
	// review: Quick Connect off answers 401 (as the harness's server does), not only 403: the server says whether it is on
	[InlineData(401, "", "false", QuickConnectApproval.Disabled)]
	[InlineData(403, "", "false", QuickConnectApproval.Disabled)]
	[InlineData(401, "", "true", QuickConnectApproval.Failed)]
	[InlineData(500, "", "true", QuickConnectApproval.Failed)]
	public async Task ApprovingAQuickConnectCode_SaysWhyItDidNotWork(int status, string body, string enabled, QuickConnectApproval expected)
	{
		_server.Respond("/QuickConnect/Authorize", status, body);
		_server.Respond("/QuickConnect/Enabled", 200, enabled);

		Assert.Equal(expected, await _client.ApproveQuickConnect("123456"));
	}

	[Fact]
	public void TheServersLibraryChange_TellsTheTopBarToReadTheLibrariesAgain()
	{
		// review: the library tabs were read once per sign-in
		var told = 0;
		_client.UserViewsChanged += (_, _) => told++;

		_client.OnLibraryChanged(new Jellyfin.Sdk.Generated.Models.LibraryChangedMessage());

		Assert.Equal(1, told);
	}

	[Theory]
	[InlineData(204, null)]
	[InlineData(403, JellyfinClient.SyncPlayRefused)]
	[InlineData(401, JellyfinClient.SyncPlayRefused)]
	public async Task StartingASyncPlayGroup_SaysTheServersRefusal(int status, string? refusal)
	{
		_server.Respond("/SyncPlay/New", status, "");

		Assert.Equal(refusal, await _client.StartSyncPlayGroup());
	}

	[Fact]
	public async Task StartingASyncPlayGroup_WithNoAnswer_SaysSoInPlainWords()
	{
		_server.Respond("/SyncPlay/New", 500, "");

		Assert.StartsWith("Couldn't start a group on", await _client.StartSyncPlayGroup(), StringComparison.Ordinal);
	}
}

/// <summary>
/// Nixie 1.9.1 (leftovers): the plugin list asked at every sign-in. Silo's Jellyfin layer 404s it and Jellyfin refuses it to a regular
/// user (401/403): an empty list, said once at Information; it logged "[ERR] Unhandled exception" with the stack after every sign-in.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class PluginListTests
{
	[Theory]
	[InlineData(404)]
	[InlineData(403)]
	[InlineData(401)]
	[InlineData(500)]
	public async Task AServerThatRefusesThePluginList_IsNoPluginFeatures_AndNoErrorInTheLog(int status)
	{
		using var server = new FakeJellyfin();
		server.Start();
		server.Respond("/Plugins", status, "");
		var log = new CoreListLogger<JellyfinClient>();
		var client = new JellyfinClient(log, Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused());
		try
		{
			await client.Initialize(server.BaseUrl, new AuthenticationResult { AccessToken = "fake-token-0123456789", ServerId = "s", User = new UserDto { Id = Guid.NewGuid(), Name = "alice" } });
		}
		finally
		{
			client.StopWebSocket();
		}

		Assert.Empty(SessionInfo.Plugins);
		Assert.DoesNotContain(log.Entries, e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Error || e.Message.Contains("Unhandled", StringComparison.Ordinal));
		var said = log.Entries.Where(e => e.Message.Contains("plugin list", StringComparison.Ordinal)).ToList();
		Assert.Single(said);
		Assert.Equal(status == 500 ? Microsoft.Extensions.Logging.LogLevel.Warning : Microsoft.Extensions.Logging.LogLevel.Information, said[0].Level);
	}
}

/// <summary>1.9.1 leftovers (review m4): a sign-in refusal's body is read only when it is small and its length is known.</summary>
public sealed class SignInRefusalBodyTests
{
	private sealed class Unseekable(byte[] bytes) : MemoryStream(bytes)
	{
		public bool Read_ { get; private set; }
		public override bool CanSeek => false;
		public override int Read(byte[] buffer, int offset, int count) { Read_ = true; return base.Read(buffer, offset, count); }
		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) { Read_ = true; return base.ReadAsync(buffer, offset, count, cancellationToken); }
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) { Read_ = true; return base.ReadAsync(buffer, cancellationToken); }
	}

	private static HttpRequestMessage Request() => new(HttpMethod.Post, "http://127.0.0.1:1/Users/AuthenticateByName");

	[Fact]
	public async Task AChunkedBody_IsNotConsumed_AndSaysNothing()
	{
		var watch = SignInRefusal.Begin();
		var stream = new Unseekable("This account has a temporary password. Sign in to Silo first."u8.ToArray());
		var response = new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new StreamContent(stream) };
		Assert.Null(response.Content.Headers.ContentLength);

		await SignInRefusal.Look(Request(), response);

		Assert.False(watch.PasswordChangeNeeded);
		Assert.False(stream.Read_);
		SignInRefusal.End();
	}

	[Fact]
	public async Task ABodyOver16KB_IsNotRead_AndASmallOneIs()
	{
		var watch = SignInRefusal.Begin();
		var big = new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new ByteArrayContent(new byte[20_000]) };
		await SignInRefusal.Look(Request(), big);
		Assert.False(watch.PasswordChangeNeeded);

		var small = new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new StringContent("sign in to Silo first") };
		await SignInRefusal.Look(Request(), small);
		Assert.True(watch.PasswordChangeNeeded);
		SignInRefusal.End();
		await SignInRefusal.Look(Request(), small); // ended: nothing watches any more
	}
}
