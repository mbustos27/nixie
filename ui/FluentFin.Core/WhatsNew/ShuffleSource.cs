using FluentFin.Core.Contracts.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.WhatsNew;

/// <summary>
/// Nixie 1.21 (shuffle): what a Shuffle plays, read from the server the user is on: a show's or a season's episodes, or a library's
/// titles, put in order by <see cref="ShuffleOrder"/>. Silo and Jellyfin alike: only reads both have are used.
/// </summary>
public static class ShuffleSource
{
	/// <summary>The longest queue a Shuffle makes.</summary>
	public const int Most = 100;

	/// <summary>How many shows of a library a Shuffle takes: each one's episodes are a request, asked together (design rule 3: never the whole library).</summary>
	public const int ShowsRead = 8;

	/// <summary>Whether a title's menu offers Shuffle: a show or a season. A playlist's page has its own, which plays all of it.</summary>
	public static bool Offers(BaseItemDto? dto) => dto is { Id: not null, Type: BaseItemDto_Type.Series or BaseItemDto_Type.Season };

	/// <summary>Whether a library's toolbar offers it: films, shows, or both together.</summary>
	public static bool OffersLibrary(BaseItemDto? library) => library is { Id: not null, Type: BaseItemDto_Type.CollectionFolder or BaseItemDto_Type.UserView,
		CollectionType: null or BaseItemDto_CollectionType.Unknown or BaseItemDto_CollectionType.Movies or BaseItemDto_CollectionType.Tvshows };

	/// <summary>A show's or a season's shuffled queue; empty when it has nothing to play, null when the server didn't answer.</summary>
	public static async Task<IReadOnlyList<BaseItemDto>?> OfTitle(IJellyfinClient client, BaseItemDto dto, Func<int, int> pick)
	{
		if (!Offers(dto) || dto.Id is not { } id)
		{
			return [];
		}

		IEnumerable<BaseItemDto>? items;
		switch (dto.Type)
		{
			case BaseItemDto_Type.Series:
				items = await EpisodesOf(client, id);
				break;
			default:
				// a season's card may not say its show
				var season = dto.SeriesId is null ? await client.GetItem(id) : dto;
				var episodes = season?.SeriesId is { } series ? await EpisodesOf(client, series) : null;
				items = episodes?.Where(x => x.SeasonId is { } own ? own == id : season!.IndexNumber is { } number && x.ParentIndexNumber == number);
				break;
		}

		return items is null ? null : ShuffleOrder.Of(items, pick, Most);
	}

	/// <summary>
	/// A library's shuffled queue: its films as they are, and the episodes of up to <see cref="ShowsRead"/> of its shows, picked at random among
	/// those not all watched. From the index in memory; a library it has no title of (mixed, of no kind, not read yet) is asked of the server
	/// (<see cref="IJellyfinClient.GetShuffleTitles"/>). Null when that failed, or when it has shows and no film and none of their episodes could be read.
	/// </summary>
	public static async Task<IReadOnlyList<BaseItemDto>?> OfLibrary(IJellyfinClient client, IndexSnapshot? snapshot, BaseItemDto library, Func<int, int> pick,
		CancellationToken cancellationToken = default)
	{
		if (library.Id is not { } own)
		{
			return [];
		}

		var (films, shows) = await Task.Run(() =>
		{
			var mine = snapshot?.Entries.Where(x => x.InLibrary(own)).ToList() ?? [];
			return (mine.Where(x => x.Kind == IndexKind.Movie).Select(x => x.ToDto()).ToList(), mine.Where(x => x.Kind == IndexKind.Series).Select(x => (x.Id, x.Played)).ToList());
		});

		if (films.Count == 0 && shows.Count == 0)
		{
			if (await client.GetShuffleTitles(library, Most, cancellationToken) is not { } titles)
			{
				return null;
			}

			films = [.. titles.Where(ShuffleOrder.CanQueue)];
			shows = [.. titles.Where(x => x is { Id: not null, Type: BaseItemDto_Type.Series }).Select(x => (x.Id!.Value, x.UserData?.Played == true))];
		}

		var unwatched = shows.Where(x => !x.Played).ToList();
		var chosen = Some(unwatched.Count > 0 ? unwatched : shows, ShowsRead, pick);
		var read = await Task.WhenAll(chosen.Select(x => EpisodesOf(client, x.Id)));
		if (films.Count == 0 && read.Length > 0 && read.All(x => x is null))
		{
			return null;
		}

		return await Task.Run(() => ShuffleOrder.Of([.. films, .. read.Where(x => x is not null).SelectMany(x => x!)], pick, Most));
	}

	private static async Task<IReadOnlyList<BaseItemDto>?> EpisodesOf(IJellyfinClient client, Guid series)
	{
		if ((await client.GetSeriesEpisodes(series))?.Items is not { } episodes)
		{
			return null;
		}

		episodes = [.. episodes.Where(x => x.LocationType != BaseItemDto_LocationType.Virtual)]; // one the server knows of and has no file for doesn't play
		foreach (var episode in episodes)
		{
			episode.Type ??= BaseItemDto_Type.Episode; // the lean read may leave out what every row of it is
			episode.SeriesId ??= series;
		}

		return episodes;
	}

	private static List<T> Some<T>(List<T> from, int most, Func<int, int> pick)
	{
		var left = new List<T>(from);
		var some = new List<T>();
		while (some.Count < most && left.Count > 0)
		{
			var at = Math.Clamp(pick(left.Count), 0, left.Count - 1);
			some.Add(left[at]);
			left[at] = left[^1];
			left.RemoveAt(left.Count - 1);
		}

		return some;
	}
}
