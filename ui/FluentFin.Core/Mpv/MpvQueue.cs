using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Mpv;

/// <summary>The server did not answer a request the queue needs (the request itself is logged by the client).</summary>
public sealed class MpvQueueException(string message) : Exception(message);

/// <summary>
/// fluentfin-mpv: what an item page's Play hands the mpv backend, in one request to the server. FluentFin's own playlist
/// (PlaylistViewModel) is not used: it asks for the series, its seasons and then each season in turn, full items with
/// images (31 s before mpv could start for a 250-episode show on a remote server). Here a movie is itself, looked up for its
/// resume point; an episode, a season or a series is the series' episodes in play order from
/// <see cref="IJellyfinClient.GetSeriesEpisodes"/>, the type and series read from the page's item. It starts where
/// FluentFin's own player starts: a movie or an episode at itself (with the streams picked on its page), a season or a
/// series at the episode up next in the series (ItemPlay.StartIndex; as FluentFin's playlist does, a season's too).
/// </summary>
public static class MpvQueue
{
	/// <summary>
	/// Nixie 1.13 (start): what an item page's Play sends first, and the rest of its queue when that comes later. An episode
	/// starts at once, looked up alone for its resume point (one small request), while the series' episodes (76 to 1,367 ms on
	/// the owner's server, one request per season on Silo) are read
	/// beside it: the play goes out with the episode alone and says <c>queueFollows</c>, and the rest goes to the player when it
	/// comes (<see cref="MpvQueueStart.Rest"/>, <c>set_queue</c>, docs/BRIDGE.md §4). A film, a video, a trailer, a season and a
	/// series are as <see cref="BuildAsync"/> builds them (a season's or a series' first episode is the list's to say).
	/// Null = nothing to play.
	/// </summary>
	/// <exception cref="MpvQueueException">A request failed.</exception>
	/// <param name="retryPause">Nixie 1.14: the pause before the series' episodes are asked again, once, when their first read failed
	/// (default <see cref="RetryPause"/>; tests shorten it).</param>
	/// <param name="left">Nixie 1.14 (the review's Minor 3): the player was left; the second ask isn't made then.</param>
	public static async Task<MpvQueueStart?> StartAsync(IJellyfinClient client, BaseItemDto item, PlaybackSelection? selection, bool fromBeginning = false,
		TimeSpan? retryPause = null, CancellationToken left = default)
	{
		ReadShowsAudioSoon(client, item, selection); // Nixie 1.14
		if (item is { Id: { } id, Type: BaseItemDto_Type.Episode, SeriesId: { } series })
		{
			// the list is asked for first, so its request runs beside the item's
			var episodes = EpisodesAsync(client, series);
			if (await client.GetItem(id) is { } fetched)
			{
				var first = BridgePlayRequest.FromPlaylist([id], 0, fromBeginning ? 0 : fetched.UserData?.PlaybackPositionTicks ?? 0, selection) with { QueueFollows = true };
				return new MpvQueueStart(first, RestAsync(client, series, episodes, id, retryPause ?? RetryPause, left));
			}

			// the item alone didn't come: the whole queue from the list on its way, as before 1.13 (its resume point is the list's)
			var list = await episodes ?? throw new MpvQueueException("The episodes could not be loaded from the server.");
			var start = list.FindIndex(x => x.Id == id);
			if (start < 0)
			{
				throw new MpvQueueException("The item could not be loaded from the server.");
			}

			var whole = BridgePlayRequest.FromPlaylist(list.Select(x => x.Id!.Value), start, fromBeginning ? 0 : list[start].UserData?.PlaybackPositionTicks ?? 0, selection);
			return FirstThenRest(whole);
		}

		return await BuildAsync(client, item, selection, fromBeginning) is { } request ? FirstThenRest(request) : null;
	}

	/// <summary>
	/// Nixie 1.23.1 (Play on a long series): a queue read whole that starts at its first item goes out as that item alone, saying
	/// <c>queueFollows</c>, with the rest right behind it (<c>set_queue</c>, docs/BRIDGE.md §4; no new message). The backend puts
	/// the earlier episodes in for an item with nothing behind it in a queue that is not the UI's (its Previous), and for that it
	/// read the series' episodes again: all 400 of a long show a second time on every Play of the show from its first episode,
	/// one request per season on Silo. Said to be the UI's queue, it asks nothing. A queue that starts further in (something is
	/// behind it), or of one item, goes out as it is.
	/// </summary>
	private static MpvQueueStart FirstThenRest(BridgePlayRequest whole)
	{
		if (whole.StartIndex != 0 || whole.ItemIds.Count < 2)
		{
			return new MpvQueueStart(whole, null);
		}

		var rest = new MpvQueueRest(whole.ItemIds, 0, null);
		return new MpvQueueStart(whole with { ItemIds = [whole.ItemIds[0]], QueueFollows = true }, Task.FromResult(rest));
	}

	/// <summary>
	/// Nixie 1.14 (1.13's known issue: every Silo episode start waited for it): on a native Silo sign-in, a show's play begins reading
	/// the show's audio as Silo keeps it now, as the play goes out. The backend asks for it (<c>get_audio_pref</c>, docs/BRIDGE.md §4)
	/// only once the episode is read, and joins this read then, so its start waits for what's left of it, if anything. Nothing on
	/// Jellyfin, for a film, or with the page's own pick of both tracks (the backend asks nothing then); 1.14.1 (BH-1141-n1) nor for an
	/// episode whose record shows one audio track or none (nor does the backend). Never throws.
	/// </summary>
	private static void ReadShowsAudioSoon(IJellyfinClient client, BaseItemDto item, PlaybackSelection? selection)
	{
		var show = item.Type switch
		{
			BaseItemDto_Type.Series => item.Id,
			BaseItemDto_Type.Episode or BaseItemDto_Type.Season => item.SeriesId,
			_ => null,
		};
		if (show is not { } series || selection is { AudioStreamIndex: not null, SubtitleStreamIndex: not null } || SiloAudioPrefs.Of(client) is not { } prefs)
		{
			return;
		}

		// 1.14.1 (BH-1141-n1): an episode known to have one audio track or none (every version of it): the backend asks nothing then, so
		// neither does this. Not known (no streams on the page's record, a show or a season): read, as before
		if (item.Type == BaseItemDto_Type.Episode && AudioTracksMost(item) is <= 1)
		{
			return;
		}

		_ = Observed(prefs, series);

		static async Task Observed(ISiloAudioPrefs prefs, Guid series)
		{
			try
			{
				await prefs.GetAudioPrefAsync(series);
			}
			catch (Exception)
			{
				// the backend's own ask says what went wrong, and keeps to this PC's choice
			}
		}
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-n1): the most audio tracks any version of <paramref name="item"/> has, by its record's streams (its versions',
	/// else its own); null when the record doesn't say (no streams, or a version without them).
	/// </summary>
	internal static int? AudioTracksMost(BaseItemDto item)
	{
		IEnumerable<List<MediaStream>?> versions = item.MediaSources is { Count: > 0 } sources ? sources.Select(x => x?.MediaStreams) : [item.MediaStreams];
		var most = 0;
		foreach (var streams in versions)
		{
			if (streams is not { Count: > 0 })
			{
				return null;
			}

			most = Math.Max(most, streams.Count(x => x?.Type == MediaStream_Type.Audio));
		}

		return most;
	}

	/// <summary>Nixie 1.13 (start): the series' episodes with an id, in play order; null when they couldn't be read. Never throws.</summary>
	private static async Task<List<BaseItemDto>?> EpisodesAsync(IJellyfinClient client, Guid series)
	{
		try
		{
			return (await client.GetSeriesEpisodes(series))?.Items?.Where(x => x.Id.HasValue).ToList();
		}
		catch (Exception)
		{
			return null; // the client logs its own failures; the rest is then the episode alone
		}
	}

	/// <summary>Nixie 1.14: the pause before the series' episodes are asked again, once, when their first read failed.</summary>
	public static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(2);

	/// <summary>
	/// Nixie 1.13 (start): the series' episodes around <paramref name="id"/> for <c>set_queue</c>; the episode alone (index 0) when
	/// they can't be read or don't hold it, which ends the backend's wait. Nixie 1.14 (1.13's known issue: one failed read left the
	/// episode with no Next for good): a read that failed is asked again once, after <paramref name="retryPause"/>, while the episode
	/// plays; failed again, the rest says so (<see cref="MpvQueueRest.Unloaded"/>: Next says it couldn't load). Never throws.
	/// </summary>
	private static async Task<MpvQueueRest> RestAsync(IJellyfinClient client, Guid series, Task<List<BaseItemDto>?> episodes, Guid id, TimeSpan retryPause,
		CancellationToken left)
	{
		var alone = new MpvQueueRest([BridgePlayRequest.ToBridgeId(id)], 0, null);
		var list = await episodes;
		if (list is null)
		{
			// Nixie 1.14 (the review's Minor 3): not asked again for a player that was left meanwhile
			try
			{
				await Task.Delay(retryPause, left);
				list = await EpisodesAsync(client, series);
			}
			catch (OperationCanceledException) when (left.IsCancellationRequested)
			{
				return alone with { Problem = "the player was left before the episodes were asked again" };
			}
		}

		if (list is null)
		{
			return alone with { Problem = "the episodes could not be loaded from the server, asked twice", Unloaded = true };
		}

		var index = list.FindIndex(x => x.Id == id);
		return index < 0
			? alone with { Problem = list.Count == 0 ? "the series has no episodes to play" : "the episode is not among the series' episodes" }
			: new MpvQueueRest([.. list.Select(x => BridgePlayRequest.ToBridgeId(x.Id!.Value))], index, null);
	}

	/// <summary>Null = nothing to play (an item of another type, a series without episodes).</summary>
	/// <param name="fromBeginning">"Play from beginning" on the item page: the first item starts at 0, not at its resume point.</param>
	/// <exception cref="MpvQueueException">A request failed.</exception>
	public static async Task<BridgePlayRequest?> BuildAsync(IJellyfinClient client, BaseItemDto item, PlaybackSelection? selection, bool fromBeginning = false)
	{
		var request = await BuildQueueAsync(client, item, selection);
		return fromBeginning && request is not null ? request with { StartPositionTicks = 0 } : request;
	}

	private static async Task<BridgePlayRequest?> BuildQueueAsync(IJellyfinClient client, BaseItemDto item, PlaybackSelection? selection)
	{
		if (item.Id is not { } id)
		{
			return null;
		}

		BaseItemDto? fetched = null;
		var type = item.Type;
		var seriesId = type == BaseItemDto_Type.Series ? id : item.SeriesId;
		if (type is null || (type is BaseItemDto_Type.Episode or BaseItemDto_Type.Season && seriesId is null))
		{
			// the page's item does not say what it is or where it belongs: looked up, as FluentFin's own player does
			fetched = await client.GetItem(id) ?? throw new MpvQueueException("The item could not be loaded from the server.");
			type = fetched.Type;
			seriesId = type == BaseItemDto_Type.Series ? id : fetched.SeriesId;
		}

		switch (type)
		{
			// Nixie 1.4.0: a home video or a music video plays alone, like a film (no next item; they said "can't play here")
			case BaseItemDto_Type.Movie or BaseItemDto_Type.Video or BaseItemDto_Type.MusicVideo:
				return await Alone(client, id, fetched, selection);

			// Nixie 1.3.1: a local trailer (the Trailer button) plays alone, like a film
			case BaseItemDto_Type.Trailer:
				return await Alone(client, id, fetched, selection);

			case BaseItemDto_Type.Episode or BaseItemDto_Type.Season or BaseItemDto_Type.Series when seriesId is { } series:
				var result = await client.GetSeriesEpisodes(series) ?? throw new MpvQueueException("The episodes could not be loaded from the server.");
				var episodes = result.Items?.Where(x => x.Id.HasValue).ToList() ?? [];
				if (episodes.Count == 0)
				{
					return null;
				}

				int start;
				if (type == BaseItemDto_Type.Episode)
				{
					start = episodes.FindIndex(x => x.Id == id);
					if (start < 0)
					{
						// not among the series' episodes the server plays (FluentFin's playlist would start somewhere else)
						return await Alone(client, id, fetched, selection);
					}
				}
				else
				{
					start = ItemPlay.StartIndex(episodes); // Nixie 1.23.1: the one rule the page's Play label reads too
				}

				return BridgePlayRequest.FromPlaylist(episodes.Select(x => x.Id!.Value), start, episodes[start].UserData?.PlaybackPositionTicks ?? 0, selection);

			default:
				return null;
		}
	}

	/// <summary>The item alone, looked up for its resume point (once): the page's copy can be older than its last playback.</summary>
	private static async Task<BridgePlayRequest> Alone(IJellyfinClient client, Guid id, BaseItemDto? fetched, PlaybackSelection? selection)
	{
		var item = fetched ?? await client.GetItem(id) ?? throw new MpvQueueException("The item could not be loaded from the server.");
		return BridgePlayRequest.FromPlaylist([id], 0, item.UserData?.PlaybackPositionTicks ?? 0, selection);
	}
}

/// <summary>
/// Nixie 1.13 (start): an item page's play. <see cref="First"/> goes to the player at once; <see cref="Rest"/>, when there is
/// one, is the rest of its queue, read beside it, for <c>set_queue</c> (<see cref="First"/> then says <c>queueFollows</c>).
/// </summary>
public sealed record MpvQueueStart(BridgePlayRequest First, Task<MpvQueueRest>? Rest);

/// <summary>
/// Nixie 1.13 (start): a play's whole queue, with its item at <see cref="Index"/>; the item alone when the rest couldn't be had,
/// <see cref="Problem"/> saying why (for the log: no titles).
/// </summary>
/// <param name="Unloaded">Nixie 1.14: the series' episodes couldn't be read (asked twice): Next says it couldn't load them.</param>
public sealed record MpvQueueRest(IReadOnlyList<string> ItemIds, int Index, string? Problem, bool Unloaded = false);
