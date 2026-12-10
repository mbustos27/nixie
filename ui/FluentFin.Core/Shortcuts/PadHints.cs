namespace FluentFin.Core.Shortcuts;

/// <summary>One gamepad hint: the button's name and what it does on the page.</summary>
public sealed record PadHint(string Button, string Words);

/// <summary>
/// Nixie 1.13 (qol #21, the QOL pass of 2026-12-07): the footer's gamepad hints on the browsing pages (never over the player, whose bars
/// are its own): shown once a gamepad's button is pressed, gone at the next mouse move or keyboard key. What each button does there,
/// as docs\SHORTCUTS.md says it: A presses what the keyboard is on, B goes back (when there is a page to go back to; it closes what is
/// open first), Y is search, Menu is the focused item's menu, and X while a notice offers Undo (UndoNotices). Drawn above the notices, never over one (Bottom).
/// </summary>
public static class PadHints
{
	// a gamepad's keys, as WinUI hands them on (Windows.System.VirtualKey 195 to 218: A, B, X, Y, the shoulders, triggers, D-pad, sticks, Menu, View)
	private const int FirstPad = 0xC3, LastPad = 0xDA;

	/// <summary>Whether a key came from a gamepad (by the key, or by its original key: WinUI may hand a gamepad's button on as another key).</summary>
	public static bool IsPad(int key, int originalKey) => originalKey is >= FirstPad and <= LastPad || key is >= FirstPad and <= LastPad;

	/// <summary>The hints for a page: <paramref name="canGoBack"/>, a page to go back to; <paramref name="undo"/>, a notice offers Undo (X).</summary>
	public static IReadOnlyList<PadHint> For(bool canGoBack, bool undo = false)
	{
		List<PadHint> hints = [new("A", "Select")];
		if (canGoBack)
		{
			hints.Add(new("B", "Back"));
		}

		hints.Add(new("Y", "Search"));
		hints.Add(new("Menu", "More options"));
		if (undo)
		{
			hints.Add(new("X", "Undo"));
		}

		return hints;
	}

	/// <summary>The footer's own gap above the window's bottom edge, with no notice on screen.</summary>
	public const double OwnBottom = 18;

	/// <summary>The least a notice is drawn tall (its MinHeight), for one not measured yet.</summary>
	private const double NoticeAtLeast = 56;

	/// <summary>
	/// How far above the window's bottom edge the footer sits: <see cref="OwnBottom"/>, or above the notices on screen (their heights,
	/// oldest first: <see cref="UndoNotices"/> stacks them from <see cref="UndoNotices.Base"/> up, a <see cref="UndoNotices.Gap"/> apart).
	/// They are 640 wide at most and centred, so a window under about 1,500 wide would otherwise have the hints over a notice's Undo.
	/// </summary>
	public static double Bottom(IEnumerable<double> noticeHeights)
	{
		var top = UndoNotices.Base;
		var any = false;
		foreach (var height in noticeHeights)
		{
			top += Math.Max(height, NoticeAtLeast) + UndoNotices.Gap;
			any = true;
		}

		return any ? top : OwnBottom;
	}

	/// <summary>
	/// Whether the mouse really moved, from <paramref name="x0"/>, <paramref name="y0"/> to <paramref name="x"/>, <paramref name="y"/>
	/// (in the window, in DIPs): XAML replays the last pointer message, at the same place, when the page moves under a mouse that
	/// stands still, as a gamepad scrolling a row does; that must not hide the hints. More than two DIPs either way is a move.
	/// </summary>
	public static bool PointerMoved(double x0, double y0, double x, double y) => Math.Abs(x - x0) > 2 || Math.Abs(y - y0) > 2;

	/// <summary>The footer's one line, as drawn and as Narrator would read it: "A Select · B Back · Y Search · Menu More options".</summary>
	public static string Line(IReadOnlyList<PadHint> hints) => string.Join("   ·   ", hints.Select(h => $"{h.Button}  {h.Words}"));
}
