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

	/// <summary>Nixie 1.15: the "Still watching?" card paused it, or Keep watching played it.</summary>
	StillWatching,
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
		PlayPauseSource.StillWatching => "Still watching?",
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
/// Nixie 1.12.4 (hotfix, after its review): the clock the time between two presses is read on. The pointer's own time
/// (<c>PointerPoint.Timestamp</c>, microseconds by the docs) is when each press was made, so clicks that waited while the UI
/// thread was busy keep their real gap. The app's clock (a Stopwatch reading as each press is handled) takes over when the
/// pointer's time can't be right: 0, going back, or far from the app's gap (milliseconds read as microseconds look a
/// thousand times shorter, and a shorter gap would make a second click out of a separate one, so the app's wins then).
/// </summary>
public static class PressClock
{
	public const string Pointer = "the pointer's clock";
	public const string AppZero = "the app's clock: the pointer's time was 0";
	public const string AppBackwards = "the app's clock: the pointer's time went back";
	public const string AppFar = "the app's clock: the pointer's time was far from it";

	/// <summary>A pointer gap under half the app's and this much shorter is not the pointer's real gap (50 ms).</summary>
	public const long ShorterByMicroseconds = 50_000;

	/// <summary>
	/// A pointer gap this much longer than the app's is not real either (3 s): longer is how queued clicks look (the first
	/// waited for a busy UI thread, the second came at once), never by more than the longest stall.
	/// </summary>
	public const long LongerByMicroseconds = 3_000_000;

	/// <summary>The gap between two presses in microseconds, and the clock it was read on.</summary>
	public static (long GapMicroseconds, string Clock) Gap(ulong pointerBefore, ulong pointerNow, long appBefore, long appNow)
	{
		var app = Math.Max(0, appNow - appBefore);
		if (pointerBefore == 0 || pointerNow == 0)
		{
			return (app, AppZero);
		}

		if (pointerNow < pointerBefore)
		{
			return (app, AppBackwards);
		}

		var gap = pointerNow - pointerBefore;
		if (gap > (ulong)(app + LongerByMicroseconds))
		{
			return (app, AppFar);
		}

		var pointer = (long)gap;
		return pointer < app / 2 && app - pointer > ShorterByMicroseconds ? (app, AppFar) : (pointer, Pointer);
	}
}

/// <summary>Nixie 1.12.5: what pressed on the player (a double tap's box is not a double click's: <see cref="DoublePressBox"/>).</summary>
public enum PressDevice
{
	Mouse,
	Touch,
	Pen,
}

/// <summary>
/// Nixie 1.12.5 (1.12.4's review, Minor): the box, in pixels, around a first press that a second one must land in to make a double
/// click or a double tap. The mouse's is the system's double-click rectangle (<c>SM_CXDOUBLECLK</c> by <c>SM_CYDOUBLECLK</c>, 4 by 4
/// pixels by default). Neither Win32 nor WinUI gives a double tap's: <c>GetSystemMetrics</c> has the mouse's only, and WinUI's
/// UISettings a double-click time and no box. A finger or a pen comes down a few pixels from where it came down before, so a tap's
/// box is one touch target, the smallest Windows' touch guidance asks for (40 by 40 effective pixels, about 7.5 mm), at the
/// window's scale, and never smaller than the mouse's. The double-click time is the same for all.
/// </summary>
public static class DoublePressBox
{
	/// <summary>The touch target's side in effective pixels (DIPs at 100 %).</summary>
	public const double TouchTarget = 40;

	/// <summary>The box for <paramref name="device"/>: the mouse's rectangle, or a touch target at <paramref name="scale"/>.</summary>
	public static (double Width, double Height) For(PressDevice device, double mouseWidth, double mouseHeight, double scale)
	{
		if (device == PressDevice.Mouse)
		{
			return (mouseWidth, mouseHeight);
		}

		var target = TouchTarget * (scale > 0 ? scale : 1);
		return (Math.Max(mouseWidth, target), Math.Max(mouseHeight, target));
	}
}

/// <summary>
/// Nixie 1.12.4 (hotfix): the presses of the pointer on the player, by Windows' own rule for a double click: a press within the
/// double-click time of the one before and inside the double-click rectangle around it is that double click's second press;
/// the press after a second press starts again. The time between them is read on <see cref="PressClock"/>'s choice. UI
/// thread only.
/// </summary>
public sealed class PointerPresses
{
	private bool _any;
	private double _x;
	private double _y;
	private ulong _pointerAt;
	private long _appAt;
	private bool _wasSecond;

	/// <summary>The latest press (1, 2, ...; 0 before any).</summary>
	public long Id { get; private set; }

	/// <summary>The press the latest one is the second press of (a double click); 0 when it is a press of its own.</summary>
	public long Doubles { get; private set; }

	/// <summary>The time from the press before to the latest one (for the log), and the clock it was read on.</summary>
	public TimeSpan Gap { get; private set; }

	/// <inheritdoc cref="Gap"/>
	public string Clock { get; private set; } = PressClock.Pointer;

	/// <summary>
	/// A press at (<paramref name="x"/>, <paramref name="y"/>): <paramref name="pointerMicroseconds"/> is the pointer's own time,
	/// <paramref name="appMicroseconds"/> the app's clock as it is handled; the rectangle is <paramref name="width"/> by
	/// <paramref name="height"/> around the first press, in the same units as the point. Returns its id.
	/// </summary>
	public long Press(double x, double y, ulong pointerMicroseconds, long appMicroseconds, TimeSpan doubleClickTime, double width, double height)
	{
		var second = false;
		if (_any)
		{
			var (gap, clock) = PressClock.Gap(_pointerAt, pointerMicroseconds, _appAt, appMicroseconds);
			Gap = TimeSpan.FromTicks(gap * 10);
			Clock = clock;
			second = !_wasSecond
				&& gap <= Math.Max(0, doubleClickTime.Ticks / 10)
				&& Math.Abs(x - _x) <= width / 2
				&& Math.Abs(y - _y) <= height / 2;
		}

		Doubles = second ? Id : 0;
		Id++;
		_any = true;
		_x = x;
		_y = y;
		_pointerAt = pointerMicroseconds;
		_appAt = appMicroseconds;
		_wasSecond = second;
		return Id;
	}
}
