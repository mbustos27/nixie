using System.Globalization;
using System.Text.Json;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.12 review (Minor): one entry of Silo's ratings list as read: the title's content id, its score (1-10), and when it was set.</summary>
public sealed record SiloRatingEntry(string ContentId, int Rating, DateTimeOffset? RatedAt)
{
	/// <summary>A <c>RatingEntry</c> of <c>GET /api/v2/ratings</c>; null for one that isn't the contract's (no id, a score outside 1-10).</summary>
	public static SiloRatingEntry? Of(JsonElement e)
	{
		if (e.ValueKind != JsonValueKind.Object
			|| !e.TryGetProperty("item_id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } contentId
			|| !e.TryGetProperty("rating", out var score) || score.ValueKind != JsonValueKind.Number || !score.TryGetInt32(out var value) || value is < 1 or > 10)
		{
			return null;
		}

		var at = e.TryGetProperty("rated_at", out var when) && when.ValueKind == JsonValueKind.String
			&& DateTimeOffset.TryParse(when.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
			? parsed
			: (DateTimeOffset?)null;
		return new SiloRatingEntry(contentId, value, at);
	}
}

/// <summary>
/// Nixie 1.12 review (Minor): a profile's ratings list as one read gave it, newest first; <see cref="Whole"/> is false when it ran past what is
/// read at once (<see cref="SiloClient.RatingsPagesMost"/> pages).
/// </summary>
public sealed record SiloRatingsList(IReadOnlyList<SiloRatingEntry> Items, bool Whole, DateTimeOffset ReadAt);

/// <summary>
/// Nixie 1.12 review (Minor): <c>GET /api/v2/ratings</c> was read twice on the day's first start: by the Journal at sign-in (up to 25 pages)
/// and by the library index's day read. Now a profile's list is read once a local day and shared by both: the first to need it reads it (the
/// other, asking meanwhile, waits for that read) and it is kept in memory for the day, by the profile's key (<see cref="HomeCache.FileKey"/>).
/// Nixie's own changes (<see cref="Rated"/>, each sent at once) are laid over the list kept, so a later use never takes them back; a change
/// made while a read is under way keeps that read from being kept. A read that fails, or that a profile switch cut across, is not kept.
/// The Diary's Sync reads again (<c>fresh</c>), and what it reads is kept.
/// </summary>
public sealed class SiloRatingsDay(TimeProvider? time = null)
{
	private readonly TimeProvider _time = time ?? TimeProvider.System;
	private readonly Lock _lock = new();
	private readonly Dictionary<string, SiloRatingsList> _kept = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Task<SiloRatingsList?>> _reading = new(StringComparer.Ordinal);
	private readonly HashSet<string> _changedWhileRead = new(StringComparer.Ordinal);

	/// <summary>Now, by this list's clock (a read's <see cref="SiloRatingsList.ReadAt"/>).</summary>
	public DateTimeOffset Now => _time.GetUtcNow();

	private DateOnly LocalDay(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone).DateTime);

	/// <summary>The profile's list read on this local day (with Nixie's own changes since), or null: none read today in this run.</summary>
	public SiloRatingsList? Today(string key)
	{
		lock (_lock)
		{
			return TodayLocked(key);
		}
	}

	private SiloRatingsList? TodayLocked(string key)
	{
		if (_kept.TryGetValue(key, out var kept) && LocalDay(kept.ReadAt) == LocalDay(_time.GetUtcNow()))
		{
			return kept;
		}

		_kept.Remove(key);
		return null;
	}

	/// <summary>
	/// The profile's list: today's when one was read (no request); else the read under way (the Journal's or the index's), waited for; else
	/// <paramref name="read"/>'s, kept for the day while <paramref name="stillSame"/> (the profile still the one signed in). With
	/// <paramref name="fresh"/> a read is made whatever is kept. Null when the read failed (nothing kept; one waiting then reads itself).
	/// </summary>
	public async Task<SiloRatingsList?> GetAsync(string key, Func<CancellationToken, Task<SiloRatingsList?>> read, bool fresh, Func<bool>? stillSame, CancellationToken cancellationToken)
	{
		Task<SiloRatingsList?>? running;
		TaskCompletionSource<SiloRatingsList?>? mine = null;
		lock (_lock)
		{
			if (!fresh && TodayLocked(key) is { } kept)
			{
				return kept;
			}

			if (!_reading.TryGetValue(key, out running))
			{
				mine = Begin(key);
			}
		}

		if (running is not null)
		{
			// another's read of the same list, begun before this asked: its list (a fresh read waits for it too: it is as new)
			try
			{
				if (await running.WaitAsync(cancellationToken).ConfigureAwait(false) is { } theirs)
				{
					return theirs;
				}
			}
			catch (Exception) when (!cancellationToken.IsCancellationRequested)
			{
				// it failed: this one reads
			}

			lock (_lock)
			{
				mine = Begin(key);
			}
		}

		var own = mine!;
		SiloRatingsList? list = null;
		try
		{
			list = await read(cancellationToken).ConfigureAwait(false);
			return list;
		}
		finally
		{
			var same = list is not null && stillSame?.Invoke() != false;
			lock (_lock)
			{
				if (_reading.TryGetValue(key, out var reading) && reading == own.Task)
				{
					_reading.Remove(key);
				}

				if (!_changedWhileRead.Remove(key) && same)
				{
					_kept[key] = list!;
				}
			}

			own.TrySetResult(list);
		}
	}

	// (under the lock) this caller's read, the one others wait for
	private TaskCompletionSource<SiloRatingsList?> Begin(string key)
	{
		var mine = new TaskCompletionSource<SiloRatingsList?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_reading[key] = mine.Task;
		_changedWhileRead.Remove(key);
		return mine;
	}

	/// <summary>
	/// Nixie's own change, which Silo took (1-10 set, 0 cleared): laid over the list kept today, newest first, so a later use never takes it back
	/// (the Journal would put Silo's older score back over the user's). A change while the list is being read keeps that read from being kept.
	/// </summary>
	public void Rated(string key, string contentId, int rating)
	{
		lock (_lock)
		{
			if (_reading.ContainsKey(key))
			{
				_changedWhileRead.Add(key);
			}

			if (TodayLocked(key) is not { } kept)
			{
				return;
			}

			var items = kept.Items.Where(x => !string.Equals(x.ContentId, contentId, StringComparison.Ordinal)).ToList();
			if (rating is >= 1 and <= 10)
			{
				items.Insert(0, new SiloRatingEntry(contentId, rating, _time.GetUtcNow()));
			}

			_kept[key] = kept with { Items = items };
		}
	}
}
