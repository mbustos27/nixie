using System.Reflection;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.WebSockets;
using Flurl;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

public partial class JellyfinClient(ILogger<JellyfinClient> logger,
									IObserver<IOutboundWebSocketMessage> socketMessageSender,
									IJumpListService jumpListService,
									IDeviceProfileFactory deviceProfileFactory,
									Settings.ISettings settings,
									HomeCache homeCache) : IJellyfinClient // fluentfin-mpv: homeCache
{
	private Jellyfin.Sdk.JellyfinApiClient _jellyfinApiClient = null!;
	private string _token = "";
	private Jellyfin.Sdk.JellyfinSdkSettings _settings = null!;
	private string _deviceId = "";
	private PlaybackProgressInfo? _currentItem = null;

	public Guid UserId { get; set; }
	public string BaseUrl { get; set; } = "";

	public async Task Initialize(string baseUrl, AuthenticationResult authResult)
	{
		ArgumentNullException.ThrowIfNull(authResult.User);
		ArgumentNullException.ThrowIfNull(authResult.User.Id);
		ArgumentNullException.ThrowIfNullOrEmpty(authResult.AccessToken);

		SessionInfo.CurrentUser = authResult.User;
		SessionInfo.BaseUrl = baseUrl;
		SessionInfo.ServerId = authResult.ServerId;
		SessionInfo.AccessToken = authResult.AccessToken;
		SessionInfo.SessionId = authResult.SessionInfo?.Id ?? "";
		SessionInfo.GroupId = null; // 1.20.1: a SyncPlay group is the last sign-in's: its "group left" never comes over this one's socket

		UserId = authResult.User.Id.Value;
		BaseUrl = baseUrl;

		// fluentfin-mpv: a sign-in makes the home page in memory stale, and tells it which saved login this user's page is for
		homeCache.SignedIn(baseUrl, UserId, authResult.ServerId, authResult.User.Name);

		_token = authResult.AccessToken;
		_deviceId = InstallDeviceId.Current; // 1.5.1 fixes (BH-150-M2): this copy's id, not the PC's
		_settings = new Jellyfin.Sdk.JellyfinSdkSettings();
		SessionInfo.ClientName = AppIdentity.ClientName; // Nixie (was "Seaglass", and "FluentFin MPV" before that)
		SessionInfo.ClientVersion = AppVersion.Current; // fluentfin-mpv: the release version ("1.0.0")
		SessionInfo.DeviceName = Environment.MachineName;
		SessionInfo.DeviceId = _deviceId;
		_settings.Initialize(SessionInfo.ClientName, SessionInfo.ClientVersion, SessionInfo.DeviceName, SessionInfo.DeviceId);
		_settings.SetAccessToken(_token);
		_settings.SetServerUrl(baseUrl);
		ForgetUserViews(); // fluentfin-mpv: another server or user (GetUserViews)
		ServerKind.Forget(baseUrl); // 1.9.1 (silo): what was seen of a server is for that sign-in
		RetryAfterHeader.Forget(); // 1.9.1 (silo): a busy server's last ask was for the one before
		_jellyfinApiClient = new Jellyfin.Sdk.JellyfinApiClient(new Jellyfin.Sdk.JellyfinRequestAdapter(new Jellyfin.Sdk.JellyfinAuthenticationProvider(_settings), _settings,
			WatchedHttpClient(baseUrl, authResult.AccessToken)));
		_serverMajor = new(ReadServerMajor, TimeProvider.System); // 1.14.5 (remote): this server's version, read only if a command with no known sender comes
		// 1.5.1 fixes (BH-150-M2): a token the server stops taking makes the pages ask for a new sign-in (SignInWatch). 1.7.5: once the
		// new sign-in's API client is made (still after its token), so what SignInState.Changed starts asks with it (RecentPlays)
		SignInState.SignedIn();

		// fluentfin-mpv: capabilities, plugins and views do not depend on each other: asked together they cost one round
		// trip instead of three before the window and Home show. The views stay in GetUserViews, so Home does not ask again.
		// (startup-perf, O13) The capabilities carry the device profile, made ready first (the Windows player's probe; it
		// was null for that player): the plugins and views are asked meanwhile, and with any other player nothing waits.
		var plugins = GetPlugins();
		var views = GetUserViews();
		await PrepareDeviceProfile();
		var capabilities = PostCapabilities();

		await Task.WhenAll(capabilities, plugins, views);
		StartWebSocketConnection();

		await jumpListService.Initialize(await views);
	}

	/// <summary>
	/// 1.5.1 fixes (BH-150-M2): Kiota's own client (its retry, redirect and other handlers, as the SDK made it before) over
	/// <see cref="SignInWatch"/>, which watches this sign-in's token.
	/// </summary>
	private HttpClient WatchedHttpClient(string baseUrl, string token) => WatchedHttpClient(() => baseUrl, () => _token == token ? token : "", logger);

	/// <summary>
	/// 1.7.5: the client's handlers, over <paramref name="network"/> (the default handler; tests give their own server): Kiota's,
	/// then <see cref="SignInWatch"/>, then <see cref="AnswerWatch"/>, which notes each answer in its work's trace (a page's
	/// load), whose words then say whose failure it was.
	/// </summary>
	internal static HttpClient WatchedHttpClient(Func<string> baseUrl, Func<string> token, ILogger logger, HttpMessageHandler? network = null) =>
		Microsoft.Kiota.Http.HttpClientLibrary.KiotaClientFactory.Create(new SignInWatch(baseUrl, token, logger)
		{
			InnerHandler = new AnswerWatch { InnerHandler = network ?? Microsoft.Kiota.Http.HttpClientLibrary.KiotaClientFactory.GetDefaultHttpMessageHandler() },
		}, [RetryAfterHeader.SameServer]); // 1.22: a redirect to another host, port or scheme is not followed (the token would go along) // 1.9.1 (silo): the index's reads and the sign-in hand a long Retry-After to the app (RetryAfterHeader.RequestOption, per request); the rest keep Kiota's waits

	/// <summary>
	/// fluentfin-mpv (startup-perf, O13): the device profile ready for the selected player. A probe that fails (the Windows
	/// player's codec and audio queries) does not fail the sign-in or the play: it is logged, and tried again next time.
	/// </summary>
	private async Task PrepareDeviceProfile()
	{
		try
		{
			await deviceProfileFactory.PrepareAsync();
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "The device profile could not be prepared for the selected player; it is tried again next time");
		}
	}

	/// <summary>What this session tells the server it can do: the selected player's device profile and remote-control commands.</summary>
	private Task PostCapabilities() => _jellyfinApiClient.Sessions.Capabilities.Full.PostAsync(new ClientCapabilitiesDto
	{
		SupportsMediaControl = true,
		PlayableMediaTypes = [MediaType.Video],
		DeviceProfile = deviceProfileFactory.GetDeviceProfile(),
		IconUrl = "https://github.com/insomniachi/FluentFin/raw/master/Installer/base-icon-transparent.png",
		SupportedCommands = SupportedCommands(settings.MediaPlayer),
	});

	/// <summary>
	/// Seaglass 1.1.4 (interaction audit, item 17): the player changed in Settings: the server hears the new player's profile
	/// and commands at once (they were sent only at sign-in, so remote control followed the change after the next one). Never
	/// throws; false when the server could not be told (it hears it at the next sign-in).
	/// </summary>
	public async Task<bool> UpdateCapabilities()
	{
		try
		{
			await PrepareDeviceProfile();
			await PostCapabilities();
			return true;
		}
		catch (Exception ex)
		{
			logger.LogWarning("The server could not be told of the new player; it hears it at the next sign-in: {Error}", ex.Message);
			return false;
		}
	}

	/// <summary>
	/// The remote-control commands the server may send to this session. With the mpv player FluentFin forwards volume and
	/// track commands to the backend (docs/BRIDGE.md), the other players do not handle them. Sent at sign-in and when the
	/// player changes (<see cref="UpdateCapabilities"/>).
	/// </summary>
	internal static List<GeneralCommandType?> SupportedCommands(Contracts.Services.MediaPlayerType player) => player == Contracts.Services.MediaPlayerType.Mpv
		? [
			GeneralCommandType.DisplayMessage,
			GeneralCommandType.SetVolume,
			GeneralCommandType.VolumeUp,
			GeneralCommandType.VolumeDown,
			GeneralCommandType.Mute,
			GeneralCommandType.Unmute,
			GeneralCommandType.ToggleMute,
			GeneralCommandType.SetAudioStreamIndex,
			GeneralCommandType.SetSubtitleStreamIndex,
		]
		: [GeneralCommandType.DisplayMessage];

	// Nixie 1.5 (search): SuggestionKinds and Search moved to JellyfinClient_Search.cs

	public async Task Logout()
	{
		StopWebSocketAtSignOut(); // 1.12.2 (sess): first, before the token ends on the server
		// fluentfin-mpv: the user's saved home page (their watch history) does not outlive the session; first, as it needs no server
		await homeCache.Forget(BaseUrl, UserId);

		try
		{
			await _jellyfinApiClient.Sessions.Logout.PostAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
		}
	}

	/// <inheritdoc/>
	public void LeaveSession()
	{
		StopWebSocket();
		logger.LogInformation("[sign-in] Switch user: this session is kept on the server for the saved sign-in; the websocket stops until the next sign-in");
	}

	public async Task<int> BitrateTest()
	{
		const int bitrateTestSize = 1024 * 1024 * 3;
		const int chunkSize = 64 * 1024;
		const double safetyRatio = 0.8;
		var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

		int totalBytesRead = 0;
		long startTime = TimeProvider.System.GetTimestamp();
		try
		{
			var stream = await _jellyfinApiClient.Playback.BitrateTest.GetAsync(x => x.QueryParameters.Size = bitrateTestSize, cts.Token);

			if (stream is null)
			{
				return 0;
			}

			var buffer = new byte[chunkSize];

			while (true)
			{
				int bytesRead = await stream.ReadAsync(buffer, cts.Token);
				if (bytesRead == 0)
				{
					break;
				}

				totalBytesRead += bytesRead;
			}
		}
		catch (OperationCanceledException) { }

		double responseTimeSeconds = TimeProvider.System.GetElapsedTime(startTime).TotalSeconds;
		double bytesPerSecond = totalBytesRead / responseTimeSeconds;
		int bitrate = (int)Math.Round(bytesPerSecond * 8 * safetyRatio);
		return bitrate;
	}

	public async Task<SystemInfo?> GetSystemInfo()
	{
		try
		{
			return await _jellyfinApiClient.System.Info.GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<SystemStorageDto?> GetSystemStorage()
	{
		try
		{
			return await _jellyfinApiClient.System.Info.Storage.GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	// Nixie 1.21: Home reads this every 30 s, so of a run of failures only the first is a warning
	private bool _sessionsUnread;

	public async Task<List<SessionInfoDto>?> GetActiveSessions()
	{
		try
		{
			var sessions = await _jellyfinApiClient.Sessions.GetAsync(x => x.QueryParameters.ActiveWithinSeconds = 960) ?? [];
			_sessionsUnread = false;
			return sessions;
		}
		catch (Exception ex)
		{
			logger.Log(_sessionsUnread ? LogLevel.Debug : LogLevel.Warning, "The active sessions could not be read: {Error}", ex.Message);
			_sessionsUnread = true;
			return null;
		}
	}

	public async Task<ActivityLogEntryQueryResult?> GetActivities(DateTimeOffset minDate, bool hasUserId)
	{
		try
		{
			return await _jellyfinApiClient.System.ActivityLog.Entries.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.StartIndex = 0;
				query.Limit = 7;
				query.MinDate = minDate;
				query.HasUserId = hasUserId;
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<ActivityLogEntryQueryResult?> GetAllActivities()
	{
		try
		{
			return await _jellyfinApiClient.System.ActivityLog.Entries.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.StartIndex = 0;
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<List<TaskInfo>> GetScheduledTasks(bool? isEnabled)
	{
		try
		{
			return await _jellyfinApiClient.ScheduledTasks.GetAsync(x => x.QueryParameters.IsEnabled = isEnabled) ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task RunTask(string? taskId)
	{
		try
		{
			await _jellyfinApiClient.ScheduledTasks.Running[taskId].PostAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}
	}

	// Nixie 1.2.0 (admin): Restart, Shutdown and ScanAllLibraries say whether the server took the request (the dashboard shows it)
	public async Task<bool> Restart()
	{
		try
		{
			await _jellyfinApiClient.System.Restart.PostAsync();
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<bool> Shutdown()
	{
		try
		{
			await _jellyfinApiClient.System.Shutdown.PostAsync();
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<bool> ScanAllLibraries()
	{
		try
		{
			await _jellyfinApiClient.Library.Refresh.PostAsync();
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<ServerConfiguration?> GetConfiguration()
	{
		try
		{
			return await _jellyfinApiClient.System.Configuration.GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task SaveConfiguration(ServerConfiguration configuration) => await TrySaveConfiguration(configuration);

	// 1.5 fixes
	public async Task<bool> TrySaveConfiguration(ServerConfiguration configuration)
	{
		try
		{
			await _jellyfinApiClient.System.Configuration.PostAsync(configuration);
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}
	// END 1.5 fixes

	public async Task<EndPointInfo?> EndpointInfo()
	{
		try
		{
			return await _jellyfinApiClient.System.Endpoint.GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<List<FileSystemEntryInfo>> GetDirectoryContents(string path)
	{
		try
		{
			return await _jellyfinApiClient.Environment.DirectoryContents.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.IncludeDirectories = true;
				query.Path = path;
			}) ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<List<TaskInfo>> GetScheduledTasks()
	{
		try
		{
			return await _jellyfinApiClient.ScheduledTasks.GetAsync(x => x.QueryParameters.IsHidden = false) ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<bool> RunScheduledTask(string id)
	{
		try
		{
			await _jellyfinApiClient.ScheduledTasks.Running[id].PostAsync();
			return true; // Nixie 1.2.0 (admin, D43): the page says "Started" only then
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task SendMessage(string sessionId, MessageCommand command)
	{
		try
		{
			await _jellyfinApiClient.Sessions[sessionId].Message.PostAsync(command);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}
	}

	private Uri AddApiKey(Uri uri)
	{
		return uri.WithApiKey(_token);
	}
}


