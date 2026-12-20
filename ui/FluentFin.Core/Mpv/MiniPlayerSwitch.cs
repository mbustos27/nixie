namespace FluentFin.Core.Mpv;

/// <summary>Why the mini player is left (every way out has a test).</summary>
public enum MiniExit
{
	/// <summary>The Restore button.</summary>
	Restore,

	/// <summary>The P key again.</summary>
	Key,

	/// <summary>A double click on the picture.</summary>
	DoubleClick,

	/// <summary>The Close button: playback stops (one Stopped, by the backend), then the window is put back.</summary>
	Close,

	/// <summary>The player page is left: Back, the end of the queue, a new Play of another page, sign-out.</summary>
	LeavePage,

	/// <summary>The window is closing.</summary>
	AppClosing,

	/// <summary>Full screen asked for: the mini player gives way to it.</summary>
	FullScreen,
}

/// <summary>
/// Nixie 1.18: the mini player's one switch, beside the full screen switch with the same rules: one change at a time, and the last
/// request wins (a P pressed twice quickly ends where the last press says, with no half state). It only decides; the window code
/// does the presenter change and tells <see cref="Settled"/> when the picture shows at the new size. Offered on the composition
/// path only (mpv's own child window cannot carry a Restore button: airspace) and only while a video plays.
/// </summary>
public sealed class MiniPlayerSwitch
{
	private bool _on;
	private bool _busy;
	private bool? _pending;

	/// <summary>The window is (or is becoming) the mini player.</summary>
	public bool IsOn => _on;

	/// <summary>A change is under way.</summary>
	public bool IsBusy => _busy;

	/// <summary>The "Mini player (P)" button and P offer the mode: composition path, something playing, a video shown.</summary>
	public static bool CanOffer(bool compositionPath, bool playing, bool videoShown) => compositionPath && playing && videoShown;

	/// <summary>
	/// Asks for the mode on (<paramref name="wanted"/>) or off. Returns what the window code should do now: start the change
	/// (true = into the mini player, false = back), or null when nothing is to be done now (already so, or a change is under way
	/// and this request waits as the last one).
	/// </summary>
	public bool? Request(bool wanted)
	{
		if (_busy)
		{
			_pending = wanted;
			return null;
		}

		if (wanted == _on)
		{
			return null;
		}

		_busy = true;
		return wanted;
	}

	/// <summary>A way out: always asks for off; null when it is not on or a change is under way (the exit then waits).</summary>
	public bool? Exit(MiniExit reason) => Request(false);

	/// <summary>
	/// The change finished (the picture shows at the new size). Returns the waiting request to run next (the last one made during
	/// the change), or null.
	/// </summary>
	public bool? Settled(bool enteredMini)
	{
		_on = enteredMini;
		_busy = false;
		var next = _pending;
		_pending = null;
		return next is { } n && n != _on ? Request(n) : null;
	}

	/// <summary>
	/// The window was put back at once (a forced way out: the page left, full screen, the window closing): it is off, nothing is
	/// under way and nothing waits. Without this, <see cref="IsOn"/> stayed true and the next P did nothing.
	/// </summary>
	public void Reset()
	{
		_on = false;
		_busy = false;
		_pending = null;
	}

	/// <summary>The change failed (the presenter refused, the window went away): the state is what it was, and nothing waits.</summary>
	public void Failed()
	{
		_busy = false;
		_pending = null;
	}
}
