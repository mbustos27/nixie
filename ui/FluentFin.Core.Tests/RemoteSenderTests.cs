using System.Collections.Concurrent;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.14.5 (remote): Jellyfin up to 10.11 sends any account's remote commands to any session (advisory GHSA-4vx8-xhc9-qg6x,
/// fixed in 12.0). The app takes only its own account's commands, drops ones with no known sender below 12, and offers only its
/// own account's sessions to play on (briefs\remote-sessions-plan.md, section 5 item 0).
/// </summary>
public sealed class RemoteSenderTests
{
	private static readonly Guid Me = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
	private static readonly Guid Other = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

	internal static PlaystateMessage Playstate(Guid? sender) =>
		new() { Data = new PlaystateRequest { Command = PlaystateRequest_Command.Pause, ControllingUserId = sender?.ToString("N") } };

	internal static PlayMessage Play(Guid? sender) =>
		new() { Data = new PlayRequest { PlayCommand = PlayRequest_PlayCommand.PlayNow, ItemIds = [Guid.NewGuid()], ControllingUserId = sender } };

	internal static GeneralCommandMessage General(GeneralCommand_Name name, Guid? sender) =>
		new() { Data = new GeneralCommand { Name = name, ControllingUserId = sender } };

	public static TheoryData<string, int?, RemoteSender.Verdict> Cases => new()
	{
		// the account's own phone or web app: taken on every server, and before the version is known
		{ "playstate-me", 10, RemoteSender.Verdict.Take },
		{ "playstate-me", 12, RemoteSender.Verdict.Take },
		{ "playstate-me", null, RemoteSender.Verdict.Take },
		{ "play-me", 10, RemoteSender.Verdict.Take },
		{ "volume-me", 10, RemoteSender.Verdict.Take },
		// another account: dropped on every server
		{ "playstate-other", 10, RemoteSender.Verdict.FromAnotherAccount },
		{ "playstate-other", 12, RemoteSender.Verdict.FromAnotherAccount },
		{ "playstate-other", null, RemoteSender.Verdict.FromAnotherAccount },
		{ "play-other", 10, RemoteSender.Verdict.FromAnotherAccount },
		{ "volume-other", 12, RemoteSender.Verdict.FromAnotherAccount },
		{ "message-other", 12, RemoteSender.Verdict.FromAnotherAccount },
		// no known sender (none, all zeros, or a message, whose id 10.11 does not set to the sender's): dropped below 12 only
		{ "playstate-none", 10, RemoteSender.Verdict.UnknownSender },
		{ "playstate-zeros", 10, RemoteSender.Verdict.UnknownSender },
		{ "play-none", 10, RemoteSender.Verdict.UnknownSender },
		{ "message-me", 10, RemoteSender.Verdict.UnknownSender },
		{ "message-zeros", 10, RemoteSender.Verdict.UnknownSender },
		{ "playstate-none", 12, RemoteSender.Verdict.Take },
		{ "message-me", 12, RemoteSender.Verdict.Take },
		{ "message-zeros", 12, RemoteSender.Verdict.Take },
		{ "playstate-none", null, RemoteSender.Verdict.NeedsServerVersion },
		{ "message-me", null, RemoteSender.Verdict.NeedsServerVersion },
		// not remote commands: untouched
		{ "library", 10, RemoteSender.Verdict.Take },
		{ "userdata", null, RemoteSender.Verdict.Take },
	};

	internal static IOutboundWebSocketMessage Message(string name) => name switch
	{
		"playstate-me" => Playstate(Me),
		"playstate-other" => Playstate(Other),
		"playstate-none" => Playstate(null),
		"playstate-zeros" => Playstate(Guid.Empty),
		"play-me" => Play(Me),
		"play-other" => Play(Other),
		"play-none" => Play(null),
		"volume-me" => General(GeneralCommand_Name.SetVolume, Me),
		"volume-other" => General(GeneralCommand_Name.SetVolume, Other),
		"message-me" => General(GeneralCommand_Name.DisplayMessage, Me),
		"message-other" => General(GeneralCommand_Name.DisplayMessage, Other),
		"message-zeros" => General(GeneralCommand_Name.DisplayMessage, Guid.Empty),
		"library" => new LibraryChangedMessage(),
		"userdata" => new UserDataChangedMessage(),
		_ => throw new ArgumentOutOfRangeException(nameof(name)),
	};

	[Theory]
	[MemberData(nameof(Cases))]
	public void ACommand_IsTakenOnlyFromThisAccount_AndFromNoKnownSenderOnlyOn12(string message, int? serverMajor, RemoteSender.Verdict expected) =>
		Assert.Equal(expected, RemoteSender.Judge(Message(message), Me, serverMajor));

	[Fact]
	public void NoOneSignedIn_TakesNoCommandThatNamesASender() =>
		Assert.Equal(RemoteSender.Verdict.FromAnotherAccount, RemoteSender.Judge(Playstate(Me), Guid.Empty, 10));

	[Theory]
	[InlineData("10.11.11", 10)]
	[InlineData("12.4.0", 12)]
	[InlineData("12.0.0-rc1", 12)]
	[InlineData("", null)]
	[InlineData(null, null)]
	[InlineData("v12", null)]
	public void TheServersMajorVersion_IsReadFromItsVersionText(string? version, int? expected) =>
		Assert.Equal(expected, RemoteSender.MajorOf(version));

	[Fact]
	public void TheSendersTag_IsShortAndOneWay()
	{
		var tag = RemoteSender.ShortHash(Other.ToString("N"));
		Assert.Matches("^[0-9a-f]{6}$", tag);
		Assert.Equal(tag, RemoteSender.ShortHash(Other.ToString())); // the same sender, whichever way the id is written
		Assert.DoesNotContain(tag, Other.ToString("N"));
		Assert.Equal("none", RemoteSender.ShortHash(null));
	}
}

/// <summary>1.14.5 (remote): the real client against a fake Jellyfin: what the socket hands the app, and the sessions offered.</summary>
[Collection(SessionInfoCollection.Name)]
public sealed class RemoteSenderClientTests : IAsyncLifetime
{
	private static readonly Guid Me = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
	private static readonly Guid Other = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

	private readonly FakeJellyfin _server = new();
	private readonly CoreListLogger<JellyfinClient> _log = new();
	private readonly ConcurrentQueue<IOutboundWebSocketMessage> _handed = new();
	private JellyfinClient _client = null!;

	public async Task InitializeAsync()
	{
		_server.Start();
		var observer = new Mock<IObserver<IOutboundWebSocketMessage>>();
		observer.Setup(x => x.OnNext(It.IsAny<IOutboundWebSocketMessage>())).Callback<IOutboundWebSocketMessage>(_handed.Enqueue);
		_client = new JellyfinClient(_log, observer.Object, Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused());
		await _client.Initialize(_server.BaseUrl, new AuthenticationResult
		{
			AccessToken = "fake-token-0123456789",
			ServerId = "fake-server",
			User = new UserDto { Id = Me, Name = "alice" },
		});
		_client.StopWebSocket(); // the fake has no socket; messages are handed in below as the socket would
	}

	public Task DisposeAsync()
	{
		_client.StopWebSocket();
		_server.Dispose();
		return Task.CompletedTask;
	}

	private readonly SteppedTime _time = new();

	private ServerMajorRead Version() => new(_client.ReadServerMajor, _time);

	private async Task<IOutboundWebSocketMessage[]> Forward(ServerMajorRead version, params IOutboundWebSocketMessage[] messages)
	{
		foreach (var message in messages)
		{
			_client.ForwardServerMessage(message, Me, version);
		}

		if (version.Last is { } read)
		{
			await read;
			await Task.Delay(100); // the continuation that hands on what waited for the version
		}

		return [.. _handed];
	}

	[Fact]
	public async Task On10_11_OnlyThisAccountsCommandsReachTheApp_AndTheDroppedOnesAreLoggedWithoutIds()
	{
		_server.Respond("/System/Info/Public", 200, """{"Version":"10.11.11","Id":"fake-server"}""");
		var mine = RemoteSenderTests.Playstate(Me);
		var volume = RemoteSenderTests.General(GeneralCommand_Name.SetVolume, Me);
		var library = new LibraryChangedMessage();

		var handed = await Forward(Version(), mine, RemoteSenderTests.Playstate(Other), RemoteSenderTests.Play(Other), volume,
			RemoteSenderTests.General(GeneralCommand_Name.DisplayMessage, null), RemoteSenderTests.Playstate(null), library);

		Assert.Equal([mine, volume, library], handed);
		var lines = _log.Entries.Select(x => x.Message).Where(x => x.Contains("[remote]", StringComparison.Ordinal)).ToList();
		Assert.Equal(2, lines.Count(x => x.Contains("from another account was dropped", StringComparison.Ordinal)));
		Assert.Equal(2, lines.Count(x => x.Contains("no known sender was dropped", StringComparison.Ordinal)));
		Assert.Contains(lines, x => x.Contains("Playstate:Pause from another account", StringComparison.Ordinal) && x.Contains(RemoteSender.ShortHash(Other.ToString()), StringComparison.Ordinal));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains(Other.ToString("N"), StringComparison.OrdinalIgnoreCase) || x.Message.Contains(Other.ToString(), StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("alice", StringComparison.Ordinal));
	}

	[Fact]
	public async Task On12_AMessageWithNoKnownSenderIsTaken_ButAnotherAccountsCommandIsNot()
	{
		_server.Respond("/System/Info/Public", 200, """{"Version":"12.4.0","Id":"fake-server"}""");
		var message = RemoteSenderTests.General(GeneralCommand_Name.DisplayMessage, null);

		var handed = await Forward(Version(), RemoteSenderTests.Playstate(Other), message);

		Assert.Equal([message], handed);
	}

	[Fact]
	public async Task AVersionThatCantBeRead_CountsAsBelow12()
	{
		_server.Respond("/System/Info/Public", 500, "");

		var handed = await Forward(Version(), RemoteSenderTests.Playstate(null), RemoteSenderTests.Playstate(Me));

		Assert.Single(handed);
	}

	// the review of 0bc126d0, m2: a blip on a 12.x server dropped the account's own messages until the next sign-in
	[Fact]
	public async Task AFailedVersionRead_IsAskedAgainAfterAFewMinutes_NotKeptForTheSignIn()
	{
		var version = Version();
		var message = RemoteSenderTests.General(GeneralCommand_Name.DisplayMessage, null);
		_server.Respond("/System/Info/Public", 500, "");
		Assert.Empty(await Forward(version, message));

		_server.Respond("/System/Info/Public", 200, """{"Version":"12.4.0","Id":"fake-server"}""");
		_time.Now += ServerMajorRead.RetryAfter - TimeSpan.FromSeconds(1);
		Assert.Empty(await Forward(version, message)); // within the few minutes: still below 12, and not asked again
		Assert.Single(_server.ApiRequests, x => x.Path == "/System/Info/Public");

		_time.Now += TimeSpan.FromSeconds(2);
		Assert.Equal([message], await Forward(version, message));
		Assert.Equal(2, _server.ApiRequests.Count(x => x.Path == "/System/Info/Public"));

		_time.Now += ServerMajorRead.RetryAfter * 10; // a version read is kept
		Assert.Equal([message, message], await Forward(version, message));
		Assert.Equal(2, _server.ApiRequests.Count(x => x.Path == "/System/Info/Public"));
	}

	// the review of 0bc126d0, m3: a remote command straight from the socket would skip the sender check
	[Fact]
	public void ObservingTheSocket_RefusesRemoteCommands_AndStillGivesTheRest()
	{
		Assert.Throws<NotSupportedException>(() => _client.ObserveWebSocket<PlayMessage>());
		Assert.Throws<NotSupportedException>(() => _client.ObserveWebSocket<PlaystateMessage>());
		Assert.Throws<NotSupportedException>(() => _client.ObserveWebSocket<GeneralCommandMessage>());
		Assert.NotNull(_client.ObserveWebSocket<SessionsMessage>()); // the dashboard's sessions list
	}

	[Fact]
	public async Task AMessageWaitingForTheVersion_IsDropped_WhenTheSignInEndedMeanwhile()
	{
		_server.Respond("/System/Info/Public", 200, """{"Version":"12.4.0","Id":"fake-server"}""");
		var version = Version();

		_client.ForwardServerMessage(RemoteSenderTests.General(GeneralCommand_Name.DisplayMessage, null), Me, version, () => false);
		await version.Last!;
		await Task.Delay(100);

		Assert.Empty(_handed);
		Assert.Contains(_log.Entries, x => x.Message.Contains("the sign-in it came for has ended", StringComparison.Ordinal));
	}

	[Fact]
	public async Task OwnCommands_NeverAskForTheServersVersion()
	{
		var version = Version();

		var handed = await Forward(version, RemoteSenderTests.Playstate(Me), RemoteSenderTests.Play(Me));

		Assert.Equal(2, handed.Length);
		Assert.Null(version.Last);
		Assert.DoesNotContain(_server.ApiRequests, x => x.Path.Contains("/System/Info", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task TheDevicesToPlayOn_AreOnlyThisAccountsOwn()
	{
		_server.Respond("/Sessions", 200, $$"""
			[{"Id":"mine","UserId":"{{Me}}","DeviceName":"Phone"},
			 {"Id":"theirs","UserId":"{{Other}}","DeviceName":"Their TV"},
			 {"Id":"nobody","DeviceName":"Shared"},
			 {"Id":"zeros","UserId":"00000000-0000-0000-0000-000000000000","DeviceName":"Zeros"}]
			""");

		var sessions = await _client.GetControllableSessions();

		Assert.Equal(["mine"], sessions.Select(x => x.Id));
	}
}

internal sealed class SteppedTime : TimeProvider
{
	public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

	public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// 1.14.5 (remote, the review of 0bc126d0, m1): the real socket path. The fake server accepts the client's own <c>/socket</c> and
/// sends Jellyfin's JSON frames down it, so the sender check is proved where the client subscribes to its socket, and the
/// "sign-in ended" check is the client's own.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class RemoteSenderSocketTests : IAsyncLifetime
{
	private static readonly Guid Me = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
	private static readonly Guid Other = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

	private readonly FakeJellyfin _server = new();
	private readonly CoreListLogger<JellyfinClient> _log = new();
	private readonly ConcurrentQueue<IOutboundWebSocketMessage> _handed = new();
	private readonly TaskCompletionSource<System.Net.WebSockets.WebSocket> _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private JellyfinClient _client = null!;

	public async Task InitializeAsync()
	{
		_server.AcceptSocket = socket =>
		{
			if (_connected.TrySetResult(socket))
			{
				_ = Drain(socket);
			}
		};
		_server.Start();
		var observer = new Mock<IObserver<IOutboundWebSocketMessage>>();
		observer.Setup(x => x.OnNext(It.IsAny<IOutboundWebSocketMessage>())).Callback<IOutboundWebSocketMessage>(_handed.Enqueue);
		_client = new JellyfinClient(_log, observer.Object, Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused());
		await _client.Initialize(_server.BaseUrl, new AuthenticationResult
		{
			AccessToken = "fake-token-0123456789",
			ServerId = "fake-server",
			User = new UserDto { Id = Me, Name = "alice" },
		});
	}

	public Task DisposeAsync()
	{
		_client.StopWebSocket();
		_server.Dispose();
		return Task.CompletedTask;
	}

	// the client's keep-alives, read and let go
	private static async Task Drain(System.Net.WebSockets.WebSocket socket)
	{
		var buffer = new byte[4096];
		try
		{
			while (socket.State == System.Net.WebSockets.WebSocketState.Open)
			{
				await socket.ReceiveAsync(buffer, CancellationToken.None);
			}
		}
		catch (Exception)
		{
			// closed
		}
	}

	private async Task Send(string type, string data)
	{
		var socket = await _connected.Task.WaitAsync(TimeSpan.FromSeconds(15));
		var frame = $$"""{"MessageType":"{{type}}","MessageId":"{{Guid.NewGuid():N}}","Data":{{data}}}""";
		await socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(frame), System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None);
	}

	private static async Task Until(Func<bool> done)
	{
		for (var i = 0; i < 100 && !done(); i++)
		{
			await Task.Delay(100);
		}
	}

	private List<IOutboundWebSocketMessage> Commands() => [.. _handed.Where(x => RemoteSender.IsRemoteCommand(x, out _, out _))];

	[Fact]
	public async Task AnotherAccountsCommand_OnTheRealSocket_NeverReachesTheApp_ButThisAccountsDoes()
	{
		await Send("Playstate", $$"""{"Command":"Unpause","ControllingUserId":"{{Other:N}}"}""");
		await Send("Playstate", $$"""{"Command":"Pause","ControllingUserId":"{{Me:N}}"}""");
		await Until(() => Commands().Count > 0);
		await Task.Delay(300);

		var command = Assert.IsType<PlaystateMessage>(Assert.Single(Commands()));
		Assert.Equal(PlaystateRequest_Command.Pause, command.Data!.Command);
		Assert.Contains(_log.Entries, x => x.Message.Contains("Playstate:Unpause from another account was dropped", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AMessageOnTheRealSocket_WaitingForTheVersion_IsDropped_WhenTheSocketStopsMeanwhile()
	{
		using var reading = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		_server.Respond("/System/Info/Public", _ =>
		{
			reading.Set();
			release.Wait(TimeSpan.FromSeconds(10));
			return (200, """{"Version":"12.4.0","Id":"fake-server"}""", null);
		});

		await Send("GeneralCommand", """{"Name":"DisplayMessage","Arguments":{"Header":"h","Text":"t"}}""");
		Assert.True(reading.Wait(TimeSpan.FromSeconds(10)), "the version read never started");
		_client.StopWebSocket(); // the sign-in ends while the version is read
		release.Set();
		await Until(() => _log.Entries.Any(x => x.Message.Contains("the sign-in it came for has ended", StringComparison.Ordinal)));

		Assert.Empty(Commands());
		Assert.Contains(_log.Entries, x => x.Message.Contains("GeneralCommand:DisplayMessage was dropped: the sign-in it came for has ended", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AMessageOnTheRealSocket_WithTheSocketStillOpen_IsTakenOn12()
	{
		_server.Respond("/System/Info/Public", 200, """{"Version":"12.4.0","Id":"fake-server"}""");

		await Send("GeneralCommand", """{"Name":"DisplayMessage","Arguments":{"Header":"h","Text":"t"}}""");
		await Until(() => Commands().Count > 0);

		var message = Assert.IsType<GeneralCommandMessage>(Assert.Single(Commands()));
		Assert.Equal(GeneralCommand_Name.DisplayMessage, message.Data!.Name);
	}
}
