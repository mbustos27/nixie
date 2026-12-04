using System.Collections.Concurrent;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S5): a built-in player's time and the item's, on a Silo plan. Silo starts a built-in player's stream at the resume
/// point, and a remux starts it at the keyframe before: the stream's 0 is then the item's <c>timeline_offset_seconds</c> (v3 §5). The player
/// seeks in its own time (the item's position less the offset) and reports in it (<see cref="SiloClient"/> adds the offset back). The offset
/// is kept by the play session's id (<see cref="Contracts.Services.MediaResponse.PlaybackSessionId"/>), noted when the stream is handed out
/// and forgotten at its stop; any other session (a Jellyfin server's) has none and nothing changes.
/// </summary>
public static class SiloPlayerTime
{
	private static readonly ConcurrentDictionary<string, double> s_offsets = new(StringComparer.Ordinal);

	/// <summary>The play session's offset (the item's position of the stream's 0), in seconds; 0 for one that isn't a Silo plan's.</summary>
	public static double OffsetOf(string? playSessionId) => playSessionId is not null && s_offsets.TryGetValue(playSessionId, out var offset) ? offset : 0;

	/// <summary>
	/// Where a player seeks for the item's position <paramref name="start"/> (null: no seek): the stream's own time. With no offset (a
	/// Jellyfin server's session, or a plan from the file's start) it is <paramref name="start"/> to the tick, never rounded through seconds.
	/// </summary>
	public static TimeSpan? PlayerPosition(string? playSessionId, TimeSpan? start)
	{
		if (start is not { } at)
		{
			return null;
		}

		var offset = OffsetOf(playSessionId);
		if (offset <= 0)
		{
			return at;
		}

		var player = at - TimeSpan.FromTicks((long)Math.Round(offset * TimeSpan.TicksPerSecond));
		return player > TimeSpan.Zero ? player : TimeSpan.Zero;
	}

	internal static void Note(string playSessionId, double offset)
	{
		if (double.IsFinite(offset) && offset > 0)
		{
			s_offsets[playSessionId] = offset;
		}
		else
		{
			s_offsets.TryRemove(playSessionId, out _);
		}
	}

	internal static void Forget(string playSessionId) => s_offsets.TryRemove(playSessionId, out _);
}
