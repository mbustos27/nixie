using System.Web;
using FluentFin.Core.Contracts.Services;
using Flurl;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;



public partial class JellyfinClient
{

	public async Task<MediaResponse?> GetMediaUrl(BaseItemDto dto, PlaybackSelection? selection = null)
	{
		if (dto.Id is not { } id)
		{
			return null;
		}

		if (dto.Type is not (BaseItemDto_Type.Episode or BaseItemDto_Type.Movie))
		{
			return null;
		}

		if (dto.MediaType is not BaseItemDto_MediaType.Video)
		{
			return null;
		}

		var endPointInfo = await EndpointInfo();
		var bitRate = endPointInfo?.IsInNetwork == true ? 0 : await BitrateTest();

		// fluentfin-mpv (startup-perf, O13): the Windows player's profile is probed the first time it is needed
		await PrepareDeviceProfile();
		var playbackInfoDto = new PlaybackInfoDto
		{
			UserId = UserId,
			AutoOpenLiveStream = true,
			DeviceProfile = deviceProfileFactory.GetDeviceProfile(),
			// Nixie 1.9.1 (silo): no StartTimeTicks. It was the stopwatch's tick count (TimeProvider.GetTimestamp), not a play
			// position; the player seeks to the resume point itself
		};

		if (bitRate != 0)
		{
			playbackInfoDto.MaxStreamingBitrate = bitRate;
		}

		if (selection is not null)
		{
			// the server only applies the requested stream indices to the media source named here
			playbackInfoDto.MediaSourceId = id.ToString("N");
		}

		if (selection?.AudioStreamIndex is { } audioIndex)
		{
			playbackInfoDto.AudioStreamIndex = audioIndex;
		}

		if (selection?.SubtitleStreamIndex is { } subtitleIndex)
		{
			playbackInfoDto.SubtitleStreamIndex = subtitleIndex;
		}

		PlaybackInfoResponse? playbackInfo;
		var refusal = PlaybackRefusal.Begin();
		try
		{
			playbackInfo = await _jellyfinApiClient.Items[id].PlaybackInfo.PostAsync(playbackInfoDto);
		}
		catch (Microsoft.Kiota.Abstractions.ApiException ex) when (refusal.Named && ex.ResponseStatusCode is >= 400 and < 500 and not 401)
		{
			// Nixie 1.9.1 (silo): a refusal that names its reason (PlaybackUnavailable over an account's stream limit) is "nothing to
			// play"; any other 4xx (a 401 above all, which ends the session) throws as it always did
			logger.LogWarning("PlaybackInfo of {ItemId} was refused (HTTP {Status}): nothing can play it", id, ex.ResponseStatusCode);
			return null;
		}

		if (playbackInfo is null or { PlaySessionId: null } or { MediaSources: null })
		{
			return null;
		}

		var sessionId = playbackInfo.PlaySessionId;
		// Nixie 1.9.1 (silo): Silo gives each version a media-source id of its own (Jellyfin reuses the item id): the version
		// offers is played when none of them has the item's id
		var mediaSource = playbackInfo.MediaSources.FirstOrDefault(x => x.Id == id.ToString("N"))
			?? playbackInfo.MediaSources.FirstOrDefault();

		if (mediaSource is null)
		{
			return null;
		}

		if (!string.IsNullOrEmpty(mediaSource.TranscodingUrl) && mediaSource.SupportsTranscoding == true)
		{
			var uri = new Uri(HttpUtility.UrlDecode(BaseUrl.AppendPathSegment(mediaSource.TranscodingUrl)));
			return new(AddApiKey(uri), PlaybackProgressInfo_PlayMethod.Transcode, sessionId, mediaSource.Id ?? "", mediaSource);
		}
		else if (mediaSource?.SupportsDirectPlay == true)
		{
			var info = _jellyfinApiClient.Videos[id].Stream.ToGetRequestInformation(x =>
			{
				var query = x.QueryParameters;
				query.Container = mediaSource.Container;
				query.PlaySessionId = sessionId;
				query.Static = true;
				query.Tag = mediaSource.ETag;
			});

			return new(AddApiKey(info.URI), PlaybackProgressInfo_PlayMethod.DirectPlay, sessionId, mediaSource.Id ?? "", mediaSource);
		}
		else
		{
			return null;
		}
	}

	public Uri GetImage(BaseItemDto item, ImageInfo info)
	{
		return BaseUrl.AppendPathSegment($"/Items/{item.Id}/Images/{info.ImageType}").SetQueryParam("tag", info.ImageTag).ToUri();
	}

	public async Task Playing(BaseItemDto dto)
	{
		try
		{
			await _jellyfinApiClient.Sessions.Playing.PostAsync(new PlaybackStartInfo
			{
				ItemId = dto?.Id,
			});
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
		}
	}

	public async Task Progress(PlaybackProgressInfo info)
	{
		try
		{
			await _jellyfinApiClient.Sessions.Playing.Progress.PostAsync(info);
			_currentItem = info;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
		}
	}

	public async Task Stop(PlaybackStopInfo info)
	{
		try
		{
			await _jellyfinApiClient.Sessions.Playing.Stopped.PostAsync(info);
			_currentItem = null;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
		}
	}

	public async Task Stop()
	{
		if (_currentItem is null)
		{
			return;
		}

		var info = new PlaybackStopInfo
		{
			ItemId = _currentItem.ItemId,
			MediaSourceId = _currentItem.MediaSourceId,
			PositionTicks = _currentItem.PositionTicks,
			SessionId = _currentItem.SessionId,
		};

		await Stop(info);
	}

	public Uri? GetStreamUrl(BaseItemDto dto)
	{
		if (dto.Id is not { } id)
		{
			return null;
		}

		var info = _jellyfinApiClient.Items[id].Download.ToGetRequestInformation();
		return AddApiKey(info.URI);
	}

	public async Task<MediaSegmentDtoQueryResult?> GetMediaSegments(BaseItemDto dto, MediaSegmentType[]? types = null)
	{
		if (dto.Id is not { } id)
		{
			return null;
		}

		try
		{
			return await _jellyfinApiClient.MediaSegments[id].GetAsync(x => x.QueryParameters.IncludeSegmentTypes = types);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return null;
		}
	}

	public async Task<List<SessionInfoDto>> GetControllableSessions()
	{
		try
		{
			// 1.14.5 (remote): only this account's own sessions. Servers up to 10.11 send commands to anyone's session (advisory
			// GHSA-4vx8-xhc9-qg6x, fixed in 12.0), and list other accounts' sessions and sessions with no user here too.
			var me = UserId;
			var sessions = await _jellyfinApiClient.Sessions.GetAsync(x => x.QueryParameters.ControllableByUserId = me) ?? [];
			var own = sessions.Where(x => me != Guid.Empty && x.UserId == me).ToList();
			if (own.Count != sessions.Count)
			{
				logger.LogInformation("[remote] {Count} session(s) of another account or of no account left out of the devices to play on", sessions.Count - own.Count);
			}

			return own;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return [];
		}
	}

	public async Task<bool> PlayOnSession(string sessionId, params IEnumerable<Guid?> items)
	{
		// Nixie 1.2.0 (admin, A71): a refused request is false (logged), not an exception out of the dialog's button
		try
		{
			await _jellyfinApiClient.Sessions[sessionId].Playing.PostAsync(x =>
			{
				x.QueryParameters.ItemIds = [.. items];
				x.QueryParameters.PlayCommand = Jellyfin.Sdk.Generated.Sessions.Item.Playing.PlayCommand.PlayNow;
			});
			return true;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return false;
		}
	}

	public async Task TogglePlayPause(string sessionId)
	{
		try
		{
			await _jellyfinApiClient.Sessions[sessionId].Playing["PlayPause"].PostAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}
	}

	public async Task Stop(string sessionId)
	{
		try
		{
			await _jellyfinApiClient.Sessions[sessionId].Playing["Stop"].PostAsync();
		}
		catch (Exception ex)
		{
			logger.LogError(ex, @"Unhandled exception");
			return;
		}
	}

	public Uri GetTrickplayImage(BaseItemDto dto, int index, int resolution)
	{
		return new Uri(HttpUtility.HtmlDecode(BaseUrl.AppendPathSegment($"/Videos/{dto?.Id}/Trickplay/{resolution}/{index}.jpg").AppendQueryParam("ApiKey", _token).ToString()));
	}

}
