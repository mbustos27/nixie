using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

public partial class JellyfinClient
{
	// Nixie 1.13 (F5, See all)
	/// <summary>How many items Home's Continue watching row reads (<see cref="GetContinueWatching"/>): its See all reads past them.</summary>
	public const int ContinueWatchingRead = 12;

	/// <summary>How many items Home's Next up row reads (<see cref="GetNextUp()"/>): its See all reads past them.</summary>
	public const int NextUpRead = 24;

	/// <summary>The items a See all asks for a page (<see cref="GetContinueWatchingAll"/>, <see cref="GetNextUpAll"/>).</summary>
	public const int SeeAllPage = 100;

	/// <summary>The most items a See all reads (pages of <see cref="SeeAllPage"/>): a list past it shows its first ones.</summary>
	public const int SeeAllMost = 1000;
	// end 1.13 (F5)

	public async Task<BaseItemDtoQueryResult?> GetContinueWatching()
	{
		try
		{
			return await ResumePage(null, ContinueWatchingRead, CancellationToken.None); // Nixie 1.13 (F5): the row's query, shared with See all
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	// Nixie 1.13 (F5): Home's Continue watching query, from start (null: none sent, the row's own request as before) for limit
	private Task<BaseItemDtoQueryResult?> ResumePage(int? start, int limit, CancellationToken cancellationToken) =>
		_jellyfinApiClient.UserItems.Resume.GetAsync(x =>
		{
			var query = x.QueryParameters;
			query.StartIndex = start;
			query.Limit = limit;
			// Seaglass: the hero shows the overview and the logo of what it features
			query.Fields = [ItemFields.Overview];
			query.ImageTypeLimit = 1;
			query.EnableImageTypes = [ImageType.Primary, ImageType.Backdrop, ImageType.Thumb, ImageType.Logo];
			query.EnableTotalRecordCount = false;
			query.MediaTypes = [MediaType.Video];
		}, cancellationToken);

	internal const int NextUpDays = 365;

	/// <summary>
	/// sg-cw: Next Up (Home's and a series' own) includes shows being watched again; 1.5: unless Settings' "Include shows I'm
	/// rewatching" is off (<see cref="Settings.SettingKeys.LeaveOutRewatching"/>).
	/// </summary>
	internal bool NextUpRewatching => !settings.LeaveOutRewatching;

	public async Task<BaseItemDtoQueryResult?> GetNextUp()
	{
		try
		{
			return await NextUpPage(null, NextUpRead, CancellationToken.None); // Nixie 1.13 (F5): the row's query, shared with See all
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	// Nixie 1.13 (F5): Home's Next up query, from start (null: none sent, the row's own request as before) for limit
	private Task<BaseItemDtoQueryResult?> NextUpPage(int? start, int limit, CancellationToken cancellationToken) =>
		_jellyfinApiClient.Shows.NextUp.GetAsync(x =>
		{
			var query = x.QueryParameters;
			query.StartIndex = start;
			query.Limit = limit;
			query.Fields = [ItemFields.DateCreated, ItemFields.Path, ItemFields.MediaSourceCount];
			query.UserId = UserId;
			query.ImageTypeLimit = 1;
			query.EnableImageTypes = [ImageType.Primary, ImageType.Backdrop, ImageType.Banner, ImageType.Thumb];
			query.EnableTotalRecordCount = false;
			// fluentfin-mpv: the oldest last-watched date of the shows to list, as Jellyfin web sends it (now minus its
			// maxDaysForNextUp, 365 by default); "now" left out every show watched before now, so Next Up stayed empty
			query.NextUpDateCutoff = Time.GetUtcNow().AddDays(-NextUpDays);
			query.EnableResumable = false;
			// sg-cw: a show you watch again comes back: with rewatching the server also offers the episode after the one
			// last played even when it is watched (QA servers 10.11.11 and 12.4.0: a fully watched show whose first
			// episode was played again was in no row without it). Jellyfin web keeps its own "rewatching in Next Up"
			// switch in the browser (userSettings.set(..., enableOnServer: false)), so there is no server setting to follow.
			query.EnableRewatching = NextUpRewatching;
		}, cancellationToken);

	// Nixie 1.13 (F5, See all)
	public Task<IReadOnlyList<BaseItemDto>?> GetContinueWatchingAll(CancellationToken cancellationToken = default) =>
		ReadAllPages("Continue watching", ResumePage, cancellationToken);

	public Task<IReadOnlyList<BaseItemDto>?> GetNextUpAll(CancellationToken cancellationToken = default) =>
		ReadAllPages("Next up", NextUpPage, cancellationToken);

	// Nixie 1.14.1 (BH-1141-m2): New films' and New shows' See all, past the 16 a library their row reads (Latest has no pages)
	public Task<IReadOnlyList<BaseItemDto>?> GetNewestAll(BaseItemDto library, CancellationToken cancellationToken = default) =>
		ReadAllPages(IsShows(library) ? "New shows" : "New films", (start, limit, token) => NewestPage(library, start, limit, token), cancellationToken);

	private static bool IsShows(BaseItemDto library) => library.CollectionType == BaseItemDto_CollectionType.Tvshows;

	// the row's own (Latest's): films by when each was added, shows by their newest episode's; the row's fields; the watched left out as
	// Latest leaves them out for this user (the account's "hide played in latest", on unless turned off)
	private Task<BaseItemDtoQueryResult?> NewestPage(BaseItemDto library, int? start, int limit, CancellationToken cancellationToken) =>
		_jellyfinApiClient.Items.GetAsync(x =>
		{
			var query = x.QueryParameters;
			var shows = IsShows(library);
			query.UserId = UserId;
			query.ParentId = library.Id;
			query.Recursive = true;
			query.IncludeItemTypes = [shows ? BaseItemKind.Series : BaseItemKind.Movie];
			query.SortBy = [shows ? ItemSortBy.DateLastContentAdded : ItemSortBy.DateCreated, ItemSortBy.SortName];
			query.SortOrder = [SortOrder.Descending, SortOrder.Ascending];
			query.StartIndex = start;
			query.Limit = limit;
			query.Fields = [ItemFields.Overview, ItemFields.DateCreated, ItemFields.DateLastMediaAdded, ItemFields.ProviderIds];
			query.ImageTypeLimit = 1;
			query.EnableImageTypes = [ImageType.Primary, ImageType.Backdrop, ImageType.Thumb, ImageType.Logo];
			query.EnableTotalRecordCount = false;
			if (SessionInfo.CurrentUser?.Configuration?.HidePlayedInLatest != false)
			{
				query.IsPlayed = false;
			}
		}, cancellationToken);

	/// <summary>
	/// A row's whole list for its See all: pages of <see cref="SeeAllPage"/> from the start until a short page (or one with nothing new),
	/// at most <see cref="SeeAllMost"/> items in as many pages as that takes, each item once. A page that fails ends the read with what came before it (null when that's
	/// nothing). Its duration and counts in the log (no names).
	/// </summary>
	private async Task<IReadOnlyList<BaseItemDto>?> ReadAllPages(string row, Func<int?, int, CancellationToken, Task<BaseItemDtoQueryResult?>> page, CancellationToken cancellationToken)
	{
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var all = new List<BaseItemDto>();
		var seen = new HashSet<Guid>();
		var pages = 0;
		var failed = false;
		try
		{
			while (all.Count < SeeAllMost && pages < SeeAllMost / SeeAllPage)
			{
				var answer = await page(pages * SeeAllPage, SeeAllPage, cancellationToken);
				pages++;
				var items = answer?.Items ?? [];
				var added = 0;
				foreach (var item in items)
				{
					if (item?.Id is { } id && seen.Add(id) && all.Count < SeeAllMost)
					{
						all.Add(item);
						added++;
					}
				}

				// a short page is the list's end; a page of nothing new is a server that doesn't page (its StartIndex not honored): what
				// came is all there is, rather than asking for the same page again and again
				if (items.Count < SeeAllPage || added == 0)
				{
					break;
				}
			}
		}
		catch (Exception) when (cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(cancellationToken);
		}
		catch (Exception ex)
		{
			failed = true;
			logger.LogWarning("See all of {Row}: page {Page} couldn't be read ({Error}); {Count} items read before it", row, pages + 1, ex.GetType().Name, all.Count);
		}

		logger.LogInformation("See all of {Row}: {Count} items in {Pages} pages, {Ms} ms", row, all.Count, pages, watch.ElapsedMilliseconds);
		return failed && all.Count == 0 ? null : all;
	}
	// end 1.13 (F5)

	// fluentfin-mpv: Home used to read the views and then each library's Latest one after another (one round trip per
	// library before anything showed); it now asks for every row at once (GetLatestItems) and reads the views from here,
	// where sign-in already put them.
	public async Task<List<BaseItemDto>?> GetLatestItems(BaseItemDto library)
	{
		try
		{
			return await _jellyfinApiClient.Items.Latest.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.UserId = UserId;
				query.Limit = 16;
				// Seaglass: the hero also features the latest items: their overview and logo
				// 1.13 (D1): when each was added (New films and New shows merge by it); 1.14 (the review's Major 1): a show's newest episode's too,
				// which Jellyfin sends only when asked (a show with new episodes is its series here, added long ago)
				// and (the review's Minor 3) the title's ids, so a copy in another library (a 4K one) is one card with it
				query.Fields = [ItemFields.Overview, ItemFields.DateCreated, ItemFields.DateLastMediaAdded, ItemFields.ProviderIds];
				query.ImageTypeLimit = 1;
				query.EnableImageTypes = [ImageType.Primary, ImageType.Backdrop, ImageType.Thumb, ImageType.Logo];
				query.ParentId = library.Id;
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	// fluentfin-mpv: the views are one request that sign-in (jump list), every Home visit and the Libraries page each made
	// again. Kept for UserViewsLifetime (a library added from another client shows up within minutes, or at once when the
	// server's LibraryChanged message comes through the websocket), dropped on a new sign-in, a library added, removed or
	// renamed here, a UserUpdated message for this user (library access, view order) or a LibraryChanged message; a failed
	// read is not kept. Concurrent callers share one request.
	internal static readonly TimeSpan UserViewsLifetime = TimeSpan.FromMinutes(5);
	internal TimeProvider Time { get; set; } = TimeProvider.System;
	private readonly Lock _userViewsLock = new();
	private Task<IReadOnlyList<BaseItemDto>?>? _userViews;
	private long _userViewsReadAt;

	/// <summary>Nixie 1.6.1: the last read of the views failed (the next good one says so: <see cref="UserViewsChanged"/>).</summary>
	private volatile bool _userViewsFailed;

	public async Task<IReadOnlyList<BaseItemDto>> GetUserViews()
	{
		Task<IReadOnlyList<BaseItemDto>?> views;
		lock (_userViewsLock)
		{
			if (_userViews is null || _userViews is { IsCompleted: true, Result: null } || Time.GetElapsedTime(_userViewsReadAt) > UserViewsLifetime)
			{
				_userViewsReadAt = Time.GetTimestamp();
				_userViews = ReadUserViews();
			}
			views = _userViews;
		}
		return await views ?? [];
	}

	public async Task<IReadOnlyList<BaseItemDto>?> GetUserViewsOrNull()
	{
		var views = await GetUserViews();
		if (views.Count > 0)
		{
			return views;
		}

		// none: an empty server, or a read that failed (GetUserViews answers both with none); asked once more to tell them apart
		// (and kept, as GetUserViews keeps its answer)
		Task<IReadOnlyList<BaseItemDto>?> again;
		lock (_userViewsLock)
		{
			_userViewsReadAt = Time.GetTimestamp();
			_userViews = again = ReadUserViews();
		}

		return await again;
	}

	internal void ForgetUserViews()
	{
		lock (_userViewsLock)
		{
			_userViews = null;
		}

		UserViewsChanged?.Invoke(this, EventArgs.Empty);
	}

	public event EventHandler? UserViewsChanged;

	private async Task<IReadOnlyList<BaseItemDto>?> ReadUserViews()
	{
		try
		{
			var views = await _jellyfinApiClient.UserViews.GetAsync(x => x.QueryParameters.UserId = UserId);
			if (views?.Items is { } read)
			{
				ViewModels.CollectionNames.RememberLibraries(read.Select(x => x.Name)); // 1.6 collections: tidy library names stay unique
			}

			IReadOnlyList<BaseItemDto>? got = views?.Items is { } items ? [.. items.OfType<BaseItemDto>()] : null;
			// Nixie 1.6.1 (the 1.6 review): a good read after a failed one says so, so the top bar, left without its
			// libraries by the failure, reads them again whoever asked (the Libraries page, Home, the bar's own retry)
			if (got is not null && _userViewsFailed)
			{
				_userViewsFailed = false;
				UserViewsChanged?.Invoke(this, EventArgs.Empty);
			}

			_userViewsFailed = got is null;
			return got;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			_userViewsFailed = true;
			return null;
		}
	}

	public async IAsyncEnumerable<BaseItemDto> GetUserLibraries()
	{
		foreach (var item in await GetUserViews())
		{
			yield return item;
		}
	}

	// 1.2.0: both return the server's answer (the item's user data after the change), so the app shows what the
	// server has (ItemUserData); null when the request failed
	public async Task<UserItemDataDto?> SetIsFavorite(BaseItemDto dto, bool isFavorite)
	{
		try
		{
			if (dto.Id is null)
			{
				return null;
			}

			var answer = isFavorite
				? await _jellyfinApiClient.UserFavoriteItems[dto.Id.Value].PostAsync()
				: await _jellyfinApiClient.UserFavoriteItems[dto.Id.Value].DeleteAsync();
			ItemUserData.LogMark(logger, isFavorite ? "favorite" : "no favorite", dto);
			return answer;
		}
		catch (Exception ex)
		{
			ItemUserData.LogMark(logger, isFavorite ? "favorite" : "no favorite", dto, ex);
			return null;
		}
	}

	public async Task<UserItemDataDto?> SetUserData(Guid id, bool played, long positionTicks)
	{
		try
		{
			return await _jellyfinApiClient.UserItems[id].UserData.PostAsync(
				new UpdateUserItemDataDto { Played = played, PlaybackPositionTicks = Math.Max(0, positionTicks) },
				x => x.QueryParameters.UserId = UserId);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Setting the user data of {ItemId} failed", id);
			return null;
		}
	}

	public async Task<UserItemDataDto?> SetPlace(Guid id, bool played, long positionTicks, DateTimeOffset lastPlayed)
	{
		try
		{
			return await _jellyfinApiClient.UserItems[id].UserData.PostAsync(
				new UpdateUserItemDataDto { Played = played, PlaybackPositionTicks = Math.Max(0, positionTicks), LastPlayedDate = lastPlayed },
				x => x.QueryParameters.UserId = UserId);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Setting the place of {ItemId} failed", id);
			return null;
		}
	}

	public async Task<UserItemDataDto?> SetPlayed(BaseItemDto dto, bool played)
	{
		try
		{
			if (dto.Id is null)
			{
				return null;
			}

			var answer = played
				? await _jellyfinApiClient.UserPlayedItems[dto.Id.Value].PostAsync(x => x.QueryParameters.DatePlayed = TimeProvider.System.GetUtcNow())
				: await _jellyfinApiClient.UserPlayedItems[dto.Id.Value].DeleteAsync();
			ItemUserData.LogMark(logger, played ? "watched" : "unwatched", dto);
			return answer;
		}
		catch (Exception ex)
		{
			ItemUserData.LogMark(logger, played ? "watched" : "unwatched", dto, ex);
			return null;
		}
	}

	public async Task<List<UserDto>> GetUsers()
	{
		try
		{
			return await _jellyfinApiClient.Users.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<UserDto?> GetUser(Guid id)
	{
		try
		{
			return await _jellyfinApiClient.Users[id].GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<UserDto?> GetCurrentUser()
	{
		try
		{
			return await _jellyfinApiClient.Users.Me.GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<bool> SaveUserConfiguration(Guid userId, UserConfiguration configuration)
	{
		try
		{
			await _jellyfinApiClient.Users.Configuration.PostAsync(configuration, x => x.QueryParameters.UserId = userId);
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<bool> DeleteUser(UserDto user)
	{
		if (user.Id is not { } id)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Users[id].DeleteAsync();
			return true; // Nixie 1.2.0 (admin): the card goes only when the server deleted the user
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<bool> UpdatePolicy(UserDto user, UserPolicy policy)
	{
		if (user.Id is not { } id)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Users[id].Policy.PostAsync(policy);
			return true; // Nixie 1.2.0 (admin): the user editor says "Saved" only then
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	// Nixie 1.2.0 (admin): ChangePassword and ResetPassword say whether the server took it (the page shows it)
	public async Task<bool> ChangePassword(UserDto user, string currentPassword, string newPassword)
	{
		if (user.Id is not { } id)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Users.Password.PostAsync(new UpdateUserPassword
			{
				CurrentPassword = currentPassword,
				NewPw = newPassword,
			}, x => x.QueryParameters.UserId = id);
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<bool> ResetPassword(UserDto user)
	{
		if (user.Id is not { } id)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Users.Password.PostAsync(new UpdateUserPassword
			{
				ResetPassword = true,
			}, x => x.QueryParameters.UserId = id);
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<bool> Authenticate(string code) => await ApproveQuickConnect(code) == QuickConnectApproval.Approved;

	/// <summary>Whether Quick Connect is on at the server (GET /QuickConnect/Enabled); null when it did not say.</summary>
	private async Task<bool?> IsQuickConnectEnabled()
	{
		try
		{
			return await _jellyfinApiClient.QuickConnect.Enabled.GetAsync();
		}
		catch (Exception)
		{
			return null;
		}
	}

	/// <summary>
	/// Seaglass 1.1.4 (review): approves another device's Quick Connect code, and how it went: a code the server has no request
	/// for (404: mistyped, expired), Quick Connect turned off on the server (403: it read as "That code didn't work"), or no
	/// answer at all.
	/// </summary>
	public async Task<QuickConnectApproval> ApproveQuickConnect(string code)
	{
		try
		{
			var approved = await _jellyfinApiClient.QuickConnect.Authorize.PostAsync(x =>
			{
				var query = x.QueryParameters;
				query.UserId = UserId;
				query.Code = code;
			}) ?? false;
			return approved ? QuickConnectApproval.Approved : QuickConnectApproval.NoSuchCode;
		}
		catch (Microsoft.Kiota.Abstractions.ApiException ex) when (ex.ResponseStatusCode == 404)
		{
			// Seaglass 1.1.4: a code that is not waiting (mistyped, expired) is the user's to fix, said in the dialog
			logger.LogInformation("Quick Connect: the server has no request waiting with that code");
			return QuickConnectApproval.NoSuchCode;
		}
		catch (Microsoft.Kiota.Abstractions.ApiException ex) when (ex.ResponseStatusCode is 401 or 403)
		{
			// review: a server with Quick Connect off answers 401 (not only 403): ask it whether Quick Connect is on
			var enabled = await IsQuickConnectEnabled();
			logger.LogInformation("Quick Connect: the server refused the code ({Status}); Quick Connect on: {Enabled}", ex.ResponseStatusCode, enabled?.ToString() ?? "unknown");
			return enabled == true ? QuickConnectApproval.Failed : QuickConnectApproval.Disabled;
		}
		catch (Exception ex)
		{
			logger.LogWarning("Quick Connect: approving the code failed: {Error}", ex.Message);
			return QuickConnectApproval.Failed;
		}
	}
}
