namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.2 (the Cinematic bug hunt's F6 and F8): where the window holds back a double press's second press, and where Cinematic's
/// library sends the D-pad to its header line. What each decides is Core's (PressEchoTests, LibraryHeaderReachTests); this checks the
/// app asks at the right moment: the echo first of all at the window (before the theatre, an Undo, a shortcut or the focused control,
/// its key-up with it), and the library's arrows before WinUI moves to the nearest control that way.
/// </summary>
public sealed class PressEchoWiringTests
{
	private static string Code(params string[] path) =>
		File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, "FluentFin", .. path])).Replace("\r\n", "\n", StringComparison.Ordinal);

	[Fact]
	public void TheWindow_HoldsBackAnEcho_BeforeAnythingElseSeesThePress()
	{
		var code = Code("Services", "WindowShortcuts.cs");
		Assert.Contains("root.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler(OnPreviewKeyUp), false);", code, StringComparison.Ordinal);

		var preview = code[code.IndexOf("private static void OnPreviewKeyDown(", StringComparison.Ordinal)..code.IndexOf("private static void OnKeyDown(", StringComparison.Ordinal)];
		var echo = preview.IndexOf("if (HoldsBackEcho(e))\n\t\t{\n\t\t\te.Handled = true;\n\t\t\treturn;\n\t\t}", StringComparison.Ordinal);
		Assert.True(echo > 0, "the preview holds back an echo");
		foreach (var later in new[] { "Controls.TrailerTheater.Repeats.Swallow(", "Trailers.KeyOverTheater(", "UndoNotices.IsUndoKey(", "Run(root, found," })
		{
			Assert.True(echo < preview.IndexOf(later, StringComparison.Ordinal), $"the echo is held back before {later}");
		}

		var holds = code[code.IndexOf("private static bool HoldsBackEcho(", StringComparison.Ordinal)..];
		// a press counts from when it went down (its key message's time): a second press waits in the queue while a big page is built
		Assert.Contains("var at = PressEcho.PressedAt(now, unchecked((uint)GetMessageTime()));", holds, StringComparison.Ordinal);
		Assert.Contains("PressEcho.HoldsBack(key, original, repeat, TextInput.IsTextInput(e.OriginalSource), at, ArrivalFocus.ArrivedAt, ArrivalFocus.GraceMs, _pressDownAt, _pressHeldBack, _passedPressAt)", holds, StringComparison.Ordinal);
		// the opener of the page is the last press that went through (a held-back press opens nothing)
		Assert.Contains("else\n\t\t\t{\n\t\t\t\t_passedPressAt = at;\n\t\t\t}", holds, StringComparison.Ordinal);
		// its key-up is held back with it; a press that goes through clears that, so a key-up lost to another window eats no later one
		Assert.Contains("if (held || !repeat)\n\t\t{\n\t\t\t_heldBackUp = held ? key : 0;\n\t\t}", holds, StringComparison.Ordinal);
		var up = code[code.IndexOf("private static void OnPreviewKeyUp(", StringComparison.Ordinal)..];
		Assert.Contains("if (_heldBackUp != 0 && (int)e.Key == _heldBackUp)", up, StringComparison.Ordinal);
	}

	[Fact]
	public void CinematicsLibrary_SendsTheArrowsToItsHeaderLine()
	{
		var code = Code("Themes", "Cinematic", "Views", "CinematicLibraryPage.xaml.cs");
		Assert.Contains("LibraryRoot.AddHandler(KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(LibraryRoot_KeyDown), false);", code, StringComparison.Ordinal);
		Assert.Contains("SectionTabs.AddHandler(PreviewKeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(HeaderLine_PreviewKeyDown), false);", code, StringComparison.Ordinal);
		Assert.Contains("SortFilterBar.AddHandler(PreviewKeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(HeaderLine_PreviewKeyDown), false);", code, StringComparison.Ordinal);
		Assert.Contains("LibraryHeaderReach.For(place, LibraryHeaderReach.Of((int)e.Key, (int)e.OriginalKey), lettersShown)", code, StringComparison.Ordinal);
		Assert.Contains("LibraryHeaderTarget.Sections => HeaderLine.Visibility == Visibility.Visible && SectionTabs.FocusSelected(FocusState.Keyboard),", code, StringComparison.Ordinal);

		// the places are read from the page's own parts, the A to Z before the grid (the A to Z is no part of the grid)
		var root = code[code.IndexOf("private void LibraryRoot_KeyDown(", StringComparison.Ordinal)..];
		Assert.Contains("IsWithin(source, LetterRow) ? HeaderPlace.Letters", root, StringComparison.Ordinal);
		Assert.Contains("IsWithin(source, Stage) ? HeaderPlace.Stage", root, StringComparison.Ordinal);

		// the line's look is unchanged: no new control on it
		var xaml = Code("Themes", "Cinematic", "Views", "CinematicLibraryPage.xaml");
		var line = xaml[xaml.IndexOf("x:Name=\"HeaderLine\"", StringComparison.Ordinal)..xaml.IndexOf("<!--  what is filtered  -->", StringComparison.Ordinal)];
		Assert.Contains("x:Name=\"SectionTabs\"", line, StringComparison.Ordinal);
		Assert.Contains("x:Name=\"SortFilterBar\"", line, StringComparison.Ordinal);
	}

	[Fact]
	public void CinematicsTabs_PutTheirOneStopOnTheTabShown_BeforeFocusingIt()
	{
		// 1.12.3: the strip's tab stop roves with the arrows and a tab that isn't the stop takes no focus, so after a walk along the
		// library's sections Up from the A to Z went past the section shown to the stage (the gate's clicks-reach checks it in the app)
		var code = Code("Themes", "Cinematic", "Controls", "CinematicTabStrip.cs");
		var focus = code[code.IndexOf("public bool FocusSelected(", StringComparison.Ordinal)..code.IndexOf("internal void Invoke(CinematicTab tab)", StringComparison.Ordinal)];
		var stop = focus.IndexOf("other.IsTabStop = ReferenceEquals(other, button);", StringComparison.Ordinal);
		Assert.True(stop >= 0, "FocusSelected moves the strip's one tab stop to the tab shown");
		Assert.True(stop < focus.IndexOf("return button.Focus(state);", StringComparison.Ordinal), "FocusSelected moves the stop before it focuses the tab");
	}
}
