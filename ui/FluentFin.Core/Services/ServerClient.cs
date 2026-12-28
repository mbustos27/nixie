using System.Globalization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using Jellyfin.Sdk.Generated.Library.VirtualFolders;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S0): the app's one <see cref="IJellyfinClient"/> (and the Journal's <see cref="IJournalServer"/>): it sends every call to
/// the client of the sign-in's kind, chosen at <see cref="Initialize"/> from <see cref="SessionInfo.Kind"/>: <see cref="JellyfinClient"/>,
/// untouched, for a Jellyfin server (and Silo's Jellyfin layer, as before 1.11), or <see cref="SiloClient"/> for a native Silo sign-in.
/// Nothing else: no call is changed on its way, so a Jellyfin server sees exactly what 1.10 sent. Until the first sign-in it is the
/// Jellyfin client.
/// </summary>
public sealed class ServerClient : IJellyfinClient, IJournalServer
{
	private readonly IJellyfinClient _jellyfin;
	private readonly IJellyfinClient _silo;
	private volatile IJellyfinClient _active;

	public ServerClient(IJellyfinClient jellyfin, IJellyfinClient silo)
	{
		_jellyfin = jellyfin;
		_silo = silo;
		_active = jellyfin;
		// the views of the client in use changed: the top bar reads them again (a client not in use is a sign-in that's over)
		jellyfin.UserViewsChanged += (_, e) => Raise(jellyfin, e);
		silo.UserViewsChanged += (_, e) => Raise(silo, e);
	}

	/// <summary>The kind of the client every call goes to now.</summary>
	public ServerSessionKind Kind => ReferenceEquals(_active, _silo) ? ServerSessionKind.Silo : ServerSessionKind.Jellyfin;

	/// <summary>The client every call goes to now (tests).</summary>
	internal IJellyfinClient Active => _active;

	private IJournalServer Journal => _active as IJournalServer ?? throw new InvalidOperationException($"{_active.GetType().Name} keeps no journal");

	private void Raise(IJellyfinClient from, EventArgs e)
	{
		if (ReferenceEquals(_active, from))
		{
			UserViewsChanged?.Invoke(this, e);
		}
	}

	public event EventHandler? UserViewsChanged;

	public string BaseUrl => _active.BaseUrl;

	public Guid UserId => _active.UserId;

	/// <summary>The client of <see cref="SessionInfo.Kind"/> (the sign-in sets it first) takes the sign-in, and every call after it.</summary>
	public Task Initialize(string baseUrl, AuthenticationResult authResult)
	{
		_active = SessionInfo.Kind == ServerSessionKind.Silo ? _silo : _jellyfin;
		return _active.Initialize(baseUrl, authResult);
	}

	public Task<EndPointInfo?> EndpointInfo() => _active.EndpointInfo();

	public Task<BaseItemDtoQueryResult?> GetContinueWatching() => _active.GetContinueWatching();

	public Task<BaseItemDtoQueryResult?> GetNextUp() => _active.GetNextUp();

	public Task<BaseItemDtoQueryResult?> GetNextUp(BaseItemDto dto) => _active.GetNextUp(dto);

	// Nixie 1.13 (F5)
	public Task<IReadOnlyList<BaseItemDto>?> GetContinueWatchingAll(CancellationToken cancellationToken = default) => _active.GetContinueWatchingAll(cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetNextUpAll(CancellationToken cancellationToken = default) => _active.GetNextUpAll(cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetNewestAll(BaseItemDto library, CancellationToken cancellationToken = default) => _active.GetNewestAll(library, cancellationToken); // 1.14.1 (BH-1141-m2)

	public Task<BaseItemDtoQueryResult?> GetItems(BaseItemDto parent, bool recursive = false) => _active.GetItems(parent, recursive);

	public Task<BaseItemDtoQueryResult?> GetLibraryItems(BaseItemDto library, int startIndex, int limit, bool withTotal = false, CancellationToken cancellationToken = default) =>
		_active.GetLibraryItems(library, startIndex, limit, withTotal, cancellationToken);

	// 1.12.3
	public Task<BaseItemDtoQueryResult?> GetLibraryItems(BaseItemDto library, LibraryOrder order, int startIndex, int limit, bool withTotal = false, CancellationToken cancellationToken = default) =>
		_active.GetLibraryItems(library, order, startIndex, limit, withTotal, cancellationToken);

	public bool SortsLibraryBy(ItemSortBy sortBy) => _active.SortsLibraryBy(sortBy);

	// 1.23.10
	public TimeSpan PauseAsked => _active.PauseAsked;

	public Task WaitOutPause(CancellationToken cancellationToken) => _active.WaitOutPause(cancellationToken);

	public bool CardsLackPlays => _active.CardsLackPlays;

	public Task ResetProgress(Guid id) => _active.ResetProgress(id);

	public Task<bool> SetResumePosition(Guid id, long positionTicks) => _active.SetResumePosition(id, positionTicks);

	public Task<BaseItemDtoQueryResult?> GetMediaFolders() => _active.GetMediaFolders();

	public Task<List<FileSystemEntryInfo>> GetDirectoryContents(string path) => _active.GetDirectoryContents(path);

	public Task<List<VirtualFolderInfo>> GetVirtualFolders() => _active.GetVirtualFolders();

	public Task DeleteItem(BaseItemDto dto) => _active.DeleteItem(dto);

	public Task<bool> CreateLibrary(string name, CollectionTypeOptions collectionType, LibraryOptions options) => _active.CreateLibrary(name, collectionType, options);

	public Task<bool> DeleteLibrary(string name) => _active.DeleteLibrary(name);

	public Task RenameLibrary(string name, string newName) => _active.RenameLibrary(name, newName);

	public Task<BaseItemDtoQueryResult?> GetSimilarItems(BaseItemDto dto) => _active.GetSimilarItems(dto);

	public Task<BaseItemDtoQueryResult?> GetPlaylistItems(Guid playlistId) => _active.GetPlaylistItems(playlistId);

	public Task<IReadOnlyList<BaseItemDto>> GetItemCollections(Guid itemId) => _active.GetItemCollections(itemId);

	public Task<List<BaseItemDto>> GetLocalTrailers(Guid id) => _active.GetLocalTrailers(id);

	public Task<BaseItemDtoQueryResult?> Search(string searchTerm) => _active.Search(searchTerm);

	public Task<bool> UpdateCapabilities() => _active.UpdateCapabilities();

	public Task<BaseItemDtoQueryResult?> Search(string searchTerm, IReadOnlyList<BaseItemKind> kinds, int limit = 100) => _active.Search(searchTerm, kinds, limit);

	public Task<SearchHintResult?> SearchHints(string searchTerm, int limit) => _active.SearchHints(searchTerm, limit);

	public Task<BaseItemDtoQueryResult?> SearchPeople(string searchTerm, int limit) => _active.SearchPeople(searchTerm, limit);

	public Task<BaseItemDtoQueryResult?> GetSearchItems(IReadOnlyList<Guid> ids) => _active.GetSearchItems(ids);

	public Task<BaseItemDtoQueryResult?> GetPersonItems(Guid personId) => _active.GetPersonItems(personId);

	public Task<BaseItemDtoQueryResult?> GetPersonEpisodes(Guid personId, int start, int limit) => _active.GetPersonEpisodes(personId, start, limit);

	public Task<BaseItemDtoQueryResult?> GetLibraryIndexPage(BaseItemDto library, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		_active.GetLibraryIndexPage(library, startIndex, limit, withTotal, cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetLibraryPeoplePage(BaseItemDto library, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		_active.GetLibraryPeoplePage(library, startIndex, limit, withTotal, cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetLibraryIndexPageSavedSince(BaseItemDto library, DateTimeOffset since, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		_active.GetLibraryIndexPageSavedSince(library, since, startIndex, limit, withTotal, cancellationToken);

	public Task<int?> GetLibraryTitleCount(BaseItemDto library, CancellationToken cancellationToken) => _active.GetLibraryTitleCount(library, cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetPlayedLatelyPage(int startIndex, int limit, CancellationToken cancellationToken) => _active.GetPlayedLatelyPage(startIndex, limit, cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetFavoritesPage(int startIndex, int limit, CancellationToken cancellationToken) => _active.GetFavoritesPage(startIndex, limit, cancellationToken);

	public Task<int?> GetPlayedEpisodeCount(Guid seriesId, CancellationToken cancellationToken) => _active.GetPlayedEpisodeCount(seriesId, cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetUserDataByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _active.GetUserDataByIds(ids, cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetPeopleByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _active.GetPeopleByIds(ids, cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetLibraryTextPage(BaseItemDto library, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		_active.GetLibraryTextPage(library, startIndex, limit, withTotal, cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetTextByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _active.GetTextByIds(ids, cancellationToken);

	public Task<string?> GetIndexCheck(CancellationToken cancellationToken) => _active.GetIndexCheck(cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetPlayedEpisodesPage(int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		_active.GetPlayedEpisodesPage(startIndex, limit, withTotal, cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetItemsByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default) => _active.GetItemsByIds(ids, cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetBoxSets(CancellationToken cancellationToken = default) => _active.GetBoxSets(cancellationToken);

	public Task<BaseItemDtoQueryResult?> GetPlaylists(CancellationToken cancellationToken = default) => _active.GetPlaylists(cancellationToken);

	public Task<PlaylistCreation> CreatePlaylist(string name, IReadOnlyList<Guid> ids) => _active.CreatePlaylist(name, ids);

	public Task<bool?> IsOwnPlaylist(Guid playlistId) => _active.IsOwnPlaylist(playlistId);

	public Task<BaseItemDto?> GetItem(Guid id) => _active.GetItem(id);

	public Task<IReadOnlyList<BaseItemDto>> GetAncestors(Guid id) => _active.GetAncestors(id);

	public Task<BaseItemDtoQueryResult?> GetSeriesEpisodes(Guid seriesId) => _active.GetSeriesEpisodes(seriesId);

	public Task<IReadOnlyList<BaseItemDto>?> GetSeasonEpisodeFiles(Guid seriesId, Guid seasonId, CancellationToken cancellationToken = default) =>
		_active.GetSeasonEpisodeFiles(seriesId, seasonId, cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>> GetUserViews() => _active.GetUserViews();

	public Task<IReadOnlyList<BaseItemDto>?> GetUserViewsOrNull() => _active.GetUserViewsOrNull();

	public Task<ViewModels.LibraryCounts?> GetLibraryCounts(BaseItemDto library) => _active.GetLibraryCounts(library);

	public Task<List<BaseItemDto>?> GetLatestItems(BaseItemDto library) => _active.GetLatestItems(library);

	public IAsyncEnumerable<BaseItemDto> GetUserLibraries() => _active.GetUserLibraries();

	public Task<QueryFiltersLegacy?> GetFilters(BaseItemDto library) => _active.GetFilters(library);

	public Task<UserItemDataDto?> SetIsFavorite(BaseItemDto dto, bool isFavorite) => _active.SetIsFavorite(dto, isFavorite);

	public Task<UserItemDataDto?> SetPlayed(BaseItemDto dto, bool played) => _active.SetPlayed(dto, played);

	public Task<UserItemDataDto?> SetUserData(Guid id, bool played, long positionTicks) => _active.SetUserData(id, played, positionTicks);

	public Task<UserItemDataDto?> SetPlace(Guid id, bool played, long positionTicks, DateTimeOffset lastPlayed) => _active.SetPlace(id, played, positionTicks, lastPlayed);

	public Task<bool> Authenticate(string code) => _active.Authenticate(code);

	public Task<QuickConnectApproval> ApproveQuickConnect(string code) => _active.ApproveQuickConnect(code);

	public Task<MediaResponse?> GetMediaUrl(BaseItemDto dto, PlaybackSelection? selection = null) => _active.GetMediaUrl(dto, selection);

	public Uri GetImage(BaseItemDto item, ImageInfo info) => _active.GetImage(item, info);

	public Task<List<SessionInfoDto>> GetControllableSessions() => _active.GetControllableSessions();

	public Uri GetTrickplayImage(BaseItemDto dto, int index, int resolution) => _active.GetTrickplayImage(dto, index, resolution);

	public Task Playing(BaseItemDto dto) => _active.Playing(dto);

	public Task Progress(PlaybackProgressInfo info) => _active.Progress(info);

	public Task Stop(PlaybackStopInfo dto) => _active.Stop(dto);

	public Task Stop() => _active.Stop();

	public Task Logout() => _active.Logout();

	public void LeaveSession() => _active.LeaveSession();

	public Task<int> BitrateTest() => _active.BitrateTest();

	public Task<List<RemoteSearchResult>> IdentifySeries(BaseItemDto dto, SeriesInfo info) => _active.IdentifySeries(dto, info);

	public Task<List<RemoteSearchResult>> IdentifyMovie(BaseItemDto dto, MovieInfo info) => _active.IdentifyMovie(dto, info);

	public Task ApplyRemoteResult(BaseItemDto dto, RemoteSearchResult remoteResult) => _active.ApplyRemoteResult(dto, remoteResult);

	public Task<bool> UpdateMetadata(BaseItemDto dto) => _active.UpdateMetadata(dto);

	public Uri? GetStreamUrl(BaseItemDto dto) => _active.GetStreamUrl(dto);

	public Task<List<ExternalIdInfo>> GetExternalIdInfo(BaseItemDto dto) => _active.GetExternalIdInfo(dto);

	public Task<MetadataEditorInfo?> GetMetadataEditorInfo(BaseItemDto dto) => _active.GetMetadataEditorInfo(dto);

	public Task<List<ParentalRating>> GetParentalRatings() => _active.GetParentalRatings();

	public Task<List<ImageInfo>> GetImages(BaseItemDto dto) => _active.GetImages(dto);

	public Task<bool> DeleteImage(BaseItemDto dto, ImageInfo info) => _active.DeleteImage(dto, info);

	public Task<List<ImageProviderInfo>> GetImageProviders(BaseItemDto dto) => _active.GetImageProviders(dto);

	public Task<RemoteImageResult?> SearchImages(BaseItemDto dto, ImageType type, string? providerName = null, bool includeAllLanguages = false) =>
		_active.SearchImages(dto, type, providerName, includeAllLanguages);

	public Task UpdateImage(BaseItemDto dto, RemoteImageInfo info) => _active.UpdateImage(dto, info);

	public Task<List<RemoteSubtitleInfo>> SearchSubtitles(BaseItemDto dto, CultureInfo culture) => _active.SearchSubtitles(dto, culture);

	public Task DownloadSubtitle(BaseItemDto dto, RemoteSubtitleInfo info) => _active.DownloadSubtitle(dto, info);

	public Task<string?> GetSubtitleText(SubtitleTextAsk ask, CancellationToken cancellationToken = default) => _active.GetSubtitleText(ask, cancellationToken);

	public Task<bool> DeleteSubtitle(BaseItemDto dto, MediaStream stream) => _active.DeleteSubtitle(dto, stream);

	public Task RefreshMetadata(Guid id, RefreshMetadataInfo info) => _active.RefreshMetadata(id, info);

	public Task<List<CountryInfo>> GetCountries() => _active.GetCountries();

	public Task<List<CultureDto>> GetCultures() => _active.GetCultures();

	public Task<MediaSegmentDtoQueryResult?> GetMediaSegments(BaseItemDto dto, MediaSegmentType[]? types = null) => _active.GetMediaSegments(dto, types);

	public Task<bool> CreateMediaSegment(MediaSegmentDto segmentDto) => _active.CreateMediaSegment(segmentDto);

	public Task<bool> DeleteMediaSegment(Guid segmentId) => _active.DeleteMediaSegment(segmentId);

	public Task<SystemInfo?> GetSystemInfo() => _active.GetSystemInfo();

	public Task<SystemStorageDto?> GetSystemStorage() => _active.GetSystemStorage();

	public Task<List<SessionInfoDto>?> GetActiveSessions() => _active.GetActiveSessions();

	public Task<WhatsNew.ReleasesRead?> GetReleases(DateOnly from, DateOnly to, CancellationToken cancellationToken = default) => _active.GetReleases(from, to, cancellationToken); // 1.21 (calendar)

	public Task<IReadOnlyList<BaseItemDto>?> GetShuffleTitles(BaseItemDto library, int most, CancellationToken cancellationToken = default) => _active.GetShuffleTitles(library, most, cancellationToken); // 1.21 (shuffle)

	public Task<ActivityLogEntryQueryResult?> GetActivities(DateTimeOffset minDate, bool hasUserId) => _active.GetActivities(minDate, hasUserId);

	public Task<ActivityLogEntryQueryResult?> GetAllActivities() => _active.GetAllActivities();

	public Task<List<UserDto>> GetUsers() => _active.GetUsers();

	public Task<UserDto?> GetUser(Guid id) => _active.GetUser(id);

	public Task<UserDto?> GetCurrentUser() => _active.GetCurrentUser();

	public Task<bool> SaveUserConfiguration(Guid userId, UserConfiguration configuration) => _active.SaveUserConfiguration(userId, configuration);

	public Task<UserDto?> CreateUser(string username, string password) => _active.CreateUser(username, password);

	public Task<bool> DeleteUser(UserDto user) => _active.DeleteUser(user);

	public Task<bool> UpdatePolicy(UserDto user, UserPolicy policy) => _active.UpdatePolicy(user, policy);

	public Task<bool> ChangePassword(UserDto user, string currentPassword, string newPassword) => _active.ChangePassword(user, currentPassword, newPassword);

	public Task<bool> ResetPassword(UserDto user) => _active.ResetPassword(user);

	public Task<List<TaskInfo>> GetScheduledTasks(bool? isEnabled) => _active.GetScheduledTasks(isEnabled);

	public Task RunTask(string? taskId) => _active.RunTask(taskId);

	public Task<bool> Restart() => _active.Restart();

	public Task<bool> Shutdown() => _active.Shutdown();

	public Task<bool> ScanAllLibraries() => _active.ScanAllLibraries();

	public Task<ServerConfiguration?> GetConfiguration() => _active.GetConfiguration();

	public Task<XbmcMetadata> GetXbmcMetadata() => _active.GetXbmcMetadata();

	public Task SaveXbmcMetadata(XbmcMetadata metadata) => _active.SaveXbmcMetadata(metadata);

	public Task<Metadata> GetMetadata() => _active.GetMetadata();

	public Task SaveMetadata(Metadata metadata) => _active.SaveMetadata(metadata);

	public Task SaveConfiguration(ServerConfiguration configuration) => _active.SaveConfiguration(configuration);

	public Task<bool> TrySaveConfiguration(ServerConfiguration configuration) => _active.TrySaveConfiguration(configuration);

	public Task<TranscodingSettings?> GetTranscodeOptions() => _active.GetTranscodeOptions();

	public Task SaveTranscodeOptions(TranscodingSettings options) => _active.SaveTranscodeOptions(options);

	public Task<LibraryOptionsResultDto?> GetAvailableInfo(Jellyfin.Sdk.Generated.Libraries.AvailableOptions.CollectionType libraryContentType, bool isNewLibrary) =>
		_active.GetAvailableInfo(libraryContentType, isNewLibrary);

	public Task<bool> SaveLibraryOptions(Guid folderId, LibraryOptions options) => _active.SaveLibraryOptions(folderId, options);

	public Task<List<TaskInfo>> GetScheduledTasks() => _active.GetScheduledTasks();

	public Task<bool> RunScheduledTask(string id) => _active.RunScheduledTask(id);

	public Task<bool> PlayOnSession(string sessionId, params IEnumerable<Guid?> itemIds) => _active.PlayOnSession(sessionId, itemIds);

	public Task TogglePlayPause(string sessionId) => _active.TogglePlayPause(sessionId);

	public Task Stop(string sessionId) => _active.Stop(sessionId);

	public IObservable<T> ObserveWebSocket<T>() where T : class, Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage, new() => _active.ObserveWebSocket<T>();

	public Task<List<GroupInfoDto>> GetSyncPlayGroups() => _active.GetSyncPlayGroups();

	public Task CreateSyncPlayGroup() => _active.CreateSyncPlayGroup();

	public Task<string?> StartSyncPlayGroup() => _active.StartSyncPlayGroup();

	public Task JoinSyncPlayGroup(Guid groupId) => _active.JoinSyncPlayGroup(groupId);

	public Task LeaveSyncPlayGroup() => _active.LeaveSyncPlayGroup();

	public Task SignalReadyForSyncPlay(ReadyRequestDto request) => _active.SignalReadyForSyncPlay(request);

	public Task SignalPingForSyncPlay(long milliseconds) => _active.SignalPingForSyncPlay(milliseconds);

	public Task SignalPauseForSyncPlay() => _active.SignalPauseForSyncPlay();

	public Task SignalUnpauseForSyncPlay() => _active.SignalUnpauseForSyncPlay();

	public Task SignalSeekForSyncPlay(TimeSpan position) => _active.SignalSeekForSyncPlay(position);

	public Task SignalNewPlaylist(PlayRequestDto request) => _active.SignalNewPlaylist(request);

	public Task<DateTimeOffset> SyncTime() => _active.SyncTime();

	public Task SendMessage(string sessionId, MessageCommand command) => _active.SendMessage(sessionId, command);

	// ---- IJournalServer: the Journal's reads and writes, to the same client ----

	public Task<JournalUserData?> GetUserDataAsync(Guid itemId, CancellationToken cancellationToken = default) => Journal.GetUserDataAsync(itemId, cancellationToken);

	public Task<JournalEpisode?> GetItemAsync(Guid itemId, CancellationToken cancellationToken = default) => Journal.GetItemAsync(itemId, cancellationToken);

	public Task<JournalPage<JournalEpisode>?> GetPlayedEpisodesAsync(int startIndex, int limit, CancellationToken cancellationToken = default) =>
		Journal.GetPlayedEpisodesAsync(startIndex, limit, cancellationToken);

	public Task<bool> MarkPlayedAsync(Guid itemId, DateTimeOffset datePlayed, CancellationToken cancellationToken = default) => Journal.MarkPlayedAsync(itemId, datePlayed, cancellationToken);

	public Task<bool> SetRatingAsync(Guid itemId, int rating, CancellationToken cancellationToken = default) => Journal.SetRatingAsync(itemId, rating, cancellationToken);

	public Task<PlaybackHistory> GetPlaybackHistoryAsync(Guid userId, CancellationToken cancellationToken = default) => Journal.GetPlaybackHistoryAsync(userId, cancellationToken);
}
