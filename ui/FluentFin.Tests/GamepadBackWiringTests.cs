namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.2 (F2): where the window hears a gamepad's B. What B does is decided in one place (Core's AppShortcuts.GamepadBack, its
/// GamepadKeysTests); this checks the window asks it at the right moment: last, in a bubbling KeyDown at the root, so a menu, flyout,
/// dialog, Editorial's details or a notice takes its own B first; except in the search box, whose text box keeps an Esc for itself, so
/// the window never heard it there. And that it knows B when it comes: WinUI hands B to the page as Esc, B only its OriginalKey
/// (AppShortcuts.KeyOf); read from the Key, B did nothing anywhere (the basics gate's clicks-pad: B left the keyboard in the search box,
/// and after a search B went nowhere).
/// </summary>
public sealed class GamepadBackWiringTests
{
	private static string Code() =>
		File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "WindowShortcuts.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);

	[Fact]
	public void B_IsHeardLast_AtTheRoot_AndFirst_InTheSearchBox()
	{
		var code = Code();
		Assert.Contains("root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDown), false);", code, StringComparison.Ordinal);

		var preview = code[code.IndexOf("private static void OnPreviewKeyDown(", StringComparison.Ordinal)..code.IndexOf("private static void OnKeyDown(", StringComparison.Ordinal)];
		const string bTest = "if (AppShortcuts.IsGamepadBack(AppShortcuts.KeyOf((int)e.Key, (int)e.OriginalKey),";
		var b = preview[preview.IndexOf(bTest, StringComparison.Ordinal)..];
		b = b[..(b.IndexOf("\t\t\treturn;\n\t\t}", StringComparison.Ordinal) + 1)];
		Assert.Contains("if (TitleBarControl.IsInSearch(e.OriginalSource as DependencyObject))", b, StringComparison.Ordinal);
		Assert.Contains("TakeGamepadB(root, e);", b, StringComparison.Ordinal);
		// the shortcut map's Back never runs for B ahead of the page: the preview returns before Run
		Assert.InRange(preview.IndexOf(bTest, StringComparison.Ordinal), 0, preview.IndexOf("Run(root, found,", StringComparison.Ordinal));

		var bubbling = code[code.IndexOf("private static void OnKeyDown(", StringComparison.Ordinal)..];
		Assert.Contains("if (e.Handled || sender is not UIElement root)", bubbling, StringComparison.Ordinal);
		Assert.Contains(bTest + " Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu)))\n\t\t{\n\t\t\tTakeGamepadB(root, e);", bubbling, StringComparison.Ordinal);
		Assert.Contains("AppShortcuts.GamepadBack(CurrentContext(), e.KeyStatus.WasKeyDown, popupOpen, searchListOnly, inSearch, inSearch && TitleBarControl.SearchCameFromShown())", bubbling, StringComparison.Ordinal);
	}
}
