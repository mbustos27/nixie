namespace FluentFin.Core.Shortcuts;

/// <summary>Where the keyboard is on Cinematic's library page, for <see cref="LibraryHeaderReach"/>.</summary>
public enum HeaderPlace
{
	Elsewhere,

	/// <summary>The A to Z (or the sort's directions) above the grid.</summary>
	Letters,

	/// <summary>The row of filters on, between the header line and the A to Z.</summary>
	AppliedFilters,

	/// <summary>The grid, with an arrow the grid itself didn't take (its top row).</summary>
	Grid,

	/// <summary>The preview stage's buttons (Play, More info).</summary>
	Stage,

	/// <summary>The last of the sections.</summary>
	LastSection,

	/// <summary>The toolbar's first button.</summary>
	ToolbarFirst,
}

/// <summary>Where <see cref="LibraryHeaderReach.For"/> sends the keyboard.</summary>
public enum LibraryHeaderTarget
{
	/// <summary>Nowhere: the arrow goes on as before (the grid's own keys, or WinUI's move to the nearest control that way).</summary>
	None,

	/// <summary>The section shown (All, Unwatched...): the header line's one Tab stop on the left.</summary>
	Sections,

	/// <summary>The toolbar's first button (then Sort, its direction, Filter and View along it).</summary>
	Toolbar,
}

/// <summary>
/// Nixie 1.12.2 (the Cinematic bug hunt's F8): Cinematic's library header line (the sections on the left, the toolbar with Sort, Filter and
/// View on the far right) is one thin row between the preview stage and the A to Z. A gamepad's D-pad moves to the nearest control that
/// way, and from most letters and stills nothing of that row lies straight above, so Up went from the A to Z to the stage's Play and on
/// to the top bar, and Sort, Filter and View were never reached (the keyboard's Tab still reached them). The page sends the arrows to the
/// line: Up from the A to Z (or the filters on, or the grid's top row while there is no A to Z) and Down from the stage go to the section
/// shown; Right from the last section goes on to the toolbar, Left from its first button back to the sections. The arrow keys too, so the
/// two ways agree. The line's look is unchanged.
/// </summary>
public static class LibraryHeaderReach
{
	public enum Direction
	{
		None,
		Up,
		Down,
		Left,
		Right,
	}

	private const int Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28;
	private const int PadUp = 0xCB, PadDown = 0xCC, PadLeft = 0xCD, PadRight = 0xCE;
	private const int StickUp = 0xD3, StickDown = 0xD4, StickRight = 0xD5, StickLeft = 0xD6;

	/// <summary>The direction of an arrow key, a gamepad's D-pad or its left stick (by the key, or by its original key: WinUI may hand a
	/// gamepad's button on as another key).</summary>
	public static Direction Of(int key, int originalKey)
	{
		var original = Of(originalKey);
		return original != Direction.None ? original : Of(key);
	}

	private static Direction Of(int key) => key switch
	{
		Up or PadUp or StickUp => Direction.Up,
		Down or PadDown or StickDown => Direction.Down,
		Left or PadLeft or StickLeft => Direction.Left,
		Right or PadRight or StickRight => Direction.Right,
		_ => Direction.None,
	};

	/// <summary>Where an arrow from <paramref name="from"/> takes the keyboard (<paramref name="lettersShown"/>: the A to Z has a control to take it).</summary>
	public static LibraryHeaderTarget For(HeaderPlace from, Direction direction, bool lettersShown) => (from, direction) switch
	{
		(HeaderPlace.Letters or HeaderPlace.AppliedFilters, Direction.Up) => LibraryHeaderTarget.Sections,
		(HeaderPlace.Grid, Direction.Up) when !lettersShown => LibraryHeaderTarget.Sections,
		(HeaderPlace.Stage, Direction.Down) => LibraryHeaderTarget.Sections,
		(HeaderPlace.LastSection, Direction.Right) => LibraryHeaderTarget.Toolbar,
		(HeaderPlace.ToolbarFirst, Direction.Left) => LibraryHeaderTarget.Sections,
		_ => LibraryHeaderTarget.None,
	};
}

/// <summary>Where an arrow on a library's chip row takes the keyboard (<see cref="ChipRowReach"/>).</summary>
public enum ChipRowTarget
{
	/// <summary>Nowhere new: the row's own keys (along it, round at its ends) or WinUI's move.</summary>
	None,

	/// <summary>The toolbar's Sort (then its direction, Filter and View along it).</summary>
	Sort,

	/// <summary>The next row of chips along (Editorial's genres after its presets).</summary>
	NextChips,

	/// <summary>The row of chips before (Editorial's presets, from its first genre).</summary>
	PreviousChips,

	/// <summary>What ends the row (Editorial's More filters, after its last genre).</summary>
	RowEnd,
}

/// <summary>
/// Nixie 1.13 (qol, left by 1.12.3's clicks stream): a short way up from a library's chips to its toolbar, in the themes whose toolbar sits
/// above the chips' right end. A gamepad took about 20 presses to Sort in Classic and Drive-in (Right along a dozen Made by Nixie presets to
/// the strip's end, where it went round, then Left and Up), and Editorial's Sort, Filter and genre chips weren't reached at all (Up from its
/// presets went to the top bar's search, and Right went round the presets). Now Up from any chip is Sort; in Editorial, Right from the last
/// preset goes on to the genres, Left from the first genre back, Right from the last genre to More filters. The arrow keys too, so the two
/// ways agree. Cinematic keeps its own line (<see cref="LibraryHeaderReach"/>).
/// </summary>
public static class ChipRowReach
{
	/// <summary>Where <paramref name="direction"/> from chip <paramref name="at"/> of <paramref name="count"/> goes; <paramref name="hasNext"/>:
	/// a row of chips follows this one (Editorial's genres), <paramref name="hasPrevious"/>: one comes before it, <paramref name="hasEnd"/>:
	/// something ends the row after its last chip.</summary>
	public static ChipRowTarget For(LibraryHeaderReach.Direction direction, int at, int count, bool hasNext = false, bool hasPrevious = false, bool hasEnd = false) => direction switch
	{
		_ when at < 0 || at >= count => ChipRowTarget.None,
		LibraryHeaderReach.Direction.Up => ChipRowTarget.Sort,
		LibraryHeaderReach.Direction.Right when at == count - 1 && hasNext => ChipRowTarget.NextChips,
		LibraryHeaderReach.Direction.Right when at == count - 1 && hasEnd => ChipRowTarget.RowEnd,
		LibraryHeaderReach.Direction.Left when at == 0 && hasPrevious => ChipRowTarget.PreviousChips,
		_ => ChipRowTarget.None,
	};
}
