using FluentFin.Core.Shortcuts;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): the window's one stack of notices (<see cref="UndoNotices"/>). With Home's hide notice
/// and the window's watchlist notice up together, Ctrl+Z undid the older hide (Home's own page-level Ctrl+Z won) and the two were drawn in the
/// same spot; with a gamepad no notice's Undo could be reached. Each test has its own stack (the window's <see cref="UndoNotices.Shared"/>
/// stays untouched).
/// </summary>
public sealed class UndoNoticesTests
{
	private sealed class Notice(string name)
	{
		public override string ToString() => name;
	}

	[Fact]
	public void TheNewestNoticeWithAnUndo_OwnsTheUndoKey_AndTheNextPressIsTheOlderOnes()
	{
		var stack = new UndoNotices();
		var undone = new List<string>();
		object home = new(), window = new();
		stack.Show(home, new Notice("hidden"), () => { undone.Add("hide"); stack.Gone(home); return Task.CompletedTask; }, null);
		stack.Show(window, new Notice("removed from watchlist"), () => { undone.Add("watchlist"); stack.Gone(window); return Task.CompletedTask; }, null);

		Assert.Same(window, stack.Newest!.Owner);
		Assert.True(stack.UndoNewest()); // run D: Ctrl+Z undid the older hide
		Assert.Equal(["watchlist"], undone);
		Assert.True(stack.UndoNewest());
		Assert.Equal(["watchlist", "hide"], undone);
		Assert.False(stack.UndoNewest()); // nothing left: the key is nobody's
		Assert.Null(stack.Newest);
	}

	[Fact]
	public void ANewerNoticeWithWordsOnly_OwnsNoKey_TheOneWithAnUndoKeepsIt()
	{
		var stack = new UndoNotices();
		object home = new(), window = new();
		stack.Show(home, new Notice("hidden"), () => Task.CompletedTask, () => true);
		stack.Show(window, new Notice("couldn't add"), undo: null, focus: null); // a refusal: no Undo

		Assert.Same(home, stack.Newest!.Owner);
		Assert.Equal(2, stack.Shown.Count);
	}

	[Fact]
	public void ANoticeShownAgain_KeepsItsPlaceInTheOrder_ANewOneIsTheNewest()
	{
		// Home left and come back to (its page leaves the stack and joins it again) with the same notice: the window's newer one still owns the key
		var stack = new UndoNotices();
		object home = new(), window = new();
		var hidden = new Notice("hidden");
		stack.Show(home, hidden, () => Task.CompletedTask, null);
		stack.Show(window, new Notice("watchlist"), () => Task.CompletedTask, null);
		stack.Gone(home);
		stack.Show(home, hidden, () => Task.CompletedTask, null);

		Assert.Same(window, stack.Newest!.Owner);

		stack.Show(home, new Notice("another hide"), () => Task.CompletedTask, null); // new words: the newest now
		Assert.Same(home, stack.Newest!.Owner);
	}

	[Fact]
	public void TwoNoticesOnScreen_AreNeverDrawnInTheSameSpot()
	{
		var stack = new UndoNotices();
		object home = new(), window = new();
		stack.Show(home, new Notice("hidden"), () => Task.CompletedTask, null);
		stack.Measured(home, 72);
		stack.Show(window, new Notice("watchlist"), () => Task.CompletedTask, null);
		stack.Measured(window, 50);

		// from the window's bottom edge: the older at the old spot, the newer above it with a gap
		Assert.Equal(UndoNotices.Base, stack.BottomOf(home));
		Assert.Equal(UndoNotices.Base + 72 + UndoNotices.Gap, stack.BottomOf(window));
		var lower = (Bottom: stack.BottomOf(home), Top: stack.BottomOf(home) + 72);
		var upper = (Bottom: stack.BottomOf(window), Top: stack.BottomOf(window) + 50);
		Assert.True(upper.Bottom > lower.Top, $"{lower} overlaps {upper}");

		// the older one goes: the newer one comes down to the spot
		var moved = 0;
		stack.Changed += () => moved++;
		stack.Gone(home);
		Assert.Equal(UndoNotices.Base, stack.BottomOf(window));
		Assert.Equal(1, moved);
	}

	[Theory]
	[InlineData(UndoNotices.Keys.Z, true, false, false, false, true)]       // Ctrl+Z
	[InlineData(UndoNotices.Keys.Z, true, false, false, true, false)]       // typing: the text box's own
	[InlineData(UndoNotices.Keys.Z, false, false, false, false, false)]     // Z alone is a letter
	[InlineData(UndoNotices.Keys.Z, true, true, false, false, false)]       // Ctrl+Shift+Z isn't Undo
	[InlineData(UndoNotices.Keys.Z, true, false, true, false, false)]
	[InlineData(UndoNotices.Keys.GamepadX, false, false, false, false, true)] // the gamepad's X (1.12.2, F2: it was Y, search now)
	[InlineData(UndoNotices.Keys.GamepadX, true, false, false, false, false)]
	[InlineData(UndoNotices.Keys.GamepadY, false, false, false, false, false)] // the gamepad's Y: search
	[InlineData(0x58, false, false, false, false, false)]                   // the letter X
	[InlineData(0x59, false, false, false, false, false)]                   // the letter Y
	public void TheUndoKeys_AreCtrlZ_AndTheGamepadsX(int key, bool control, bool shift, bool alt, bool typing, bool undo) =>
		Assert.Equal(undo, UndoNotices.IsUndoKey(key, control, shift, alt, typing));

	[Fact]
	public void DPadDownFromTheBottomRow_GoesOntoTheNewestUndo_AndRemembersTheWayBack()
	{
		var stack = new UndoNotices();
		object home = new(), window = new(), card = new();
		var focused = new List<string>();
		Assert.False(stack.Enter(card)); // no notice: the keyboard stays on the row

		stack.Show(home, new Notice("hidden"), () => Task.CompletedTask, () => { focused.Add("home"); return true; });
		stack.Show(window, new Notice("refused"), undo: null, focus: null);
		Assert.True(stack.Enter(card));
		Assert.Equal(["home"], focused); // the one with an Undo, not the newer words-only one
		Assert.Same(card, stack.CameFrom);

		stack.Left();
		Assert.Null(stack.CameFrom);
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m1): Home's notice with its kind off is in the stack, not drawn: Ctrl+Z and X are its Undo (it is the newest),
	/// but it takes no place over the window's notice and D-pad Down goes to the notice that is drawn. Before, nothing was in the stack,
	/// and Ctrl+Z after a removal with its notice off did nothing.
	/// </summary>
	[Fact]
	public void ANoticeNotDrawn_StillOwnsTheUndoKey_ButTakesNoPlace_AndNoKeyboard()
	{
		var stack = new UndoNotices();
		object home = new(), window = new(), card = new();
		var undone = new List<string>();
		var focused = new List<string>();
		stack.Show(window, new Notice("watchlist"), () => { undone.Add("watchlist"); return Task.CompletedTask; }, () => { focused.Add("window"); return true; });
		stack.Measured(window, 50);
		stack.Show(home, new Notice("removed (its kind off)"), () => { undone.Add("removal"); stack.Gone(home); return Task.CompletedTask; },
			() => { focused.Add("home"); return true; }, drawn: false);
		stack.Measured(home, 72); // its panel's last height: not drawn, it counts for nothing

		Assert.Same(home, stack.Newest!.Owner);
		Assert.False(stack.Newest.Drawn);
		var window2 = new object();
		stack.Show(window2, new Notice("season marked"), undo: null, focus: null);
		Assert.Equal(UndoNotices.Base + 50 + UndoNotices.Gap, stack.BottomOf(window2)); // above the window's only, not the silent one too

		Assert.True(stack.Enter(card));
		Assert.Equal(["window"], focused); // the one drawn: the silent one has no button to go to

		Assert.True(stack.UndoNewest()); // Ctrl+Z: the removal's Undo, the newest
		Assert.Equal(["removal"], undone);
		Assert.True(stack.UndoNewest());
		Assert.Equal(["removal", "watchlist"], undone);
	}

	/// <summary>
	/// Nixie 1.14.1 (the review of BH-1141-m1): the gamepad's hint bar sits above the notices drawn (the shell reads <see cref="UndoNotices.Shown"/>);
	/// Home's notice with its kind off isn't drawn, so the bar stays where it was, not a notice's height higher over nothing for its 10 s. Its X
	/// (Undo) still shows: the key is the silent notice's.
	/// </summary>
	[Fact]
	public void ANoticeNotDrawn_LeavesTheGamepadHints_WhereTheyWere()
	{
		var stack = new UndoNotices();
		object home = new(), window = new();
		stack.Show(home, new Notice("removed (its kind off)"), () => Task.CompletedTask, () => true, drawn: false);
		stack.Measured(home, 72);

		Assert.Empty(stack.Shown);
		Assert.Equal(PadHints.OwnBottom, PadHints.Bottom(stack.Shown.Select(x => x.Height))); // no notice under the hints
		Assert.Contains(PadHints.For(canGoBack: true, undo: stack.Newest is not null), x => x is { Button: "X", Words: "Undo" });

		stack.Show(window, new Notice("watchlist"), () => Task.CompletedTask, () => true);
		stack.Measured(window, 72);
		Assert.Equal([window], stack.Shown.Select(x => x.Owner));
		Assert.Equal(UndoNotices.Base + 72 + UndoNotices.Gap, PadHints.Bottom(stack.Shown.Select(x => x.Height))); // above the drawn one only
	}

	[Theory]
	[InlineData(UndoNotices.Keys.Up, true)]
	[InlineData(UndoNotices.Keys.GamepadDPadUp, true)]
	[InlineData(UndoNotices.Keys.GamepadB, true)]
	[InlineData(UndoNotices.Keys.Escape, true)]
	[InlineData(0x28, false)] // Down stays on the notice
	[InlineData(0xC3, false)] // A presses the button
	public void TheWayBackFromANotice_IsUpBOrEsc(int key, bool back) => Assert.Equal(back, UndoNotices.IsWayBack(key));

	// the window's notice, between two of its marks
	private static string ToastCode(string from, string to)
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		var code = File.ReadAllText(Path.Combine(dir!.FullName, "FluentFin", "Controls", "UndoToast.cs"));
		var start = code.IndexOf(from, StringComparison.Ordinal);
		Assert.True(start >= 0, from);
		var end = code.IndexOf(to, start, StringComparison.Ordinal);
		Assert.True(end > start, to);
		return code[start..end];
	}

	/// <summary>
	/// Nixie 1.22 (a gamepad's X turns subtitles on or off in the player): a notice left over from browsing stays up when a video
	/// starts, and its Undo's tooltip went on saying "Undo (Ctrl+Z, or X on a gamepad)" while neither key is the notice's there.
	/// While the player is open the button names no key, to the eye and to Narrator; the notice and its Undo stay; the keys are
	/// named again when the player closes. The notice follows the player opening and closing while it shows.
	/// </summary>
	[Fact]
	public void ANoticeUpBeforeThePlayerOpens_NamesNoKeyWhileItIsOpen_AndNamesThemAgainAfter()
	{
		var browsing = UndoNotices.HelpFor(playerOpen: false);
		Assert.Equal("Undo (Ctrl+Z, or X on a gamepad)", browsing.Tip);
		Assert.Equal("Control+Z", browsing.Accelerator);
		var playing = UndoNotices.HelpFor(playerOpen: true);
		Assert.Equal("Undo", playing.Tip);
		Assert.Equal("", playing.Accelerator);
		Assert.Equal(browsing, UndoNotices.HelpFor(playerOpen: false)); // back as it was once the player closes

		// the notice hears the player open and close, and says its keys again for where the app is then
		var listen = ToastCode("public static void Listen()", "private static void Show(");
		Assert.Contains("App.GetService<Services.PlayerChrome>().PropertyChanged +=", listen, StringComparison.Ordinal);
		Assert.Contains("e.PropertyName == nameof(Services.PlayerChrome.IsPlayerOpen)", listen, StringComparison.Ordinal);
		Assert.Contains("TryEnqueue(SayUndoKeys)", listen, StringComparison.Ordinal);
		var say = ToastCode("private static void SayUndoKeys()", "private static void Show(");
		Assert.Contains("UndoNotices.HelpFor(App.GetService<Services.PlayerChrome>().IsPlayerOpen)", say, StringComparison.Ordinal);
		Assert.Contains("ToolTipService.SetToolTip(undo, help.Tip);", say, StringComparison.Ordinal);
		Assert.Contains("AutomationProperties.SetAcceleratorKey(undo, help.Accelerator);", say, StringComparison.Ordinal);
		// a notice that went leaves no button behind to be written to
		Assert.Contains("s_undo = null;", ToastCode("private static void Close()", "UndoNotices.Shared.Gone(s_owner);"), StringComparison.Ordinal);
	}

	/// <summary>
	/// Nixie 1.22: a notice that arrives while the player is open (a change made from it) starts with no key named: the button is
	/// set from where the app is as the notice is made, by the one rule, and what Narrator hears names no key either. No key's
	/// name is written into the notice anywhere else.
	/// </summary>
	[Fact]
	public void ANoticeThatArrivesWhileThePlayerIsOpen_NamesNoKey()
	{
		var playing = UndoNotices.HelpFor(playerOpen: true);
		foreach (var text in new[] { playing.Tip, playing.Accelerator, playing.Said })
		{
			Assert.DoesNotContain("Ctrl", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("Control", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("gamepad", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("X", text, StringComparison.Ordinal);
		}

		Assert.Equal(" Undo is on the notice.", playing.Said);
		Assert.Equal(" Undo with Control+Z.", UndoNotices.HelpFor(playerOpen: false).Said);

		var show = ToastCode("private static void Show(", "private static Core.Contracts.Services.ILocalSettingsService Settings");
		var made = show.IndexOf("s_undo = undo;", StringComparison.Ordinal);
		Assert.True(made > 0);
		Assert.StartsWith("SayUndoKeys();", show[(made + "s_undo = undo;".Length)..].TrimStart(), StringComparison.Ordinal);
		Assert.Contains("message + UndoNotices.HelpFor(App.GetService<Services.PlayerChrome>().IsPlayerOpen).Said", show, StringComparison.Ordinal);
		// the rule's words are the only ones: the notice's own code names no key
		var whole = ToastCode("internal static class UndoToast", "private static bool IsWithin(");
		Assert.DoesNotContain("\"Undo (Ctrl+Z", whole, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Control+Z\"", whole, StringComparison.Ordinal);
		Assert.DoesNotContain("Undo with Control+Z", whole, StringComparison.Ordinal);
	}

	/// <summary>1.23.12: the watch party's bar docked under the pages: only what is placed from the window's edge stands higher, and D-pad Down goes to it when no notice takes it.</summary>
	[Fact]
	public void TheDockedBar_LiftsTheWindowsNotices_AndTakesDownLast()
	{
		var notices = new UndoNotices();
		object toast = new(), card = new();
		var (moves, went) = (0, "");
		notices.Changed += () => moves++;
		Assert.False(notices.Enter(card));
		notices.SetDock(72, () => { went = "bar"; return true; });
		notices.SetDock(72, () => { went = "bar"; return true; });
		Assert.Equal(1, moves); // the same height again moves nothing
		Assert.Equal((UndoNotices.Base, UndoNotices.Base + 72), (notices.BottomOf(toast), notices.WindowBottomOf(toast)));
		Assert.True(notices.Enter(card));
		Assert.Equal(("bar", card), (went, notices.CameFrom));
		notices.Show(toast, new object(), () => Task.CompletedTask, () => { went = "undo"; return true; });
		notices.Enter(card);
		Assert.Equal("undo", went);
		notices.Gone(toast);
		notices.SetDock(0, null);
		Assert.Equal((0, false), (notices.Dock, notices.Enter(card)));
	}
}
