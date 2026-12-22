using System.Globalization;
using FluentFin.Core.Contracts.Services;
using Flurl;
using Flurl.Http;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

public partial class JellyfinClient
{
	public async Task<List<RemoteSearchResult>> IdentifySeries(BaseItemDto dto, SeriesInfo info)
	{
		try
		{
			return await _jellyfinApiClient.Items.RemoteSearch.Series.PostAsync(new SeriesInfoRemoteSearchQuery
			{
				ItemId = dto.Id,
				SearchInfo = info
			}) ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<List<RemoteSearchResult>> IdentifyMovie(BaseItemDto dto, MovieInfo info)
	{
		try
		{
			return await _jellyfinApiClient.Items.RemoteSearch.Movie.PostAsync(new MovieInfoRemoteSearchQuery
			{
				ItemId = dto.Id,
				SearchInfo = info
			}) ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task ApplyRemoteResult(BaseItemDto dto, RemoteSearchResult remoteResult)
	{
		if (dto.Id is not { } id)
		{
			return;
		}

		try
		{
			await _jellyfinApiClient.Items.RemoteSearch.Apply[id].PostAsync(remoteResult);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
		}

	}

	public async Task<bool> UpdateMetadata(BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Items[id].PostAsync(dto);
			return true; // Nixie 1.2.0 (admin): the caller says whether it was saved
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<List<ExternalIdInfo>> GetExternalIdInfo(BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return [];
		}

		try
		{
			return await _jellyfinApiClient.Items[id].ExternalIdInfos.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<MetadataEditorInfo?> GetMetadataEditorInfo(BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return null;
		}

		try
		{
			return await _jellyfinApiClient.Items[id].MetadataEditor.GetAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<List<ParentalRating>> GetParentalRatings()
	{
		try
		{
			return await _jellyfinApiClient.Localization.ParentalRatings.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<List<RemoteSubtitleInfo>> SearchSubtitles(BaseItemDto dto, CultureInfo culture)
	{
		if (dto.Id is not { } id)
		{
			return [];
		}

		try
		{
			return await _jellyfinApiClient.Items[id].RemoteSearch.Subtitles[culture.ThreeLetterISOLanguageName].GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task DownloadSubtitle(BaseItemDto dto, RemoteSubtitleInfo info)
	{
		if (dto.Id is not { } id)
		{
			return;
		}

		try
		{
			await _jellyfinApiClient.Items[id].RemoteSearch.Subtitles[info.Id].PostAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}
	}

	public async Task<string?> GetSubtitleText(SubtitleTextAsk ask, CancellationToken cancellationToken = default)
	{
		var source = string.IsNullOrEmpty(ask.MediaSourceId) ? ask.ItemId.ToString("N") : ask.MediaSourceId;
		using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		patience.CancelAfter(SubtitleText.Patience);
		try
		{
			// always SubRip: the server converts what the file has (SubStation, WebVTT)
			await using var stream = await _jellyfinApiClient.Videos[ask.ItemId][source].Subtitles[ask.Index].StreamWithRouteFormat("srt").GetAsync(cancellationToken: patience.Token);
			return stream is null ? null : await SubtitleText.ReadAsync(stream, patience.Token);
		}
		catch (Exception ex)
		{
			logger.LogInformation("The text of subtitle {Index} of {ItemId} couldn't be read ({Error})", ask.Index, ask.ItemId, ex.GetType().Name);
			return null;
		}
	}

	// Nixie 1.2.0 (admin): the deletes say whether the server did it (the dialogs drop the row only then)
	public async Task<bool> DeleteSubtitle(BaseItemDto dto, MediaStream stream)
	{
		if (dto.Id is not { } id)
		{
			return false;
		}

		if (stream.Index is null)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Videos[id].Subtitles[stream.Index.Value].DeleteAsync();
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<List<ImageProviderInfo>> GetImageProviders(BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return [];
		}

		try
		{
			return await _jellyfinApiClient.Items[id].RemoteImages.Providers.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task RefreshMetadata(Guid id, RefreshMetadataInfo info)
	{
		try
		{
			await _jellyfinApiClient.Items[id].Refresh.PostAsync(x =>
			{
				var query = x.QueryParameters;
				query.ReplaceAllMetadata = info.ReplaceAllMetadata;
				query.ReplaceAllImages = info.ReplaceAllImages;
				query.MetadataRefreshMode = info.MetadataRefreshMode;
				query.ImageRefreshMode = info.ImageRefreshMode;
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}

	}

	public async Task<QueryFiltersLegacy?> GetFilters(BaseItemDto library)
	{
		if (library.Type != BaseItemDto_Type.CollectionFolder)
		{
			return null;
		}

		if (library.Id is not { } id)
		{
			return null;
		}

		try
		{
			return await _jellyfinApiClient.Items.Filters.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.UserId = UserId;
				query.ParentId = id;
				query.IncludeItemTypes = library.CollectionType switch
				{
					BaseItemDto_CollectionType.Movies => [BaseItemKind.Movie],
					BaseItemDto_CollectionType.Tvshows => [BaseItemKind.Series],
					_ => []
				};
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<BaseItemDtoQueryResult?> GetNextUp(BaseItemDto dto)
	{
		try
		{
			return await _jellyfinApiClient.Shows.NextUp.GetAsync(x =>
			{
				var query = x.QueryParameters;
				if (dto.Type == BaseItemDto_Type.Series)
				{
					query.SeriesId = dto.Id;
				}
				query.Fields = [ItemFields.MediaSourceCount];
				query.UserId = UserId;
				query.EnableRewatching = NextUpRewatching; // sg-cw: as Home's (GetNextUp)
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}
	public async Task<List<ImageInfo>> GetImages(BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return [];
		}

		try
		{
			return await _jellyfinApiClient.Items[id].Images.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<bool> DeleteImage(BaseItemDto dto, ImageInfo info)
	{
		if (dto.Id is not { } id || info.ImageType is not { } type || info.ImageIndex is not { } index)
		{
			return false;
		}

		try
		{
			await _jellyfinApiClient.Items[id].Images[type.ToString()][index].DeleteAsync();
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task<RemoteImageResult?> SearchImages(BaseItemDto dto, ImageType type, string? providerName = null, bool includeAllLanguages = false)
	{
		if (dto.Id is not { } id)
		{
			return null;
		}

		try
		{
			return await _jellyfinApiClient.Items[id].RemoteImages.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.StartIndex = 0;
				query.Limit = 30;
				query.IncludeAllLanguages = includeAllLanguages;
				query.ProviderName = providerName;
				query.Type = Enum.Parse<Jellyfin.Sdk.Generated.Items.Item.RemoteImages.ImageType>(type.ToString());
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task UpdateImage(BaseItemDto dto, RemoteImageInfo info)
	{
		if (dto.Id is not { } id || info.Type is null)
		{
			return;
		}

		try
		{
			await _jellyfinApiClient.Items[id].RemoteImages.Download.PostAsync(x =>
			{
				var query = x.QueryParameters;
				query.ImageUrl = info.Url;
				query.Type = Enum.Parse<Jellyfin.Sdk.Generated.Items.Item.RemoteImages.Download.ImageType>(info.Type.Value.ToString());
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}
	}

	public async Task<List<CountryInfo>> GetCountries()
	{
		try
		{
			return await _jellyfinApiClient.Localization.Countries.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<List<CultureDto>> GetCultures()
	{
		try
		{
			return await _jellyfinApiClient.Localization.Cultures.GetAsync() ?? [];
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	// Nixie 1.2.0 (admin, review fix): these calls went with ?ApiKey=<token> in the URL, and a failed one logged that URL. They
	// send the token in the Authorization header (Signed), and a failure is logged redacted (LogFailure).
	private IFlurlRequest Signed(Uri uri) => Signed(new Url(uri));

	private IFlurlRequest Signed(Url url) => new FlurlRequest(url).WithHeader("Authorization", $"MediaBrowser Token=\"{_token}\"");

	/// <summary>A failure, logged with any token in its text (the URL, a header) masked.</summary>
	private void LogFailure(Exception ex, string what) =>
		logger.LogError("{What} failed: {Error}", what, Mpv.BridgeRedaction.Redact(ex.ToString()));

	public async Task<XbmcMetadata> GetXbmcMetadata()
	{
		var response = _jellyfinApiClient.System.Configuration["xbmcmetadata"].ToGetRequestInformation();
		return await Signed(response.URI).GetJsonAsync<XbmcMetadata>();
	}

	public async Task SaveXbmcMetadata(XbmcMetadata metadata)
	{
		var response = _jellyfinApiClient.System.Configuration["xbmcmetadata"].ToGetRequestInformation();
		await Signed(response.URI).PostJsonAsync(metadata);
	}

	public async Task<Metadata> GetMetadata()
	{
		var response = _jellyfinApiClient.System.Configuration["metadata"].ToGetRequestInformation();
		return await Signed(response.URI).GetJsonAsync<Metadata>();
	}

	public async Task SaveMetadata(Metadata metadata)
	{
		var response = _jellyfinApiClient.System.Configuration["metadata"].ToGetRequestInformation();
		await Signed(response.URI).PostJsonAsync(metadata);
	}

	public async Task<bool> CreateMediaSegment(MediaSegmentDto segmentDto)
	{
		try
		{
			await Signed(BaseUrl
				.AppendPathSegment($"/MediaSegmentsApi/{segmentDto.ItemId:N}")
				.SetQueryParam("providerId", "Intro Skipper"))
				.PostJsonAsync(new
				{
					Id = segmentDto.Id?.ToString("N"),
					ItemId = segmentDto.ItemId?.ToString("N"),
					Type = segmentDto.Type?.ToString(),
					segmentDto.StartTicks,
					segmentDto.EndTicks,
				});
			return true;
		}
		catch (Exception ex)
		{
			LogFailure(ex, "Creating a media segment");
			return false;
		}
	}

	public async Task<bool> DeleteMediaSegment(Guid segmentId)
	{
		try
		{
			await Signed(BaseUrl.AppendPathSegment($"/MediaSegmentsApi/{segmentId:N}")).DeleteAsync();
			return true;
		}
		catch (Exception ex)
		{
			LogFailure(ex, "Deleting a media segment");
			return false;
		}
	}

	public async Task<TranscodingSettings?> GetTranscodeOptions()
	{
		try
		{
			var builder = _jellyfinApiClient.System.Configuration["encoding"].ToGetRequestInformation();
			return await Signed(builder.URI).GetJsonAsync<TranscodingSettings>();
		}
		catch (Exception ex)
		{
			LogFailure(ex, "Reading the transcoding options");
			return null;
		}
	}

	public async Task SaveTranscodeOptions(TranscodingSettings options)
	{
		try
		{
			var builder = _jellyfinApiClient.System.Configuration["encoding"].ToGetRequestInformation();
			await Signed(builder.URI).PostJsonAsync(options);
		}
		catch (Exception ex)
		{
			LogFailure(ex, "Saving the transcoding options");
			return;
		}
	}

	/// <summary>
	/// The plugin list. Many servers do not give it to a regular user: Jellyfin answers 401/403, and Silo's Jellyfin layer 404s
	/// (/Plugins is not served): "no plugin list" is an empty list, said once at Information. Nothing that fails here may escape
	/// (it runs beside the sign-in's other reads) or look like an unhandled exception in the log (1.9.1 leftovers: it did, with a 404).
	/// </summary>
	private async Task GetPlugins()
	{
		try
		{
			SessionInfo.Plugins = await _jellyfinApiClient.Plugins.GetAsync() ?? [];
		}
		catch (Microsoft.Kiota.Abstractions.ApiException ex) when (ex.ResponseStatusCode is 401 or 403 or 404)
		{
			SessionInfo.Plugins = [];
			logger.LogInformation("The server does not give this user a plugin list (HTTP {Status}): no plugin features", ex.ResponseStatusCode);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			SessionInfo.Plugins = [];
			logger.LogWarning("The plugin list could not be read ({Error}): no plugin features this session", Mpv.BridgeRedaction.Redact(ex.Message));
		}
	}
}
