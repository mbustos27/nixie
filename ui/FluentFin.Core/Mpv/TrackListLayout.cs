namespace FluentFin.Core.Mpv;

/// <summary>
/// How tall a list in one of the player's menus may be, where its scroll mark sits, and where it opens. A list takes the room the
/// window has above the bar; one too long for that room is cut mid-row, never on a row's edge, so it cannot look complete.
/// </summary>
public static class TrackListLayout
{
	/// <summary>A row of the menus' lists at 100 % text size.</summary>
	public const double Row = 40;

	/// <summary>The least a list is given, however small the window: three and a half rows.</summary>
	public const double Least = 3.5 * Row;

	/// <summary>The most a list is given, however tall the window: ten and a half rows, so a menu never grows into a wall over the video.</summary>
	public const double Most = 10.5 * Row;

	/// <summary>The gap between the bar's button and its menu, the menu's padding and border, and a margin under the window's top.</summary>
	public const double Around = 8 + 26 + 8;

	/// <summary>The room a menu's list has: from the window's top down to the button's top, less the menu's edges and its other content.</summary>
	public static double Room(double buttonTop, double otherContent) => buttonTop - Around - otherContent;

	/// <summary>
	/// The list's greatest height. With room for every row, the room itself (nothing is cut). Otherwise a whole number of rows and
	/// a half, between <see cref="Least"/> and <see cref="Most"/>. An unknown room counts as the least.
	/// </summary>
	public static double Cap(double room, int rows)
	{
		var most = double.IsFinite(room) ? Math.Clamp(room, Least, Most) : Least;
		if (rows * Row <= most)
		{
			return most;
		}

		return (Math.Floor((most - (Row / 2)) / Row) * Row) + (Row / 2);
	}

	/// <summary>
	/// The scroll mark beside a list: where it starts and how long it is, or null when every row shows. It stays while rows are
	/// hidden (the platform's own scroll bar hides itself until the pointer is over it).
	/// </summary>
	public static (double Top, double Length)? Mark(double offset, double viewport, double extent)
	{
		var hidden = extent - viewport;
		if (!(viewport > 0) || !(hidden > 0.5))
		{
			return null;
		}

		var length = Math.Min(viewport, Math.Max(24, viewport * viewport / extent));
		return ((viewport - length) * Math.Clamp(offset / hidden, 0, 1), length);
	}

	/// <summary>Where a list opens so that the chosen row shows: at its top when the row is whole there, otherwise with the row mid-list.</summary>
	public static double OffsetToShow(int index, double viewport, double extent)
	{
		var hidden = extent - viewport;
		if (index < 0 || !(viewport > 0) || !(hidden > 0))
		{
			return 0;
		}

		var top = index * Row;
		return top + Row <= viewport ? 0 : Math.Clamp(top - ((viewport - Row) / 2), 0, hidden);
	}
}
