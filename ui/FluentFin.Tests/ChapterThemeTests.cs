using System.Xml.Linq;
using FluentFin.Themes.Editorial.Controls;

namespace FluentFin.Tests;

/// <summary>Nixie 1.18: the themes' chapter parts stay wired to the shared player (Drive-in's bulbs, Editorial's paused column).</summary>
public sealed class ChapterThemeTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Find(params string[] parts)
	{
		var relative = Path.Combine(["ui", "FluentFin", .. parts]);
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, relative);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(relative);
	}

	private static XDocument Xaml(params string[] parts) => XDocument.Load(Find(parts));

	[Fact]
	public void EditorialsColumn_ReadsPartsThePlayerStillHas()
	{
		var names = Xaml("Controls", "MpvPlayerControls.xaml").Descendants().Select(e => (string?)e.Attribute(X + "Name")).OfType<string>().ToHashSet();
		Assert.All(EditorialPlayer.Parts, part => Assert.Contains(part, names));
	}

	[Fact]
	public void EditorialsTopBarStyle_TurnsTheColumnOn_ThroughTheStyleSoASwitchTakesItOff()
	{
		var style = Xaml("Themes", "Editorial", "Editorial.xaml").Descendants()
			.Single(e => e.Name.LocalName == "Style" && (string?)e.Attribute(X + "Key") == "PlayerTopBarStyle");

		Assert.Contains(style.Elements(), s => (string?)s.Attribute("Property") == "ec:EditorialPlayer.Column" && (string?)s.Attribute("Value") == "True");
	}

	[Fact]
	public void TheSharedPlayer_ExposesItsChapters_ToThemes()
	{
		var code = File.ReadAllText(Find("Controls", "MpvPlayerControls.xaml.cs"));
		Assert.Contains("public IReadOnlyList<PlayerChapter> Chapters", code);
		Assert.Contains("public event EventHandler? ChaptersChanged", code);
	}

	[Fact]
	public void DriveInsBulbs_AreNotUnderTheHighContrastSkip_AndItsHighContrastBrushesExist()
	{
		var code = File.ReadAllText(Find("Themes", "DriveIn", "Controls", "DriveInPlayer.cs"));
		Assert.DoesNotContain("is { Parent: Grid seekCell } seek && !BulbFrame.HighContrast()", code);
		Assert.Contains("dress.Bulbs = new Canvas", code);

		var doc = Xaml("Themes", "DriveIn", "DriveIn.xaml");
		var hc = doc.Descendants().First(e => (string?)e.Attribute(X + "Key") == "HighContrast");
		var keys = hc.Elements().Select(e => (string?)e.Attribute(X + "Key")).ToHashSet();
		Assert.All(new[] { "DriveInNeonCoreBrush", "DriveInConsoleBrush", "DriveInNeonCoralBrush", "DriveInTileRestBrush" }, k => Assert.Contains(k, keys));
	}

	[Fact]
	public void TheMiniPlayersBar_HasEveryPartTheHarnessAndNarratorRelyOn()
	{
		var doc = Xaml("Controls", "MpvPlayerControls.xaml");
		var names = doc.Descendants().Select(e => (string?)e.Attribute(X + "Name")).OfType<string>().ToHashSet();
		Assert.All(new[] { "MiniButton", "MiniBar", "MiniPlayPauseButton", "MiniSeek", "MiniRestoreButton", "MiniCloseButton" }, n => Assert.Contains(n, names));
		var bars = doc.Descendants().Where(e => (string?)e.Attribute(X + "Name") is "TopBar" or "BottomBar");
		Assert.All(bars, b => Assert.Contains("VisibleFull(Controls.ControlsVisible, Controls.IsMini)", (string?)b.Attribute("Visibility")));
	}

	[Fact]
	public void TheMiniWindow_IsNotTheWindowsKeptPlace()
	{
		var keeper = File.ReadAllText(Find("Services", "WindowPlacementKeeper.cs"));
		Assert.Contains("if (MiniActive ||", keeper);
	}

	[Theory]
	[InlineData("LeaveMiniNow(\"the page is left\")")] // Back, the end of the queue, a new play
	[InlineData("LeaveMiniNow(\"the page was removed\")")] // sign-out, a server switch
	[InlineData("LeaveMiniNow(\"full screen asked\")")]
	[InlineData("LeaveMiniNow(\"Esc\")")]
	[InlineData("LeaveMiniNow(\"B\")")]
	[InlineData("PlayerEscape.For(_mpvFullScreen || _miniOn")]
	public void EveryWayOutOfTheMiniPlayer_IsWiredInThePage(string needle) =>
		Assert.Contains(needle, File.ReadAllText(Find("Views", "VideoPlayerPage.xaml.cs")));
}
