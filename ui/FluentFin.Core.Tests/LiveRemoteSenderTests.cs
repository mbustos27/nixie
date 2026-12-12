using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// A fact that runs only when asked for (<c>NIXIE_LIVE_REMOTE=1</c>), against one of our QA Jellyfin servers on this PC
/// (<c>NIXIE_LIVE_REMOTE_SERVER</c>, loopback only; docs\QA-SERVERS.md) whose generated accounts are in
/// <c>NIXIE_LIVE_REMOTE_CREDENTIALS</c> (read here, never printed). Never anyone's own server.
/// </summary>
public sealed class LiveRemoteFactAttribute : FactAttribute
{
	public LiveRemoteFactAttribute()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_LIVE_REMOTE") != "1")
		{
			Skip = "the opt-in check of remote commands on a real Jellyfin (NIXIE_LIVE_REMOTE=1)";
		}
	}
}

/// <summary>
/// Nixie 1.14.5 (remote): the real client signed in as the QA's ordinary user, its socket open and its capabilities posted, gets
/// commands through the real server: from the same user's second device ("the phone"), and from the second QA account. Only
/// the phone's Pause and SetVolume reach the app; the second account's commands, and (below 12) any message, are dropped.
/// Writes the client's "[remote]" log lines (no names, no ids beyond a short hash) to NIXIE_LIVE_REMOTE_OUT. Signs every
/// session out at the end.
/// </summary>
[Trait("Category", "LiveIndex")] // the local QA servers' category, which the release build leaves out
[Collection(SessionInfoCollection.Name)]
public sealed class LiveRemoteSenderTests
{
	private static string Header(string device) => $"MediaBrowser Client=\"nixie-live-remote\", Device=\"{device}\", DeviceId=\"nixie-live-remote-{device}\", Version=\"1.0\"";

	[LiveRemoteFact]
	public async Task OnlyThisAccountsCommands_ReachTheApp_ThroughARealServer()
	{
		var server = Environment.GetEnvironmentVariable("NIXIE_LIVE_REMOTE_SERVER") ?? "";
		Assert.True(Uri.TryCreate(server, UriKind.Absolute, out var uri) && uri.IsLoopback, "a server on this PC only");
		using var http = new HttpClient { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(30) };
		var version = (string?)JsonNode.Parse(await http.GetStringAsync("/System/Info/Public"))?["Version"];
		var major = RemoteSender.MajorOf(version);
		var credentials = JsonNode.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("NIXIE_LIVE_REMOTE_CREDENTIALS")
			?? throw new InvalidOperationException("NIXIE_LIVE_REMOTE_CREDENTIALS")))!;

		var me = await SignIn(http, credentials["user"]!, "desktop");
		var phone = await SignIn(http, credentials["user"]!, "phone");
		var other = await SignIn(http, credentials["admin"]!, "other");
		Assert.Equal(me.UserId, phone.UserId);
		Assert.NotEqual(me.UserId, other.UserId);

		var handed = new ConcurrentQueue<IOutboundWebSocketMessage>();
		var observer = new Mock<IObserver<IOutboundWebSocketMessage>>();
		observer.Setup(x => x.OnNext(It.IsAny<IOutboundWebSocketMessage>())).Callback<IOutboundWebSocketMessage>(handed.Enqueue);
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		var log = new CoreListLogger<JellyfinClient>();
		var client = new JellyfinClient(log, observer.Object, Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), settings.Object, TestHomeCache.Unused());
		try
		{
			await client.Initialize(server.TrimEnd('/'), new AuthenticationResult
			{
				AccessToken = me.Token,
				ServerId = "live",
				User = new UserDto { Id = me.UserId, Name = "live" },
			});

			// the app's session once its socket is open (the server lists it as controllable then)
			string? target = null;
			for (var i = 0; i < 60 && target is null; i++)
			{
				var sessions = JsonNode.Parse(await Send(http, phone.Token, "phone", HttpMethod.Get, $"/Sessions?controllableByUserId={me.UserId:N}"))!.AsArray();
				target = sessions.FirstOrDefault(x => (string?)x!["DeviceId"] is { } id && (id == SessionInfo.DeviceId || id == "nixie-live-remote-desktop") && (bool?)x["SupportsRemoteControl"] == true)?["Id"]?.ToString();
				if (target is null)
				{
					await Task.Delay(250);
				}
			}

			Assert.NotNull(target);
			var seen = await client.GetControllableSessions();
			Assert.All(seen, x => Assert.Equal(me.UserId, x.UserId)); // the devices to play on: this account's only

			// the same user's phone: Pause and SetVolume are taken
			await Send(http, phone.Token, "phone", HttpMethod.Post, $"/Sessions/{target}/Playing/Pause");
			await Send(http, phone.Token, "phone", HttpMethod.Post, $"/Sessions/{target}/Command", """{"Name":"SetVolume","Arguments":{"Volume":"40"}}""");
			// the second account: Unpause, SetVolume, PlayNow and a message are dropped (10.11 delivers them all)
			await Send(http, other.Token, "other", HttpMethod.Post, $"/Sessions/{target}/Playing/Unpause");
			await Send(http, other.Token, "other", HttpMethod.Post, $"/Sessions/{target}/Command", """{"Name":"SetVolume","Arguments":{"Volume":"5"}}""");
			var movie = (string?)JsonNode.Parse(await Send(http, phone.Token, "phone", HttpMethod.Get, $"/Items?userId={me.UserId:N}&includeItemTypes=Movie&recursive=true&limit=1"))?["Items"]?[0]?["Id"];
			Assert.NotNull(movie);
			await Send(http, other.Token, "other", HttpMethod.Post, $"/Sessions/{target}/Playing?playCommand=PlayNow&itemIds={movie}");
			await Send(http, other.Token, "other", HttpMethod.Post, $"/Sessions/{target}/Message", """{"Header":"h","Text":"from the other account","TimeoutMs":1000}""");
			// the same user's phone sends a message: below 12 its sender is not known, so it is dropped too; 12 vouches for it
			await Send(http, phone.Token, "phone", HttpMethod.Post, $"/Sessions/{target}/Message", """{"Header":"h","Text":"from the phone","TimeoutMs":1000}""");

			var expected = major >= RemoteSender.ChecksOwnershipFromMajor ? 3 : 2;
			for (var i = 0; i < 40 && Commands(handed).Count < expected; i++)
			{
				await Task.Delay(250);
			}

			await Task.Delay(2000); // anything dropped wrongly would come by now
			var commands = Commands(handed);
			var lines = log.Entries.Select(x => x.Message).Where(x => x.Contains("[remote]", StringComparison.Ordinal)).ToList();
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_REMOTE_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllLinesAsync(outFile, [$"server major {major}", .. commands.Select(x => "taken: " + RemoteSender.Describe(x)), .. lines]);
			}

			Assert.Equal(expected, commands.Count);
			Assert.Contains(commands, x => x is PlaystateMessage { Data.Command: PlaystateRequest_Command.Pause });
			Assert.Contains(commands, x => x is GeneralCommandMessage { Data.Name: GeneralCommand_Name.SetVolume });
			Assert.DoesNotContain(commands, x => x is PlaystateMessage { Data.Command: PlaystateRequest_Command.Unpause } or PlayMessage);
			Assert.DoesNotContain(commands, x => x is GeneralCommandMessage { Data.Name: GeneralCommand_Name.SetVolume, Data.Arguments: var a } && a!.AdditionalData["Volume"]?.ToString() == "5");
			Assert.True(lines.Count(x => x.Contains("from another account was dropped", StringComparison.Ordinal)) >= 3, string.Join(" | ", lines));
			Assert.DoesNotContain(log.Entries, x => x.Message.Contains(other.UserId.ToString("N"), StringComparison.OrdinalIgnoreCase)
				|| x.Message.Contains(other.UserId.ToString(), StringComparison.OrdinalIgnoreCase)
				|| x.Message.Contains(me.Token, StringComparison.Ordinal));
		}
		finally
		{
			client.StopWebSocket();
			foreach (var (token, device) in new[] { (me.Token, "desktop"), (phone.Token, "phone"), (other.Token, "other") })
			{
				try
				{
					await Send(http, token, device, HttpMethod.Post, "/Sessions/Logout");
				}
				catch (HttpRequestException)
				{
				}
			}
		}
	}

	private static List<IOutboundWebSocketMessage> Commands(ConcurrentQueue<IOutboundWebSocketMessage> handed) =>
		[.. handed.Where(x => RemoteSender.IsRemoteCommand(x, out _, out _))];

	private sealed record Account(string Token, Guid UserId);

	private static async Task<Account> SignIn(HttpClient http, JsonNode user, string device)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName")
		{
			Content = new StringContent(new JsonObject { ["Username"] = (string?)user["username"], ["Pw"] = (string?)user["password"] }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
		};
		request.Headers.TryAddWithoutValidation("Authorization", Header(device));
		using var answer = await http.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"sign-in ({device}): HTTP {(int)answer.StatusCode}");
		var json = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!;
		return new((string)json["AccessToken"]!, Guid.Parse((string)json["User"]!["Id"]!));
	}

	private static async Task<string> Send(HttpClient http, string token, string device, HttpMethod method, string path, string? body = null)
	{
		using var request = new HttpRequestMessage(method, path);
		request.Headers.TryAddWithoutValidation("Authorization", $"{Header(device)}, Token=\"{token}\"");
		if (body is not null)
		{
			request.Content = new StringContent(body, System.Text.Encoding.UTF8);
			request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
		}

		using var answer = await http.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"{method} {path.Split('?')[0].Split('/').Take(3).Last()}: HTTP {(int)answer.StatusCode}");
		return await answer.Content.ReadAsStringAsync();
	}
}
