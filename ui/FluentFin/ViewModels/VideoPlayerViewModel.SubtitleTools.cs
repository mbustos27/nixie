using System.Globalization;
using FluentFin.Core;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.21: what the player's Subtitle tools panel asks of the server (<see cref="MpvControlsViewModel"/>'s SubtitleTools part): a
/// track's text, on Silo and Jellyfin; the subtitle search and the download, on Jellyfin for an account that may manage subtitles.
/// </summary>
public partial class VideoPlayerViewModel
{
	private static readonly TimeSpan[] s_downloadLooks = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

	private MpvControlsViewModel WithSubtitleTools(MpvControlsViewModel controls)
	{
		var policy = SessionInfo.CurrentUser?.Policy;
		controls.CanFindSubtitles = SubtitleSearch.IsAvailable(SessionInfo.Kind, policy);
		controls.FindUnavailable = controls.CanFindSubtitles ? ""
			: SessionInfo.Kind == ServerSessionKind.Silo ? "Not available on Silo."
			: "Not available: this account can’t manage subtitles on the server.";
		controls.SubtitleTextOf = async ask =>
		{
			try
			{
				return await JellyfinClient.GetSubtitleText(ask);
			}
			catch (Exception ex)
			{
				logger.LogInformation("Subtitle tools: the track's text couldn't be read ({Error})", ex.GetType().Name);
				return null;
			}
		};
		controls.StreamOffsetOf = session => siloClient?.Plays?.Session(session)?.Plan.Timeline.TimelineOffsetSeconds ?? 0;
		controls.FindSubtitles = FindSubtitles;
		controls.GetSubtitle = GetSubtitle;
		return controls;
	}

	private async Task<SubtitleFindings> FindSubtitles(string itemId, BridgeTrack? showing)
	{
		var language = SubtitleSearch.LanguageFor(SessionInfo.CurrentUser?.Configuration?.SubtitleLanguagePreference, showing?.Language, CultureInfo.CurrentUICulture);
		var name = language.EnglishName;
		try
		{
			if (!Guid.TryParse(itemId, out var id) || await JellyfinClient.GetItem(id) is not { } item)
			{
				return new SubtitleFindings(new SubtitleSearchResult(true, []), name);
			}

			var wish = new SubtitleWish(Path.GetFileName(item.Path),
				item.MediaStreams?.FirstOrDefault(s => s.Type == MediaStream_Type.Video)?.RealFrameRate, showing?.IsHearingImpaired == true, showing?.IsForced == true);
			var result = await SubtitleSearch.SearchAsync(JellyfinClient, SessionInfo.Kind, SessionInfo.CurrentUser?.Policy, item, language, wish);
			logger.LogInformation("Subtitle tools: a search came back with {Count}", result.Subtitles.Count);
			return new SubtitleFindings(result, name);
		}
		catch (Exception ex)
		{
			logger.LogInformation("Subtitle tools: the search failed ({Error})", ex.GetType().Name);
			return new SubtitleFindings(new SubtitleSearchResult(true, []), name);
		}
	}

	/// <summary>The download doesn't say whether it worked, and the server reads the new file a little later: the item is looked at again until it has one more.</summary>
	private async Task<bool> GetSubtitle(string itemId, RemoteSubtitleInfo info)
	{
		try
		{
			if (!Guid.TryParse(itemId, out var id) || await JellyfinClient.GetItem(id) is not { } item)
			{
				return false;
			}

			var before = SubtitlesOf(item);
			await JellyfinClient.DownloadSubtitle(item, info);
			foreach (var wait in s_downloadLooks)
			{
				await Task.Delay(wait);
				if (await JellyfinClient.GetItem(id) is { } now && SubtitlesOf(now) > before)
				{
					return true;
				}
			}
		}
		catch (Exception ex)
		{
			logger.LogInformation("Subtitle tools: a download failed ({Error})", ex.GetType().Name);
		}

		return false;
	}

	private static int SubtitlesOf(BaseItemDto item) => item.MediaStreams?.Count(s => s.Type == MediaStream_Type.Subtitle) ?? 0;
}
