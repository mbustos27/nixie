using FluentFin.Controls;
using VirtualKey = Windows.System.VirtualKey;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.3 (QOL pass 2, item 20; the review of wip/1122-small, Minors 5 and 6): a failed Home row's Try again, its keys and the
/// keyboard's hand-on to the cards, as behaviour (they were source-text matches). Where Up and Down stop is RowPagingTests'
/// (NextVertical); drawn and focused, the gate's home-row-retry rows.
/// </summary>
public sealed class RowRetryRulesTests
{
	[Theory]
	[InlineData(VirtualKey.Down, true)]
	[InlineData(VirtualKey.GamepadDPadDown, true)]
	[InlineData(VirtualKey.Up, false)]
	[InlineData(VirtualKey.GamepadDPadUp, false)]
	public void UpAndDown_KeysAndDPad_GoTheRowsWay(VirtualKey key, bool down) =>
		Assert.Equal(down, RowRetryKeys.Direction(key));

	[Theory]
	[InlineData(VirtualKey.Left)]
	[InlineData(VirtualKey.Right)]
	[InlineData(VirtualKey.Enter)]
	[InlineData(VirtualKey.GamepadA)]
	[InlineData(VirtualKey.Tab)]
	public void OtherKeys_GoOnAsBefore(VirtualKey key) =>
		Assert.Null(RowRetryKeys.Direction(key));

	[Theory]
	[InlineData(VirtualKey.Enter, false, false)]   // the press
	[InlineData(VirtualKey.Enter, true, true)]     // its auto-repeat while held: each asked again on a server failing at once
	[InlineData(VirtualKey.GamepadA, false, false)]
	[InlineData(VirtualKey.GamepadA, true, true)]
	[InlineData(VirtualKey.Space, true, false)]    // Space presses on its release: a held one presses once already
	[InlineData(VirtualKey.Down, true, false)]     // a held Down still goes on down the rows
	[InlineData(VirtualKey.GamepadDPadDown, true, false)]
	public void AHeldEnterOrA_PressesOnce(VirtualKey key, bool wasKeyDown, bool ignored) =>
		Assert.Equal(ignored, RowRetryKeys.IsHeldRepeat(key, wasKeyDown));

	[Fact]
	public void PressedByTheKeyboard_TheCardsTakeIt_Once()
	{
		var handOn = new RetryHandOn();
		handOn.Pressed(byKeyboard: true);
		handOn.Left(rowStillFailed: false); // the line collapsing as the cards come: WinUI moved the keyboard, not the user
		Assert.True(handOn.CardsCame());
		Assert.False(handOn.CardsCame()); // a refresh's cards later: no second hand-on
	}

	[Fact]
	public void PressedByTheMouse_TheFocusIsLeftAlone()
	{
		var handOn = new RetryHandOn();
		handOn.Pressed(byKeyboard: false);
		Assert.False(handOn.CardsCame());
	}

	[Fact]
	public void TheUserWentElsewhereWhileItAsked_TheCardsTakeNothing()
	{
		var handOn = new RetryHandOn();
		handOn.Pressed(byKeyboard: true);
		handOn.Left(rowStillFailed: true); // Up to the row above while it asked
		Assert.False(handOn.CardsCame());
	}

	[Fact]
	public void APressAfterLeaving_CountsAgain()
	{
		var handOn = new RetryHandOn();
		handOn.Pressed(byKeyboard: true);
		handOn.Left(rowStillFailed: true);
		Assert.False(handOn.CardsCame()); // it failed again; back to Try again and pressed once more
		handOn.Pressed(byKeyboard: true);
		Assert.True(handOn.CardsCame());
	}

	// Nixie 1.14.5 (BH-1123-m4): Down from the hero takes the lines with the rows (where it stops: RowPagingTests' FirstBelow)
	[Fact]
	public void DownFromTheHero_PicksAmongTheRowsAndTheTryAgainLines()
	{
		var code = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", "ShelfRow.xaml.cs")).Replace("\r\n", "\n");
		var below = code[code.IndexOf("internal static bool FocusRowBelow(", StringComparison.Ordinal)..];
		below = below[..below.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("RowRetryLine.ShownOn(page)", below);
		Assert.Contains("RowPaging.FirstBelow(", below);
		Assert.Contains("return lines[lineAt].FocusButton();", below);
	}

	[Fact]
	public void AKeyboardPress_ThenAMouseOne_TheMouseOneDecides()
	{
		var handOn = new RetryHandOn();
		handOn.Pressed(byKeyboard: true);
		handOn.Pressed(byKeyboard: false);
		Assert.False(handOn.CardsCame());
	}
}
