using System.Xml.Linq;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M2): the player's bottom bar folds into its More menu as the window narrows, by one rule in
/// every theme (<see cref="PlayerBarFold"/>). Until 1.12.3 nothing folded: from about 1000 px the right group ran into the
/// transport and was clipped, at 500 px Drive-in lost its seek bar and Cinematic its volume and full screen, and Cinematic's tabs
/// covered the player's Back.
/// </summary>
public sealed class PlayerBarFoldTests
{
	/// <summary>Each theme's side of the bar (margin, border and padding), as its PlayerBottomBarStyle draws it.</summary>
	public static TheoryData<string, double, double> Themes => new()
	{
		{ "Classic", 32, 80 },     // PlayerBottomBarBaseStyle's padding 32; the times as text
		{ "Cinematic", 96, 80 },   // padding 96
		{ "Editorial", 48, 80 },   // padding 48
		{ "DriveIn", 68, 320 },    // margin 40, border 2, padding 26; the times in their tubes (0:02:24 and -0:07:35: about 320)
	};

	private static BarMeasure Bar(double width, double inset, double times, bool queue = true, bool stats = false) => new()
	{
		Width = width,
		ThemeInset = inset,
		Times = times,
		Stats = stats ? PlayerBarFold.Button : 0,
		Previous = queue ? PlayerBarFold.Button : 0,
		Next = queue ? PlayerBarFold.Button : 0,
	};

	[Theory]
	[MemberData(nameof(Themes))]
	public void Nothing_folds_in_a_wide_window(string theme, double inset, double times)
	{
		foreach (var width in new double[] { 3840, 2560, 1920, 1280 })
		{
			Assert.Equal(new BarPlan(BarFold.None, inset), PlayerBarFold.Plan(Bar(width, inset, times, stats: true)));
		}

		Assert.False(PlayerBarFold.HasMore(BarFold.None, true, true), theme);
	}

	/// <summary>
	/// From 2560 px down to the window's least (484 px of client), a step at a time: the right group folds first, Skip parts first and
	/// Audio and subtitles last, then Previous and Next; the theme's side narrows only after; a narrower window never brings back a
	/// button a wider one folded, nor widens the side again; and at every width the plan fits (the groups apart, the seek bar 120 px).
	/// </summary>
	[Theory]
	[MemberData(nameof(Themes))]
	public void It_folds_in_order_and_never_brings_a_button_back(string theme, double inset, double times)
	{
		foreach (var (queue, stats) in new[] { (true, false), (true, true), (false, false), (false, true) })
		{
			var wider = new BarPlan(BarFold.None, inset);
			for (var width = 2560.0; width >= 484; width -= 2)
			{
				var bar = Bar(width, inset, times, queue, stats);
				var plan = PlayerBarFold.Plan(bar);
				Assert.True((plan.Folded & wider.Folded) == wider.Folded, $"{theme} at {width}: {wider.Folded} folded wider, {plan.Folded} now");
				Assert.True(plan.Inset <= wider.Inset, $"{theme} at {width}: the side widened");
				Assert.True(PlayerBarFold.Fits(bar, plan.Inset, plan.Folded, plan.TimesAbove), $"{theme} at {width} (queue {queue}, stats {stats}): {plan} does not fit");
				// the times go above the seek bar only once the sides are narrow, and stay there in a narrower window
				Assert.True(!plan.TimesAbove || plan.Inset == PlayerBarFold.NarrowInset, $"{theme} at {width}: {plan}");
				Assert.True(plan.TimesAbove || !wider.TimesAbove, $"{theme} at {width}: the times came back beside the seek bar");

				// the order: a later part folds only once every earlier one has
				var order = new[] { BarFold.SkipParts, BarFold.Chapters, BarFold.Speed, BarFold.Quality, BarFold.Tracks, BarFold.Previous | BarFold.Next };
				for (var i = 1; i < order.Length; i++)
				{
					if ((plan.Folded & order[i]) != 0)
					{
						Assert.True(plan.Folded.HasFlag(order[i - 1]), $"{theme} at {width}: {plan.Folded}");
					}
				}

				// the side narrows only when the whole right group and Previous and Next are folded already
				if (plan.Inset < inset)
				{
					Assert.True(plan.Folded.HasFlag(BarFold.Tracks | BarFold.Previous | BarFold.Next), $"{theme} at {width}: {plan}");
				}

				// the stats button and the 10-second buttons go last of all
				if ((plan.Folded & (BarFold.Stats | BarFold.SkipBack | BarFold.SkipForward)) != 0)
				{
					Assert.Equal(PlayerBarFold.NarrowInset, plan.Inset);
				}

				wider = plan;
			}
		}
	}

	/// <summary>At the window's least, every theme keeps the seek bar, the volume, Play/Pause, Full screen and More (the essentials never fold).</summary>
	[Theory]
	[MemberData(nameof(Themes))]
	public void The_least_window_keeps_the_seek_bar_and_the_essentials(string theme, double inset, double times)
	{
		var bar = Bar(484, inset, times, queue: true, stats: true);
		var plan = PlayerBarFold.Plan(bar);
		Assert.True(PlayerBarFold.Fits(bar, plan.Inset, plan.Folded, plan.TimesAbove), theme);
		var seek = 484 - (2 * plan.Inset) - (plan.TimesAbove ? 0 : times + (2 * PlayerBarFold.SeekSpacing));
		Assert.True(seek >= PlayerBarFold.MinSeek, $"{theme}: the seek bar {seek}");
		// Drive-in's tubes leave the seek bar 100 px beside them at 500 px (the gate's first run): they go above it
		Assert.Equal(theme == "DriveIn", plan.TimesAbove);
		Assert.True(PlayerBarFold.HasMore(plan.Folded, true, true), theme);
		// Skip, the seek bar, the volume, Play/Pause, Full screen and Back have no fold at all
		Assert.Equal(
			["SkipParts", "Chapters", "Speed", "Quality", "Tracks", "Previous", "Next", "Stats", "SkipBack", "SkipForward"],
			Enum.GetValues<BarFold>().Where(f => f != BarFold.None).Select(f => f.ToString()));
	}

	[Fact]
	public void More_shows_only_for_what_is_shown()
	{
		Assert.False(PlayerBarFold.HasMore(BarFold.None, true, true));
		// a film has no Previous and Next, and Settings can hide the stats button: their folds alone leave More away
		Assert.False(PlayerBarFold.HasMore(BarFold.Previous | BarFold.Next, hasPreviousNext: false, hasStats: false));
		Assert.False(PlayerBarFold.HasMore(BarFold.Stats, hasPreviousNext: true, hasStats: false));
		Assert.True(PlayerBarFold.HasMore(BarFold.Previous, hasPreviousNext: true, hasStats: false));
		Assert.True(PlayerBarFold.HasMore(BarFold.Stats, hasPreviousNext: false, hasStats: true));
		foreach (var part in PlayerBarFold.RightOrder.Append(BarFold.SkipBack).Append(BarFold.SkipForward))
		{
			Assert.True(PlayerBarFold.HasMore(part, false, false), part.ToString());
		}
	}

	/// <summary>Cinematic's tabs go under the title's row when they would crowd the player's Back and its title (they covered Back at 500 px).</summary>
	[Fact]
	public void Cinematics_tabs_go_under_the_title_when_they_would_crowd_back()
	{
		const double Tabs = 400, Back = 44, Ends = 80;
		Assert.False(PlayerBarFold.TabsBelow(1920, Tabs, Back, Ends));
		Assert.False(PlayerBarFold.TabsBelow(958, Tabs, Back, Ends));
		Assert.True(PlayerBarFold.TabsBelow(800, Tabs, Back, Ends));
		Assert.True(PlayerBarFold.TabsBelow(484, Tabs, Back, Ends));
		// the end time at the right needs its room too
		Assert.True(PlayerBarFold.TabsBelow(1000, Tabs, Back, 400));

		// beside the tabs the title stops short of them; under them it has the row to the end time
		Assert.Equal(((1920 - Tabs) / 2) - Back - 32, PlayerBarFold.TitleRoom(1920, Tabs, Back, Ends, tabsBelow: false));
		Assert.Equal(484 - Back - 16 - Ends - 16, PlayerBarFold.TitleRoom(484, Tabs, Back, Ends, tabsBelow: true));
		Assert.Equal(484 - Back - 16, PlayerBarFold.TitleRoom(484, Tabs, Back, 0, tabsBelow: true));
		Assert.Equal(0, PlayerBarFold.TitleRoom(100, Tabs, Back, Ends, tabsBelow: false));
	}

	/// <summary>Each foldable button's Visibility reads its own fold, the essentials read none, and More has an item for every fold.</summary>
	[Fact]
	public void Each_button_folds_by_its_own_part_and_More_has_an_item_for_it()
	{
		XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var xaml = XDocument.Load(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.xaml"));
		string? VisibilityOf(string name) => (string?)xaml.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name).Attribute("Visibility");
		var parts = new Dictionary<string, BarFold>
		{
			["SkipPartsButton"] = BarFold.SkipParts, ["ChaptersButton"] = BarFold.Chapters, ["SpeedButton"] = BarFold.Speed,
			["QualityButton"] = BarFold.Quality, ["TracksButton"] = BarFold.Tracks, ["PreviousButton"] = BarFold.Previous,
			["NextButton"] = BarFold.Next, ["StatsButton"] = BarFold.Stats, ["SkipBackButton"] = BarFold.SkipBack, ["SkipForwardButton"] = BarFold.SkipForward,
		};
		foreach (var (name, part) in parts)
		{
			Assert.Contains($"FoldMask, {(int)part})", VisibilityOf(name) ?? "");
		}

		foreach (var name in new[] { "VolumeButton", "PlayPauseButton", "FullScreenButton", "BackButton", "SeekBar" })
		{
			Assert.DoesNotContain("FoldMask", VisibilityOf(name) ?? "");
		}

		var fold = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.Fold.cs"));
		var menu = fold[fold.IndexOf("private void OnMoreMenuOpening", StringComparison.Ordinal)..fold.IndexOf("private FrameworkElement AnchorFor", StringComparison.Ordinal)];
		foreach (var part in parts.Values)
		{
			Assert.Contains($"fold.HasFlag(BarFold.{part})", menu);
		}

		// the bar folds on its own size and a theme's restyle, and the More button is the only new stop
		Assert.Contains("Root.SizeChanged += (_, _) => QueueFold();", fold);
		Assert.Contains("BottomBar.RegisterPropertyChangedCallback(StyleProperty", fold);
		Assert.Contains("PlayerBarFold.Plan(bar)", fold);
		// the times above: the seek bar and what a theme laid in its cell with it (Drive-in's neon tube) move, the times' cells stay
		Assert.Contains("PlaceTimes(plan.TimesAbove);", fold);
		Assert.Contains("foreach (var child in SeekRow.Children.OfType<FrameworkElement>())", fold);
		Assert.Contains("ReferenceEquals(child, ElapsedCell) || ReferenceEquals(child, RemainingCell)", fold);
	}

	/// <summary>
	/// The review of wip/1122-window: the fold ran on the player's size and a theme's restyle only, so a part drawn wider with no resize
	/// (the clock passing 1:00:00 and Drive-in's tubes with it, a label, the volume's readout) left the bar folded for the old widths.
	/// Each foldable button, the left group and the times' cells fold it again when they change by a character or so.
	/// </summary>
	[Fact]
	public void The_bar_folds_again_when_a_part_draws_wider_with_no_resize()
	{
		var fold = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.Fold.cs"));
		var hook = fold[fold.IndexOf("private void HookFold()", StringComparison.Ordinal)..fold.IndexOf("private static readonly BarFold[] FoldParts", StringComparison.Ordinal)];
		Assert.Contains("foreach (var part in FoldParts)", hook);
		Assert.Contains("PartButton(part).SizeChanged += OnFoldPartSizeChanged;", hook);
		Assert.Contains("LeftGroup.SizeChanged += OnFoldPartSizeChanged;", hook);
		// the times' cells by their names: HookFold runs in the constructor, where an element's Parent is still null (a hook through
		// ElapsedText.Parent was never made; Drive-in's hero lost its pager fit the same way)
		Assert.Contains("ElapsedCell.SizeChanged += OnFoldPartSizeChanged;", hook);
		Assert.Contains("RemainingCell.SizeChanged += OnFoldPartSizeChanged;", hook);
		Assert.DoesNotContain(".Parent is", hook);
		var xaml = XDocument.Load(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.xaml"));
		XElement Named(string name) => xaml.Descendants().Single(e => (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == name);
		Assert.Same(Named("ElapsedCell"), Named("ElapsedText").Parent);
		Assert.Same(Named("RemainingCell"), Named("RemainingText").Parent);

		// every part that folds, and the change it takes: a character's width, not a proportional digit's pixel
		var parts = fold[fold.IndexOf("FoldParts = [", StringComparison.Ordinal)..];
		parts = parts[..parts.IndexOf("];", StringComparison.Ordinal)];
		foreach (var part in Enum.GetValues<BarFold>().Where(p => p != BarFold.None && System.Numerics.BitOperations.IsPow2((int)p)))
		{
			Assert.Contains($"BarFold.{part}", parts);
		}

		var handler = fold[fold.IndexOf("private void OnFoldPartSizeChanged", StringComparison.Ordinal)..];
		handler = handler[..handler.IndexOf("internal const double FoldWidthStep", StringComparison.Ordinal)];
		Assert.Contains("Math.Abs(e.NewSize.Width - e.PreviousSize.Width) >= FoldWidthStep", handler);
		Assert.Contains("QueueFold();", handler);
		Assert.Contains("internal const double FoldWidthStep = 3;", fold);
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
