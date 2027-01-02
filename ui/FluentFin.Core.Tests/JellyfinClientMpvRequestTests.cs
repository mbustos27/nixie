using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// fluentfin-mpv: FluentFin's real client against a fake Jellyfin (HttpListener on localhost, a fake token): the one request the
/// mpv player's queue makes, and the plugin list a user who is not an administrator is refused at login.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class JellyfinClientMpvRequestTests : IAsyncLifetime
{
	private const string FakeToken = "fake-token-0123456789";
	private static readonly Guid UserId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

	private readonly FakeJellyfin _server = new();
	private readonly CoreListLogger<JellyfinClient> _log = new();
	private JellyfinClient _client = null!;

	public Task InitializeAsync()
	{
		_server.Start();
		return Task.CompletedTask;
	}

	public Task DisposeAsync()
	{
		_server.Dispose();
		return Task.CompletedTask;
	}

	private async Task LogIn(bool leaveOutRewatching = false)
	{
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.LeaveOutRewatching).Returns(leaveOutRewatching);
		settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		_client = new JellyfinClient(_log, Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), settings.Object, TestHomeCache.Unused());
		await _client.Initialize(_server.BaseUrl, new AuthenticationResult
		{
			AccessToken = FakeToken,
			ServerId = "fake-server",
			User = new UserDto { Id = UserId, Name = "alice" },
		});
	}

	// 1.25.3: a mark taken had no line, and a refused one was "Unhandled exception"
	[Theory]
	[InlineData(200, "[mark] watched: taken (Episode)|[mark] no favorite: taken (Episode)")]
	[InlineData(403, "[mark] watched: not taken (Episode; 403, ApiException)|[mark] no favorite: not taken (Episode; 403, ApiException)")]
	[InlineData(502, "[mark] watched: not confirmed (Episode; 502, ApiException)|[mark] no favorite: not confirmed (Episode; 502, ApiException)")]
	public async Task AMark_IsInTheLog_TakenOrNot_WithoutItsTitle(int status, string expected)
	{
		var item = new BaseItemDto { Id = Guid.NewGuid(), Name = "Secret title", Type = BaseItemDto_Type.Episode };
		_server.Respond($"/UserPlayedItems/{item.Id}", status, "{}");
		_server.Respond($"/UserFavoriteItems/{item.Id}", status, "{}");
		await LogIn();

		Assert.Equal(status == 200, await _client.SetPlayed(item, true) is not null);
		Assert.Equal(status == 200, await _client.SetIsFavorite(item, false) is not null);

		Assert.Equal(expected.Split('|'), _log.Entries.Select(x => x.Message).Where(x => x.StartsWith("[mark]", StringComparison.Ordinal)));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("Unhandled", StringComparison.Ordinal) || x.Message.Contains("Secret", StringComparison.Ordinal));
	}

	// Seaglass 1.1.4: Remove from Continue Watching (and Reset Watch Progress, which used to post the whole item to the
	// administrators' metadata endpoint, /Items/{id}, where the user data is never read) set the resume point through the
	// user-data endpoint any user may call, and nothing else of the user's data
	[Theory]
	[InlineData(0L)]
	[InlineData(4_200_000_000L)]
	public async Task SetResumePosition_PostsTheResumePointAlone_ToTheUserDataEndpoint(long ticks)
	{
		var item = Guid.NewGuid();
		_server.Respond($"/UserItems/{item}/UserData", 200, """{"PlaybackPositionTicks":0,"Played":false}""");
		await LogIn();
		var before = _server.ApiRequests.Count;

		Assert.True(await _client.SetResumePosition(item, ticks));

		var request = Assert.Single(_server.ApiRequests.Skip(before));
		Assert.Equal("POST", request.Method);
		Assert.Equal($"/UserItems/{item}/UserData", request.Path, ignoreCase: true);
		Assert.Equal(UserId, Guid.Parse(request.Query["userId"]!));
		using var body = System.Text.Json.JsonDocument.Parse(request.Body);
		Assert.Equal(ticks, body.RootElement.GetProperty("PlaybackPositionTicks").GetInt64());
		Assert.Equal(["PlaybackPositionTicks"], body.RootElement.EnumerateObject().Where(p => p.Value.ValueKind != System.Text.Json.JsonValueKind.Null).Select(p => p.Name));
	}

	// Nixie 1.26: Start over's requests (StartOver has the steps)
	[Fact]
	public async Task StartOver_ReadsEveryPage_UnmarksOnce_AndPutsAnEpisodeBackWithItsDateAndCount()
	{
		var (show, one, two) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
		_server.Respond("/Items", 200, $$$"""{"Items":[{"Id":"{{{two}}}","ParentIndexNumber":1,"IndexNumber":2,"UserData":{"Played":false,"PlaybackPositionTicks":900}},{"Id":"{{{one}}}","ParentIndexNumber":1,"IndexNumber":1,"UserData":{"Played":true,"PlayCount":3,"LastPlayedDate":"2026-05-01T20:00:00Z"}}],"TotalRecordCount":2}""");
		_server.Respond($"/UserPlayedItems/{show}", 200, "{}");
		_server.Respond($"/UserItems/{one}/UserData", 200, "{}");
		_server.Respond($"/UserItems/{two}/UserData", 200, "{}");
		await LogIn();
		var on = _client.OpenStartOver()!;
		var before = _server.ApiRequests.Count;

		var episodes = await on.EpisodesAsync(show);
		await on.UnmarkAsync(show);
		await on.ClearPositionAsync(two);
		await on.RestoreAsync([episodes[0]], episodes.ToDictionary(x => x.Id));

		Assert.Equal([one, two], episodes.Select(x => x.Id));
		Assert.Equal((true, 3, 900L), (episodes[0].Played, episodes[0].PlayCount, episodes[1].PositionTicks));
		var sent = _server.ApiRequests.Skip(before).ToList();
		Assert.Equal(["GET", "DELETE", "POST", "POST"], sent.Select(x => x.Method));
		Assert.Equal(show, Guid.Parse(sent[0].Query["parentId"]!));
		Assert.Equal($"/UserPlayedItems/{show}", sent[1].Path, ignoreCase: true);
		using var back = System.Text.Json.JsonDocument.Parse(sent[3].Body);
		Assert.Equal((true, 3), (back.RootElement.GetProperty("Played").GetBoolean(), back.RootElement.GetProperty("PlayCount").GetInt32()));
		Assert.Equal(new DateTimeOffset(2026, 5, 1, 20, 0, 0, TimeSpan.Zero), back.RootElement.GetProperty("LastPlayedDate").GetDateTimeOffset());

		// a list that ends before its end is no list, and another sign-in gets nothing
		_server.Respond("/Items", 200, $$$"""{"Items":[{"Id":"{{{one}}}"}],"TotalRecordCount":2}""");
		await Assert.ThrowsAsync<IOException>(() => on.EpisodesAsync(show));
		_client.UserId = Guid.NewGuid();
		before = _server.ApiRequests.Count;
		await Assert.ThrowsAsync<OtherSignInException>(() => on.UnmarkAsync(show));
		await Assert.ThrowsAsync<OtherSignInException>(() => on.RestoreAsync(episodes, episodes.ToDictionary(x => x.Id)));
		Assert.Equal(before, _server.ApiRequests.Count);
	}

	[Fact]
	public async Task ResetProgress_IsTheSameUserDataRequest_NotTheMetadataEditor()
	{
		var item = Guid.NewGuid();
		_server.Respond($"/UserItems/{item}/UserData", 200, """{"PlaybackPositionTicks":0}""");
		await LogIn();
		var before = _server.ApiRequests.Count;

		await _client.ResetProgress(item);

		var request = Assert.Single(_server.ApiRequests.Skip(before));
		Assert.Equal(("POST", $"/UserItems/{item}/UserData".ToLowerInvariant()), (request.Method, request.Path.ToLowerInvariant()));
	}

	[Fact]
	public async Task SetResumePosition_TheServerRefusing_IsFalse()
	{
		await LogIn();
		Assert.False(await _client.SetResumePosition(Guid.NewGuid(), 0)); // 404
	}

	[Fact]
	public async Task ASeriesSeasons_AreAskedWithTheirLogos_ForTheSeasonPageHeader()
	{
		// Nixie 1.5 (season stream, review M1): a season page opened from a pill first shows the pill's season, from this list;
		// without Logo among the image types Jellyfin leaves out the show's logo (ParentLogoImageTag), and the header showed
		// the name as text, then the logo a moment later
		var seriesId = Guid.NewGuid();
		_server.Respond("/Items", 200, """{"Items":[],"TotalRecordCount":0}""");
		await LogIn();
		var before = _server.ApiRequests.Count;

		await _client.GetItems(new BaseItemDto { Id = seriesId, Type = BaseItemDto_Type.Series });

		var request = Assert.Single(_server.ApiRequests.Skip(before));
		Assert.Equal("/Items", request.Path, ignoreCase: true);
		Assert.Equal(seriesId, Guid.Parse(request.Query["parentId"]!));
		var types = request.Query["enableImageTypes"]!.Split(',');
		Assert.Contains("Logo", types);
		Assert.Contains("Backdrop", types);
		Assert.Contains("Primary", types);
	}

	[Fact]
	public async Task SeriesEpisodes_IsOneRequest_WithTheUserAndUserData_AndNoImagesOrFields()
	{
		var seriesId = Guid.NewGuid();
		var episodes = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToList();
		_server.Respond($"/Shows/{seriesId}/Episodes", 200, $$$"""
			{"Items":[
			  {"Id":"{{{episodes[0]:N}}}","Type":"Episode","UserData":{"Played":true,"PlaybackPositionTicks":0}},
			  {"Id":"{{{episodes[1]:N}}}","Type":"Episode","UserData":{"Played":false,"PlaybackPositionTicks":4200}},
			  {"Id":"{{{episodes[2]:N}}}","Type":"Episode"}
			],"TotalRecordCount":3}
			""");
		await LogIn();
		var before = _server.ApiRequests.Count;

		var result = await _client.GetSeriesEpisodes(seriesId);

		var request = Assert.Single(_server.ApiRequests.Skip(before));
		Assert.Equal("GET", request.Method);
		Assert.Equal($"/Shows/{seriesId}/Episodes", request.Path, ignoreCase: true);
		var query = request.Query;
		Assert.Equal(UserId, Guid.Parse(query["userId"]!));
		Assert.Equal("false", query["isMissing"], ignoreCase: true);
		Assert.Equal("false", query["enableImages"], ignoreCase: true);
		Assert.Equal("true", query["enableUserData"], ignoreCase: true);
		// nothing the queue does not need
		Assert.Null(query["fields"]);
		Assert.Null(query["enableImageTypes"]);
		Assert.Null(query["imageTypeLimit"]);
		// the token goes in the header, never the URL
		Assert.DoesNotContain(FakeToken, request.Url, StringComparison.Ordinal);

		Assert.Equal(episodes, result!.Items!.Select(x => x.Id!.Value));
		Assert.Equal(4200L, result.Items![1].UserData!.PlaybackPositionTicks);
		Assert.True(result.Items[0].UserData!.Played);
	}

	// Nixie 1.26.1: a show watched again goes on where that is, by the dates of that one request (JellyfinRewatchTests has the rule)
	[Theory]
	[InlineData(false, 2)]
	[InlineData(true, 4)] // Settings' "Include shows I'm rewatching" off
	public async Task SeriesEpisodes_OfAShowWatchedAgain_StartPlayAfterTheOneWatchedLast(bool leftOut, int starts)
	{
		var seriesId = Guid.NewGuid();
		static string Row(int n, string state) => $$$"""{"Id":"{{{Guid.NewGuid():N}}}","Type":"Episode","ParentIndexNumber":1,"IndexNumber":{{{n}}},"UserData":{ {{{state}}} } }""";
		_server.Respond($"/Shows/{seriesId}/Episodes", 200, $$"""
			{"Items":[{{Row(1, "\"Played\":true,\"LastPlayedDate\":\"2026-12-20T20:00:00Z\"")}},{{Row(2, "\"Played\":true,\"LastPlayedDate\":\"2026-12-21T20:00:00Z\"")}},
			{{Row(3, "\"Played\":true,\"LastPlayedDate\":\"2026-02-03T20:00:00Z\"")}},{{Row(4, "\"Played\":true,\"LastPlayedDate\":\"2026-02-04T20:00:00Z\"")}},{{Row(5, "\"Played\":false")}}],"TotalRecordCount":5}
			""");
		await LogIn(leftOut);
		var before = _server.ApiRequests.Count;

		var episodes = (await _client.GetSeriesEpisodes(seriesId))!.Items!;

		Assert.Equal(starts, ItemPlay.StartIndex(episodes));
		Assert.Single(_server.ApiRequests.Skip(before));
	}

	[Fact]
	public async Task SeriesEpisodes_ThatFail_AreNull_AndLoggedWithoutTheToken()
	{
		var seriesId = Guid.NewGuid();
		_server.Respond($"/Shows/{seriesId}/Episodes", 500, "");
		await LogIn();

		var result = await _client.GetSeriesEpisodes(seriesId);

		Assert.Null(result);
		Assert.Contains(_log.Entries, x => x.Level == LogLevel.Error && x.Message.Contains(seriesId.ToString(), StringComparison.Ordinal));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains(FakeToken, StringComparison.Ordinal) || (x.Exception?.ToString().Contains(FakeToken, StringComparison.Ordinal) ?? false));
	}

	[Theory]
	[InlineData(401)]
	[InlineData(403)]
	public async Task Plugins_RefusedToAUserWhoIsNotAnAdministrator_AreNone_AndNoError(int status)
	{
		SessionInfo.Plugins = [new PluginInfo { Name = "Playback Reporting" }];
		_server.Respond("/Plugins", status, "");

		await LogIn();

		Assert.Contains(_server.Requests, x => x.Path.Equals("/Plugins", StringComparison.OrdinalIgnoreCase));
		Assert.NotNull(SessionInfo.Plugins);
		Assert.Empty(SessionInfo.Plugins);
		Assert.DoesNotContain(_log.Entries, x => x.Level >= LogLevel.Error);
		Assert.Contains(_log.Entries, x => x.Level == LogLevel.Information && x.Message.Contains("plugin", StringComparison.OrdinalIgnoreCase) && x.Message.Contains(status.ToString(), StringComparison.Ordinal));
	}

	[Fact]
	public async Task Plugins_ListedToAnAdministrator_AreRead()
	{
		_server.Respond("/Plugins", 200, """[{"Name":"Playback Reporting","Version":"1.0","Id":"5c534381-91a3-43cb-907a-35aa02eb9d2c","CanUninstall":true,"HasImage":false,"Status":"Active"}]""");

		await LogIn();

		Assert.Equal(["Playback Reporting"], SessionInfo.Plugins.Select(x => x.Name));
		Assert.DoesNotContain(_log.Entries, x => x.Level >= LogLevel.Error);
	}

	[Fact]
	public async Task Plugins_ThatFailOtherwise_AreNoneAndAWarning_NotAnUnhandledError()
	{
		// 1.9.1 leftovers: it logged "[ERR] Unhandled exception" with the stack after every sign-in
		_server.Respond("/Plugins", 500, "");

		await LogIn();

		Assert.Empty(SessionInfo.Plugins);
		Assert.Contains(_log.Entries, x => x.Level == LogLevel.Warning && x.Message.Contains("plugin list", StringComparison.Ordinal));
		Assert.DoesNotContain(_log.Entries, x => x.Level >= LogLevel.Error);
	}
}

[CollectionDefinition(Name)]
public sealed class SessionInfoCollection
{
	/// <summary>Tests that log in set SessionInfo (static): they run one at a time.</summary>
	public const string Name = "SessionInfo";
}

/// <summary>A Jellyfin server as far as FluentFin's login and the tests need it; everything else 404. Records every request.</summary>
internal sealed class FakeJellyfin : IDisposable
{
	private readonly HttpListener _listener = new();
	private readonly ConcurrentDictionary<string, (int Status, string Body)> _responses = new(StringComparer.OrdinalIgnoreCase);
	private readonly ConcurrentQueue<FakeRequest> _requests = new();
	private Task? _loop;

	// 1.12: set before the listener stops: Stop closes the listener's handle before IsListening turns false, so a wait
	// for the next request can fail (ObjectDisposedException) while the listener still says it listens
	private volatile bool _stopping;

	public string BaseUrl { get; private set; } = "";

	public IReadOnlyList<FakeRequest> Requests => [.. _requests];

	/// <summary>Without the session websocket's connection attempts (they come whenever its client tries).</summary>
	public IReadOnlyList<FakeRequest> ApiRequests => [.. _requests.Where(x => !x.Path.Equals("/socket", StringComparison.OrdinalIgnoreCase))];

	public void Respond(string path, int status, string body) => _responses[path] = (status, body);

	/// <summary>1.14.5 (remote): when set, <c>/socket</c> upgrades to a websocket, handed here; unset, it answers 404 as before.</summary>
	public Action<System.Net.WebSockets.WebSocket>? AcceptSocket { get; set; }

	/// <summary>Nixie 1.9.1 (silo): an answer worked out per request (a server that caps its pages, or asks for a wait): status, body, and headers.</summary>
	public void Respond(string path, Func<FakeRequest, (int Status, string Body, IReadOnlyDictionary<string, string>? Headers)> answer) => _dynamic[path] = answer;

	private readonly ConcurrentDictionary<string, Func<FakeRequest, (int Status, string Body, IReadOnlyDictionary<string, string>? Headers)>> _dynamic = new(StringComparer.OrdinalIgnoreCase);

	public void Start()
	{
		var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		BaseUrl = $"http://localhost:{port}";
		_listener.Prefixes.Add(BaseUrl + "/");
		_listener.Start();
		Respond("/Sessions/Capabilities/Full", 204, "");
		Respond("/Plugins", 200, "[]");
		Respond("/UserViews", 200, """{"Items":[],"TotalRecordCount":0}""");
		_loop = Task.Run(Serve);
	}

	private async Task Serve()
	{
		while (_listener.IsListening)
		{
			HttpListenerContext context;
			try
			{
				context = await _listener.GetContextAsync();
			}
			catch (Exception) when (_stopping || !_listener.IsListening)
			{
				return;
			}
			catch (HttpListenerException)
			{
				return;
			}

			var url = context.Request.Url!;
			// 1.14.5 (remote, the review of 0bc126d0, m1): the session websocket, accepted only when a test asks for it
			if (AcceptSocket is { } accept && context.Request.IsWebSocketRequest && url.AbsolutePath.Equals("/socket", StringComparison.OrdinalIgnoreCase))
			{
				_requests.Enqueue(new FakeRequest(context.Request.HttpMethod, url.AbsolutePath, url.ToString(), System.Web.HttpUtility.ParseQueryString(url.Query)));
				try
				{
					accept((await context.AcceptWebSocketAsync(null)).WebSocket);
				}
				catch (Exception)
				{
					// the client went away
				}

				continue;
			}

			var sent = "";
			if (context.Request.HasEntityBody)
			{
				using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
				sent = await reader.ReadToEndAsync();
			}

			var seen = new FakeRequest(context.Request.HttpMethod, url.AbsolutePath, url.ToString(), System.Web.HttpUtility.ParseQueryString(url.Query), sent,
				context.Request.Headers["Authorization"] ?? context.Request.Headers["X-Emby-Authorization"], context.Request.UserAgent);
			_requests.Enqueue(seen);
			IReadOnlyDictionary<string, string>? headers = null;
			var (status, body) = _dynamic.TryGetValue(url.AbsolutePath, out var dynamic)
				? ((Func<(int, string)>)(() => { var a = dynamic(seen); headers = a.Headers; return (a.Status, a.Body); }))()
				: _responses.TryGetValue(url.AbsolutePath, out var response) ? response : (404, "");
			try
			{
				context.Response.StatusCode = status;
				foreach (var h in headers ?? new Dictionary<string, string>())
				{
					context.Response.Headers[h.Key] = h.Value;
				}

				if (body.Length > 0)
				{
					var bytes = Encoding.UTF8.GetBytes(body);
					context.Response.ContentType = "application/json";
					context.Response.ContentLength64 = bytes.Length;
					await context.Response.OutputStream.WriteAsync(bytes);
				}
				context.Response.Close();
			}
			catch (Exception)
			{
				// the client went away
			}
		}
	}

	public void Dispose()
	{
		_stopping = true;
		try
		{
			_listener.Stop();
			_listener.Close();
		}
		catch (ObjectDisposedException)
		{
		}

		_loop?.Wait(TimeSpan.FromSeconds(2));
	}
}

/// <summary>A request the fake server saw: <see cref="Body"/> what was sent; <see cref="Authorization"/> and <see cref="UserAgent"/> are the client's headers (Nixie: the client name).</summary>
internal sealed record FakeRequest(string Method, string Path, string Url, System.Collections.Specialized.NameValueCollection Query, string Body = "", string? Authorization = null, string? UserAgent = null);

internal sealed class CoreListLogger<T> : ILogger<T>
{
	private readonly ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

	public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries => [.. _entries];

	public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

	public bool IsEnabled(LogLevel logLevel) => true;

	public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
		_entries.Enqueue((logLevel, formatter(state, exception), exception));
}
