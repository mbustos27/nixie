using FluentFin.Core.Mpv;
using FluentFin.Core.Shortcuts;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (F2, Microsoft's design for Xbox and TV): a gamepad's B is Back everywhere and its Y opens search. Before, B was Back in
/// four places only (the trailer's theatre, a notice's way back, Editorial's open details on Home and in a library) and search had no button;
/// Y was a notice's Undo, which moved to X. B goes last, after whatever is on its way (an open menu, flyout or dialog closes on its own B), so
/// it closes the innermost thing first (WinUI hands B to the page as Esc, so whatever Esc closes closes on B); the player keeps its own keys,
/// where B never was Back (it was the player's Esc, and still is). What each theme does is the basics gate's (clicks-pad).
/// </summary>
public sealed class GamepadKeysTests
{
	private const int GamepadA = 0xC3, GamepadX = 0xC5;

	[Fact]
	public void B_IsBack_AndY_IsSearch()
	{
		Assert.Equal(AppShortcut.Back, AppShortcuts.For(AppShortcuts.Keys.GamepadB, false, false, false, inTextInput: false));
		Assert.Equal(AppShortcut.FocusSearch, AppShortcuts.For(AppShortcuts.Keys.GamepadY, false, false, false, inTextInput: false));
		Assert.True(AppShortcuts.IsGamepadBack(AppShortcuts.Keys.GamepadB, false, false, false));
		Assert.False(AppShortcuts.IsGamepadBack(AppShortcuts.Keys.GamepadB, true, false, false)); // a keyboard chord held with it: nothing
		Assert.False(AppShortcuts.IsGamepadBack(0x42, false, false, false)); // the letter B is a letter (and the player's audio track)
		Assert.Null(AppShortcuts.For(0x59, false, false, false, inTextInput: false)); // the letter Y is nothing
		Assert.Null(AppShortcuts.For(GamepadA, false, false, false, inTextInput: false));
		Assert.Null(AppShortcuts.For(GamepadX, false, false, false, inTextInput: false)); // X is the notices' Undo (UndoNotices), not a global key
	}

	/// <summary>
	/// WinUI hands a gamepad's B to the page as Esc (the key event's Key), B only its OriginalKey: what the window reads as B. Before,
	/// the window looked for B in the Key, never saw it, and B did nothing outside the places whose Esc it was (the gate's clicks-pad).
	/// </summary>
	[Fact]
	public void B_ComesAsEsc_WithBAsTheOriginalKey()
	{
		const int Escape = 0x1B;
		Assert.Equal(AppShortcuts.Keys.GamepadB, AppShortcuts.KeyOf(Escape, AppShortcuts.Keys.GamepadB));
		Assert.True(AppShortcuts.IsGamepadBack(AppShortcuts.KeyOf(Escape, AppShortcuts.Keys.GamepadB), false, false, false));
		Assert.Equal(Escape, AppShortcuts.KeyOf(Escape, Escape)); // the keyboard's Esc stays Esc: never Back
		Assert.False(AppShortcuts.IsGamepadBack(AppShortcuts.KeyOf(Escape, Escape), false, false, false));
		Assert.Equal(AppShortcuts.Keys.GamepadY, AppShortcuts.KeyOf(AppShortcuts.Keys.GamepadY, AppShortcuts.Keys.GamepadY)); // Y comes as itself
		Assert.Equal(GamepadX, AppShortcuts.KeyOf(GamepadX, GamepadX));
	}

	[Fact]
	public void TheNoticesUndo_MovedFromY_ToX()
	{
		Assert.True(UndoNotices.IsUndoKey(UndoNotices.Keys.GamepadX, false, false, false, inTextInput: false));
		Assert.False(UndoNotices.IsUndoKey(UndoNotices.Keys.GamepadY, false, false, false, inTextInput: false));
		Assert.Equal(GamepadX, UndoNotices.Keys.GamepadX);
		Assert.Equal(AppShortcuts.Keys.GamepadY, UndoNotices.Keys.GamepadY);
		Assert.Equal(AppShortcuts.Keys.GamepadB, UndoNotices.Keys.GamepadB);
	}

	[Fact]
	public void TheirOwnPlaces_AreTheSame()
	{
		Assert.Null(MpvControlsViewModel.ActionFor(AppShortcuts.Keys.GamepadB, false, false, false)); // the player: B was never its Back
		Assert.Null(MpvControlsViewModel.ActionFor(AppShortcuts.Keys.GamepadY, false, false, false));
		Assert.Equal(TheaterKey.Close, Trailers.KeyOverTheater(AppShortcuts.Keys.GamepadB, false, false, false, repeat: false)); // the theatre closes
		Assert.Equal(TheaterKey.HoldBack, Trailers.KeyOverTheater(AppShortcuts.Keys.GamepadY, false, false, false)); // no search behind the dim
		Assert.Equal(TheaterKey.Pass, Trailers.KeyOverTheater(GamepadA, false, false, false)); // its controls keep A and the stick
		Assert.True(UndoNotices.IsWayBack(UndoNotices.Keys.GamepadB)); // a notice: back where the keyboard came from
	}

	[Fact]
	public void Y_IsNoKey_InATextBox_ButBTypesNothing()
	{
		// the text box keeps its keys: Y would be no search from inside one; B types nothing, so it steps back from a text box, as the Back key (1.7.5)
		Assert.Null(AppShortcuts.For(AppShortcuts.Keys.GamepadY, false, false, false, inTextInput: true));
		Assert.Equal(AppShortcut.Back, AppShortcuts.For(AppShortcuts.Keys.GamepadB, false, false, false, inTextInput: true));
	}

	[Fact]
	public void AHeldB_ActsOnce_AHeldYToo()
	{
		Assert.Null(AppShortcuts.For(AppShortcuts.Keys.GamepadB, false, false, false, inTextInput: false, repeat: true));
		Assert.Null(AppShortcuts.For(AppShortcuts.Keys.GamepadY, false, false, false, inTextInput: false, repeat: true));
		Assert.False(AppShortcuts.Repeats(AppShortcut.Back, AppShortcuts.Keys.GamepadB));
		Assert.True(AppShortcuts.Repeats(AppShortcut.Back, AppShortcuts.Keys.BrowserBack)); // the Back key still steps on
		Assert.Equal(GamepadBackStep.None, AppShortcuts.GamepadBack(ShortcutContext.Browsing, repeat: true, popupOpen: false, searchListOnly: false, inSearchBox: false, searchCameFromShown: false));
	}

	[Theory]
	// context, popup open, only the search list, in the search box, came from still shown => step
	[InlineData(ShortcutContext.Browsing, false, false, false, false, GamepadBackStep.Back)]
	[InlineData(ShortcutContext.SignedOut, false, false, false, false, GamepadBackStep.Back)]         // the server list and sign-in pages
	[InlineData(ShortcutContext.Player, false, false, false, false, GamepadBackStep.None)]            // the player's keys are its own
	[InlineData(ShortcutContext.Player, false, false, true, true, GamepadBackStep.None)]
	[InlineData(ShortcutContext.Browsing, true, false, false, false, GamepadBackStep.None)]           // a menu or dialog: its own B closes it
	[InlineData(ShortcutContext.Browsing, true, true, true, true, GamepadBackStep.CloseSuggestions)]  // the search list first
	[InlineData(ShortcutContext.Browsing, false, false, true, true, GamepadBackStep.LeaveSearch)]     // then back where Y came from
	[InlineData(ShortcutContext.Browsing, false, false, true, false, GamepadBackStep.Back)]           // a search ran: that page is gone, Back
	[InlineData(ShortcutContext.Browsing, false, false, false, true, GamepadBackStep.Back)]           // not in the box: the came-from is nothing
	public void B_ClosesTheInnermostThing_ThenGoesBack(ShortcutContext context, bool popup, bool searchListOnly, bool inSearch, bool cameFromShown, GamepadBackStep step) =>
		Assert.Equal(step, AppShortcuts.GamepadBack(context, repeat: false, popup, searchListOnly, inSearch, cameFromShown));

	[Fact]
	public void TheSheet_ListsBAndY_AndXForUndo()
	{
		var everywhere = ShortcutCatalog.Sections.Single(s => s.Title == "Everywhere").Entries;
		Assert.Contains(everywhere, e => e.Keys == "B on a gamepad" && e.Scope == ShortcutScope.Global && e.Chords.Single().Key == AppShortcuts.Keys.GamepadB);
		Assert.Contains(everywhere, e => e.Keys == "Y on a gamepad" && e.Description.StartsWith("Search", StringComparison.Ordinal));
		Assert.Contains(everywhere, e => e.Keys == "Ctrl+Z, X on a gamepad");
		Assert.DoesNotContain(ShortcutCatalog.Sections.SelectMany(s => s.Entries), e => e.Keys.Contains("Y on a gamepad", StringComparison.Ordinal) && e.Description.StartsWith("Undo", StringComparison.Ordinal));
	}
}
