namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15 (Seek and sleep): "Still watching?". When the next episode starts by itself after
/// <see cref="MaxEpisodes"/> episodes with no press, or the viewer has not pressed anything for <see cref="MaxHours"/>
/// hours, playback pauses and asks, so a viewer who fell asleep doesn't leave the server (and the PC) streaming all night.
/// A press is a key, a click, a seek or a play or pause (<see cref="Press"/>); mouse movement is not one. Pure logic
/// with the clock handed in; MpvControlsViewModel owns one per player page. The switch is Settings > Playback >
/// "In the player" (<see cref="Settings.PlayerHabits.StillWatching"/>); off, nothing here ever asks.
/// </summary>
public sealed class StillWatching
{
	/// <summary>Episodes that may start by themselves with no press before Nixie asks (Netflix asks after the same).</summary>
	public const int MaxEpisodes = 3;

	/// <summary>Hours of playing with no press before Nixie asks.</summary>
	public const double MaxHours = 2.5;

	public static TimeSpan MaxTime { get; } = TimeSpan.FromHours(MaxHours);

	private DateTimeOffset _lastPress;
	private int _unattended;
	private bool _hasItem;
	private bool _pressedSinceItem;
	private bool _asked;

	public StillWatching(DateTimeOffset now) => _lastPress = now;

	/// <summary>Whether the prompt is up now (until <see cref="Press"/>).</summary>
	public bool Asking => _asked;

	/// <summary>The viewer pressed something: the count and the clock start over, and the prompt, if up, is answered.</summary>
	public void Press(DateTimeOffset now)
	{
		_lastPress = now;
		_unattended = 0;
		_pressedSinceItem = true;
		_asked = false;
	}

	/// <summary>
	/// An item started. <paramref name="another"/>: it is a different item from the last one; <paramref name="isEpisode"/>: a
	/// film or a clip is not counted (it is its own sitting). Returns true when playback should pause and ask.
	/// </summary>
	public bool ItemStarted(DateTimeOffset now, bool another, bool isEpisode)
	{
		if (!another)
		{
			return false;
		}

		var byItself = _hasItem && !_pressedSinceItem;
		_hasItem = true;
		_pressedSinceItem = false;
		if (!isEpisode)
		{
			// a film starting by itself in a queue is the viewer's own queue; it ends the run of episodes
			_unattended = 0;
			return Due(now);
		}

		if (byItself)
		{
			_unattended++;
		}

		return Due(now);
	}

	/// <summary>Checked while playing (each position): true once, when the time without a press runs out.</summary>
	public bool Due(DateTimeOffset now)
	{
		if (_asked)
		{
			return false;
		}

		if (_unattended >= MaxEpisodes || now - _lastPress >= MaxTime)
		{
			_asked = true;
			return true;
		}

		return false;
	}
}
