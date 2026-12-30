using System.Globalization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.23 (one-click invites): the title the host picked, by the ids every server shares and nothing else: no name, no server, no path. A film is
/// its own ids; an episode is its show's ids with the season and episode number (and its own ids, for the party's "same title" check). It travels
/// inside the invite, which only the invited friend can open. Text: <c>m;tmdb:603,imdb:tt0133093</c> or <c>e;tvdb:123;tmdb:1396;2;5</c>.
/// </summary>
public sealed record WatchTitleRef(bool IsEpisode, string? Key, string? SeriesKey = null, int? Season = null, int? Episode = null)
{
	private const string None = "-";

	public string ToText() => IsEpisode
		? string.Create(CultureInfo.InvariantCulture, $"e;{Key ?? None};{SeriesKey ?? None};{Season?.ToString(CultureInfo.InvariantCulture) ?? None};{Episode?.ToString(CultureInfo.InvariantCulture) ?? None}")
		: $"m;{Key}";

	/// <summary>Null for anything that isn't one: it is read as a stranger's text, like everything else in an invite.</summary>
	public static WatchTitleRef? TryParse(string? text)
	{
		if (text is not { Length: > 2 and <= WatchInvite.MaxTitle })
		{
			return null;
		}

		var part = text.Split(';');
		if (part is ["m", var film] && Ids(film) is not null)
		{
			return new(false, film);
		}

		if (part is ["e", var own, var show, var season, var episode])
		{
			var (key, series) = (Ids(own) is null ? null : own, Ids(show) is null ? null : show);
			int? s = int.TryParse(season, NumberStyles.None, CultureInfo.InvariantCulture, out var sn) && sn is >= 0 and <= 9999 ? sn : null;
			int? e = int.TryParse(episode, NumberStyles.None, CultureInfo.InvariantCulture, out var en) && en is >= 0 and <= 99999 ? en : null;
			return key is null && series is null ? null : new(true, key, series, s, e);
		}

		return null;
	}

	/// <summary>The ids of a key ("tmdb:603,imdb:tt0133093"); null when it has none Nixie knows.</summary>
	public static OutsideRef? Ids(string? key)
	{
		if (key is not { Length: > 0 and <= LinkWire.MaxTitle })
		{
			return null;
		}

		string? tmdb = null, imdb = null, tvdb = null;
		foreach (var one in key.Split(',', StringSplitOptions.RemoveEmptyEntries))
		{
			var at = one.IndexOf(':', StringComparison.Ordinal);
			if (at <= 0 || one[(at + 1)..] is not { Length: > 0 and <= 20 } id || !id.All(char.IsAsciiLetterOrDigit))
			{
				return null;
			}

			switch (one[..at])
			{
				case "tmdb": tmdb = id; break;
				case "imdb": imdb = id; break;
				case "tvdb": tvdb = id; break;
				default: return null;
			}
		}

		return tmdb is null && imdb is null && tvdb is null ? null : new OutsideRef(tmdb, imdb, tvdb);
	}

	/// <summary>
	/// After 1.23.11: the same film, or the same episode: one id of its own in common, or its show's with the season and the number. A film and an episode
	/// can carry the same number, so the kind must match. Many episodes of a Silo server have no id of their own.
	/// </summary>
	public bool IsSame(WatchTitleRef? other) => other is not null && IsEpisode == other.IsEpisode
		&& (WatchTogetherSession.SameTitle(Key, other.Key)
			|| (IsEpisode && Season is not null && Episode is not null && Season == other.Season && Episode == other.Episode && WatchTogetherSession.SameTitle(SeriesKey, other.SeriesKey)));

	/// <summary>The title of a film or an episode; null for anything else, and for one with no shared ids. An episode's show is read with <paramref name="read"/>.</summary>
	public static async Task<WatchTitleRef?> OfAsync(BaseItemDto? dto, Func<Guid, Task<BaseItemDto?>> read)
	{
		var key = WatchTogetherSession.KeyOf(dto);
		if (dto?.Type == BaseItemDto_Type.Movie)
		{
			return key is null ? null : new(false, key);
		}

		if (dto?.Type != BaseItemDto_Type.Episode)
		{
			return null;
		}

		string? series = null;
		try
		{
			series = dto.SeriesId is { } id ? WatchTogetherSession.KeyOf(await read(id).ConfigureAwait(false)) : null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// the show couldn't be read: the episode's own ids still say which title it is
		}

		return key is null && series is null ? null : new(true, key, series, dto.ParentIndexNumber, dto.IndexNumber);
	}
}

/// <summary>
/// What the friend's library has for an invite's title: the film, or the show (and which episode of it). From <see cref="IWatchTitles.LookAsync"/>, for
/// playing, <paramref name="Item"/> is the episode itself.
/// </summary>
public sealed record FoundTitle(BaseItemDto Item, int? Season = null, int? Episode = null)
{
	/// <summary>From <see cref="IWatchTitles.LookAsync"/>, for an episode: its show's episodes with a file, in order. They are read once for each start.</summary>
	public IReadOnlyList<Guid> Queue { get; init; } = [];
}

/// <summary>How a look for a title to play went.</summary>
public enum TitleLookup
{
	Found,

	/// <summary>Not in this library, or not shown to this profile: a screen never says which.</summary>
	NotHere,

	/// <summary>The show is here, the episode isn't.</summary>
	NoEpisode,

	/// <summary>It came with no id to look for.</summary>
	NoIds,

	/// <summary>The library's titles aren't read yet: worth another look.</summary>
	NotRead,

	/// <summary>The server didn't answer: worth another look.</summary>
	NoAnswer,

	/// <summary>Signed in through Silo's Jellyfin address only, where the profile's age limit can't be read: nothing is looked for until the person signs in to Silo too.</summary>
	NeedsSilo,
}

/// <summary>Looks an invite's title up in this PC's library, and opens it.</summary>
public interface IWatchTitles
{
	/// <summary>Null when this library doesn't have it, or doesn't show it to the profile that is signed in. Never throws.</summary>
	Task<FoundTitle?> FindAsync(WatchTitleRef title, CancellationToken cancellationToken = default);

	Task OpenAsync(FoundTitle found);

	/// <summary>As <see cref="OpenAsync(FoundTitle)"/>, but nothing opens once <paramref name="still"/> says no: the server may take seconds to answer.</summary>
	Task OpenAsync(FoundTitle found, Func<bool> still) => still() ? OpenAsync(found) : Task.CompletedTask;

	/// <summary>After 1.23.11: the title to play, an episode as itself; else why not. Never throws but for the cancel.</summary>
	async Task<(FoundTitle? Found, TitleLookup Why)> LookAsync(WatchTitleRef title, CancellationToken cancellationToken = default) =>
		await FindAsync(title, cancellationToken).ConfigureAwait(false) is { } found ? (found, TitleLookup.Found) : (null, TitleLookup.NotHere);

	/// <summary>For the log: the step of the last <see cref="LookAsync"/> that gave no answer, and the kind of error; empty when it had one. Never a title or a name.</summary>
	string NoAnswerFrom => "";
}

/// <summary>
/// The app's <see cref="IWatchTitles"/>. Found in the library index already in memory (no library read), and held to the age limit by the same check as a
/// friend's suggestion (<see cref="SuggestionNames"/>): a title this profile may not see counts as not found, and is never named.
/// </summary>
public sealed class WatchTitles(SuggestionNames names, LibraryIndex index, IJellyfinClient client, Action<BaseItemDto> open) : IWatchTitles
{
	/// <summary>How long the season's episodes may take before the show's own page opens instead.</summary>
	internal TimeSpan EpisodeWait { get; init; } = TimeSpan.FromSeconds(5);

	public async Task<FoundTitle?> FindAsync(WatchTitleRef title, CancellationToken cancellationToken = default) => (await SeekAsync(title, cancellationToken).ConfigureAwait(false)).Found;

	private volatile string _noAnswerFrom = "";

	public string NoAnswerFrom => _noAnswerFrom;

	private (FoundTitle?, TitleLookup) Unanswered(string step, Exception? error = null)
	{
		_noAnswerFrom = error is null ? step : $"{step}, {NameCheck.KindOf(error)}";
		return (null, TitleLookup.NoAnswer);
	}

	/// <summary>The film, or the episode's show; and the check, when nothing found means only that it couldn't be told.</summary>
	private async Task<(FoundTitle? Found, NameCheck? NoAnswer)> SeekAsync(WatchTitleRef title, CancellationToken cancellationToken)
	{
		try
		{
			if (WatchTitleRef.Ids(title.IsEpisode ? title.SeriesKey : title.Key) is not { } ids)
			{
				return default;
			}

			var wanted = new PackTitle(title.IsEpisode ? PackTitle.Show : PackTitle.Movie, "", null, ids.Tmdb, ids.Imdb, ids.Tvdb);
			var check = await names.CheckAsync([wanted], cancellationToken, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
			if ((!check.Open && check.Names?.ContainsKey(wanted) != true) || await index.SavedAsync().ConfigureAwait(false) is not { } snapshot
				|| new OutsideMatcher(snapshot).Match(wanted.ToRef()) is not { } entry)
			{
				return (null, check.NoAnswer ? check : null);
			}

			return (title.IsEpisode ? new(entry.ToDto(), title.Season, title.Episode) : new(entry.ToDto()), null);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return (null, NameCheck.Unanswered("saved titles", ex));
		}
	}

	/// <summary>How long the show's episodes may take when one is to be played: nothing opens instead.</summary>
	internal TimeSpan PlayWait { get; init; } = TimeSpan.FromSeconds(20);

	public async Task<(FoundTitle? Found, TitleLookup Why)> LookAsync(WatchTitleRef title, CancellationToken cancellationToken = default)
	{
		if (WatchTitleRef.Ids(title.IsEpisode ? title.SeriesKey : title.Key) is null)
		{
			return (null, TitleLookup.NoIds);
		}

		_noAnswerFrom = "";
		var step = "saved titles";
		try
		{
			var (sought, unanswered) = await SeekAsync(title, cancellationToken).ConfigureAwait(false);
			if (sought is not { } found)
			{
				if (unanswered?.NeedsSilo == true)
				{
					_noAnswerFrom = unanswered.Step;
					return (null, TitleLookup.NeedsSilo); // before the titles: reading them would not help
				}

				return await index.SavedAsync().ConfigureAwait(false) is null ? (null, TitleLookup.NotRead)
					: unanswered is not null ? Unanswered(unanswered.Step) : (null, TitleLookup.NotHere);
			}

			step = "the title itself";

			// the saved titles can be older than the server's: one that has gone since, or isn't shown to this profile now, is not here, and is not named
			if (found.Item.Id is not { } saved || await client.GetItemsByIds([saved], cancellationToken).WaitAsync(PlayWait, cancellationToken).ConfigureAwait(false) is not { } now)
			{
				return Unanswered(step);
			}

			if (now.FirstOrDefault(x => x.Id == saved) is not { } item)
			{
				return (null, TitleLookup.NotHere);
			}

			if (SiloTitleCheckOf.Of(client) is { } silo) // there the read above is the library index's own answer
			{
				switch (await silo.IsThereAsync(saved, cancellationToken).WaitAsync(PlayWait, cancellationToken).ConfigureAwait(false))
				{
					case false:
						return (null, TitleLookup.NotHere);
					case null:
						return Unanswered(step);
				}
			}

			if (!title.IsEpisode)
			{
				return (new(item), TitleLookup.Found);
			}

			if (title is not { Season: { } season, Episode: { } number } || found.Item.Id is not { } show)
			{
				return (null, TitleLookup.NoEpisode);
			}

			step = "the show's episodes";
			var all = await client.GetSeriesEpisodes(show).WaitAsync(PlayWait, cancellationToken).ConfigureAwait(false);
			return all?.Items is not { } episodes ? Unanswered(step)
				: ToPlay(episodes, season, number) is { } episode ? (new(episode, season, number) { Queue = [.. episodes.Where(IsThere).Select(e => e.Id!.Value)] }, TitleLookup.Found)
				: all.TotalRecordCount > episodes.Count ? Unanswered("a season's episodes") : (null, TitleLookup.NoEpisode); // more than came: it may be in a season that didn't
		}
		catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
		{
			// whatever the server or the network did
			return Unanswered(step, ex);
		}
	}

	private static bool IsThere(BaseItemDto episode) => episode.Id is not null && episode.LocationType != BaseItemDto_LocationType.Virtual;

	/// <summary>
	/// The episode's file: one the server only lists as missing has none, and a file of two episodes is listed under its first number.
	/// </summary>
	private static BaseItemDto? ToPlay(IReadOnlyList<BaseItemDto> episodes, int season, int number)
	{
		List<BaseItemDto> there = [.. episodes.Where(e => e.ParentIndexNumber == season && IsThere(e))];
		return there.FirstOrDefault(e => e.IndexNumber == number) ?? there.FirstOrDefault(e => e.IndexNumber < number && e.IndexNumberEnd >= number);
	}

	public Task OpenAsync(FoundTitle found) => OpenAsync(found, () => true);

	public async Task OpenAsync(FoundTitle found, Func<bool> still)
	{
		var item = found.Item;
		if (found is { Season: { } season, Episode: { } number } && item.Id is { } show)
		{
			try
			{
				var all = await client.GetSeriesEpisodes(show).WaitAsync(EpisodeWait).ConfigureAwait(true);
				item = all?.Items?.FirstOrDefault(e => e.ParentIndexNumber == season && e.IndexNumber == number) ?? item;
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				// the show's page has the episode
			}
		}

		if (still())
		{
			open(item);
		}
	}
}
