using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Mpv;

/// <summary>Settings > Playback > "Mini player size": what the mini player opens at.</summary>
public enum MiniSizeChoice
{
	/// <summary>The size it was left at (the default).</summary>
	RememberLast,
	Small,
	Medium,
	Large,
}

/// <summary>One monitor's mini player place: the window's anchor corner in epx from the same corner of the work area (<see cref="MiniPlayerGeometry.PlaceEpx"/>; never pixels: the monitor's scale may change). The size is not here: it is one size (<see cref="SavedMiniPlayer.LastWidthEpx"/>).</summary>
public sealed record MiniPlaceEntry
{
	public string Monitor { get; init; } = "";

	public bool HasPlace { get; init; }

	public double XEpx { get; init; }

	public double YEpx { get; init; }

	/// <summary>The corner the place is of: the right one, the bottom one (neither: the top left).</summary>
	public bool AnchorRight { get; init; }

	public bool AnchorBottom { get; init; }
}

/// <summary>What is kept (one setting): the place on every monitor it was used on, the one last width, and the last width that was not a preset.</summary>
public sealed record SavedMiniPlayer
{
	public string LastMonitor { get; init; } = "";

	public double LastWidthEpx { get; init; }

	/// <summary>The last size that was none of the presets (0: none): the fourth stop of the size key.</summary>
	public double CustomWidthEpx { get; init; }

	public List<MiniPlaceEntry> Entries { get; init; } = [];
}

/// <summary>
/// Nixie 1.21: which size the mini player is, and the only things that may change it. The size is the picture's width in epx, kept
/// per monitor; pausing, a new video (another aspect), Back to full and P again, a restart, Still watching?, Watch together, a theme
/// switch, standby, a DPI change and a re-fit all leave it alone (they only read it: <see cref="WidthEpx"/>). It changes only by what
/// the user does: dragging an edge, the size key or button, Ctrl and the wheel, or Settings. A monitor that cannot hold it shows it
/// smaller without forgetting it (<see cref="MiniPlayerGeometry.EffectiveWidth"/>). Pure; the page reads and keeps it.
/// </summary>
public sealed class MiniPlayerSizeModel
{
	public const string PlaceKey = "MiniPlayerPlace";

	public const string ChoiceKey = "MiniPlayerSize";

	private double? _session;

	public MiniPlayerSizeModel(SavedMiniPlayer? saved, MiniSizeChoice choice)
	{
		Saved = saved ?? new SavedMiniPlayer();
		Choice = choice;
	}

	public MiniSizeChoice Choice { get; private set; }

	public SavedMiniPlayer Saved { get; private set; }

	/// <summary>The kept state changed since <see cref="Saved"/> was last written.</summary>
	public bool Dirty { get; set; }

	/// <summary>The presets, smallest first.</summary>
	public static IReadOnlyList<double> Presets { get; } = [MiniPlayerGeometry.SmallWidth, MiniPlayerGeometry.DefaultWidth, MiniPlayerGeometry.LargeWidth];

	public static double WidthOf(MiniSizeChoice choice) => choice switch
	{
		MiniSizeChoice.Small => MiniPlayerGeometry.SmallWidth,
		MiniSizeChoice.Large => MiniPlayerGeometry.LargeWidth,
		_ => MiniPlayerGeometry.DefaultWidth,
	};

	/// <summary>The width (epx) the mini player is: the user's choice in this run, else Settings' (or the one last width for "Remember last"). The same on every monitor.</summary>
	public double WidthEpx()
	{
		if (_session is { } s)
		{
			return s;
		}

		if (Choice != MiniSizeChoice.RememberLast)
		{
			return WidthOf(Choice);
		}

		return Saved.LastWidthEpx > 0 ? Saved.LastWidthEpx : MiniPlayerGeometry.DefaultWidth;
	}

	/// <summary>The corner kept for this monitor, when the window was ever put on it.</summary>
	public (double X, double Y)? PlaceEpx(string monitor) => EntryOf(monitor) is { HasPlace: true } e ? (e.XEpx, e.YEpx) : null;

	/// <summary>The corner the place kept for this monitor is of.</summary>
	public MiniAnchor AnchorAt(string monitor) => EntryOf(monitor) is { HasPlace: true } e ? new MiniAnchor(e.AnchorRight, e.AnchorBottom) : default;

	/// <summary>The monitor it opens on: the one it was last put on, while that is connected; else the one the big window is on.</summary>
	public string MonitorFor(string current, IEnumerable<string> connected) =>
		Saved.LastMonitor.Length > 0 && connected.Contains(Saved.LastMonitor, StringComparer.OrdinalIgnoreCase) ? Saved.LastMonitor : current;

	/// <summary>Settings' choice changed: it is the size from now on, over what the user did in this run.</summary>
	public void SetChoice(MiniSizeChoice choice)
	{
		Choice = choice;
		_session = null;
	}

	/// <summary>The user made it this wide (a drag, the size key, the wheel): the size from now on, on every monitor.</summary>
	public void UserSized(double widthEpx)
	{
		if (!double.IsFinite(widthEpx) || widthEpx <= 0)
		{
			return;
		}

		_session = widthEpx;
		var custom = Presets.Any(p => Math.Abs(p - widthEpx) < 1) ? Saved.CustomWidthEpx : widthEpx;
		Saved = Saved with { LastWidthEpx = widthEpx, CustomWidthEpx = custom };
		Dirty = true;
	}

	/// <summary>The user put the window here (a drop): its corner on this monitor.</summary>
	public void UserMoved(string monitor, double xEpx, double yEpx, MiniAnchor anchor = default)
	{
		if (!double.IsFinite(xEpx) || !double.IsFinite(yEpx))
		{
			return;
		}

		Update(monitor, e => e with { HasPlace = true, XEpx = xEpx, YEpx = yEpx, AnchorRight = anchor.Right, AnchorBottom = anchor.Bottom }, saved => saved with { LastMonitor = monitor });
	}

	/// <summary>
	/// The size key: the next stop after <paramref name="currentEpx"/>: Small, Medium, Large, then the last custom size, then Small. A
	/// stop that looks the same as the one it is at on this monitor (<paramref name="pixelsOf"/>: the pixels a width comes to here,
	/// clamped) is passed over, so a press always changes what is seen; when none differs, nothing changes.
	/// </summary>
	public double Next(double currentEpx, Func<double, int> pixelsOf)
	{
		var stops = new List<double>(Presets);
		if (Saved.CustomWidthEpx > 0 && !Presets.Any(p => Math.Abs(p - Saved.CustomWidthEpx) < 1))
		{
			stops.Add(Saved.CustomWidthEpx);
		}

		var at = stops.FindIndex(s => Math.Abs(s - currentEpx) < 1);
		if (at < 0)
		{
			// a size that is none of the stops (a drag, the wheel): the next stop above it, or the first
			at = stops.FindLastIndex(s => s < currentEpx);
		}

		var here = pixelsOf(currentEpx);
		for (var i = 1; i <= stops.Count; i++)
		{
			var stop = stops[(at + i + stops.Count) % stops.Count];
			if (pixelsOf(stop) != here)
			{
				return stop;
			}
		}

		return currentEpx;
	}

	private MiniPlaceEntry? EntryOf(string monitor) => Saved.Entries.FirstOrDefault(e => e.Monitor == monitor);

	private void Update(string monitor, Func<MiniPlaceEntry, MiniPlaceEntry> entry, Func<SavedMiniPlayer, SavedMiniPlayer> saved)
	{
		var entries = Saved.Entries.ToList();
		var at = entries.FindIndex(e => e.Monitor == monitor);
		var updated = entry(at >= 0 ? entries[at] : new MiniPlaceEntry { Monitor = monitor });
		if (at >= 0)
		{
			entries[at] = updated;
		}
		else
		{
			entries.Add(updated);
		}

		Saved = saved(Saved with { Entries = entries });
		Dirty = true;
	}

	/// <summary>Reads the kept state; a file that does not parse (hand edited) reads as nothing kept.</summary>
	public static SavedMiniPlayer? Read(ILocalSettingsService? settings)
	{
		try
		{
			return settings?.ReadSettingRaw(PlaceKey)?.Deserialize<SavedMiniPlayer>() is { } saved ? Sane(saved) : null;
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
		{
			return null;
		}
	}

	public static MiniSizeChoice ReadChoice(ILocalSettingsService? settings) =>
		Enum.TryParse<MiniSizeChoice>(settings?.ReadSetting(ChoiceKey, nameof(MiniSizeChoice.RememberLast)), ignoreCase: true, out var c) && Enum.IsDefined(c) ? c : MiniSizeChoice.RememberLast;

	public static void SaveChoice(ILocalSettingsService settings, MiniSizeChoice choice) => settings.SaveSetting(ChoiceKey, choice.ToString());

	public void Save(ILocalSettingsService settings)
	{
		settings.SaveSetting(PlaceKey, Saved);
		Dirty = false;
	}

	/// <summary>A hand-edited file's nonsense (NaN, negative, a null list) never reaches the window.</summary>
	private static SavedMiniPlayer Sane(SavedMiniPlayer saved)
	{
		static bool Good(double v) => double.IsFinite(v) && v > 0 && v < 20000;
		var entries = (saved.Entries ?? [])
			.Where(e => e is not null && !string.IsNullOrEmpty(e.Monitor))
			.Select(e => e with
			{
				HasPlace = e.HasPlace && double.IsFinite(e.XEpx) && double.IsFinite(e.YEpx) && Math.Abs(e.XEpx) < 100000 && Math.Abs(e.YEpx) < 100000,
			})
			.ToList();
		return saved with
		{
			Entries = entries,
			LastWidthEpx = Good(saved.LastWidthEpx) ? saved.LastWidthEpx : 0,
			CustomWidthEpx = Good(saved.CustomWidthEpx) ? saved.CustomWidthEpx : 0,
			LastMonitor = saved.LastMonitor ?? "",
		};
	}
}

/// <summary>Settings > Playback > Mini player size: the one card (plain words, kept on this PC).</summary>
public sealed class MiniPlayerSizeSettingViewModel(ILocalSettingsService settings) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
	public string Header => "Mini player size";

	public string Description => "How big the mini player opens. \"Remember last\", the default, opens it the way you left it. Drag its edge, press T or use Ctrl and the mouse wheel to change it while it's open.";

	public IReadOnlyList<MiniSizeOption> Choices { get; } =
	[
		new(MiniSizeChoice.RememberLast, "Remember last"),
		new(MiniSizeChoice.Small, "Small"),
		new(MiniSizeChoice.Medium, "Medium"),
		new(MiniSizeChoice.Large, "Large"),
	];

	/// <summary>Raised after a choice is saved: the open mini player (if any) takes it at once.</summary>
	public static event Action<MiniSizeChoice>? ChoiceChanged;

	public MiniSizeOption Selected
	{
		get => Choices.First(c => c.Choice == MiniPlayerSizeModel.ReadChoice(settings));
		set
		{
			if (value is null || value.Choice == MiniPlayerSizeModel.ReadChoice(settings))
			{
				return;
			}

			MiniPlayerSizeModel.SaveChoice(settings, value.Choice);
			OnPropertyChanged();
			ChoiceChanged?.Invoke(value.Choice);
		}
	}
}

/// <summary>One choice of Mini player size.</summary>
public sealed record MiniSizeOption(MiniSizeChoice Choice, string Label)
{
	public override string ToString() => Label;
}

/// <summary>What the mini bar shows at a width: the pieces drop out in a fixed order, never clip.</summary>
public readonly record struct MiniBarLayout(bool ShowSeek, bool ShowTime)
{
	/// <summary>The time's column is never wider than this (the XAML's MaxWidth; a longer text is trimmed, never pushes the buttons out).</summary>
	public const int TimeMaxWidth = 112;

	/// <summary>The seek slider keeps at least this much beside the time (the guard of the 440 rule).</summary>
	public const int SeekLeastWithTime = 96;

	/// <summary>The bar's fixed parts: four 44 px buttons, 8 px of padding each side, 6 px between the six columns.</summary>
	public const int FixedParts = 4 * 44 + 16 + 5 * 6;

	/// <summary>At and over 300 epx the seek slider has room beside the four buttons; at and over 440 the time as well. Buttons are always all four.</summary>
	public static MiniBarLayout For(double clientWidthEpx) => new(clientWidthEpx >= 300, clientWidthEpx >= 440);

	/// <summary>What the seek slider is left at a width, the time shown or not (never negative: the layout can't give less than nothing).</summary>
	public static double SeekWidth(double clientWidthEpx) =>
		Math.Max(0, clientWidthEpx - FixedParts - (For(clientWidthEpx).ShowTime ? TimeMaxWidth : 0));
}

/// <summary>Writes a change a moment after the last one (a burst of wheel notches or drag drops is one write), and at once on <see cref="Flush"/> (leaving, closing). Pure: the page gives it a timer.</summary>
public sealed class WriteBehind(Action write, Action<TimeSpan> restart, Action stop)
{
	public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

	private bool _pending;

	public int Writes { get; private set; }

	/// <summary>Something changed: the write waits for a quiet <see cref="Delay"/>.</summary>
	public void Changed()
	{
		_pending = true;
		restart(Delay);
	}

	/// <summary>The timer fired.</summary>
	public void TimerFired() => Flush();

	/// <summary>Writes now if anything changed since the last write.</summary>
	public void Flush()
	{
		stop();
		if (!_pending)
		{
			return;
		}

		_pending = false;
		Writes++;
		write();
	}
}

/// <summary>What a window message that was not the user's (Windows' snap, Win+Arrow, minimize, a late display settle, "remember window locations") makes the mini player do: fit it back to the kept size, never change the size.</summary>
public static class MiniConverge
{
	/// <summary>The rectangle to put the window at, or null to leave it (minimized, or already the kept size within a pixel or two).</summary>
	public static PixelRect? Target(PixelRect now, bool minimized, PixelRect work, double scale, double aspect, double keptWidthEpx, int gapWidth, int gapHeight, FrameInset inset = default)
	{
		if (minimized)
		{
			return null;
		}

		var px = MiniPlayerGeometry.EffectiveWidth(keptWidthEpx, work, scale, aspect);
		var (w, h) = MiniPlayerGeometry.WindowSize(px, gapWidth, gapHeight, aspect);
		if (Math.Abs(now.Width - w) <= 2 && Math.Abs(now.Height - h) <= 2)
		{
			return null;
		}

		return MiniPlayerGeometry.Resized(now, w, h, work, inset);
	}
}

/// <summary>Timings of a drag, in milliseconds (the harness's scripted drag logs them): how steady the frames were.</summary>
public static class ResizeTimings
{
	/// <summary>The intervals between consecutive marks (ms).</summary>
	public static IReadOnlyList<double> Intervals(IReadOnlyList<double> marksMs) =>
		[.. marksMs.Zip(marksMs.Skip(1), (a, b) => b - a)];

	/// <summary>The value at the given percentile (nearest rank), 0 for none.</summary>
	public static double Percentile(IReadOnlyList<double> values, double percentile)
	{
		if (values.Count == 0)
		{
			return 0;
		}

		var sorted = values.OrderBy(v => v).ToList();
		var rank = (int)Math.Ceiling(Math.Clamp(percentile, 0, 100) * sorted.Count / 100.0);
		return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
	}
}
