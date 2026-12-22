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

		// 1.21: a snapped window's rectangle (not in its WINDOWPLACEMENT) is taken before any change, and put back after the placement
		var page = MiniPage();
		var apply = page[page.IndexOf("private void ApplyEnter()", StringComparison.Ordinal)..];
		var taken = apply.IndexOf("WindowPlacementKeeper.BeginMini();", StringComparison.Ordinal);
		Assert.True(taken > 0 && taken < apply.IndexOf("maximized.Restore();", StringComparison.Ordinal) && taken < apply.IndexOf("SetPresenter(onTop)", StringComparison.Ordinal));
		var leave = page[page.IndexOf("private void LeaveMini(bool settleNow)", StringComparison.Ordinal)..];
		Assert.True(leave.IndexOf("SetWindowPlacement(", StringComparison.Ordinal) is > 0 and var put && put < leave.IndexOf("WindowPlacementKeeper.EndMini();", StringComparison.Ordinal));
		Assert.Contains("PutBack(before, \"the mini player\");", keeper);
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

	private static string MiniPage() => File.ReadAllText(Find("Views", "VideoPlayerPage.MiniPlayer.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);

	/// <summary>Review M1: a step of ApplyEnter that throws must be undone, so the window is "on" before its first change.</summary>
	[Fact]
	public void ApplyEnter_MarksTheMiniPlayerOn_BeforeItsFirstChangeToTheWindow()
	{
		var code = MiniPage();
		var apply = code[code.IndexOf("private void ApplyEnter()", StringComparison.Ordinal)..];
		var on = apply.IndexOf("_miniOn = true;", StringComparison.Ordinal);
		Assert.True(on > 0);
		Assert.True(on < apply.IndexOf("WindowPlacementKeeper.BeginMini();", StringComparison.Ordinal));
		Assert.True(on < apply.IndexOf("App.MainWindow.MinWidth = 0;", StringComparison.Ordinal));
		Assert.True(on < apply.IndexOf("appWindow.SetPresenter(onTop);", StringComparison.Ordinal));
		Assert.Equal(1, apply.Split("_miniOn = true;").Length - 1);
	}

	/// <summary>Review M2: F (full screen) asked while P waited for full screen to end cancels the pending enter.</summary>
	[Fact]
	public void AnEnterThatWaitedForFullScreen_IsCancelled_WhenFullScreenWasAskedMeanwhile()
	{
		var code = MiniPage();
		var wait = code[code.IndexOf("private async Task EnterMiniAsync()", StringComparison.Ordinal)..];
		var guard = wait.IndexOf("_navigatedFrom || App.IsClosing || _mpvFullScreen || _switch.Target", StringComparison.Ordinal);
		Assert.True(guard > 0);
		Assert.True(guard < wait.IndexOf("ApplyEnter();", StringComparison.Ordinal));
		Assert.Contains("_miniSwitch.Failed();", wait[guard..wait.IndexOf("ApplyEnter();", StringComparison.Ordinal)]);
	}

	/// <summary>Review m2: a forced leave uncloaks the window (a leave waiting on its timer had cloaked it).</summary>
	[Fact]
	public void AForcedLeave_UncloaksTheWindow()
	{
		var code = MiniPage();
		var now = code[code.IndexOf("private void LeaveMiniNow(string why)", StringComparison.Ordinal)..];
		now = now[..now.IndexOf("private void StartMiniTimer", StringComparison.Ordinal)];
		Assert.Contains("Cloak(false);", now);
	}

	/// <summary>Review m3: the bar stays in the tree while playing (clear, not collapsed), so Tab can reach Back to full and Close.</summary>
	[Fact]
	public void TheMiniBar_WhilePlaying_IsClearNotCollapsed()
	{
		var code = File.ReadAllText(Find("Controls", "MpvPlayerControls.Mini.cs"));
		Assert.Contains("MiniBar.Visibility = c.IsMini ? Visibility.Visible : Visibility.Collapsed;", code);
		Assert.Contains("MiniBar.Opacity = show ? 1 : 0;", code);
		Assert.Contains("MiniBar.IsHitTestVisible = show;", code);
	}

	/// <summary>Review m4: the Still-watching prompt sits in the hidden pill row, so asking it takes the window back to full.</summary>
	[Fact]
	public void TheStillWatchingPrompt_IsInThePillRow_AndLeavesTheMiniPlayer()
	{
		var doc = Xaml("Controls", "MpvPlayerControls.xaml");
		var row = doc.Descendants().First(e => (string?)e.Attribute(X + "Name") == "PillRow");
		Assert.Contains(row.Descendants(), e => (string?)e.Attribute(X + "Name") == "StillWatching");
		Assert.Contains(row.Descendants(), e => (string?)e.Attribute(X + "Name") == "NextPill");
		Assert.Contains("IsStillPromptVisible) && c.IsMini", File.ReadAllText(Find("Controls", "MpvPlayerControls.Mini.cs")));
	}
}
