using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15 (Seek and sleep): the "Still watching?" pause. <see cref="StillWatching"/> counts episodes that started by
/// themselves and the time with no press; when it is due the video pauses and a card asks "Still watching?" with
/// Keep watching (plays on; Esc or a gamepad's B does the same) and Stop (leaves the player, which reports where it was).
/// </summary>
public sealed partial class MpvControlsViewModel
{
	public const string StillWatchingQuestion = "Still watching?";

	public const string StillWatchingDetail = "Nixie paused because nothing was pressed for a while.";

	public const string StillWatchingKeepText = "Keep watching";

	public const string StillWatchingStopText = "Stop";

	private StillWatching? _still;

	/// <summary>Settings > Playback > "In the player" > Ask "Still watching?" (on by default). Off, the card never comes.</summary>
	public bool StillWatchingEnabled { get; set; } = true;

	/// <summary>The card is up and the video is paused under it.</summary>
	[ObservableProperty]
	public partial bool IsStillWatchingVisible { get; set; }

	/// <summary>The log's line for a "Still watching?" pause or answer ("[player] ..."); counts and times only.</summary>
	public Action<string>? StillWatchingLog { get; set; }

	private StillWatching Still => _still ??= new StillWatching(_now());

	/// <summary>A key, a click, a seek or a play or pause: the count and the clock start over. Mouse movement is not one.</summary>
	private void StillPress()
	{
		if (_still is null && !StillWatchingEnabled)
		{
			return;
		}

		Still.Press(_now());
	}

	private void StillItemStarted(bool another, bool isEpisode)
	{
		if (StillWatchingEnabled && Still.ItemStarted(_now(), another, isEpisode))
		{
			AskStillWatching("episodes");
		}
	}

	private void StillPosition()
	{
		if (StillWatchingEnabled && !IsPaused && Still.Due(_now()))
		{
			AskStillWatching("time");
		}
	}

	private void AskStillWatching(string why)
	{
		StillWatchingLog?.Invoke($"Still watching? asked after {why} with no press");
		IsStillWatchingVisible = true;
		NotifyActivity();
		if (!IsPaused)
		{
			_ = SetPaused(true, PlayPauseSource.StillWatching);
		}
	}

	/// <summary>Keep watching (the card's button, Esc, a gamepad's B): plays on and starts the count over.</summary>
	public Task KeepWatching()
	{
		if (!IsStillWatchingVisible)
		{
			return Task.CompletedTask;
		}

		IsStillWatchingVisible = false;
		StillPress();
		StillWatchingLog?.Invoke("Still watching? answered: keep watching");
		return SetPaused(false, PlayPauseSource.StillWatching);
	}

	/// <summary>Stop: leaves the player the way Back does (the page reports where the video was).</summary>
	public void StopWatching()
	{
		if (!IsStillWatchingVisible)
		{
			return;
		}

		IsStillWatchingVisible = false;
		StillWatchingLog?.Invoke("Still watching? answered: stop");
		GoBack?.Invoke();
	}
}
