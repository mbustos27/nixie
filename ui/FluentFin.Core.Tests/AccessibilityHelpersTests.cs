using FluentFin.Core.Accessibility;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (accessibility): the two small decisions behind what Narrator hears and what large text gets.
/// <see cref="SpokenOnce"/>: a changed line is said once. <see cref="TextScaledSize"/>: a fixed box grows with Windows' text size.
/// </summary>
public class AccessibilityHelpersTests
{
	[Fact]
	public void WhatALineShowsAsItOpens_IsNotNews()
	{
		var line = new SpokenOnce();
		line.Seed("Not watching with anyone.", shown: true);

		Assert.False(line.ShouldSay("Not watching with anyone.", shown: true)); // Narrator reads a window as it opens
		Assert.True(line.ShouldSay("Sam joined.", shown: true));
	}

	[Fact]
	public void TheSameWords_AreSaidOnce()
	{
		var line = new SpokenOnce();
		line.Seed("", shown: true);

		Assert.True(line.ShouldSay("Your code is copied.", shown: true));
		Assert.False(line.ShouldSay("Your code is copied.", shown: true)); // its Visibility changed in the same breath, or the window was resized
		Assert.False(line.ShouldSay("  Your code is copied. ", shown: true));
	}

	[Fact]
	public void AfterTheLineEmptiedOrWentAway_TheSameWordsAreNewsAgain()
	{
		var line = new SpokenOnce();
		line.Seed("", shown: false);

		Assert.True(line.ShouldSay("Join this unknown host anyway?", shown: true));
		Assert.False(line.ShouldSay("", shown: true)); // the question was answered: nothing to say
		Assert.True(line.ShouldSay("Join this unknown host anyway?", shown: true)); // asked again: said again

		Assert.False(line.ShouldSay("Join this unknown host anyway?", shown: false)); // its panel collapsed
		Assert.True(line.ShouldSay("Join this unknown host anyway?", shown: true));
	}

	[Fact]
	public void AHiddenLine_AndAnEmptyOne_SayNothing()
	{
		var line = new SpokenOnce();
		line.Seed(null, shown: true);

		Assert.False(line.ShouldSay("Couldn't reach the friend inbox.", shown: false));
		Assert.False(line.ShouldSay(null, shown: true));
		Assert.False(line.ShouldSay("   ", shown: true));
	}

	[Fact]
	public void ALineNeverSeeded_TakesItsFirstWordsAsKnown()
	{
		var line = new SpokenOnce();

		Assert.False(line.ShouldSay("Signing in…", shown: true)); // a change that came before the line was on screen
		Assert.True(line.ShouldSay("Signed in.", shown: true));
	}

	[Theory]
	[InlineData(1.0, 148)] // 100%: the card as designed, to the pixel
	[InlineData(1.3, 177)] // the audit's first clipped size: 94 px of text is 122.2 now, 28.2 more, rounded up
	[InlineData(1.5, 195)]
	[InlineData(2.0, 242)]
	[InlineData(2.25, 266)] // Windows' largest
	[InlineData(3.0, 266)] // never beyond it
	[InlineData(0.5, 148)] // never smaller than designed
	[InlineData(double.NaN, 148)]
	public void TheOtherDevicesCard_GrowsByWhatItsTextGrows(double textScale, double expected) =>
		Assert.Equal(expected, TextScaledSize.Height(148, 94, textScale));

	[Fact]
	public void AtEveryTextSize_TheCardsFiveLinesFit()
	{
		// the card: 148 high, 1 px border and 12 px margin top and bottom, five lines of 16 + 22 + 16 + 24 + 16 at 100%
		for (var scale = 1.0; scale <= TextScaledSize.Largest; scale += 0.05)
		{
			var room = TextScaledSize.Height(148, 94, scale) - 2 - 24;
			Assert.True(94 * scale <= room, $"at {scale:P0} the lines need {94 * scale:0.#} and have {room:0.#}");
		}
	}

	[Fact]
	public void TheCardsCode_UsesTheSameNumbersAsItsXaml()
	{
		var root = FindRepoRoot();
		var xaml = File.ReadAllText(Path.Combine(root, "FluentFin", "Controls", "OtherDeviceButton.xaml"));
		var code = File.ReadAllText(Path.Combine(root, "FluentFin", "Controls", "OtherDeviceButton.xaml.cs"));

		Assert.Contains("Height=\"148\"", xaml);
		Assert.Contains("internal const double DesignedHeight = 148;", code);
		Assert.Contains("internal const double TextHeight = 94;", code);
		Assert.Contains("TextScaledSize.Height(DesignedHeight, TextHeight, s_settings.TextScaleFactor)", code);
		Assert.Contains("TextScaleFactorChanged -= OnTextSizeChanged", code); // the setting outlives the card
	}

	[Fact]
	public void WatchTogether_Scrolls()
	{
		var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(FindRepoRoot(), "FluentFin", "Dialogs", "Views", "WatchTogetherDialog.xaml"));
		System.Xml.Linq.XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
		var content = Assert.Single(xaml.Root!.Elements().Where(e => !e.Name.LocalName.Contains('.')));

		Assert.Equal(p + "ScrollViewer", content.Name);
		Assert.Equal("Auto", (string?)content.Attribute("VerticalScrollBarVisibility"));
		Assert.Equal("Disabled", (string?)content.Attribute("HorizontalScrollBarVisibility"));
		// everything the dialog shows is inside it, the last button too
		Assert.Contains(content.Descendants(p + "Button"), b => (string?)b.Attribute("Content") == "Leave the watch party");
	}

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
