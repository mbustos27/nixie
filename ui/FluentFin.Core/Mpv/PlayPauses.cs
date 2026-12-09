namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.12.4 (hotfix): what asked for a play or pause, for the log's line per play or pause ("[player] pause asked by
/// video click"). Never a title or a server's name.
/// </summary>
public enum PlayPauseSource
{
	Key,
	Gamepad,
	Button,
	VideoClick,
	VideoDoubleClick,
	Remote,
}

public static class PlayPauses
{
	/// <summary>The log's word for <paramref name="source"/>.</summary>
	public static string Word(PlayPauseSource source) => source switch
	{
		PlayPauseSource.Key => "key",
		PlayPauseSource.Gamepad => "gamepad",
		PlayPauseSource.Button => "button",
		PlayPauseSource.VideoClick => "video click",
		PlayPauseSource.VideoDoubleClick => "video double click",
		PlayPauseSource.Remote => "remote",
		_ => "something else",
	};

	/// <summary>The log line's text for a play or pause asked for: "pause asked by key".</summary>
	public static string Asked(bool paused, PlayPauseSource source) => $"{(paused ? "pause" : "play")} asked by {Word(source)}";

	/// <summary>A gamepad's key (Windows' VK_GAMEPAD_A 0xC3 to VK_GAMEPAD_RIGHT_THUMBSTICK_LEFT 0xDA): WinUI hands A on as Space.</summary>
	public static bool IsGamepadKey(int virtualKey) => virtualKey is >= 0xC3 and <= 0xDA;

	/// <summary>
	/// The state a remote's play or pause command asks for (true: paused): <paramref name="pausedNow"/> is the backend's last
	/// state for a toggle; null for any other command, or a toggle whose state before is not known.
	/// </summary>
	public static bool? RemoteAsks(string command, bool? pausedNow) => command switch
	{
		Bridge.Commands.Pause => true,
		Bridge.Commands.Unpause => false,
		Bridge.Commands.TogglePause => pausedNow is { } paused ? !paused : null,
		_ => null,
	};
}

/// <summary>
/// Nixie 1.12.4 (hotfix): the presses of the pointer on the player, by Windows' own rule for a double click: a press within the
/// double-click time of the one before and inside the double-click rectangle around it is that double click's second press;
/// the press after a second press starts again. Times are the input's own (the pointer's timestamp, in microseconds), so
/// clicks that waited while the UI thread was busy are still judged by when they were made. UI thread only.
/// </summary>
public sealed class PointerPresses
{
	private bool _any;
	private double _x;
	private double _y;
	private ulong _at;
	private bool _wasSecond;

	/// <summary>The latest press (1, 2, ...; 0 before any).</summary>
	public long Id { get; private set; }

	/// <summary>The press the latest one is the second press of (a double click); 0 when it is a press of its own.</summary>
	public long Doubles { get; private set; }

	/// <summary>
	/// A press at (<paramref name="x"/>, <paramref name="y"/>) at <paramref name="timestampMicroseconds"/>; the rectangle is
	/// <paramref name="width"/> by <paramref name="height"/> around the first press, in the same units as the point. Returns its id.
	/// </summary>
	public long Press(double x, double y, ulong timestampMicroseconds, TimeSpan doubleClickTime, double width, double height)
	{
		var second = _any && !_wasSecond
			&& timestampMicroseconds >= _at
			&& timestampMicroseconds - _at <= (ulong)Math.Max(0, doubleClickTime.Ticks / 10)
			&& Math.Abs(x - _x) <= width / 2
			&& Math.Abs(y - _y) <= height / 2;
		Doubles = second ? Id : 0;
		Id++;
		_any = true;
		_x = x;
		_y = y;
		_at = timestampMicroseconds;
		_wasSecond = second;
		return Id;
	}
}
