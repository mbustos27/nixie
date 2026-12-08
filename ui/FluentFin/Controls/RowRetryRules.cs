using VirtualKey = Windows.System.VirtualKey;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12.3 (QOL pass 2, item 20): what <see cref="RowRetryLine"/>'s keys do, apart from WinUI (the review of wip/1122-small, Minor 6:
/// tested as behaviour, FluentFin.Tests' RowRetryRulesTests).
/// </summary>
internal static class RowRetryKeys
{
	/// <summary>Down (true) or Up (false) for the arrows and the gamepad's D-pad; null for any other key (it goes on as before).</summary>
	public static bool? Direction(VirtualKey key) => key switch
	{
		VirtualKey.Down or VirtualKey.GamepadDPadDown => true,
		VirtualKey.Up or VirtualKey.GamepadDPadUp => false,
		_ => null,
	};

	/// <summary>
	/// A held Enter's (or the gamepad's A's) auto-repeat, which Try again ignores (the review of wip/1122-small, Minor 5): a Button presses on
	/// each Enter down, so on a server that fails at once (a 500, Silo's "paused") a held Enter asked again on every repeat. A press is a key
	/// going down; a second one needs the key let go first.
	/// </summary>
	public static bool IsHeldRepeat(VirtualKey key, bool wasKeyDown) =>
		wasKeyDown && key is VirtualKey.Enter or VirtualKey.GamepadA;
}

/// <summary>
/// Nixie 1.12.3: whether the keyboard goes on from Try again to the row's first card once they come. It does when Try again was pressed with
/// the keyboard or a gamepad and the keyboard didn't leave it while the row still failed (the user went elsewhere while it asked). Leaving as
/// the line collapses is the line going (WinUI puts the keyboard on the next stop: the gate's home-row-retry, Classic and Editorial), never the
/// user's choice. A mouse press leaves the focus alone.
/// </summary>
internal sealed class RetryHandOn
{
	// read at the press: by the time the cards come the line may be collapsed already (the page's binding can run first), and the button's
	// focus with it
	private bool _byKeyboard;
	private bool _movedAway;

	/// <summary>Try again pressed; <paramref name="byKeyboard"/>: the button had the keyboard's focus (a key or the gamepad pressed it).</summary>
	public void Pressed(bool byKeyboard)
	{
		_byKeyboard = byKeyboard;
		_movedAway = false;
	}

	/// <summary>The keyboard left Try again; <paramref name="rowStillFailed"/>: its row still failed then (not the line going).</summary>
	public void Left(bool rowStillFailed) => _movedAway |= rowStillFailed;

	/// <summary>The row's cards came: true when the keyboard goes on to the first of them. Once per press.</summary>
	public bool CardsCame()
	{
		var go = _byKeyboard && !_movedAway;
		_byKeyboard = false;
		return go;
	}
}
