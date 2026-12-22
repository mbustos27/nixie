using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.WhatsNew;

/// <summary>What plays on another of the user's devices, and where Continue here starts it.</summary>
/// <param name="Device">"Living room TV"; the app's name when the device has none, else "Another device".</param>
/// <param name="Position">Where it is, never past the end; null when the server doesn't say, which is not the start.</param>
/// <param name="Progress">0 to 100 for the bar; null without a length or a position.</param>
/// <param name="CanContinue">Continue here is offered: a film, an episode or a video, not live TV or music.</param>
public sealed record OtherDevicePlay(string Key, string Device, string App, BaseItemDto Item, bool Paused, TimeSpan? Position, double? Progress, bool CanContinue)
{
	/// <summary>"Playing at 12:34", "Paused at 1:02:03"; without a position "Playing" or "Paused".</summary>
	public string Status => $"{(Paused ? "Paused" : "Playing")}{(Position is { } at && at > TimeSpan.Zero ? $" at {ItemLabels.FormatPosition(at)}" : "")}";
}

/// <summary>
/// Nixie 1.17 (Silo, what's new: On your other devices): the server's sessions as one row per device, the user's own only. Pure:
/// each new list from the server is put through it whole. Jellyfin's sessions are its input today; Silo's join once their shape
/// is known, as the same type.
/// </summary>
public static class OtherDevices
{
	/// <summary>A session not heard from for this long has ended without saying so (the 16 minutes GetActiveSessions asks for).</summary>
	public static readonly TimeSpan Stale = TimeSpan.FromSeconds(960);

	/// <param name="sessions">What the server lists; other users' sessions may be in it (they are left out).</param>
	/// <param name="me">The signed-in user; nothing is shown without one.</param>
	/// <param name="thisDevice">This copy's device id (<see cref="SessionInfo.DeviceId"/>); nothing is shown without one, as this PC's own play would be.</param>
	public static IReadOnlyList<OtherDevicePlay> Of(IEnumerable<SessionInfoDto> sessions, Guid me, string? thisDevice, DateTimeOffset now)
	{
		ArgumentNullException.ThrowIfNull(sessions);
		if (me == Guid.Empty || string.IsNullOrEmpty(thisDevice))
		{
			return [];
		}

		return [.. sessions
			.Where(x => x is { NowPlayingItem.Id: not null } && x.UserId == me && !string.Equals(x.DeviceId, thisDevice, StringComparison.Ordinal))
			.Select(x => (Session: x, Key: KeyOf(x), Heard: Heard(x)))
			// a time that isn't there is not a reason to hide a play; a server clock ahead of this PC's isn't either
			.Where(x => x.Key.Length > 0 && (x.Heard is not { } at || now - at <= Stale))
			// a device that reconnected can be listed twice: the session heard from last is the one that plays
			.GroupBy(x => x.Key, StringComparer.Ordinal)
			.Select(x => x.OrderByDescending(y => y.Heard ?? DateTimeOffset.MinValue).ThenBy(y => y.Session.Id, StringComparer.Ordinal).First())
			// by name and not by time: every report changes the time, and the rows would keep trading places
			.Select(x => Row(x.Key, x.Session))
			.OrderBy(x => x.Paused).ThenBy(x => x.Device, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Key, StringComparer.Ordinal)];
	}

	private static string KeyOf(SessionInfoDto session) => session.DeviceId is { Length: > 0 } device ? device : session.Id ?? "";

	private static DateTimeOffset? Heard(SessionInfoDto session) =>
		session.LastPlaybackCheckIn is { } played && (session.LastActivityDate is not { } active || played > active) ? played : session.LastActivityDate;

	private static OtherDevicePlay Row(string key, SessionInfoDto session)
	{
		var item = session.NowPlayingItem!;
		var app = session.Client?.Trim() ?? "";
		var name = session.DeviceName?.Trim() is { Length: > 0 } device ? device : app.Length > 0 ? app : "Another device";
		var length = Math.Max(0, item.RunTimeTicks ?? 0);
		long? ticks = session.PlayState?.PositionTicks is { } said ? Math.Clamp(said, 0, length > 0 ? length : long.MaxValue) : null;
		return new(key, name, app, item, session.PlayState?.IsPaused == true, ticks is { } at ? TimeSpan.FromTicks(at) : null,
			length > 0 ? 100.0 * ticks / length : null, ShuffleOrder.CanQueue(item));
	}
}
