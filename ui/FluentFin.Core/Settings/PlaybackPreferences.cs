namespace FluentFin.Core.Settings;

/// <summary>
/// fluentfin-mpv: Settings > Playback as FluentFin's own players apply it (docs/research/ux-review.md T1). The MPV player
/// does not use these yet: the bridge carries no player settings (docs/BRIDGE.md v1).
/// </summary>
public static class PlaybackPreferences
{
	/// <summary>
	/// The volume after one wheel notch or arrow key (<paramref name="direction"/>: its sign). <paramref name="step"/> is in
	/// percent of the player's scale, which runs from 0 to <paramref name="full"/> (1 for Windows' player, 100 for the others).
	/// </summary>
	public static double StepVolume(double volume, double direction, int step, double full = 100) =>
		direction == 0 ? volume : Math.Clamp(volume + Math.Sign(direction) * Math.Clamp(step, 1, 20) * full / 100, 0, full);

	/// <summary>
	/// Whether the next item starts by itself at the end of one: the server's per-user "auto-play next episode", which
	/// jellyfin-web honours too. Unknown (no session, an old server) = yes, as before.
	/// </summary>
	public static bool PlaysNextItem() => SessionInfo.CurrentUser?.Configuration?.EnableNextEpisodeAutoPlay != false;

	/// <summary>
	/// 1.12.3 play: the profile's Subtitles mode by its name (Jellyfin's <c>SubtitleMode</c>: "Default", "Smart", ...), sent
	/// with each mpv <c>play</c> so a kept subtitles choice holds only under the mode it was made under (docs/BRIDGE.md §4,
	/// "Kept track choices"). Null when not known (no session, an old server).
	/// </summary>
	public static string? SubtitleModeName() => SessionInfo.CurrentUser?.Configuration?.SubtitleMode?.ToString();
}
