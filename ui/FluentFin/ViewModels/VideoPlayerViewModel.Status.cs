using FluentFin.Core.Social.Sync;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.23 (friend status): while the player page is open, friend status knows something plays (<see cref="PlayingStatus"/>). It reports
/// nothing to the media server: the backend still is the one reporter (docs/BRIDGE.md §6). With the friend inbox off, or nobody picked to see
/// titles, nothing is read and nothing leaves this PC.
/// </summary>
public partial class VideoPlayerViewModel
{
	private PlayingStatus? _playingStatus;

	/// <summary>The app's friend status, or null where there is none (a test host).</summary>
	internal static Func<FriendPresence?> PresenceOf { get; set; } = () => FriendPresence.App;

	/// <summary>Called once the play was accepted, beside <see cref="StartWatch"/>.</summary>
	private void StartStatus()
	{
		_playingStatus?.Dispose();
		_playingStatus = MpvControls is { } controls && PresenceOf() is { } presence
			? new PlayingStatus(controls, presence, id => JellyfinClient.GetItem(id))
			: null;
	}

	/// <summary>The player page is left, every way out.</summary>
	private void StopStatus()
	{
		_playingStatus?.Dispose();
		_playingStatus = null;
	}
}
