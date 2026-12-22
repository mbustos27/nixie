namespace FluentFin.Core;

/// <summary>A rectangle on the screen in physical pixels (a window's outer rectangle, its invisible resize borders included).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
	public int Right => X + Width;

	public int Bottom => Y + Height;

	public bool IsEmpty => Width <= 0 || Height <= 0;

	/// <summary>The area this rectangle shares with <paramref name="other"/> (0 when they don't meet).</summary>
	public long Overlap(PixelRect other)
	{
		var w = Math.Min(Right, other.Right) - Math.Max(X, other.X);
		var h = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
		return w > 0 && h > 0 ? (long)w * h : 0;
	}

	public override string ToString() => $"{X},{Y} {Width}x{Height}";
}

/// <summary>A display as the window sees it: Windows' device name, its rectangle, its work area (less the taskbar) and its DPI.</summary>
public sealed record ScreenMonitor(string Device, PixelRect Bounds, PixelRect Work, int Dpi, bool Primary);

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M1): the main window as it was last seen in a window (never minimised or full screen): its
/// normal rectangle, whether it was maximised, and the monitor it was on (its device name, work area and DPI then). Kept in
/// the app's own settings under <see cref="WindowPlacementPolicy.SettingKey"/>.
/// </summary>
public sealed record SavedWindowPlacement
{
	public int X { get; init; }

	public int Y { get; init; }

	public int Width { get; init; }

	public int Height { get; init; }

	public bool Maximized { get; init; }

	public string Monitor { get; init; } = "";

	public int WorkX { get; init; }

	public int WorkY { get; init; }

	public int WorkWidth { get; init; }

	public int WorkHeight { get; init; }

	public int Dpi { get; init; }

	[System.Text.Json.Serialization.JsonIgnore]
	public PixelRect Normal => new(X, Y, Width, Height);

	[System.Text.Json.Serialization.JsonIgnore]
	public PixelRect Work => new(WorkX, WorkY, WorkWidth, WorkHeight);
}

/// <summary>Where the window opens: its normal rectangle, maximised on top of it or not, the monitor, and why (for the log).</summary>
public sealed record WindowOpening(PixelRect Normal, bool Maximized, string Monitor, string Why);

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M1 and W-m1): the rules for keeping the window's size, place, maximised state and monitor
/// across a restart, apart from the window so they can be tested. Nixie opened maximised on the main monitor at every start
/// (ActivationService's Maximize; WinUIEx's PersistenceId keeps nothing in an unpackaged app). Now:
/// <list type="bullet">
/// <item>the first start (nothing saved) is maximised on the main monitor, as before;</item>
/// <item>the window opens where it was, at its size, maximised when it was, on its monitor;</item>
/// <item>on a monitor whose place, size or scale changed, at the same place in its work area and the same size in view pixels;</item>
/// <item>when its monitor is gone, or its caption would be on no screen, on the main monitor inside its work area;</item>
/// <item>never minimised or full screen (the window as it was before either), and never bigger than its monitor's work area.</item>
/// </list>
/// </summary>
public static class WindowPlacementPolicy
{
	/// <summary>The settings key (the app's LocalSettings.json).</summary>
	public const string SettingKey = "WindowPlacement";

	/// <summary>
	/// The invisible resize border Windows keeps around a normal window, at 96 dpi: a window snapped to the left half starts 7 px
	/// left of the work area, a maximised one 8. A rectangle may stand out of the work area by this much and still be "inside".
	/// </summary>
	public const int Border96 = 8;

	/// <summary>The strip along the window's top that has to be on a screen for it to be dragged back (96 dpi).</summary>
	public const int Caption96 = 32;

	/// <summary>How much of that strip's width has to be on a screen (96 dpi), or all of it when the window is narrower.</summary>
	public const int MinVisible96 = 100;

	/// <summary>
	/// Where the window opens, from what was saved and the monitors now; null when nothing (usable) was saved: the first start,
	/// maximised on the main monitor.
	/// </summary>
	public static WindowOpening? Opening(SavedWindowPlacement? saved, IReadOnlyList<ScreenMonitor> monitors)
	{
		if (saved is null || saved.Normal.IsEmpty || monitors.Count == 0)
		{
			return null;
		}

		var primary = monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
		// its monitor: by Windows' name, else one with the very same work area (the same screen, numbered again)
		var same = monitors.FirstOrDefault(m => string.Equals(m.Device, saved.Monitor, StringComparison.OrdinalIgnoreCase))
			?? (saved.Work.IsEmpty ? null : monitors.FirstOrDefault(m => m.Work == saved.Work));
		var from = saved.Work.IsEmpty ? (same ?? primary).Work : saved.Work;

		if (same is not null)
		{
			var there = Onto(saved.Normal, from, saved.Dpi, same);
			if (CaptionOnScreen(there, monitors, same.Dpi))
			{
				var kept = Fits(there, same) ? there : Clamp(there, same);
				return new WindowOpening(kept, saved.Maximized, same.Device,
					kept == saved.Normal ? "as it was" : kept == there ? "as it was, on its monitor as it is now" : "as it was, made to fit its monitor");
			}
		}

		var main = Clamp(Onto(saved.Normal, from, saved.Dpi, primary), primary);
		return new WindowOpening(main, saved.Maximized, primary.Device, same is null ? "its monitor is gone: on the main one" : "its place is off screen: on the main monitor");
	}

	/// <summary>
	/// What is saved: the normal rectangle (the window's own, or the one it goes back to from maximised), on the monitor the window
	/// is on. A maximised window moved to another monitor (Win+Shift+arrow) may have its last normal rectangle on the first one:
	/// it goes onto this one, at the same place in its work area, so the window opens maximised where it was.
	/// </summary>
	public static SavedWindowPlacement Capture(PixelRect? normal, bool maximized, ScreenMonitor monitor, IReadOnlyList<ScreenMonitor> monitors)
	{
		var rect = normal is { IsEmpty: false } n ? n : DefaultNormal(monitor);
		if (maximized)
		{
			var on = monitors.Where(m => m.Bounds.Overlap(rect) > 0).OrderByDescending(m => m.Bounds.Overlap(rect)).FirstOrDefault();
			if (on is null || !string.Equals(on.Device, monitor.Device, StringComparison.OrdinalIgnoreCase))
			{
				rect = Clamp(Onto(rect, on?.Work ?? monitor.Work, on?.Dpi ?? monitor.Dpi, monitor), monitor);
			}
		}

		return new SavedWindowPlacement
		{
			X = rect.X,
			Y = rect.Y,
			Width = rect.Width,
			Height = rect.Height,
			Maximized = maximized,
			Monitor = monitor.Device,
			WorkX = monitor.Work.X,
			WorkY = monitor.Work.Y,
			WorkWidth = monitor.Work.Width,
			WorkHeight = monitor.Work.Height,
			Dpi = monitor.Dpi,
		};
	}

	/// <summary>A normal rectangle when none was ever seen (a window maximised from its first start): three quarters of the work area, centred.</summary>
	public static PixelRect DefaultNormal(ScreenMonitor monitor)
	{
		var w = monitor.Work.Width * 3 / 4;
		var h = monitor.Work.Height * 3 / 4;
		return new PixelRect(monitor.Work.X + (monitor.Work.Width - w) / 2, monitor.Work.Y + (monitor.Work.Height - h) / 2, w, h);
	}

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-m1): back from full screen, the window's rectangle when it isn't the one it had just before
	/// (null: nothing to do). The Windows App SDK's presenter puts a normal window back at its own rectangle, moved so its invisible
	/// borders are inside the work area: a window snapped to the left half (-7,0) came back at 0,0, and the bottom-right quarter 7 px
	/// up and left, over its neighbours. Only a normal window, back as a normal one, and only onto a monitor that is still there.
	/// </summary>
	public static PixelRect? AfterFullScreen(PixelRect before, bool wasMaximized, PixelRect now, bool nowNormal, bool beforeOnAMonitor) =>
		!wasMaximized && nowNormal && beforeOnAMonitor && !before.IsEmpty && before != now ? before : null;

	/// <summary>
	/// Nixie 1.21: a window's rectangle from before full screen or the mini player, on the monitors there are now: exactly it while its
	/// monitor (<paramref name="was"/>) is as it was, made to fit when that monitor's work area or scale changed, null when its title strip would be on no screen.
	/// </summary>
	public static PixelRect? OnMonitorsNow(PixelRect before, ScreenMonitor? was, IReadOnlyList<ScreenMonitor> monitors)
	{
		if (was is not null && monitors.FirstOrDefault(m => string.Equals(m.Device, was.Device, StringComparison.OrdinalIgnoreCase)) is { } now)
		{
			return now.Work == was.Work && now.Dpi == was.Dpi ? before : Clamp(Onto(before, was.Work, was.Dpi, now), now);
		}

		return CaptionOnScreen(before, monitors, was?.Dpi ?? 96) ? before : null;
	}

	/// <summary><paramref name="rect"/>, saved in <paramref name="from"/> (a work area at <paramref name="fromDpi"/>), at the same place in <paramref name="to"/>'s work area and the same size in view pixels.</summary>
	public static PixelRect Onto(PixelRect rect, PixelRect from, int fromDpi, ScreenMonitor to)
	{
		var ratio = fromDpi > 0 && to.Dpi > 0 ? to.Dpi / (double)fromDpi : 1;
		return new PixelRect(
			to.Work.X + (int)Math.Round((rect.X - from.X) * ratio),
			to.Work.Y + (int)Math.Round((rect.Y - from.Y) * ratio),
			(int)Math.Round(rect.Width * ratio),
			(int)Math.Round(rect.Height * ratio));
	}

	/// <summary>Whether the window's caption strip is on some screen: its top inside a work area, and enough of its width on it.</summary>
	public static bool CaptionOnScreen(PixelRect rect, IReadOnlyList<ScreenMonitor> monitors, int dpi)
	{
		var b = Scale(Border96, dpi);
		var caption = Scale(Caption96, dpi);
		var stripX = rect.X + b;
		var stripWidth = Math.Max(1, rect.Width - 2 * b);
		var need = Math.Min(Scale(MinVisible96, dpi), stripWidth);
		foreach (var m in monitors)
		{
			var w = m.Work;
			var across = Math.Min(stripX + stripWidth, w.Right) - Math.Max(stripX, w.X);
			if (rect.Y >= w.Y - b && rect.Y + caption <= w.Bottom && across >= need)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>Whether the window is no bigger than the monitor's work area (its invisible borders may stand out).</summary>
	public static bool Fits(PixelRect rect, ScreenMonitor monitor)
	{
		var b = Scale(Border96, monitor.Dpi);
		return rect.Width <= monitor.Work.Width + 2 * b && rect.Height <= monitor.Work.Height + b;
	}

	/// <summary>The rectangle made to fit inside the monitor's work area (its invisible borders may stand out), moved as little as it can be.</summary>
	public static PixelRect Clamp(PixelRect rect, ScreenMonitor monitor)
	{
		var b = Scale(Border96, monitor.Dpi);
		var work = monitor.Work;
		var w = Math.Min(rect.Width, work.Width + 2 * b);
		var h = Math.Min(rect.Height, work.Height + b);
		var x = Math.Clamp(rect.X, work.X - b, work.Right + b - w);
		var y = Math.Clamp(rect.Y, work.Y, Math.Max(work.Y, work.Bottom + b - h));
		return new PixelRect(x, y, w, h);
	}

	private static int Scale(int at96, int dpi) => dpi > 0 ? (int)Math.Round(at96 * dpi / 96.0) : at96;
}
