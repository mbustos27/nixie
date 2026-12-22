using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.21.1 (accessibility audit, FR-2): Answer, Don't add, Dismiss and Remove on the Friends page take their own row out,
/// and the keyboard went with it. The choices are in <see cref="RowFocus"/>; the page's part is read as text here, since no test
/// can press a key in a WinUI window. Whether the focus really lands is the owner's hand check.
/// </summary>
public class RowFocusTests
{
	[Theory]
	[InlineData(0, 2, 0)] // the first of three goes: the row that takes its place
	[InlineData(1, 2, 1)] // the middle one: the next
	[InlineData(2, 2, 1)] // the last: the one before
	[InlineData(0, 1, 0)]
	[InlineData(1, 1, 0)]
	[InlineData(0, 0, RowFocus.FirstControl)] // the only row: out of the list, to the page's first control
	[InlineData(9999, 9999, 9998)] // the last of 10,000
	[InlineData(-1, 3, 0)] // a change that names no place
	[InlineData(7, 3, 2)]
	public void AfterARowGoes_TheNextRow_ElseThePrevious_ElseThePagesFirstControl(int removed, int left, int expected) =>
		Assert.Equal(expected, RowFocus.After(removed, left));

	[Theory]
	[InlineData(0, 2, 0)] // Answer goes to the next row's Answer
	[InlineData(1, 2, 1)] // Don't add to the next row's Don't add
	[InlineData(1, 1, 0)] // a row with one button gives that one
	[InlineData(0, 0, RowFocus.FirstControl)]
	public void TheSameButtonOfTheNextRow(int ordinal, int buttons, int expected) =>
		Assert.Equal(expected, RowFocus.Button(ordinal, buttons));

	[Fact]
	public void AHeldEnterOrA_RemovesOneRow_NotTheList()
	{
		Assert.True(RowFocus.DropsRepeat(wasKeyDown: true, isPressKey: true, onRowButton: true));
		Assert.False(RowFocus.DropsRepeat(wasKeyDown: false, isPressKey: true, onRowButton: true)); // the press itself
		Assert.False(RowFocus.DropsRepeat(wasKeyDown: true, isPressKey: false, onRowButton: true)); // a held Tab or arrow still repeats
		Assert.False(RowFocus.DropsRepeat(wasKeyDown: true, isPressKey: true, onRowButton: false)); // Enter held in the paste box is not ours
	}

	/// <summary>1.23: "Add a friend" puts the keyboard on Copy in the panel it opens: a held Enter went on to press Copy, and replaced the clipboard.</summary>
	[Fact]
	public void AHeldEnterOnAddAFriend_DoesNotGoOnToCopy()
	{
		Assert.True(RowFocus.DropsRepeat(wasKeyDown: true, isPressKey: true, onRowButton: false, onAddFlowButton: true));
		Assert.False(RowFocus.DropsRepeat(wasKeyDown: false, isPressKey: true, onRowButton: false, onAddFlowButton: true)); // the press itself opens the panel
		Assert.False(RowFocus.DropsRepeat(wasKeyDown: true, isPressKey: false, onRowButton: false, onAddFlowButton: true)); // a held Tab still walks through it

		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml.cs"));
		Assert.Contains("button is not null && IsAddFlow(button)))", code);
		Assert.Contains("if (ReferenceEquals(at, AddFriendButton) || ReferenceEquals(at, AddPanel))", code);
		Assert.Contains("CopyLinkButton.Focus(state);", code); // where the keyboard goes when the panel opens: what the repeats would have pressed
	}

	[Fact]
	public void TheFocusMoves_UnlessTheUserTookItElsewhereInTheWindow()
	{
		Assert.True(RowFocus.MayMove(focusIsNowhere: true, focusIsInThePage: false, focusedElementHasLeft: false, answering: false));
		Assert.True(RowFocus.MayMove(focusIsNowhere: false, focusIsInThePage: true, focusedElementHasLeft: false, answering: false));
		Assert.True(RowFocus.MayMove(focusIsNowhere: false, focusIsInThePage: false, focusedElementHasLeft: true, answering: false));
		Assert.True(RowFocus.MayMove(focusIsNowhere: false, focusIsInThePage: false, focusedElementHasLeft: false, answering: true));
		Assert.False(RowFocus.MayMove(focusIsNowhere: false, focusIsInThePage: false, focusedElementHasLeft: false, answering: false));
	}

	/// <summary>
	/// 1.22, found by the off-screen check: Remove on a friend (the last list of the page) left the keyboard on the top bar's Back,
	/// where WinUI drops the focus of a row with no later stop in the page; a held Enter then pressed Back. A row that held the
	/// keyboard until it went moves it on, wherever the focus was dropped; a move by the user while the row is there forgets the row.
	/// </summary>
	[Fact]
	public void ARowOfTheLastList_KeepsTheKeyboardInTheList()
	{
		Assert.True(RowFocus.MayMove(focusIsNowhere: false, focusIsInThePage: false, focusedElementHasLeft: false, answering: false, rowHeldItUntilItWent: true));

		Assert.True(RowFocus.UserMovedOn(rowButtonIsStillOnThePage: true, answering: false));
		Assert.False(RowFocus.UserMovedOn(rowButtonIsStillOnThePage: false, answering: false)); // the row went: WinUI dropped the focus there
		Assert.False(RowFocus.UserMovedOn(rowButtonIsStillOnThePage: true, answering: true)); // the row's own "Add Sam?" window has it

		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml.cs"));
		Assert.Contains("FocusManager.GotFocus += OnWindowGotFocus;", code);
		Assert.Equal(2, Regex.Matches(code, Regex.Escape("FocusManager.GotFocus -= OnWindowGotFocus;")).Count); // before each subscribe, and on leaving
		Assert.Contains("RowFocus.UserMovedOn(rowButtonIsStillOnThePage: IsWithin(button), answering: _answering)", code);
		Assert.Contains("rowHeldItUntilItWent: true", code);
	}

	// ---- the page's part, read as text

	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	/// <summary>The handlers that take their own row out. A new one added to the page belongs here and in a watched list.</summary>
	private static readonly string[] RowRemovers = ["OnAnswer", "OnDecline", "OnDismiss", "OnFriendMenu"]; // 1.23: Remove is in the friend's "..." menu

	[Fact]
	public void EveryListWhoseButtonsRemoveTheirRow_IsWatchedByThePage()
	{
		var page = XDocument.Load(Path.Combine(RepoRoot, "FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml"));
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml.cs"));

		var watched = Regex.Match(code, @"_lists = \[(?<lists>[^\]]+)\];");
		Assert.True(watched.Success, "FriendsPage.xaml.cs no longer names the lists it keeps the focus in (KeepFocusInTheLists)");
		var names = watched.Groups["lists"].Value.Split(',').Select(n => n.Trim().Replace("ViewModel.", "")).ToArray();

		var found = 0;
		foreach (var button in page.Descendants(Presentation + "Button").Where(b => RowRemovers.Contains((string?)b.Attribute("Click"))))
		{
			found++;
			var list = button.Ancestors(Presentation + "ItemsControl").First();
			var source = Regex.Match((string?)list.Attribute("ItemsSource") ?? "", @"ViewModel\.(\w+)").Groups[1].Value;
			Assert.True(names.Contains(source), $"{(string?)button.Attribute("Click")}'s list ({source}) is not one the page keeps the focus in: {string.Join(", ", names)}");
		}

		Assert.Equal(4, found); // Add, Don't add, Dismiss, and "..." with Remove in it

		// the page wires it up, drops a held key's repeats, and has its first control to fall back on
		Assert.Contains("KeepFocusInTheLists();", code);
		Assert.Contains("CollectionChanged += OnRowsChanged", code);
		Assert.Contains("CollectionChanged -= OnRowsChanged", code); // the view model outlives the page
		Assert.Contains("PreviewKeyDown += OnPagePreviewKeyDown", code);
		Assert.Contains("RowFocus.After(", code);
		Assert.Contains("RowFocus.DropsRepeat(", code);
		var fallback = Regex.Match(code, @"Control target = (\w+);").Groups[1].Value;
		Assert.Contains(page.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == fallback);
		// the first control: nothing that takes the keyboard comes before it on the page
		var first = page.Descendants().First(e => e.Name.LocalName is "Button" or "TextBox" or "HyperlinkButton" or "ToggleSwitch");
		Assert.Equal(fallback, (string?)first.Attribute(Xaml + "Name"));
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
