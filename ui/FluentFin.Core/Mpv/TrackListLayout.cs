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
	/// a half within <see cref="Least"/> and <see cref="Most"/> (one and a half at the least). An unknown room counts as the
	/// least. <paramref name="row"/> is the rows' real height: a list whose longest label wraps has taller rows, all alike.
	/// </summary>
	public static double Cap(double room, int rows, double row = Row)
	{
		row = row > 0 ? row : Row;
		var most = double.IsFinite(room) ? Math.Clamp(room, Least, Most) : Least;
		if (rows * row <= most)
		{
			return most;
		}

		return (Math.Max(1, Math.Floor((most - (row / 2)) / row)) * row) + (row / 2);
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
	public static double OffsetToShow(int index, double viewport, double extent, double row = Row)
	{
		var hidden = extent - viewport;
		if (index < 0 || !(viewport > 0) || !(hidden > 0))
		{
			return 0;
		}

		row = row > 0 ? row : Row;
		var top = index * row;
		return top + row <= viewport ? 0 : Math.Clamp(top - ((viewport - row) / 2), 0, hidden);
	}

	/// <summary>The height of a list's rows as laid out (they are all alike), or <see cref="Row"/> before that is known.</summary>
	public static double RowOf(double extent, int rows, double spacing = 0) => rows > 0 && extent > 0 ? (extent + spacing) / rows : Row;

	/// <summary>
	/// Where a list scrolls to when the keyboard or the gamepad lands on a row: the least that shows the whole row. A row already
	/// whole in view moves nothing.
	/// </summary>
	public static double OffsetToReveal(double top, double height, double offset, double viewport, double extent)
	{
		var hidden = Math.Max(0, extent - viewport);
		if (!(viewport > 0))
		{
			return offset;
		}

		var at = top < offset ? top : top + height > offset + viewport ? top + height - viewport : offset;
		return Math.Clamp(Math.Min(at, top), 0, hidden); // a row taller than the list shows from its top
	}

	/// <summary>Cinematic's panel drops from the top: under a list's own top, the panel's padding and border and a margin above the window's end.</summary>
	public const double Under = 20 + 1 + 8;

	/// <summary>The room a list of a panel that drops from the top has: from the list's top down to the window's end, less <see cref="Under"/>.</summary>
	public static double RoomUnder(double windowHeight, double listTop) => windowHeight - listTop - Under;

	/// <summary>The audio column's width in the Audio and subtitles menu when the window has room for it.</summary>
	public const double AudioColumn = 200;

	/// <summary>The menu's width apart from the audio column: the gap, the subtitles column (300), its padding and border, and a margin each side.</summary>
	public const double BesideAudio = 24 + 300 + 26 + 20;

	/// <summary>
	/// The audio column's width: 200, or less in a window too narrow for the whole menu (it was 550 wide in the app's smallest
	/// window, 500: the subtitles column's right edge, with its buttons, was outside). The subtitles column keeps its width; audio
	/// labels wrap. Never under 120.
	/// </summary>
	public static double AudioWidth(double windowWidth) =>
		double.IsFinite(windowWidth) ? Math.Clamp(windowWidth - BesideAudio, 120, AudioColumn) : AudioColumn;
}
