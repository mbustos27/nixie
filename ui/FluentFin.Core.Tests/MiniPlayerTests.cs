using FluentFin.Core;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.18: the mini player's geometry (sizes, places, the aspect lock) and its one switch.</summary>
public sealed class MiniPlayerTests
{
	private static readonly PixelRect Work1080 = new(0, 0, 1920, 1040);
	private static readonly PixelRect Work2K = new(0, 0, 2560, 1392);

	[Theory]
	[InlineData(1.0, 480)]
	[InlineData(1.5, 720)] // 150% DPI: 480 epx
	[InlineData(2.0, 960)]
	public void TheStartWidth_Is480Epx_AtTheDisplaysScale(double scale, int expected) =>
		Assert.Equal(expected, MiniPlayerGeometry.EffectiveWidth(MiniPlayerGeometry.DefaultWidth, Work2K, scale));

	[Fact]
	public void ATinyWorkArea_NeverGoesUnderTheLeast_NorOverHalfALargeOne()
	{
		var tiny = new PixelRect(0, 0, 500, 300);
		Assert.Equal(250, MiniPlayerGeometry.EffectiveWidth(MiniPlayerGeometry.DefaultWidth, tiny, 1.0)); // half the area's height at 16:9 is the limit
		Assert.Equal(1237, MiniPlayerGeometry.MaxWidth(Work2K, 1.0)); // half the height (696) at 16:9 is the tighter limit on a wide monitor
		Assert.True(MiniPlayerGeometry.MaxWidth(Work1080, 1.0) <= Work1080.Width / 2);
	}

	[Fact]
	public void TheWindow_IsTheClientPlusTheMeasuredGap_SoThePictureFillsThePanel()
	{
		// the spike: AppWindow counted a 31 px caption with the title bar hidden
		var (w, h) = MiniPlayerGeometry.WindowSize(480, 16, 39);
		Assert.Equal(496, w);
		Assert.Equal(270 + 39, h);
		Assert.Equal(270, MiniPlayerGeometry.HeightFor(480));
	}

	[Fact]
	public void ItSits_AtTheBottomRight_AMarginFromBothEdges_AndNeverOffTheWorkArea()
	{
		var (x, y) = MiniPlayerGeometry.BottomRight(Work1080, 496, 309, 1.0);
		Assert.Equal((1920 - 496 - 16, 1040 - 309 - 16), (x, y));
		var (x15, y15) = MiniPlayerGeometry.BottomRight(Work1080, 700, 400, 1.5);
		Assert.Equal((1920 - 700 - 24, 1040 - 400 - 24), (x15, y15));
		// a window bigger than the area starts at its corner, not at a negative place
		var (xb, yb) = MiniPlayerGeometry.BottomRight(new PixelRect(100, 50, 300, 200), 496, 309, 1.0);
		Assert.Equal((100, 50), (xb, yb));
		// a second monitor to the left (negative x) keeps its own corner
		var (xl, _) = MiniPlayerGeometry.BottomRight(new PixelRect(-1920, 0, 1920, 1040), 496, 309, 1.0);
		Assert.Equal(-496 - 16, xl);
	}

	[Fact]
	public void ARememberedPlace_OnAMonitorThatWentAway_IsPutBackOnScreen()
	{
		var fixedPlace = MiniPlayerGeometry.KeepOnScreen(new PixelRect(3000, 2000, 496, 309), Work1080);
		Assert.Equal(new PixelRect(1920 - 496, 1040 - 309, 496, 309), fixedPlace);
		var negative = MiniPlayerGeometry.KeepOnScreen(new PixelRect(-900, -50, 496, 309), Work1080);
		Assert.Equal((0, 0), (negative.X, negative.Y));
	}

	[Theory]
	[InlineData(SizingEdge.Right)]
	[InlineData(SizingEdge.BottomRight)]
	[InlineData(SizingEdge.Left)]
	[InlineData(SizingEdge.TopLeft)]
	[InlineData(SizingEdge.Bottom)]
	[InlineData(SizingEdge.Top)]
	public void ADraggedEdge_KeepsThePictureSixteenByNine_AndTheOppositeEdgeStill(SizingEdge edge)
	{
		const int gapW = 16, gapH = 39;
		var start = new PixelRect(1000, 600, 480 + gapW, 270 + gapH);
		var dragged = edge switch
		{
			SizingEdge.Right or SizingEdge.BottomRight => start with { Width = start.Width + 200 },
			SizingEdge.Left or SizingEdge.TopLeft => new PixelRect(start.X - 200, start.Y, start.Width + 200, start.Height),
			SizingEdge.Bottom => start with { Height = start.Height + 120 },
			_ => new PixelRect(start.X, start.Y - 120, start.Width, start.Height + 120),
		};

		var locked = MiniPlayerGeometry.LockAspect(dragged, edge, gapW, gapH, Work2K, 1.0);

		Assert.Equal(MiniPlayerGeometry.HeightFor(locked.Width - gapW), locked.Height - gapH);
		if (edge is SizingEdge.Left or SizingEdge.TopLeft)
		{
			Assert.Equal(start.Right, locked.Right);
		}

		if (edge is SizingEdge.Top or SizingEdge.TopLeft)
		{
			Assert.Equal(start.Bottom, locked.Bottom);
		}

		if (edge is SizingEdge.Right or SizingEdge.BottomRight or SizingEdge.Bottom)
		{
			Assert.Equal(start.X, locked.X);
		}
	}

	[Fact]
	public void ADragPastTheLimits_StopsAtTheLeastAndTheMost()
	{
		var small = MiniPlayerGeometry.LockAspect(new PixelRect(0, 0, 100, 100), SizingEdge.BottomRight, 16, 39, Work2K, 1.0);
		Assert.Equal(MiniPlayerGeometry.MinWidthPx(1.0), small.Width - 16);
		Assert.Equal(240, small.Width - 16);
		var big = MiniPlayerGeometry.LockAspect(new PixelRect(0, 0, 4000, 2000), SizingEdge.BottomRight, 16, 39, Work2K, 1.0);
		Assert.Equal(MiniPlayerGeometry.MaxWidth(Work2K, 1.0), big.Width - 16);
	}

	// ---- the switch -------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(true, true, true, true)]
	[InlineData(false, true, true, false)] // mpv's own controls: no mini player
	[InlineData(true, false, true, false)] // nothing playing
	[InlineData(true, true, false, false)] // no picture yet
	public void TheMiniPlayer_IsOffered_OnlyOnTheCompositionPathWhileAVideoPlays(bool composition, bool playing, bool shown, bool offered) =>
		Assert.Equal(offered, MiniPlayerSwitch.CanOffer(composition, playing, shown));

	[Fact]
	public void P_ThenP_BeforeTheFirstSettles_EndsWhereTheLastPressSays()
	{
		var sw = new MiniPlayerSwitch();
		Assert.True(sw.Request(true));          // P: starts going in
		Assert.Null(sw.Request(false));         // P again at once: waits as the last request
		Assert.Equal(false, sw.Settled(true));  // went in; the waiting request now takes it out
		Assert.Null(sw.Settled(false));         // back out: nothing more
		Assert.False(sw.IsOn);
		Assert.False(sw.IsBusy);
	}

	[Fact]
	public void ThreePresses_EndOn_TheMiniPlayer_AndARepeatedOnPressChangesNothing()
	{
		var sw = new MiniPlayerSwitch();
		Assert.True(sw.Request(true));
		Assert.Null(sw.Request(false));
		Assert.Null(sw.Request(true)); // the last wins: on
		Assert.Null(sw.Settled(true));  // already what the last asked for
		Assert.True(sw.IsOn);
		Assert.Null(sw.Request(true));  // already on
	}

	[Theory]
	[InlineData(MiniExit.Restore)]
	[InlineData(MiniExit.Key)]
	[InlineData(MiniExit.DoubleClick)]
	[InlineData(MiniExit.Close)]
	[InlineData(MiniExit.LeavePage)]
	[InlineData(MiniExit.AppClosing)]
	[InlineData(MiniExit.FullScreen)]
	public void EveryWayOut_LeavesTheMiniPlayer_AndOnlyOnce(MiniExit reason)
	{
		var sw = new MiniPlayerSwitch();
		Assert.True(sw.Request(true));
		sw.Settled(true);

		Assert.Equal(false, sw.Exit(reason));
		Assert.Null(sw.Exit(reason)); // a second exit while it goes back does nothing (no double restore)
		sw.Settled(false);
		Assert.Null(sw.Exit(reason)); // and when it is not on, nothing at all
		Assert.False(sw.IsOn);
	}

	[Fact]
	public void AForcedWayOut_ResetsTheSwitch_SoTheNextPWorks()
	{
		// the page's forced leave (Esc, full screen, the page left) puts the window back at once: the switch must read "off"
		var sw = new MiniPlayerSwitch();
		Assert.True(sw.Request(true));
		sw.Settled(true);
		Assert.True(sw.IsOn);

		sw.Reset();

		Assert.False(sw.IsOn);
		Assert.True(sw.Request(true));
	}

	[Fact]
	public void AFailedChange_LeavesTheStateAsItWas_AndNothingWaits()
	{
		var sw = new MiniPlayerSwitch();
		Assert.True(sw.Request(true));
		Assert.Null(sw.Request(false));
		sw.Failed();

		Assert.False(sw.IsOn);
		Assert.False(sw.IsBusy);
		Assert.True(sw.Request(true)); // it can be tried again
	}
}

/// <summary>Nixie 1.18: the controls' side of the mini player (P, the button, what is offered).</summary>
public sealed class MiniPlayerControlsTests
{
	private static MpvControlsViewModel Vm(List<bool> asked, bool offered)
	{
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask) { MiniOffered = offered, SetMini = asked.Add };
		return vm;
	}

	[Fact]
	public void P_AsksForTheMiniPlayer_WhenOffered_AndForTheWayBackWhenOn()
	{
		var asked = new List<bool>();
		var vm = Vm(asked, offered: true);

		Assert.True(vm.HandleKey(MpvControlsViewModel.Keys.P));
		vm.IsMini = true;
		Assert.True(vm.HandleKey(MpvControlsViewModel.Keys.P));

		Assert.Equal([true, false], asked);
	}

	[Fact]
	public void P_PressedThreeTimesBeforeTheWindowChanges_AsksOnOffOn()
	{
		var asked = new List<bool>();
		var vm = Vm(asked, offered: true);

		vm.ToggleMini();
		vm.ToggleMini();
		vm.ToggleMini();

		Assert.Equal([true, false, true], asked); // IsMini never changed in between: each press flips the last one's ask
	}

	[Fact]
	public void P_WhereItIsNotOffered_DoesNothing_ButAWayOutStillWorksInIt()
	{
		var asked = new List<bool>();
		var vm = Vm(asked, offered: false);

		vm.ToggleMini();
		Assert.Empty(asked);

		vm.IsMini = true; // already on (offer lost meanwhile): P still takes it out
		vm.ToggleMini();
		Assert.Equal([false], asked);
	}

	[Fact]
	public void ShiftP_IsStillPrevious()
	{
		Assert.Equal(MpvControlsAction.Previous, MpvControlsViewModel.ActionFor(MpvControlsViewModel.Keys.P, false, true, false));
		Assert.Null(MpvControlsViewModel.ActionFor(MpvControlsViewModel.Keys.P, true, false, false));
	}

	[Fact]
	public void P_RefusedByThePage_AsksAgainOnTheNextP()
	{
		var asked = new List<bool>();
		var vm = Vm(asked, offered: true);
		vm.SetMini = want => { asked.Add(want); vm.MiniNotTaken(); }; // the page refuses (start screen, full screen came first)

		vm.ToggleMini();
		vm.ToggleMini();

		Assert.Equal([true, true], asked);
	}

	[Fact]
	public async Task ASeekWhilePaused_MovesThePosition_WithoutAReportFromTheBackend()
	{
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask) { IsPaused = true, DurationTicks = TimeSpan.FromMinutes(10).Ticks };

		await vm.SeekTo(TimeSpan.FromMinutes(5).Ticks);

		Assert.Equal(TimeSpan.FromMinutes(5).Ticks, vm.PositionTicks); // the lit chapter row and the mini slider follow this
	}

	// -- 1.21: the Playback stats and the panels, which the mini player hides ------------------------------------------------------

	[Fact]
	public void StatsOpenInFull_AreClosed_OnTheWayIntoTheMiniPlayer()
	{
		var vm = Vm([], offered: true);
		vm.SetStatsOpen(true);

		vm.IsMini = true;

		Assert.False(vm.IsStatsOpen);
	}

	[Fact]
	public void TheStatsKey_InTheMiniPlayer_OpensNothing_AndInFullItStillDoes()
	{
		var vm = Vm([], offered: true);
		vm.IsMini = true;

		Assert.True(vm.HandleKey(MpvControlsViewModel.Keys.I));
		Assert.False(vm.IsStatsOpen);

		vm.IsMini = false;
		vm.HandleKey(MpvControlsViewModel.Keys.I);
		Assert.True(vm.IsStatsOpen);
		Assert.True(vm.ClosePanels());
		Assert.False(vm.IsStatsOpen);
	}

	[Fact]
	public void Esc_InTheMiniPlayer_ClosesNoPanelItHides_AndInFullItDoes()
	{
		var vm = Vm([], offered: true);
		var asked = 0;
		vm.ClosePanelsRequested += (_, e) => { asked++; e.Handled = true; }; // a theme's panel left open in full (Cinematic's tabs)
		vm.IsMini = true;

		Assert.False(vm.ClosePanels()); // the press is the mini player's way out
		Assert.Equal(0, asked);

		vm.IsMini = false;
		Assert.True(vm.ClosePanels());
		Assert.Equal(1, asked);
	}
}
