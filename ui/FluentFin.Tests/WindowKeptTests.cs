using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Helpers;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.12.3 (the window hunt, 2026-12-08): the window's wiring. W-M1: it opens as it was closed (WindowPlacementKeeper; the
/// rules are FluentFin.Core.Tests' WindowPlacementTests), and the place is kept at the close while the window still shows. W-M4:
/// every caller of <c>SetRegionRects</c> (physical pixels) sets its areas again when the window's scale changes. W-m3: the window
/// takes a quarter snap of a 1080p screen at 125 %. The live checks: tools\gate\manifest\window.psd1.
/// </summary>
public sealed class WindowKeptTests
{
	private static string UiRoot => FlyleafEngineTests.RepoRoot;

	private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([UiRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	[Theory]
	[InlineData(1.0, 1.5, true)]
	[InlineData(1.5, 1.0, true)]
	[InlineData(1.25, 1.25, false)]
	[InlineData(0.0, 1.5, false)]  // not known yet: the first one seen
	[InlineData(1.0, 0.0, false)]
	public void TheScale_ChangesWhenItIsAnotherOne(double before, double now, bool changed)
	{
		Assert.Equal(changed, ScaleWatch.Changed(before, now));
	}

	/// <summary>W-M4: the top bar's and the trailer theatre's click-through areas followed SizeChanged only, which a DPI change doesn't raise.</summary>
	[Fact]
	public void EveryClickThroughArea_IsSetAgainWhenTheScaleChanges()
	{
		var callers = Directory.GetFiles(Path.Combine(UiRoot, "FluentFin"), "*.cs", SearchOption.AllDirectories)
			.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
				&& !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
			.Where(f => File.ReadAllText(f).Contains(".SetRegionRects(", StringComparison.Ordinal))
			.Select(f => Path.GetFileName(f))
			.Order(StringComparer.Ordinal)
			.ToList();
		Assert.Equal(["TitleBarControl.xaml.cs", "TrailerTheater.cs", "VideoPlayerPage.MiniPlayer.cs"], callers);

		var bar = Read("Views", "TitleBarControl.xaml.cs");
		Assert.Matches(new Regex(@"Helpers\.ScaleWatch\.Attach\(this, \(\) =>\s*\{\s*QueueRelayout\(\);\s*QueuePassthrough\(\);\s*\}\);"), bar);
		var theatre = Read("Controls", "TrailerTheater.cs");
		Assert.Contains("Helpers.ScaleWatch.Attach(this, KeepCaptionOff);", theatre);
		// 1.18: the mini player's drag area is set again on a scale change (1.21: MiniScaleChanged does it, and re-fits the size from its width in epx)
		Assert.Matches(new Regex(@"Helpers\.ScaleWatch\.Attach\(this, \(\) =>\s*\{\s*MiniScaleChanged\(\);"), Read("Views", "VideoPlayerPage.xaml.cs"));
		Assert.Matches(new Regex(@"private void MiniScaleChanged\(\)\s*\{\s*if \(_miniOn\)\s*\{\s*SetMiniDragRegion\(\);"), Read("Views", "VideoPlayerPage.MiniPlayer.cs"));
	}

	/// <summary>W-M1: no maximise at every start; the saved place before the window first shows, followed once it does.</summary>
	[Fact]
	public void TheWindow_OpensAtItsKeptPlace_AndKeepsItAtTheClose()
	{
		var activation = Read("Services", "ActivationService.cs");
		var show = activation[activation.IndexOf("private static void ShowMainWindow()", StringComparison.Ordinal)..];
		show = show[..show.IndexOf("\n\t}\n", StringComparison.Ordinal)];
		Assert.DoesNotContain("Maximize()", show);
		var open = show.IndexOf("WindowPlacementKeeper.Open(App.MainWindow,", StringComparison.Ordinal);
		var activate = show.IndexOf("App.MainWindow.Activate();", StringComparison.Ordinal);
		var follow = show.IndexOf("WindowPlacementKeeper.Follow();", StringComparison.Ordinal);
		Assert.True(open > 0 && activate > open && follow > activate, "Open, then Activate, then Follow");

		// at the close, before the window hides (a hidden window's place isn't the user's)
		var app = Read("App.xaml.cs");
		var closing = app[app.IndexOf("private async void AppWindow_Closing(", StringComparison.Ordinal)..];
		var save = closing.IndexOf("Services.WindowPlacementKeeper.SaveNow();", StringComparison.Ordinal);
		Assert.True(save > 0 && save < closing.IndexOf("sender.Hide();", StringComparison.Ordinal), "kept before the window hides");

		// the gate's simulated monitor (dev builds) is named only where a release build leaves it out
		var keeper = Read("Services", "WindowPlacementKeeper.cs");
		var harness = keeper.IndexOf("HarnessMonitor.IsActive", StringComparison.Ordinal);
		Assert.True(harness > keeper.LastIndexOf("#if !NIXIE_RELEASE", harness, StringComparison.Ordinal) && keeper.IndexOf("#endif", harness, StringComparison.Ordinal) > harness);
		Assert.Equal(1, keeper.Split("HarnessMonitor.").Length - 1);
	}

	/// <summary>
	/// W-m3: MinHeight 500 view pixels is 625 pixels at 125 %, taller than a quarter of a 1080p screen's work area ((1080 - 60) / 2 =
	/// 510), so Windows kept the window over the one below; MinWidth fits a quarter at 150 % (960 / 1.5). And no PersistenceId:
	/// WinUIEx keeps nothing in an unpackaged app, and a packaged build would place the window twice.
	/// </summary>
	[Fact]
	public void TheWindowsMinimum_TakesAQuarterSnapAt125Percent()
	{
		var window = XDocument.Load(Path.Combine(UiRoot, "FluentFin", "MainWindow.xaml")).Root!;
		var minHeight = double.Parse((string)window.Attribute("MinHeight")!, System.Globalization.CultureInfo.InvariantCulture);
		var minWidth = double.Parse((string)window.Attribute("MinWidth")!, System.Globalization.CultureInfo.InvariantCulture);
		Assert.True(minHeight * 1.25 <= (1080 - 48 * 1.25) / 2, $"MinHeight {minHeight}");
		Assert.True(minWidth * 1.5 <= 1920 / 2, $"MinWidth {minWidth}");
		Assert.True(minHeight >= 360 && minWidth >= 480, "still a usable window");
		Assert.Null(window.Attribute("PersistenceId"));
	}
}
