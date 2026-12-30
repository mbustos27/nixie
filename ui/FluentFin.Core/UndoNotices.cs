using System.Runtime.CompilerServices;

namespace FluentFin.Core;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): the notices on screen now, newest last, in one stack: Home's (each theme's, after a
/// removal or a hide) and the window's (UndoToast: a watchlist change, a season marked, a reset). Before, each had its own Ctrl+Z: Home's
/// page-level one won over the window's, so with both up Ctrl+Z undid the older hide, and both were drawn in the same spot at the bottom.
/// <list type="bullet">
/// <item><b>Keys:</b> the newest notice that has an Undo owns Ctrl+Z and the gamepad's X (<see cref="IsUndoKey"/>, <see cref="Newest"/>);
/// the window's key handler asks here, before any page's. 1.12.2 (F2): X, not Y, which is search now (Microsoft's gamepad design).</item>
/// <item><b>The way in:</b> D-pad Down (or Down) from the bottom row goes onto the newest Undo (<see cref="Enter"/>), and Up, B or Esc from
/// the notice goes back to where it came from (<see cref="CameFrom"/>).</item>
/// <item><b>Places:</b> the oldest notice sits at the bottom; each newer one above the ones under it (<see cref="BottomOf"/>), so two are
/// never drawn over each other.</item>
/// </list>
/// Pure (no WinUI): each notice gives its own Undo and its own way to take the keyboard; the window's one instance is <see cref="Shared"/>.
/// </summary>
public sealed class UndoNotices
{
	/// <summary>The window's.</summary>
	public static UndoNotices Shared { get; } = new();

	/// <summary>The gap under the lowest notice, as each notice had it (32 px above the window's bottom edge).</summary>
	public const double Base = 32;

	/// <summary>The gap between two notices, one above the other.</summary>
	public const double Gap = 12;

	/// <summary>Win32 virtual-key codes (the values of Windows.System.VirtualKey).</summary>
	public static class Keys
	{
		public const int Z = 0x5A, GamepadX = 0xC5, GamepadB = 0xC4, Escape = 0x1B, Up = 0x26, GamepadDPadUp = 0xCB;

		/// <summary>The gamepad's Y: search since 1.12.2 (F2), never Undo (it was until then).</summary>
		public const int GamepadY = 0xC6;
	}

	/// <summary>One notice on screen.</summary>
	public sealed class Entry
	{
		internal Entry(object owner, long order)
		{
			Owner = owner;
			Order = order;
		}

		/// <summary>Who shows it (a Home page, the window's notice): one entry each.</summary>
		public object Owner { get; }

		/// <summary>Its Undo; null for a notice with words only (a refusal), which owns no key.</summary>
		public Func<Task>? Undo { get; internal set; }

		/// <summary>Puts the keyboard on its Undo; false when it couldn't.</summary>
		public Func<bool>? Focus { get; internal set; }

		/// <summary>How tall it is drawn (0 until it is measured).</summary>
		public double Height { get; internal set; }

		/// <summary>
		/// Nixie 1.14.1 (BH-1141-m1): drawn on screen. One that isn't (Home's notice with its kind off) owns Ctrl+Z and X as the newest,
		/// but takes no place (<see cref="BottomOf"/>) and no keyboard (<see cref="Enter"/>).
		/// </summary>
		public bool Drawn { get; internal set; } = true;

		/// <summary>Nixie 1.23: a notice with buttons but no Undo (a friend's watch invite: Join, Not now): D-pad Down reaches it (<see cref="Enter"/>); Ctrl+Z and X are never its.</summary>
		public bool Reachable { get; internal set; }

		internal long Order { get; set; }
	}

	private readonly object _lock = new();
	private readonly List<Entry> _shown = [];

	// when each notice was first shown (its words' own object): shown again (Home left and come back to) it keeps its place in the order
	private readonly ConditionalWeakTable<object, StrongBox<long>> _orders = new();
	private long _next;
	private WeakReference<object>? _cameFrom;

	/// <summary>The notices moved (one came, went or was measured): each notice places itself again (<see cref="BottomOf"/>).</summary>
	public event Action? Changed;

	/// <summary>
	/// <paramref name="owner"/>'s notice is on screen, with <paramref name="undo"/> (null: words only). <paramref name="notice"/> is the
	/// notice's own object (its words, its offer): a new one is the newest; the same one shown again keeps its place. 1.14.1 (BH-1141-m1):
	/// <paramref name="drawn"/> false: its Undo is the keys' (as the newest) though nothing is drawn (<see cref="Entry.Drawn"/>).
	/// </summary>
	public void Show(object owner, object notice, Func<Task>? undo, Func<bool>? focus, bool drawn = true, bool reachable = false)
	{
		lock (_lock)
		{
			var order = _orders.GetValue(notice, _ => new StrongBox<long>(++_next)).Value;
			var entry = _shown.FirstOrDefault(x => ReferenceEquals(x.Owner, owner));
			if (entry is null)
			{
				entry = new Entry(owner, order);
				_shown.Add(entry);
			}

			entry.Order = order;
			entry.Undo = undo;
			entry.Focus = drawn ? focus : null;
			entry.Drawn = drawn;
			entry.Reachable = reachable;
			_shown.Sort((a, b) => a.Order.CompareTo(b.Order));
		}

		Changed?.Invoke();
	}

	/// <summary><paramref name="owner"/>'s notice went (closed, timed out, undone, or its page left).</summary>
	public void Gone(object owner)
	{
		bool removed;
		lock (_lock)
		{
			removed = _shown.RemoveAll(x => ReferenceEquals(x.Owner, owner)) > 0;
		}

		if (removed)
		{
			Changed?.Invoke();
		}
	}

	/// <summary><paramref name="owner"/>'s notice is drawn <paramref name="height"/> tall.</summary>
	public void Measured(object owner, double height)
	{
		bool moved;
		lock (_lock)
		{
			var entry = _shown.FirstOrDefault(x => ReferenceEquals(x.Owner, owner));
			moved = entry is not null && Math.Abs(entry.Height - height) > 0.5;
			if (moved)
			{
				entry!.Height = height;
			}
		}

		if (moved)
		{
			Changed?.Invoke();
		}
	}

	/// <summary>Whether <paramref name="owner"/>'s notice is on screen.</summary>
	public bool IsShown(object owner)
	{
		lock (_lock)
		{
			return _shown.Any(x => ReferenceEquals(x.Owner, owner));
		}
	}

	/// <summary>
	/// The notices drawn on screen, oldest first (the gamepad hints sit above them). 1.14.1 (the review of BH-1141-m1): one not drawn
	/// (<see cref="Entry.Drawn"/>) isn't listed, or the hints sat a notice's height higher over nothing; its Undo is still <see cref="Newest"/>'s.
	/// </summary>
	public IReadOnlyList<Entry> Shown
	{
		get
		{
			lock (_lock)
			{
				return [.. _shown.Where(x => x.Drawn)];
			}
		}
	}

	/// <summary>The newest notice with an Undo: Ctrl+Z and X are its. Null when none has one.</summary>
	public Entry? Newest
	{
		get
		{
			lock (_lock)
			{
				return _shown.LastOrDefault(x => x.Undo is not null);
			}
		}
	}

	/// <summary>
	/// How far above the window's bottom edge <paramref name="owner"/>'s notice is drawn: <see cref="Base"/>, and above every older notice on
	/// screen (its height and a <see cref="Gap"/>), so no two are drawn in the same spot. A notice not in the stack: <see cref="Base"/>.
	/// </summary>
	public double BottomOf(object owner)
	{
		lock (_lock)
		{
			var bottom = Base;
			foreach (var entry in _shown)
			{
				if (ReferenceEquals(entry.Owner, owner))
				{
					return bottom;
				}

				if (entry.Drawn) // 1.14.1 (BH-1141-m1): one not drawn takes no place
				{
					bottom += entry.Height + Gap;
				}
			}

			return Base;
		}
	}

	// ---- Nixie 1.23.12 (Watch together): the party's bar, in a row of its own under the pages

	private Func<bool>? _dockFocus;

	/// <summary>How tall the bar docked under the pages is (0: none).</summary>
	public double Dock { get; private set; }

	/// <summary>
	/// The watch party's bar is drawn under the pages, <paramref name="height"/> tall (0: it went). A page is that much shorter, so its own notice
	/// stands right as it is; a notice placed from the window's edge uses <see cref="WindowBottomOf"/>. <paramref name="focus"/> puts the keyboard
	/// on it: where D-pad Down goes when no notice takes it (<see cref="Enter"/>).
	/// </summary>
	public void SetDock(double height, Func<bool>? focus)
	{
		bool moved;
		lock (_lock)
		{
			moved = Math.Abs(Dock - height) > 0.5;
			(Dock, _dockFocus) = (moved ? height : Dock, focus);
		}

		if (moved)
		{
			Changed?.Invoke();
		}
	}

	/// <summary><see cref="BottomOf"/> for a notice placed from the window's bottom edge: above the docked bar too.</summary>
	public double WindowBottomOf(object owner) => BottomOf(owner) + Dock;

	/// <summary>
	/// Undo of the newest notice that has one (Ctrl+Z, X); true when there was one. Its owner closes it (it goes from the stack), so a second
	/// press is the next one's.
	/// </summary>
	public bool UndoNewest()
	{
		if (Newest?.Undo is not { } undo)
		{
			return false;
		}

		_ = undo();
		return true;
	}

	/// <summary>
	/// D-pad Down (or Down) from the bottom row: the keyboard onto the newest notice's Undo; <paramref name="from"/> is remembered, for the way
	/// back (Up, B, Esc). False when no notice with an Undo is on screen or it couldn't take the keyboard.
	/// </summary>
	public bool Enter(object? from)
	{
		Func<bool>? focus;
		lock (_lock)
		{
			// 1.14.1 (BH-1141-m1): the newest one drawn (one that isn't has no Undo button to go to)
			focus = _shown.LastOrDefault(x => (x.Undo is not null || x.Reachable) && x.Drawn)?.Focus ?? _dockFocus;
		}

		if (focus is null)
		{
			return false;
		}

		var took = focus();
		if (took)
		{
			_cameFrom = from is null ? null : new WeakReference<object>(from);
		}

		return took;
	}

	/// <summary>Where the keyboard was before <see cref="Enter"/> took it onto a notice (null: it came another way, or that is gone).</summary>
	public object? CameFrom => _cameFrom is { } weak && weak.TryGetTarget(out var from) ? from : null;

	/// <summary>The way back has been taken (or the keyboard went elsewhere): forgotten.</summary>
	public void Left() => _cameFrom = null;

	/// <summary>
	/// Whether a key is Undo: Ctrl+Z (not while typing: it is the text box's own then), or the gamepad's X (no modifier; 1.12.2, F2: it was
	/// Y, which is search now). The window's key handler asks, then gives it to <see cref="Newest"/>.
	/// </summary>
	public static bool IsUndoKey(int virtualKey, bool control, bool shift, bool alt, bool inTextInput) => virtualKey switch
	{
		Keys.Z => control && !shift && !alt && !inTextInput,
		Keys.GamepadX => !control && !shift && !alt && !inTextInput,
		_ => false,
	};

	/// <summary>
	/// Nixie 1.22: what a notice's Undo button says about its keys (<see cref="HelpFor"/>): the tooltip, the accelerator Narrator
	/// reads (none: empty), and the words Narrator hears after the notice's own as it appears.
	/// </summary>
	public readonly record struct UndoHelp(string Tip, string Accelerator, string Said);

	/// <summary>
	/// Nixie 1.22: the Undo button's help. While browsing it names its keys (Ctrl+Z, and X on a gamepad). While the player is open
	/// neither is the notice's (the window gives an Undo key to a notice only while browsing, and a gamepad's X turns the
	/// subtitles on or off there), so it names no key: just "Undo", which the mouse, or A with the keyboard on it, still presses.
	/// A notice left over from browsing as a video starts, and one that arrives while it plays, say the same; the keys are named
	/// again when the player closes.
	/// </summary>
	public static UndoHelp HelpFor(bool playerOpen) => playerOpen
		? new("Undo", "", " Undo is on the notice.")
		: new("Undo (Ctrl+Z, or X on a gamepad)", "Control+Z", " Undo with Control+Z.");

	/// <summary>Whether a key on a notice takes the keyboard back where it came from: Up, D-pad Up, B or Esc.</summary>
	public static bool IsWayBack(int virtualKey) => virtualKey is Keys.Up or Keys.GamepadDPadUp or Keys.GamepadB or Keys.Escape;
}
