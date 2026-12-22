using System.Globalization;
using System.Reactive.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using Jellyfin.Sdk.Generated.Library.VirtualFolders;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S0): the 1.11 streams that make <see cref="SiloClient"/>'s members native (briefs\111-plan.md); the member-to-stream
/// map is docs\SILO-NATIVE.md's table, which SiloClientTests holds to this code.
/// </summary>
public static class SiloStreams
{
	/// <summary>Native sign-in as the main session, profiles, PIN profiles.</summary>
	public const string S1 = "S1";

	/// <summary>The catalog: browse, search, details, people, similar, trailers, the views.</summary>
	public const string S2 = "S2";

	/// <summary>The library index's reads.</summary>
	public const string S3 = "S3";

	/// <summary>Home's rows, user-data writes, collections.</summary>
	public const string S4 = "S4";

	/// <summary>Playback: start, replan, progress, stop, stream credentials, trickplay, markers.</summary>
	public const string S5 = "S5";

	/// <summary>The bridge's forwarder and dispatcher.</summary>
	public const string S6 = "S6";

	/// <summary>The realtime socket.</summary>
	public const string S7 = "S7";

	/// <summary>Signed, expiring images in the caches.</summary>
	public const string S9 = "S9";
}

/// <summary>
/// Nixie 1.11 (silo, S0): a member of <see cref="SiloClient"/> that isn't native yet: the 1.11 stream named by <see cref="Stream"/> makes it
/// so. Only ever thrown on the Silo path (a native Silo sign-in); a Jellyfin server never reaches <see cref="SiloClient"/>.
/// </summary>
public sealed class SiloNotNativeYet(string member, string stream)
	: NotSupportedException($"{member} isn't native on Silo yet (stream {stream})")
{
	/// <summary>The <see cref="IJellyfinClient"/> member (an overload with its parameters' types: <c>Stop(PlaybackStopInfo)</c>).</summary>
	public string Member { get; } = member;

	/// <summary>The stream that owns it (<see cref="SiloStreams"/>).</summary>
	public string Stream { get; } = stream;
}

/// <summary>
/// Nixie 1.11 (silo, S0): <see cref="IJellyfinClient"/> on Silo's own API (<c>/api/v2</c>), for a native Silo sign-in
/// (<see cref="ServerSessionKind.Silo"/>; <see cref="ServerClient"/> sends it every call then). It maps Silo's answers into the same Kiota
/// models the pages read (no model of its own), with ids by <see cref="SiloIds"/>. The skeleton the 1.11 streams fill in:
/// <list type="bullet">
/// <item><b>Stubbed for good:</b> the administrator's and Jellyfin-only members (the dashboard, the editor, users, libraries' settings,
/// SyncPlay, remote control, playlists, plugins) return what a non-administrator gets from Silo's Jellyfin-compatible layer today: empty,
/// false, nothing (the failure value <see cref="JellyfinClient"/> gives a refusal), so the pages hide them as they do for any
/// non-administrator. Writes do nothing.</item>
/// <item><b>Answered on this PC:</b> what Silo's own API has no list of but a non-administrator's page reads (the languages,
/// <see cref="LocalCultures"/>).</item>
/// <item><b>Everything else</b> throws <see cref="SiloNotNativeYet"/>, naming the stream that owns it (docs\SILO-NATIVE.md).</item>
/// </list>
/// </summary>
public sealed partial class SiloClient(ILogger<SiloClient>? logger = null) : IJellyfinClient, IJournalServer
{
	private readonly ILogger _logger = (ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

	private static SiloNotNativeYet NotYet(string member, string stream) => new(member, stream);

	// ---- the session (S1) ----

	public string BaseUrl { get; private set; } = "";

	public Guid UserId { get; private set; }

	// S1's members (Initialize, Logout, LeaveSession, GetCurrentUser, SaveUserConfiguration, Authenticate, ApproveQuickConnect): SiloClient.Session.cs

	// ---- the catalog (S2): native in SiloClient.Catalog.cs ----

	// ---- the library index (S3): native in SiloClient.Index.cs ----

	// ---- Home, user data, collections (S4) ----

	// native in SiloClient.Home.cs (1.11, S4)

	// ---- playback (S5) ----

	// native in SiloClient.Playback.cs (1.11, S5)

	// ---- answered on this PC (S0) ----

	/// <summary>The review's Minor 7: Settings > Playback's language pickers read these; Silo's own API has no list, so it is made here (<see cref="LocalCultures"/>).</summary>
	public Task<List<CultureDto>> GetCultures() => Task.FromResult(LocalCultures.All());

	// ---- stubbed for good: what a non-administrator gets from Silo's Jellyfin layer (the pages hide these) ----

	/// <summary>The editor's picture (hidden on Silo): the signed URL when one is known (<see cref="ServerImages"/>), else nothing.</summary>
	public Uri GetImage(BaseItemDto item, ImageInfo info) =>
		ServerImages.SiloImage(BaseUrl, item?.Id, info?.ImageType?.ToString() ?? nameof(ImageType.Primary), info?.ImageTag, info?.Width ?? 0) ?? new Uri("about:blank");

	public Task<EndPointInfo?> EndpointInfo() => Task.FromResult<EndPointInfo?>(null);

	public Task<BaseItemDtoQueryResult?> GetMediaFolders() => Task.FromResult<BaseItemDtoQueryResult?>(null);

	public Task<List<FileSystemEntryInfo>> GetDirectoryContents(string path) => Task.FromResult<List<FileSystemEntryInfo>>([]);

	public Task<List<VirtualFolderInfo>> GetVirtualFolders() => Task.FromResult<List<VirtualFolderInfo>>([]);

	public Task DeleteItem(BaseItemDto dto) => Task.CompletedTask;

	public Task<bool> CreateLibrary(string name, CollectionTypeOptions collectionType, LibraryOptions options) => Task.FromResult(false);

	public Task<bool> DeleteLibrary(string name) => Task.FromResult(false);

	public Task RenameLibrary(string name, string newName) => Task.CompletedTask;

	/// <summary>Silo has no playlists: none.</summary>
	public Task<BaseItemDtoQueryResult?> GetPlaylistItems(Guid playlistId) => Task.FromResult<BaseItemDtoQueryResult?>(null);

	public Task<BaseItemDtoQueryResult?> GetPlaylists(CancellationToken cancellationToken = default) =>
		Task.FromResult<BaseItemDtoQueryResult?>(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0, StartIndex = 0 });

	/// <summary>Silo has no playlists: "Save as playlist" is refused as a 404 (the layer's answer); its page hides the button.</summary>
	public Task<PlaylistCreation> CreatePlaylist(string name, IReadOnlyList<Guid> ids) => Task.FromResult(new PlaylistCreation(null, 404, "no playlists on this server"));

	public Task<bool?> IsOwnPlaylist(Guid playlistId) => Task.FromResult<bool?>(null);

	/// <summary>Nothing to tell Silo of a player (its playback negotiates per play).</summary>
	public Task<bool> UpdateCapabilities() => Task.FromResult(true);

	/// <summary>Search Hints are optional (search asks per type without them).</summary>
	public Task<SearchHintResult?> SearchHints(string searchTerm, int limit) => Task.FromResult<SearchHintResult?>(null);

	public Task<List<SessionInfoDto>> GetControllableSessions() => Task.FromResult<List<SessionInfoDto>>([]);

	public Task<int> BitrateTest() => Task.FromResult(0);

	public Task<List<RemoteSearchResult>> IdentifySeries(BaseItemDto dto, SeriesInfo info) => Task.FromResult<List<RemoteSearchResult>>([]);

	public Task<List<RemoteSearchResult>> IdentifyMovie(BaseItemDto dto, MovieInfo info) => Task.FromResult<List<RemoteSearchResult>>([]);

	public Task ApplyRemoteResult(BaseItemDto dto, RemoteSearchResult remoteResult) => Task.CompletedTask;

	public Task<bool> UpdateMetadata(BaseItemDto dto) => Task.FromResult(false);

	public Task<List<ExternalIdInfo>> GetExternalIdInfo(BaseItemDto dto) => Task.FromResult<List<ExternalIdInfo>>([]);

	public Task<MetadataEditorInfo?> GetMetadataEditorInfo(BaseItemDto dto) => Task.FromResult<MetadataEditorInfo?>(null);

	public Task<List<ParentalRating>> GetParentalRatings() => Task.FromResult<List<ParentalRating>>([]);

	public Task<List<ImageInfo>> GetImages(BaseItemDto dto) => Task.FromResult<List<ImageInfo>>([]);

	public Task<bool> DeleteImage(BaseItemDto dto, ImageInfo info) => Task.FromResult(false);

	public Task<List<ImageProviderInfo>> GetImageProviders(BaseItemDto dto) => Task.FromResult<List<ImageProviderInfo>>([]);

	public Task<RemoteImageResult?> SearchImages(BaseItemDto dto, ImageType type, string? providerName = null, bool includeAllLanguages = false) =>
		Task.FromResult<RemoteImageResult?>(null);

	public Task UpdateImage(BaseItemDto dto, RemoteImageInfo info) => Task.CompletedTask;

	public Task<List<RemoteSubtitleInfo>> SearchSubtitles(BaseItemDto dto, CultureInfo culture) => Task.FromResult<List<RemoteSubtitleInfo>>([]);

	public Task DownloadSubtitle(BaseItemDto dto, RemoteSubtitleInfo info) => Task.CompletedTask;

	/// <summary>
	/// Nixie 1.21 (subtitle tools): read from the plan's own link, as the player reads it: no token is sent, and it goes nowhere else
	/// (a redirect isn't followed).
	/// </summary>
	public async Task<string?> GetSubtitleText(SubtitleTextAsk ask, CancellationToken cancellationToken = default)
	{
		if (Plays?.SubtitleTextUrl(ask.PlaySessionId, ask.Index) is not { } url)
		{
			_logger.LogInformation("[silo] subtitle {Index} has no text link", ask.Index);
			return null;
		}

		using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		patience.CancelAfter(SubtitleText.Patience);
		try
		{
			using var response = await SubtitleHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, patience.Token);
			if (!response.IsSuccessStatusCode)
			{
				_logger.LogInformation("[silo] subtitle {Index}'s text wasn't given ({Status})", ask.Index, (int)response.StatusCode);
				return null;
			}

			await using var stream = await response.Content.ReadAsStreamAsync(patience.Token);
			return await SubtitleText.ReadAsync(stream, patience.Token);
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
		{
			_logger.LogInformation("[silo] subtitle {Index}'s text couldn't be read ({Error})", ask.Index, ex.GetType().Name); // never the message: it can hold the link
			return null;
		}
	}

	private static readonly HttpClient s_subtitleHttp = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

	/// <summary>The links' own HTTP client (the tests give theirs).</summary>
	internal HttpClient SubtitleHttp { get; init; } = s_subtitleHttp;

	public Task<bool> DeleteSubtitle(BaseItemDto dto, MediaStream stream) => Task.FromResult(false);

	public Task RefreshMetadata(Guid id, RefreshMetadataInfo info) => Task.CompletedTask;

	public Task<List<CountryInfo>> GetCountries() => Task.FromResult<List<CountryInfo>>([]);


	public Task<bool> CreateMediaSegment(MediaSegmentDto segmentDto) => Task.FromResult(false);

	public Task<bool> DeleteMediaSegment(Guid segmentId) => Task.FromResult(false);

	public Task<SystemInfo?> GetSystemInfo() => Task.FromResult<SystemInfo?>(null);

	public Task<SystemStorageDto?> GetSystemStorage() => Task.FromResult<SystemStorageDto?>(null);

	public Task<List<SessionInfoDto>> GetActiveSessions() => Task.FromResult<List<SessionInfoDto>>([]);

	// 1.21 (calendar): Silo's calendar has no documented read; CalendarViewModel shows the index's films
	public Task<IReadOnlyList<BaseItemDto>?> GetReleases(DateOnly from, DateOnly to, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BaseItemDto>?>(null);

	public Task<ActivityLogEntryQueryResult?> GetActivities(DateTimeOffset minDate, bool hasUserId) => Task.FromResult<ActivityLogEntryQueryResult?>(null);

	public Task<ActivityLogEntryQueryResult?> GetAllActivities() => Task.FromResult<ActivityLogEntryQueryResult?>(null);

	/// <summary>The layer lists a non-administrator only themselves.</summary>
	public Task<List<UserDto>> GetUsers() => Task.FromResult<List<UserDto>>(SessionInfo.CurrentUser is { } me ? [me] : []);

	public Task<UserDto?> GetUser(Guid id) => Task.FromResult<UserDto?>(null);

	public Task<UserDto?> CreateUser(string username, string password) => Task.FromResult<UserDto?>(null);

	public Task<bool> DeleteUser(UserDto user) => Task.FromResult(false);

	public Task<bool> UpdatePolicy(UserDto user, UserPolicy policy) => Task.FromResult(false);

	public Task<bool> ChangePassword(UserDto user, string currentPassword, string newPassword) => Task.FromResult(false);

	public Task<bool> ResetPassword(UserDto user) => Task.FromResult(false);

	public Task<List<TaskInfo>> GetScheduledTasks(bool? isEnabled) => Task.FromResult<List<TaskInfo>>([]);

	public Task<List<TaskInfo>> GetScheduledTasks() => Task.FromResult<List<TaskInfo>>([]);

	public Task RunTask(string? taskId) => Task.CompletedTask;

	public Task<bool> RunScheduledTask(string id) => Task.FromResult(false);

	public Task<bool> Restart() => Task.FromResult(false);

	public Task<bool> Shutdown() => Task.FromResult(false);

	public Task<bool> ScanAllLibraries() => Task.FromResult(false);

	public Task<ServerConfiguration?> GetConfiguration() => Task.FromResult<ServerConfiguration?>(null);

	public Task<XbmcMetadata> GetXbmcMetadata() => Task.FromResult(new XbmcMetadata());

	public Task SaveXbmcMetadata(XbmcMetadata metadata) => Task.CompletedTask;

	public Task<Metadata> GetMetadata() => Task.FromResult(new Metadata());

	public Task SaveMetadata(Metadata metadata) => Task.CompletedTask;

	public Task SaveConfiguration(ServerConfiguration configuration) => Task.CompletedTask;

	public Task<bool> TrySaveConfiguration(ServerConfiguration configuration) => Task.FromResult(false);

	public Task<TranscodingSettings?> GetTranscodeOptions() => Task.FromResult<TranscodingSettings?>(null);

	public Task SaveTranscodeOptions(TranscodingSettings options) => Task.CompletedTask;

	public Task<LibraryOptionsResultDto?> GetAvailableInfo(Jellyfin.Sdk.Generated.Libraries.AvailableOptions.CollectionType libraryContentType, bool isNewLibrary) =>
		Task.FromResult<LibraryOptionsResultDto?>(null);

	public Task<bool> SaveLibraryOptions(Guid folderId, LibraryOptions options) => Task.FromResult(false);

	public Task<bool> PlayOnSession(string sessionId, params IEnumerable<Guid?> itemIds) => Task.FromResult(false);

	public Task TogglePlayPause(string sessionId) => Task.CompletedTask;

	public Task Stop(string sessionId) => Task.CompletedTask;

	/// <summary>The dashboard's sessions (hidden): no message ever comes (Silo's own events are S7's, on the app's one message stream).</summary>
	public IObservable<T> ObserveWebSocket<T>() where T : class, Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage, new() => Observable.Never<T>();

	public Task<List<GroupInfoDto>> GetSyncPlayGroups() => Task.FromResult<List<GroupInfoDto>>([]);

	public Task CreateSyncPlayGroup() => Task.CompletedTask;

	/// <summary>No SyncPlay on Silo: a group is never started (the same words a refusal gets).</summary>
	public Task<string?> StartSyncPlayGroup() => Task.FromResult<string?>(JellyfinClient.SyncPlayRefused);

	public Task JoinSyncPlayGroup(Guid groupId) => Task.CompletedTask;

	public Task LeaveSyncPlayGroup() => Task.CompletedTask;

	public Task SignalReadyForSyncPlay(ReadyRequestDto request) => Task.CompletedTask;

	public Task SignalPingForSyncPlay(long milliseconds) => Task.CompletedTask;

	public Task SignalPauseForSyncPlay() => Task.CompletedTask;

	public Task SignalUnpauseForSyncPlay() => Task.CompletedTask;

	public Task SignalSeekForSyncPlay(TimeSpan position) => Task.CompletedTask;

	public Task SignalNewPlaylist(PlayRequestDto request) => Task.CompletedTask;

	/// <summary>This PC's clock (what <see cref="JellyfinClient"/> falls back to).</summary>
	public Task<DateTimeOffset> SyncTime() => Task.FromResult(TimeProvider.System.GetUtcNow());

	public Task SendMessage(string sessionId, MessageCommand command) => Task.CompletedTask;

	/// <summary>Playback Reporting is a Jellyfin plugin: not on Silo.</summary>
	public Task<PlaybackHistory> GetPlaybackHistoryAsync(Guid userId, CancellationToken cancellationToken = default) =>
		Task.FromResult(PlaybackHistory.Unavailable("not on Silo"));
}
