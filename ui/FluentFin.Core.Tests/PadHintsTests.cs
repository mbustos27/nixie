using System.Xml.Linq;
using FluentFin.Core.Shortcuts;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.13 (qol #21, the QOL pass of 2026-12-07): the footer's gamepad hints on the browsing pages.</summary>
public sealed class PadHintsTests
{
	[Theory]
	[InlineData(0xC3, 0xC3)] // A
	[InlineData(0x1B, 0xC4)] // B, handed on as Esc
	[InlineData(0x26, 0xCB)] // the D-pad's Up, handed on as Up
	[InlineData(0xCF, 0xCF)] // Menu
	[InlineData(0xDA, 0xDA)] // the right stick's last
	public void AGamepadsButtons_ArePad(int key, int original) => Assert.True(PadHints.IsPad(key, original));

	[Theory]
	[InlineData(0x1B, 0x1B)] // Esc
	[InlineData(0x26, 0x26)] // Up
	[InlineData(0x0D, 0x0D)] // Enter
	[InlineData(0xC2, 0xC2)] // below the pad's range
	[InlineData(0xDB, 0xDB)] // [ (above it)
	public void TheKeyboardsKeys_AreNot(int key, int original) => Assert.False(PadHints.IsPad(key, original));

	[Fact]
	public void TheHints_SayWhatEachButtonDoesHere_BackOnlyWithAPageToGoBackTo()
	{
		Assert.Equal("A  Select   ·   B  Back   ·   Y  Search   ·   Menu  More options", PadHints.Line(PadHints.For(canGoBack: true)));
		Assert.Equal("A  Select   ·   Y  Search   ·   Menu  More options", PadHints.Line(PadHints.For(canGoBack: false)));
		Assert.Equal("A  Select   ·   B  Back   ·   Y  Search   ·   Menu  More options   ·   X  Undo", PadHints.Line(PadHints.For(true, undo: true)));
	}

	// a notice (Undo after a removal, a season marked) sits at the bottom centre, 640 wide at most: the hints go above the stack
	[Fact]
	public void TheHints_SitAboveTheNotices_NeverOverOne()
	{
		Assert.Equal(PadHints.OwnBottom, PadHints.Bottom([]));
		Assert.Equal(UndoNotices.Base + 60 + UndoNotices.Gap, PadHints.Bottom([60]));
		Assert.Equal(UndoNotices.Base + 60 + UndoNotices.Gap + 70 + UndoNotices.Gap, PadHints.Bottom([60, 70]));
		Assert.Equal(UndoNotices.Base + 56 + UndoNotices.Gap, PadHints.Bottom([0])); // shown, not measured yet: at least its MinHeight
		Assert.True(PadHints.Bottom([0]) > UndoNotices.Base + 56); // its top edge
	}

	[Theory]
	[InlineData(100, 100, 100, 100, false)] // a replay where the mouse stands
	[InlineData(100, 100, 101.5, 98.5, false)] // a jitter
	[InlineData(100, 100, 103, 100, true)]
	[InlineData(100, 100, 100, 96, true)]
	public void OnlyAMouseThatReallyMoved_HidesThem(double x0, double y0, double x, double y, bool moved) =>
		Assert.Equal(moved, PadHints.PointerMoved(x0, y0, x, y));

	// they match what the buttons do (the shortcuts sheet's words): Y is search, B is Back
	[Fact]
	public void TheHints_AgreeWithTheShortcutsSheet()
	{
		var sheet = ShortcutCatalog.Sections.SelectMany(s => s.Entries).ToList();
		Assert.Contains(sheet, s => s.Keys == "Y on a gamepad" && s.Description.StartsWith("Search", StringComparison.Ordinal));
	}

	[Fact]
	public void TheShell_DrawsThemOverThePage_NeverOverThePlayer_AndHidesThemOnTheMouseOrKeyboard()
	{
		var root = Find();
		var xaml = XDocument.Load(Path.Combine(root, "FluentFin", "Views", "ShellPage.xaml"));
		XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation", x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var bar = Assert.Single(xaml.Descendants(p + "Border"), b => (string?)b.Attribute(x + "Name") == "PadHintBar");
		Assert.Equal(("False", "Collapsed", "1", "Bottom"), ((string?)bar.Attribute("IsHitTestVisible"), (string?)bar.Attribute("Visibility"), (string?)bar.Attribute("Grid.Row"), (string?)bar.Attribute("VerticalAlignment")));
		var code = File.ReadAllText(Path.Combine(root, "FluentFin", "Views", "ShellPage.xaml.cs"));
		Assert.Contains("var show = _padInUse && Chrome.IsNavigationVisible;", code, StringComparison.Ordinal);
		Assert.Contains("PadHintBar.Margin = new Thickness(0, 0, 24, FluentFin.Core.Shortcuts.PadHints.Bottom(notices.Select(n => n.Height)));", code, StringComparison.Ordinal);
		Assert.Contains("FluentFin.Core.UndoNotices.Shared.Changed += OnNoticesForPadHints;", code, StringComparison.Ordinal);
		Assert.Contains("root.AddHandler(PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnAnyPointerMoved), true);", code, StringComparison.Ordinal);
		Assert.Contains("if (_padInUse && was is { } w && FluentFin.Core.Shortcuts.PadHints.PointerMoved(w.X, w.Y, at.X, at.Y))", code, StringComparison.Ordinal);
		Assert.Contains("PadInUse(FluentFin.Core.Shortcuts.PadHints.IsPad((int)e.Key, (int)e.OriginalKey))", code, StringComparison.Ordinal);
	}

	private static string Find()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new InvalidOperationException("ui folder not found");
	}
}
