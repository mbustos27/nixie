using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

// Nixie 1.21 (calendar, shuffle): what comes out when, and a library's titles at random, from Jellyfin's own documented reads
public partial class JellyfinClient
{
	/// <summary>The most titles one read of the calendar asks for.</summary>
	internal const int ReleasesMost = 300;

	public async Task<ReleasesRead?> GetReleases(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
	{
		// the days already here newest first and the coming ones soonest first, so a cap never drops the days nearest today
		var today = DateOnly.FromDateTime(DateTime.Now);
		var reads = new List<Task<IReadOnlyList<BaseItemDto>?>>();
		if (from < today)
		{
			reads.Add(ReleasesPage(from, to < today ? to : today.AddDays(-1), SortOrder.Descending, cancellationToken));
		}

		if (to >= today)
		{
			reads.Add(ReleasesPage(from > today ? from : today, to, SortOrder.Ascending, cancellationToken));
			reads.Add(UpcomingEpisodes(cancellationToken));
		}

		var answers = await Task.WhenAll(reads);
		return answers.All(x => x is null) ? null
			: new([.. answers.OfType<IReadOnlyList<BaseItemDto>>().SelectMany(x => x).DistinctBy(x => x.Id)], Whole: answers.All(x => x is not null));
	}

	public async Task<IReadOnlyList<BaseItemDto>?> GetShuffleTitles(BaseItemDto library, int most, CancellationToken cancellationToken = default)
	{
		// what isn't watched first, as a random page of a library mostly watched may hold nothing else; all of it once everything is
		var fresh = await ShufflePage(library, most, unwatched: true, cancellationToken);
		return fresh is { Count: 0 } ? await ShufflePage(library, most, unwatched: false, cancellationToken) : fresh;
	}

	private async Task<IReadOnlyList<BaseItemDto>?> ShufflePage(BaseItemDto library, int most, bool unwatched, CancellationToken cancellationToken)
	{
		try
		{
			var answer = await _jellyfinApiClient.Items.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.UserId = UserId;
				query.ParentId = library.Id;
				query.Recursive = true;
				query.IncludeItemTypes = IndexKinds(library) ?? [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Video];
				query.Filters = unwatched ? [ItemFilter.IsUnplayed] : null;
				query.SortBy = [ItemSortBy.Random];
				query.Limit = most;
				query.EnableTotalRecordCount = false;
				query.EnableImages = false;
			}, cancellationToken);
			return answer?.Items ?? [];
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			logger.LogWarning("A library's titles for Shuffle could not be read: {Error}", ex.Message);
			return null;
		}
	}

	private async Task<IReadOnlyList<BaseItemDto>?> ReleasesPage(DateOnly from, DateOnly to, SortOrder order, CancellationToken cancellationToken)
	{
		try
		{
			var answer = await _jellyfinApiClient.Items.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.UserId = UserId;
				query.Recursive = true;
				query.IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode];
				// a release day is midnight UTC as the server writes it (ReleaseCalendar.DayOf): the whole of the last day with it
				query.MinPremiereDate = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
				query.MaxPremiereDate = new DateTimeOffset(to.ToDateTime(new TimeOnly(23, 59, 59)), TimeSpan.Zero);
				query.SortBy = [ItemSortBy.PremiereDate, ItemSortBy.SortName];
				query.SortOrder = [order, SortOrder.Ascending];
				query.Limit = ReleasesMost;
				query.EnableTotalRecordCount = false;
				query.ImageTypeLimit = 1;
				query.EnableImageTypes = [ImageType.Primary];
			}, cancellationToken);
			return answer?.Items ?? [];
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			logger.LogWarning("The calendar's titles could not be read: {Error}", ex.Message);
			return null;
		}
	}

	// the episodes the server knows of and doesn't have yet, whatever the user's "display missing episodes" says of /Items
	private async Task<IReadOnlyList<BaseItemDto>?> UpcomingEpisodes(CancellationToken cancellationToken)
	{
		try
		{
			var answer = await _jellyfinApiClient.Shows.Upcoming.GetAsync(x =>
			{
				var query = x.QueryParameters;
				query.UserId = UserId;
				query.Limit = ReleasesMost;
				query.ImageTypeLimit = 1;
				query.EnableImageTypes = [ImageType.Primary];
			}, cancellationToken);
			return answer?.Items ?? [];
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			logger.LogWarning("The coming episodes could not be read: {Error}", ex.Message);
			return null;
		}
	}
}
