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
	/// <remarks>
	/// Nixie 1.23: <paramref name="onAddFlowButton"/>. "Add a friend" opens its panel and puts the keyboard on Copy: a held Enter went on to
	/// press Copy, which replaced what was on the clipboard, and could go on to Done. The repeats are dropped there too.
	/// </remarks>
	public static bool DropsRepeat(bool wasKeyDown, bool isPressKey, bool onRowButton, bool onAddFlowButton = false) => wasKeyDown && isPressKey && (onRowButton || onAddFlowButton);

	/// <summary>
	/// Whether the page may move the focus when the row that last held it leaves. Yes when the focus is nowhere, is still in the
	/// page (on the row's own button, or where the list's change dropped it), is on something that has left the screen, or the
	/// row's own "Add Sam?" window has it. No when it is elsewhere in the window (the search box, the menu): the user moved on.
	/// </summary>
	/// <remarks>
	/// Nixie 1.22: <paramref name="rowHeldItUntilItWent"/>. When the last list's row goes there is no later stop in the page, and
	/// WinUI puts the focus on the window's first control (Back, in the top bar): "elsewhere in the window", though nobody moved
	/// it (the off-screen check of Remove found it; a held Enter then pressed Back and left the page). The page now knows of a
	/// move while the row is still there (<see cref="UserMovedOn"/>), so a row still noted when it goes held the keyboard.
	/// </remarks>
	public static bool MayMove(bool focusIsNowhere, bool focusIsInThePage, bool focusedElementHasLeft, bool answering, bool rowHeldItUntilItWent = false) =>
		focusIsNowhere || focusIsInThePage || focusedElementHasLeft || answering || rowHeldItUntilItWent;

	/// <summary>
	/// The focus went to something outside the page. It was the user's own move when the row's button is still on the page (it
	/// did not lose the focus by leaving) and no "Add Sam?" window of the row's own is open; the page then forgets the row.
	/// </summary>
	public static bool UserMovedOn(bool rowButtonIsStillOnThePage, bool answering) => rowButtonIsStillOnThePage && !answering;
}
