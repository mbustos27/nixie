namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.21.1 (accessibility): where the keyboard goes when the row that holds it leaves a list (Remove, Dismiss, Answer and
/// Don't add on the Friends page). The rule for a deleted list item: the row that takes its place, else the one before it, else
/// out of the list to the page's first control. The page does the focusing; the choices are here so they can be tested.
/// </summary>
public static class RowFocus
{
	/// <summary>No row is left: focus goes to the page's first control.</summary>
	public const int FirstControl = -1;

	/// <summary>The row to focus once the row at <paramref name="removedIndex"/> is gone and <paramref name="countAfter"/> rows are left.</summary>
	public static int After(int removedIndex, int countAfter) =>
		countAfter <= 0 ? FirstControl : Math.Clamp(removedIndex, 0, countAfter - 1);

	/// <summary>
	/// The same button in the row that takes the focus: a row's second button ("Don't add") goes to the next row's second button.
	/// A row with fewer buttons gives its last; a row with none gives <see cref="FirstControl"/>.
	/// </summary>
	public static int Button(int ordinal, int buttonsInRow) =>
		buttonsInRow <= 0 ? FirstControl : Math.Clamp(ordinal, 0, buttonsInRow - 1);

	/// <summary>
	/// A held Enter or gamepad A repeats its press. With focus moving to the next row's Remove, a held key would empty the list,
	/// so the repeats of a press on a row's button are dropped: one press, one row.
	/// </summary>
	public static bool DropsRepeat(bool wasKeyDown, bool isPressKey, bool onRowButton) => wasKeyDown && isPressKey && onRowButton;

	/// <summary>
	/// Whether the page may move the focus when the row that last held it leaves. Yes when the focus is nowhere, is still in the
	/// page (on the row's own button, or where the list's change dropped it), is on something that has left the screen, or the
	/// row's own "Add Sam?" window has it. No when it is elsewhere in the window (the search box, the menu): the user moved on.
	/// </summary>
	public static bool MayMove(bool focusIsNowhere, bool focusIsInThePage, bool focusedElementHasLeft, bool answering) =>
		focusIsNowhere || focusIsInThePage || focusedElementHasLeft || answering;
}
