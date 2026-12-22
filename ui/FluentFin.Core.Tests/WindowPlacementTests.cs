using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M1 and W-m1): the window keeps its size, place, maximised state and monitor across a
/// restart, falling back to the main monitor when its own is gone or its place is off screen (<see cref="WindowPlacementPolicy"/>);
/// back from full screen it is put back at the exact rectangle it had. The monitors are this PC's (two 1920 x 1080 at 96 dpi, the
/// second at -1920,122) and a 2560 x 1440 one at 150 % to the right.
/// </summary>
public sealed class WindowPlacementTests
{
	private static readonly ScreenMonitor Main = new(@"\\.\DISPLAY1", new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 96, Primary: true);
	private static readonly ScreenMonitor Left = new(@"\\.\DISPLAY2", new(-1920, 122, 1920, 1080), new(-1920, 122, 1920, 1032), 96, Primary: false);
	private static readonly ScreenMonitor Big = new(@"\\.\DISPLAY3", new(1920, 0, 2560, 1440), new(1920, 0, 2560, 1392), 144, Primary: false);
	private static readonly ScreenMonitor[] ThisPc = [Main, Left];

	private static SavedWindowPlacement Saved(PixelRect normal, ScreenMonitor on, bool maximized = false, int? dpi = null) => new()
	{
		X = normal.X,
		Y = normal.Y,
		Width = normal.Width,
		Height = normal.Height,
		Maximized = maximized,
		Monitor = on.Device,
		WorkX = on.Work.X,
		WorkY = on.Work.Y,
		WorkWidth = on.Work.Width,
		WorkHeight = on.Work.Height,
		Dpi = dpi ?? on.Dpi,
	};

	[Fact]
	public void NothingSaved_IsTheFirstStart_MaximisedOnTheMainMonitor()
	{
		Assert.Null(WindowPlacementPolicy.Opening(null, ThisPc));
		Assert.Null(WindowPlacementPolicy.Opening(new SavedWindowPlacement(), ThisPc)); // an empty or unreadable value
		Assert.Null(WindowPlacementPolicy.Opening(Saved(new(210, 160, 1280, 760), Main), []));
	}

	[Theory]
	[InlineData(210, 160, 1280, 760)]   // the hunt's normal window
	[InlineData(600, 300, 900, 600)]
	[InlineData(-7, 0, 974, 1039)]      // snapped to the left half: its invisible borders stand out of the work area
	[InlineData(953, 516, 974, 523)]    // the bottom-right quarter
	[InlineData(1700, 160, 1280, 760)]  // mostly past the right edge, the caption's start still on screen: where the user put it
	public void ANormalWindow_OpensExactlyWhereItWas(int x, int y, int w, int h)
	{
		var opening = WindowPlacementPolicy.Opening(Saved(new(x, y, w, h), Main), ThisPc)!;
		Assert.Equal(new PixelRect(x, y, w, h), opening.Normal);
		Assert.False(opening.Maximized);
		Assert.Equal(Main.Device, opening.Monitor);
		Assert.Equal("as it was", opening.Why);
	}

	[Fact]
	public void AMaximisedWindow_OpensMaximisedOnItsMonitor_TheSecondOneToo()
	{
		var normal = new PixelRect(-1820, 202, 1200, 700);
		var opening = WindowPlacementPolicy.Opening(Saved(normal, Left, maximized: true), ThisPc)!;
		Assert.True(opening.Maximized);
		Assert.Equal(Left.Device, opening.Monitor);
		Assert.Equal(normal, opening.Normal); // maximised over it there, and restored to it

		opening = WindowPlacementPolicy.Opening(Saved(new(26, 26, 1440, 753), Main, maximized: true), ThisPc)!;
		Assert.True(opening.Maximized);
		Assert.Equal(Main.Device, opening.Monitor);
	}

	[Fact]
	public void ItsMonitorGone_OpensOnTheMainOne_AtTheSamePlaceInTheWorkArea()
	{
		var opening = WindowPlacementPolicy.Opening(Saved(new(-1820, 202, 1200, 700), Left), [Main])!;
		Assert.Equal(new PixelRect(100, 80, 1200, 700), opening.Normal);
		Assert.Equal(Main.Device, opening.Monitor);
		Assert.Equal("its monitor is gone: on the main one", opening.Why);

		// maximised there: maximised on the main one
		Assert.True(WindowPlacementPolicy.Opening(Saved(new(-1820, 202, 1200, 700), Left, maximized: true), [Main])!.Maximized);

		// a window bigger than the main monitor: made to fit it
		var big = WindowPlacementPolicy.Opening(Saved(new(1950, 20, 2500, 1350), Big), [Main])!;
		Assert.True(big.Normal.Width <= Main.Work.Width + 16 && big.Normal.Height <= Main.Work.Height + 8, big.Normal.ToString());
		Assert.True(big.Normal.X >= -8 && big.Normal.Y >= 0 && big.Normal.Right <= Main.Work.Right + 8 && big.Normal.Bottom <= Main.Work.Bottom + 8, big.Normal.ToString());
	}

	[Theory]
	[InlineData(5000, 300)]    // past every monitor to the right
	[InlineData(300, -400)]    // its caption above the screen
	[InlineData(300, 1050)]    // its caption below the work area
	[InlineData(-5000, 300)]   // past the left monitor too
	public void ItsPlaceOffScreen_OpensOnTheMainMonitor_InsideItsWorkArea(int x, int y)
	{
		var opening = WindowPlacementPolicy.Opening(Saved(new(x, y, 1280, 720), Main), ThisPc)!;
		Assert.Equal(Main.Device, opening.Monitor);
		var r = opening.Normal;
		Assert.True(r.X >= Main.Work.X - 8 && r.Y >= Main.Work.Y && r.Right <= Main.Work.Right + 8 && r.Bottom <= Main.Work.Bottom + 8, r.ToString());
		Assert.Equal((1280, 720), (r.Width, r.Height));
		Assert.True(WindowPlacementPolicy.CaptionOnScreen(r, [Main], 96));
	}

	[Fact]
	public void AMonitorNumberedAgain_IsFoundByItsWorkArea()
	{
		var saved = Saved(new(-1820, 202, 1200, 700), Left) with { Monitor = @"\\.\DISPLAY7" };
		var opening = WindowPlacementPolicy.Opening(saved, ThisPc)!;
		Assert.Equal(Left.Device, opening.Monitor);
		Assert.Equal(new PixelRect(-1820, 202, 1200, 700), opening.Normal);
	}

	[Fact]
	public void ItsMonitorMoved_ItGoesWithIt()
	{
		// the left monitor is now on the right, at 1920,0
		var moved = Left with { Bounds = new(1920, 0, 1920, 1080), Work = new(1920, 0, 1920, 1032) };
		var opening = WindowPlacementPolicy.Opening(Saved(new(-1820, 202, 1200, 700), Left), [Main, moved])!;
		Assert.Equal(Left.Device, opening.Monitor);
		Assert.Equal(new PixelRect(2020, 80, 1200, 700), opening.Normal);
		Assert.Equal("as it was, on its monitor as it is now", opening.Why);
	}

	[Fact]
	public void ItsMonitorsScaleChanged_ItKeepsItsSizeInViewPixels()
	{
		// kept at 100 % on the big monitor, which is at 150 % now
		var saved = Saved(new(2020, 100, 1280, 720), Big, dpi: 96);
		var opening = WindowPlacementPolicy.Opening(saved, [Main, Big])!;
		Assert.Equal(new PixelRect(2070, 150, 1920, 1080), opening.Normal);
		Assert.Equal(Big.Device, opening.Monitor);

		// onto the main monitor (100 %) from the big one (150 %): two thirds
		var gone = WindowPlacementPolicy.Opening(Saved(new(2070, 150, 1920, 1080), Big), [Main])!;
		Assert.Equal(new PixelRect(100, 100, 1280, 720), gone.Normal);
	}

	[Fact]
	public void ItsMonitorShrank_TheWindowIsMadeToFit()
	{
		var small = Main with { Bounds = new(0, 0, 1280, 720), Work = new(0, 0, 1280, 672) };
		var opening = WindowPlacementPolicy.Opening(Saved(new(100, 50, 1800, 1000), Main), [small])!;
		Assert.Equal(Main.Device, opening.Monitor);
		Assert.Equal(new PixelRect(-8, 0, 1296, 680), opening.Normal);
		Assert.Equal("as it was, made to fit its monitor", opening.Why);
	}

	[Fact]
	public void Capture_KeepsTheNormalRectangle_OnTheMonitorTheWindowIsOn()
	{
		var normal = new PixelRect(210, 160, 1280, 760);
		var saved = WindowPlacementPolicy.Capture(normal, maximized: false, Main, ThisPc);
		Assert.Equal(normal, saved.Normal);
		Assert.Equal((Main.Device, Main.Work, 96, false), (saved.Monitor, saved.Work, saved.Dpi, saved.Maximized));
		Assert.Equal(normal, WindowPlacementPolicy.Opening(saved, ThisPc)!.Normal); // and opens there

		// maximised, then moved to the left monitor (Win+Shift+Left): its last normal rectangle goes there with it
		var moved = WindowPlacementPolicy.Capture(normal, maximized: true, Left, ThisPc);
		Assert.Equal(new PixelRect(-1710, 282, 1280, 760), moved.Normal);
		Assert.Equal(Left.Device, moved.Monitor);
		var opening = WindowPlacementPolicy.Opening(moved, ThisPc)!;
		Assert.True(opening.Maximized);
		Assert.Equal(Left.Device, opening.Monitor);

		// maximised from the first start (no normal rectangle seen): three quarters of the work area, centred
		var first = WindowPlacementPolicy.Capture(null, maximized: true, Main, ThisPc);
		Assert.Equal(new PixelRect(240, 129, 1440, 774), first.Normal);
		Assert.True(first.Maximized);
	}

	[Fact]
	public void Saved_RoundTripsThroughTheSettingsFile()
	{
		// as LocalSettingsService writes it (its options) and as WindowPlacementKeeper reads it back (a JsonNode)
		var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
		var saved = WindowPlacementPolicy.Capture(new(-7, 0, 974, 1039), maximized: false, Main, ThisPc);
		var node = JsonNode.Parse(JsonSerializer.Serialize(saved, options))!;
		Assert.Equal(saved, node.Deserialize<SavedWindowPlacement>());
		Assert.Null(node["Normal"]); // only the numbers are written
		Assert.Equal(-7, (int)node["X"]!);
	}

	/// <summary>1.21: the monitor's resolution changed while the window was the mini player (or full screen): the old rectangle was put back past its edge.</summary>
	[Fact]
	public void BackFromTheMiniPlayer_TheWindowFitsItsMonitorAsItIsNow()
	{
		var was = new ScreenMonitor("M1", new(0, 0, 2560, 1440), new(0, 0, 2560, 1392), 96, true);
		var other = new ScreenMonitor("M2", new(2560, 0, 1920, 1080), new(2560, 0, 1920, 1040), 96, false);
		var half = new PixelRect(1273, 0, 1294, 1399); // snapped to the right half
		Assert.Equal(half, WindowPlacementPolicy.OnMonitorsNow(half, was, [was, other]));

		var smaller = was with { Bounds = new(0, 0, 1920, 1080), Work = new(0, 0, 1920, 1032) };
		var back = Assert.IsType<PixelRect>(WindowPlacementPolicy.OnMonitorsNow(half, was, [smaller]));
		Assert.True(back.X >= -8 && back.Right <= 1928 && back.Y >= 0 && back.Bottom <= 1040, back.ToString());

		Assert.Null(WindowPlacementPolicy.OnMonitorsNow(half, was, [other])); // gone, and on no other screen
	}

	[Fact]
	public void BackFromFullScreen_TheExactRectangleItHadIsPutBack()
	{
		// the hunt (W-m1): the left half came back at 0,0, the bottom-right quarter 7 px up and left
		var half = new PixelRect(-7, 0, 974, 1039);
		Assert.Equal(half, WindowPlacementPolicy.AfterFullScreen(half, wasMaximized: false, new(0, 0, 974, 1039), nowNormal: true, beforeOnAMonitor: true));
		var quarter = new PixelRect(953, 516, 974, 523);
		Assert.Equal(quarter, WindowPlacementPolicy.AfterFullScreen(quarter, false, new(946, 509, 974, 523), true, true));

		// already there, maximised before (the presenter gives that back), not a normal window now, or its monitor gone: nothing
		Assert.Null(WindowPlacementPolicy.AfterFullScreen(half, false, half, true, true));
		Assert.Null(WindowPlacementPolicy.AfterFullScreen(half, true, new(0, 0, 974, 1039), true, true));
		Assert.Null(WindowPlacementPolicy.AfterFullScreen(half, false, new(0, 0, 974, 1039), false, true));
		Assert.Null(WindowPlacementPolicy.AfterFullScreen(half, false, new(0, 0, 974, 1039), true, false));
	}

	[Theory]
	[InlineData(-7, 0, 974, 1039, true)]
	[InlineData(1700, 160, 1280, 760, true)]   // 212 px of the caption on screen
	[InlineData(1840, 160, 1280, 760, false)]  // 72 px: not enough to drag it back
	[InlineData(300, -9, 1280, 760, false)]    // its top above the work area by more than the border
	[InlineData(300, -8, 1280, 760, true)]
	[InlineData(300, 1000, 1280, 760, true)]   // the caption's 32 px still inside the work area (to 1032)
	[InlineData(300, 1001, 1280, 760, false)]
	public void TheCaption_HasToBeOnAScreen(int x, int y, int w, int h, bool on)
	{
		Assert.Equal(on, WindowPlacementPolicy.CaptionOnScreen(new(x, y, w, h), [Main], 96));
	}
}
