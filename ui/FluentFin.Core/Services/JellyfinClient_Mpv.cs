using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>fluentfin-mpv: requests only the mpv player makes (a file of its own, so upstream pulls do not touch it).</summary>
public partial class JellyfinClient
{
	/// <summary>Nixie 1.9.1: the most episodes of one series queued (a server whose total never comes true stops here).</summary>
	internal const int EpisodesMost = 100_000;

	private Task<BaseItemDtoQueryResult?> EpisodesPage(Guid seriesId, int? start) =>
		_jellyfinApiClient.Shows[seriesId].Episodes.GetAsync(x =>
		{
			var query = x.QueryParameters;
			query.UserId = UserId;
			query.IsMissing = false;
			query.EnableImages = false;
			query.EnableUserData = true;
			if (start is { } from)
			{
				query.StartIndex = from;
				query.Limit = 1000;
			}
		});

	/// <summary>
	/// Nixie 1.10 (silo, B3): <c>GET /Shows/{seriesId}/Episodes?seasonId=</c> with the versions (<c>Fields=MediaSources,Path</c>), no
	/// images and no user data, page by page (Silo caps a page at 1,000 rows), at most <see cref="EpisodesMost"/>: the one season only
	/// (the review's Minor 9), never the whole series with its versions.
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>?> GetSeasonEpisodeFiles(Guid seriesId, Guid seasonId, CancellationToken cancellationToken = default)
	{
		try
		{
			List<BaseItemDto> all = [];
			while (all.Count < EpisodesMost)
			{
				var start = all.Count;
				var page = await _jellyfinApiClient.Shows[seriesId].Episodes.GetAsync(x =>
				{
					var query = x.QueryParameters;
					query.UserId = UserId;
					query.IsMissing = false;
					query.EnableImages = false;
					query.EnableUserData = false;
					query.SeasonId = seasonId;
					query.Fields = [ItemFields.MediaSources, ItemFields.Path];
					query.StartIndex = start;
					query.Limit = 1000;
				}, cancellationToken);
				var have = all.Select(x => x.Id).ToHashSet();
				var fresh = page?.Items?.Where(x => !have.Contains(x.Id)).ToList() ?? [];
				all.AddRange(fresh);
				if (fresh.Count == 0 || page?.TotalRecordCount is not { } total || all.Count >= total)
				{
					break;
				}
			}

			return all;
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			logger.LogWarning("The episode files of season {SeasonId} of series {SeriesId}: {Error}", seasonId, seriesId, ex.Message);
			return null;
		}
	}

	/// <summary>
	/// <c>GET /Shows/{seriesId}/Episodes</c> as jellyfin-web asks it when it plays a series (no missing episodes), but with
	/// nothing the queue does not need: the ids in order and the user data (played, resume point); no images, no extra fields.
	/// </summary>
	public async Task<BaseItemDtoQueryResult?> GetSeriesEpisodes(Guid seriesId)
	{
		var answer = await ReadSeriesEpisodes(seriesId);
		ItemPlay.FollowsRewatches(answer?.Items ?? [], () => NextUpRewatching); // Nixie 1.26.1
		return answer;
	}

	private async Task<BaseItemDtoQueryResult?> ReadSeriesEpisodes(Guid seriesId)
	{
		try
		{
			var first = await EpisodesPage(seriesId, null);
			// Nixie 1.9.1 (silo): a server that caps its pages (Silo: 1,000 rows, jellycompat-api.md 267-277) says in
			// TotalRecordCount that there are more: read on from where the rows ended, so a long series is queued whole.
			// A server that answers everything (Jellyfin) is still the one request.
			if (first?.Items is not { Count: > 0 } rows || first.TotalRecordCount is not { } total || rows.Count >= total)
			{
				return first;
			}

			List<BaseItemDto> all = [.. rows];
			try
			{
				while (all.Count < total && all.Count < EpisodesMost)
				{
					var page = await EpisodesPage(seriesId, all.Count);
					if (page?.Items is not { Count: > 0 } more)
					{
						break;
					}

					// a server that leaves StartIndex out answers the first episodes again: stop, and keep none twice
					var have = all.Select(x => x.Id).ToHashSet();
					var fresh = more.Where(x => !have.Contains(x.Id)).ToList();
					if (fresh.Count == 0)
					{
						break;
					}

					all.AddRange(fresh);
				}
			}
			catch (Exception ex)
			{
				logger.LogWarning("The episodes of series {SeriesId} from {Start}: {Error}; the {Count} read stand", seriesId, all.Count, ex.Message, all.Count);
			}

			return new BaseItemDtoQueryResult { Items = all, TotalRecordCount = total, StartIndex = 0 };
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Loading the episodes of series {SeriesId} failed", seriesId);
			return null;
		}
	}
}
