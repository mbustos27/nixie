using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.24 (the owner: "really work on the up next on drive in"): near an item's end Drive-in's player showed the shared
/// Next prompt alone, two small buttons in a corner with the next item's name only in a tooltip, under a console of nixie
/// tubes. A marquee stands over the prompt now: UP NEXT, what plays next, and the seconds in tubes. What it says and when it
/// stands (<see cref="DriveInNext"/>), and that it is only a sign: the row, its buttons and their keys stay the shared
/// player's, the other themes get nothing, and everything it hooks is taken back.
/// </summary>
public sealed class DriveInPlayerUpNextTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	[Theory]
	[InlineData(true, false, false, 1920, 1080, true)]
	[InlineData(true, false, false, 1280, 800, true)]
	[InlineData(false, false, false, 1920, 1080, false)] // nothing next, not near the end, or "Still watching?" asks: no board
	[InlineData(true, true, false, 1920, 1080, false)]   // the mini player hides the prompt, and the board with it
	[InlineData(true, false, true, 1920, 1080, false)]   // "Skip this every episode?" stands over the prompt: not both
	[InlineData(true, false, false, 600, 800, false)]    // a player too small for a board: the prompt alone
	[InlineData(true, false, false, 1280, 400, false)]
	public void TheBoardStands_OnlyWithThePrompt_AndOnlyWhereThereIsRoom(bool pill, bool mini, bool asking, double width, double height, bool stands) =>
		Assert.Equal(stands, DriveInNext.Stands(pill, mini, asking, width, height));

	[Fact]
	public void TheBoardNamesWhatPlaysNext_AndFallsBackToThePromptsWords()
	{
		Assert.Equal("S2 E1 · The Return", DriveInNext.Title("  S2 E1 · The Return ", "Next episode"));
		Assert.Equal("Next episode", DriveInNext.Title(null, "Next episode"));
		Assert.Equal("Next episode", DriveInNext.Title("   ", "Next episode"));
		Assert.Equal("UP NEXT", DriveInNext.Heading);
	}

	[Fact]
	public void TheCount_IsTwoTubes_AndNoneWithoutACountdown()
	{
		Assert.Equal("10", DriveInNext.Count(10));
		Assert.Equal("08", DriveInNext.Count(8));
		Assert.Equal("00", DriveInNext.Count(0));
		Assert.Equal("00", DriveInNext.Count(-3));
		Assert.Equal("40", DriveInNext.Count(40)); // at 0.25× the 10 seconds are 40
		Assert.Equal("120", DriveInNext.Count(120));
		Assert.Equal("", DriveInNext.Count(null)); // auto-play off, or the countdown stopped
	}

	[Fact]
	public void TheCountSaysWhatItCounts_AndThatItHoldsWhilePaused()
	{
		Assert.Equal("STARTS IN", DriveInNext.CountCaption(paused: false));
		Assert.Equal("PAUSED", DriveInNext.CountCaption(paused: true));
		Assert.Equal("Starts in 8 seconds", DriveInNext.CountSpoken(8, paused: false));
		Assert.Equal("Starts in 1 second", DriveInNext.CountSpoken(1, paused: false));
		Assert.Equal("Paused, 8 seconds before it starts", DriveInNext.CountSpoken(8, paused: true));
		Assert.Equal("", DriveInNext.CountSpoken(null, paused: false));
	}

	[Fact]
	public void OnlyDriveInDressesThePromptRow_AndItsStyleSetsNothingElse()
	{
		var row = Xaml("Controls", "MpvPlayerControls.xaml").Descendants().Single(e => (string?)e.Attribute(X + "Name") == "PillRow");
		Assert.Equal("PlayerPromptRowStyle", row.Attributes().Single(a => a.Name.LocalName == "ThemeStyle.Key").Value);

		foreach (var theme in new[] { "Cinematic", "Editorial" })
		{
			Assert.DoesNotContain(Xaml("Themes", theme, theme + ".xaml").Descendants(), e => (string?)e.Attribute(X + "Key") == "PlayerPromptRowStyle");
		}

		var style = Xaml("Themes", "DriveIn", "DriveIn.xaml").Descendants().Single(e => (string?)e.Attribute(X + "Key") == "PlayerPromptRowStyle");
		Assert.Equal("StackPanel", (string?)style.Attribute("TargetType"));
		var setter = Assert.Single(style.Elements(), e => e.Name.LocalName == "Setter");
		Assert.Equal("dc:DriveInPlayer.UpNext", (string?)setter.Attribute("Property"));
	}

	[Fact]
	public void TheBoardIsASign_NeverAControl()
	{
		var board = Xaml("Themes", "DriveIn", "Controls", "UpNextMarquee.xaml").Root!;
		Assert.Equal("False", (string?)board.Attribute("IsHitTestVisible")); // a press on it goes to the video, as beside the buttons
		Assert.Equal("False", (string?)board.Attribute("IsTabStop"));
		Assert.Equal("Dark", (string?)board.Attribute("RequestedTheme")); // a lit sign, in every palette
		Assert.DoesNotContain(board.Descendants(), e => e.Name.LocalName is "Button" or "HyperlinkButton" or "ToggleButton");
		var ids = board.Descendants().Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.AutomationId")?.Value).OfType<string>().ToList();
		Assert.Equal(["UpNextHeading", "UpNextTitle", "UpNextCount"], ids);
		// two lines at most, then an ellipsis: a long title never grows the board over the video
		var title = board.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "TitleText");
		Assert.Equal("2", (string?)title.Attribute("MaxLines"));
		Assert.Equal("CharacterEllipsis", (string?)title.Attribute("TextTrimming"));

		var code = Code("Themes", "DriveIn", "Controls", "DriveInPlayer.UpNext.cs") + Code("Themes", "DriveIn", "Controls", "UpNextMarquee.xaml.cs");
		Assert.DoesNotContain(".Focus(", code);
		Assert.DoesNotContain("AllowFocusOnInteraction", code);
		Assert.DoesNotContain("IsTabStop", code);
	}

	[Fact]
	public void WhatTheBoardHooks_IsTakenBack()
	{
		var code = Code("Themes", "DriveIn", "Controls", "DriveInPlayer.UpNext.cs");
		// every event it listens to has its "-=" (the view model outlives nothing of the board; the row and its host neither)
		foreach (Match hook in Regex.Matches(code, @"(?<target>[\w.]+)\.(?<event>\w+) \+= "))
		{
			var target = hook.Groups["target"].Value.Replace("controls", "old");
			Assert.True(
				code.Contains($"{hook.Groups["target"].Value}.{hook.Groups["event"].Value} -= ", StringComparison.Ordinal)
				|| code.Contains($"{target}.{hook.Groups["event"].Value} -= ", StringComparison.Ordinal)
				|| code.Contains($".{hook.Groups["event"].Value} -= dress.Sized", StringComparison.Ordinal),
				$"{hook.Value.Trim()} is never taken back");
		}

		Assert.Equal(Regex.Matches(code, @"\.RegisterPropertyChangedCallback\(").Count, Regex.Matches(code, @"\.UnregisterPropertyChangedCallback\(").Count);
		// when the row leaves the window, and when the theme goes
		Assert.Contains("dress.Unloaded = (_, _) =>", code);
		Assert.Matches(@"if \(!on\)\s*\{[^}]*\{[^}]*UnhookNext\(old\);", code);
		Assert.Contains("host.Children.Remove(board);", code);
	}

	private static XDocument Xaml(params string[] parts) => XDocument.Load(Path.Combine([RepoRoot, "FluentFin", .. parts]));

	private static string Code(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot, "FluentFin", .. parts]));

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
