using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.25.3 (Nixie TV 1.5.6's <c>SiloWatched</c>): how long a play was watched and the positions it gave Silo. Watched is time spent
/// playing between two of the player's reports, never more than the title moved on, so a jump forward or a stalled stream adds nothing of
/// its own. The positions tell a spot this PC left from one another device did.
/// </summary>
internal sealed class SiloWatched
{
	/// <summary>The players report every 20 s at most while playing: a longer gap was no playing (the PC asleep).</summary>
	private const double MostBetween = 45;

	private readonly Lock _lock = new();
	private readonly HashSet<long> _places = [];
	private double _seconds;

	public double Seconds
	{
		get
		{
			lock (_lock)
			{
				return _seconds;
			}
		}
	}

	/// <summary>The player was playing from <paramref name="from"/> to <paramref name="to"/> (the title's seconds) for <paramref name="elapsed"/>.</summary>
	public void Played(double from, double to, TimeSpan elapsed)
	{
		var spent = Math.Clamp(elapsed.TotalSeconds, 0, MostBetween);
		lock (_lock)
		{
			_seconds += to < from ? spent : Math.Min(spent, to - from);
		}
	}

	/// <summary>A sample sent to Silo. The start of the title is no one's: a removed or finished title is at 0 too.</summary>
	public void Sent(double position)
	{
		if (position >= SiloShortPlay.AtStart)
		{
			lock (_lock)
			{
				_places.Add(Tenths(position));
			}
		}
	}

	public bool Left(double position)
	{
		lock (_lock)
		{
			return _places.Contains(Tenths(position));
		}
	}

	/// <summary>The play of this title before this one: its places, and (<paramref name="goesOn"/>: its session ended midway) the time watched in it.</summary>
	public void Follows(SiloWatched before, bool goesOn)
	{
		long[] places;
		double seconds;
		lock (before._lock)
		{
			places = [.. before._places];
			seconds = before._seconds;
		}

		lock (_lock)
		{
			_places.UnionWith(places);
			_seconds += goesOn ? seconds : 0;
		}
	}

	private static long Tenths(double seconds) => (long)Math.Round(seconds * 10, MidpointRounding.AwayFromZero);
}

/// <summary>Where a play ended (<paramref name="Position"/>, the title's seconds), when it began and ended, and what it gave Silo.</summary>
internal sealed record SiloPlayedTo(string ContentId, double Position, DateTimeOffset Began, DateTimeOffset Ended, SiloWatched Watched);

/// <summary>
/// Nixie 1.25.3 (Nixie TV 1.5.6's rule, <c>SiloShortPlay.kt</c>: both apps decide alike): a short play keeps its place. Silo drops a spot
/// under its own share of the title (a setting Nixie can't read), and the stop's answer doesn't say so; the profile's progress does. So
/// after a stop Silo is asked what it holds, and the place is written only when that is nothing, or a spot from before this play (or from
/// earlier in it). The write is <c>sync/progress</c> with no length, which skips the limit, dated at the play's end and not forced: Silo
/// keeps whatever is newer (another device's spot, a removal, a watched mark), and a watched title stays watched.
/// </summary>
internal static class SiloShortPlay
{
	/// <summary>At least this many seconds watched, or the place is left to Silo.</summary>
	public const double WatchedLeast = 30;

	/// <summary>A spot before this is the title's start.</summary>
	public const double AtStart = 1;

	private const double Same = 1;
	private const double NearEnd = 0.9;
	private const double FirstHalf = 0.5;
	private const int ReadMost = 50;
	private static readonly TimeSpan Again = TimeSpan.FromSeconds(3);
	private static readonly TimeSpan AgainMost = TimeSpan.FromSeconds(30);

	/// <summary>Why a play that ended at <paramref name="position"/> needs no look at Silo; null when it does. <paramref name="watch"/> is the item's <c>watch/{id}</c>.</summary>
	public static string? NotNeeded(double position, double watched, JsonElement watch, string fileId)
	{
		if (Text(watch, "type") is not ("movie" or "episode"))
		{
			return "no film or episode";
		}

		if (watched < WatchedLeast)
		{
			return string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(watched):0} s watched");
		}

		if (position < AtStart)
		{
			return "at the start";
		}

		var versions = watch.TryGetProperty("versions", out var all) && all.ValueKind == JsonValueKind.Array ? all.EnumerateArray().ToList() : [];
		var version = versions.FirstOrDefault(x => SiloTrackMap.Text(x, "file_id") == fileId);
		if (version.ValueKind != JsonValueKind.Object)
		{
			version = versions.FirstOrDefault();
		}

		if (version.ValueKind != JsonValueKind.Object)
		{
			return null;
		}

		var length = Number(version, "duration_seconds") is > 0 and var seconds ? seconds : (double?)null;
		if (CreditsOf(version, length) is { } credits && position >= credits)
		{
			return "in the credits";
		}

		return position >= length * NearEnd ? "near the end" : null;
	}

	// where the credits begin: the earliest Silo says, past the half of the title
	private static double? CreditsOf(JsonElement version, double? length)
	{
		List<double?> starts = [];
		if (version.TryGetProperty("marker_segments", out var markers) && markers.ValueKind == JsonValueKind.Array)
		{
			starts.AddRange(markers.EnumerateArray().Where(x => Text(x, "kind") == SiloMarkers.Credits).Select(x => Number(x, "start_seconds")));
		}

		if (version.TryGetProperty("credits", out var credits))
		{
			starts.Add(Number(credits, "start_seconds"));
		}

		return starts.Where(x => x is not null && (length is null || x > length * FirstHalf)).Min();
	}

	private static string? Text(JsonElement of, string name) =>
		of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

	private static IEnumerable<JsonElement> Items(JsonElement root) =>
		root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray() : [];

	internal static double? Number(JsonElement of, string name) =>
		of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

	/// <summary>
	/// Looks at what Silo holds and writes the place when it is needed, once more after a failure (<paramref name="pausing"/>: the wait before
	/// that begins). True: written. Never throws.
	/// </summary>
	public static async Task<bool> KeepAsync(ISiloTransport silo, SiloPlayedTo end, Func<TimeSpan, CancellationToken, Task> delay, ILogger logger, Action pausing)
	{
		for (var again = false; ; again = true)
		{
			try
			{
				return await KeepOnceAsync(silo, end, logger).ConfigureAwait(false); // the second time asked anew: a spot, a removal or a mark made meanwhile stays
			}
			catch (Exception failed)
			{
				if (again)
				{
					logger.LogWarning("[silo] the place: couldn't be kept, tried twice ({Error})", Said(failed));
					return false;
				}

				var wait = (failed as SiloException)?.RetryAfter is { } asked ? TimeSpan.FromTicks(Math.Clamp(asked.Ticks, 0, AgainMost.Ticks)) : Again;
				pausing();
				await delay(wait, CancellationToken.None).ConfigureAwait(false);
			}
		}
	}

	private static async Task<bool> KeepOnceAsync(ISiloTransport silo, SiloPlayedTo end, ILogger logger)
	{
		var held = await HeldAsync(silo, end.ContentId).ConfigureAwait(false);
		if (held is { } spot)
		{
			var during = spot.At >= end.Began;
			var leave = Math.Abs(spot.Position - end.Position) < Same ? during ? "kept by Silo" : "not needed, held already"
				: during && !end.Watched.Left(spot.Position) ? "not needed, Silo has something newer"
				: null;
			if (leave is not null)
			{
				logger.LogInformation("[silo] the place: {What}", leave);
				return false;
			}
		}

		await WriteAsync(silo, end).ConfigureAwait(false);
		try
		{
			// Silo answers "success" for a place it dropped too: only a read tells
			var kept = await HeldAsync(silo, end.ContentId).ConfigureAwait(false) is { } now && Math.Abs(now.Position - end.Position) < Same;
			logger.LogInformation("[silo] the place: {What}", kept ? "written by Nixie" : "sent by Nixie, and Silo didn't keep it");
			return kept;
		}
		catch (Exception failed)
		{
			logger.LogInformation("[silo] the place: written by Nixie, not read back ({Error})", Said(failed));
			return true;
		}
	}

	// newest change first: what changed during the play is among the first; an older spot further down is an older spot
	private static async Task<(double Position, DateTimeOffset? At)?> HeldAsync(ISiloTransport silo, string contentId)
	{
		using var page = await silo.SendAsync(HttpMethod.Get, $"/api/v2/progress?limit={ReadMost}", null).ConfigureAwait(false);
		foreach (var entry in Items(page.RootElement))
		{
			if (Text(entry, "media_item_id") == contentId)
			{
				return (Number(entry, "position_seconds") ?? 0,
					DateTimeOffset.TryParse(Text(entry, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null);
			}
		}

		return null;
	}

	private static async Task WriteAsync(ISiloTransport silo, SiloPlayedTo end)
	{
		var body = new
		{
			items = new[]
			{
				new
				{
					media_item_id = end.ContentId,
					position_ms = (long)Math.Round(end.Position * 1000),
					duration_ms = 0L, // with the length given, Silo's limit drops it again
					updated_at = SiloClient.Instant(end.Ended),
				},
			},
		};
		using var answer = await silo.SendAsync(HttpMethod.Post, "/api/v2/sync/progress", body).ConfigureAwait(false);
		var result = Items(answer.RootElement).FirstOrDefault();
		if (Text(result, "status") != "success")
		{
			throw new SiloException(SiloFailure.Other, 0, code: "not_taken");
		}
	}

	private static string Said(Exception failed) => failed is SiloException silo ? $"{silo.Status}, {silo.Code ?? silo.Failure.ToString()}" : failed.GetType().Name;
}
