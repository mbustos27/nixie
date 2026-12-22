using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21: the mini player's variable sizes: aspect lock, limits, snap, per-monitor memory, DPI, and that the size never drifts.</summary>
public sealed class MiniSizeTests
{
	private static readonly PixelRect Work2K = new(0, 0, 2560, 1392);
	private static readonly PixelRect Work1080 = new(0, 0, 1920, 1040);
	private const double Wide = 16 / 9.0;

	/// <summary>1.21.1: on monitors of different sizes it opened on the other one: Windows counts a window on the monitor with most of it.</summary>
	[Theory]
	[InlineData(-1080, 0, 1080, 1880)] // a tall one to the left of a 2560 x 1392 one
	[InlineData(-1280, 200, 1280, 680)]
	[InlineData(2560, -300, 1280, 984)]
	public void TheMiniPlayer_LandsWhollyOnTheMonitorItOpensOn_AndStaysThereAtItsSize(int x, int y, int width, int height)
	{
		var small = new PixelRect(x, y, width, height);
		var landing = MiniPlayerGeometry.Landing(small);
		foreach (var scale in new[] { 1.0, 1.5, 2.0 })
		{
			var client = MiniPlayerGeometry.EffectiveWidth(5000, small, scale, 2.39); // the largest it can be there
			foreach (var at in new[] { landing, landing with { Width = client, Height = MiniPlayerGeometry.HeightFor(client, 2.39) } })
			{
				Assert.True(at.X >= small.X && at.Y >= small.Y && at.Right <= small.Right && at.Bottom <= small.Bottom, $"{at} in {small} at {scale}");
			}
		}
	}

	// ---- aspect -----------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(1.7778, 1.7778)]
	[InlineData(2.39, 2.39)]
	[InlineData(1.3333, 1.3333)]
	[InlineData(0.5625, 1.0)] // a portrait video: a square window, letterboxed
	[InlineData(4.0, 2.6)] // a sliver: capped
	[InlineData(0, Wide)]
	[InlineData(double.NaN, Wide)]
	[InlineData(-2, Wide)]
	public void TheWindowsAspect_IsTheVideosOwn_WithinLimits(double video, double expected) =>
		Assert.Equal(expected, MiniPlayerGeometry.AspectOf(video), 3);

	[Fact]
	public void ANewVideoWithAnotherShape_KeepsTheWidth_AndOnlyTheHeightFollows()
	{
		var width = MiniPlayerGeometry.EffectiveWidth(600, Work2K, 1.0);
		var heights = new[] { Wide, 2.39, 4 / 3.0, 1.0 }.Select(a => MiniPlayerGeometry.HeightFor(width, a)).ToArray();
		Assert.Equal([338, 251, 450, 600], heights);
		Assert.All(new[] { Wide, 2.39, 4 / 3.0, 1.0 }, a => Assert.Equal(600, MiniPlayerGeometry.EffectiveWidth(600, Work2K, 1.0, a)));
	}

	[Fact]
	public void TheLeast_NeedsTheBarsHeight_SoAWideVideoGetsWiderThan240()
	{
		Assert.Equal(240, MiniPlayerGeometry.MinWidthPx(1.0, Wide));
		Assert.Equal(268, MiniPlayerGeometry.MinWidthPx(1.0, 2.39)); // 112 epx tall at 2.39
		Assert.Equal(360, MiniPlayerGeometry.MinWidthPx(1.5, Wide));
		Assert.True(MiniPlayerGeometry.HeightFor(MiniPlayerGeometry.MinWidthPx(1.0, 2.39), 2.39) >= 112);
	}

	// ---- limits, DPI, no drift -----------------------------------------------------------------------------------------------

	[Fact]
	public void TheMost_IsHalfTheWorkArea_AndNeverOffTheMonitor()
	{
		Assert.Equal(1237, MiniPlayerGeometry.MaxWidth(Work2K, 1.0));
		Assert.Equal(924, MiniPlayerGeometry.MaxWidth(Work1080, 1.0)); // half the width is 960, half the height (520) at 16:9 is 924
		var (_, _, maxW, maxH) = MiniPlayerGeometry.WindowLimits(Work1080, 1.0, Wide, 16, 39);
		Assert.True(maxW <= Work1080.Width && maxH <= Work1080.Height);
	}

	[Fact]
	public void AMonitorThatCannotHoldTheSize_ShowsLess_AndTheBiggerOneShowsItAllAgain()
	{
		var small = new PixelRect(0, 0, 800, 480);
		Assert.True(MiniPlayerGeometry.EffectiveWidth(720, small, 1.0) < 720);
		Assert.Equal(720, MiniPlayerGeometry.EffectiveWidth(720, Work2K, 1.0));
	}

	[Theory]
	[InlineData(1.0)]
	[InlineData(1.25)]
	[InlineData(1.5)]
	[InlineData(1.75)]
	[InlineData(2.0)]
	[InlineData(2.5)]
	[InlineData(3.0)]
	public void AWidthKeptAsEpx_ComesBackToTheSamePixels_ThroughTheSettingsFile(double scale)
	{
		var work = new PixelRect(0, 0, 7680, 4320);
		for (var px = MiniPlayerGeometry.MinWidthPx(scale); px <= MiniPlayerGeometry.MaxWidth(work, scale); px++)
		{
			var kept = JsonSerializer.Deserialize<double>(JsonSerializer.Serialize(MiniPlayerGeometry.ToEpx(px, scale)));
			Assert.Equal(px, MiniPlayerGeometry.EffectiveWidth(kept, work, scale));
		}
	}

	[Fact]
	public void TheSize_IsTheSamePixels_AfterAThousandTripsBetweenTwoScales()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		model.UserSized(MiniPlayerGeometry.ToEpx(777, 1.5));
		var first = MiniPlayerGeometry.EffectiveWidth(model.WidthEpx(), Work2K, 1.5);
		for (var i = 0; i < 1000; i++)
		{
			MiniPlayerGeometry.EffectiveWidth(model.WidthEpx(), Work1080, 1.0);
			Assert.Equal(first, MiniPlayerGeometry.EffectiveWidth(model.WidthEpx(), Work2K, 1.5));
		}

		Assert.Equal(777, first);
	}

	[Fact]
	public void ARefit_ChangesNothing_WhenNothingChanged_ForAThousandRuns()
	{
		var rect = MiniPlayerGeometry.Open(Work2K, 1.5, Wide, 600, 16, 39, 100, 200);
		var current = rect;
		for (var i = 0; i < 1000; i++)
		{
			var (w, h) = MiniPlayerGeometry.WindowSize(MiniPlayerGeometry.EffectiveWidth(600, Work2K, 1.5), 16, 39);
			current = MiniPlayerGeometry.Resized(current, w, h, Work2K);
		}

		Assert.Equal(rect, current);
	}

	[Fact]
	public void EveryEventThatIsNotTheUsers_LeavesTheKeptSizeAlone()
	{
		// the decisions the page runs on every event that is not the user's (a minimize, Windows' snap, Win+Arrow, a late display settle, a new
		// video's shape, a DPI change, another monitor, standby): the converge target, the re-fit and the open. None writes the model
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		model.UserSized(612.5);
		model.UserMoved("A", 20, 30);
		var kept = model.Saved;
		var rects = new[]
		{
			new PixelRect(160, 800, 160, 28), // minimized
			new PixelRect(0, 0, 1280, 1392), // Win+Left: half the screen
			new PixelRect(0, 0, 2560, 1392), // maximized
			new PixelRect(1000, 500, 100, 60),
			new PixelRect(-32000, -32000, 160, 28),
		};
		foreach (var minimized in new[] { true, false })
		{
			foreach (var rect in rects)
			{
				foreach (var aspect in new[] { Wide, 2.39, 4 / 3.0, 0.5, 9.0, 0, double.NaN })
				{
					foreach (var scale in new[] { 1.0, 1.5, 2.0, 1.0 })
					{
						foreach (var work in new[] { Work2K, new PixelRect(0, 0, 900, 500), Work1080, Work2K })
						{
							var a = MiniPlayerGeometry.AspectOf(aspect);
							var target = MiniConverge.Target(rect, minimized, work, scale, a, model.WidthEpx(), 16, 39);
							if (minimized)
							{
								Assert.Null(target); // a minimized window is nobody's size: it is left alone
							}
							else if (target is { } t)
							{
								// put back to the kept size at this display (as much of it as the screen holds), never the size it was found at
								var wanted = MiniPlayerGeometry.WindowSize(MiniPlayerGeometry.EffectiveWidth(model.WidthEpx(), work, scale, a), 16, 39, a);
								Assert.Equal((Math.Min(wanted.Width, work.Width), Math.Min(wanted.Height, work.Height)), (t.Width, t.Height));
							}

							MiniPlayerGeometry.Open(work, scale, a, model.WidthEpx(), 16, 39, model.PlaceEpx("A")?.X, model.PlaceEpx("A")?.Y);
						}
					}
				}
			}
		}

		Assert.Equal(612.5, model.WidthEpx());
		Assert.Same(kept, model.Saved);
		Assert.Equal(612, MiniPlayerGeometry.EffectiveWidth(model.WidthEpx(), Work2K, 1.0));
	}

	[Fact]
	public void AMinimizedWindow_IsNotAUsersSize_AndWindowsSnapIsPutBackToTheKeptSize()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		model.UserSized(480);
		model.Dirty = false;
		var saved = model.Saved;
		Assert.Null(MiniConverge.Target(new PixelRect(160, 900, 160, 28), true, Work2K, 1.0, Wide, model.WidthEpx(), 16, 39));
		var snapped = MiniConverge.Target(new PixelRect(1280, 0, 1280, 1392), false, Work2K, 1.0, Wide, model.WidthEpx(), 16, 39);
		Assert.Equal((496, 309), (snapped!.Value.Width, snapped.Value.Height));
		Assert.Null(MiniConverge.Target(snapped.Value, false, Work2K, 1.0, Wide, model.WidthEpx(), 16, 39)); // idempotent: nothing more to do
		Assert.Null(MiniConverge.Target(snapped.Value with { Width = 497 }, false, Work2K, 1.0, Wide, model.WidthEpx(), 16, 39)); // a pixel of rounding is never a new size
		Assert.Same(saved, model.Saved);
		Assert.False(model.Dirty);
	}

	// ---- the aspect lock while dragging --------------------------------------------------------------------------------------

	public static IEnumerable<object[]> Edges() => Enum.GetValues<SizingEdge>().Select(e => new object[] { e });

	[Theory]
	[MemberData(nameof(Edges))]
	public void AnyEdge_KeepsTheVideosShape_AtEveryAspect(SizingEdge edge)
	{
		foreach (var aspect in new[] { Wide, 2.39, 4 / 3.0, 1.0 })
		{
			var start = new PixelRect(1000, 600, 560 + 16, MiniPlayerGeometry.HeightFor(560, aspect) + 39);
			var proposed = start with { Width = start.Width + 137, Height = start.Height - 41 };
			var locked = MiniPlayerGeometry.LockAspect(proposed, edge, 16, 39, Work2K, 1.0, aspect);
			Assert.Equal(MiniPlayerGeometry.HeightFor(locked.Width - 16, aspect), locked.Height - 39);
		}
	}

	[Theory]
	[MemberData(nameof(Edges))]
	public void TheLock_IsIdempotent_SoAnEdgeNeverJitters(SizingEdge edge)
	{
		for (var dw = -300; dw <= 300; dw += 7)
		{
			for (var dh = -200; dh <= 200; dh += 11)
			{
				var proposed = new PixelRect(900, 500, 496 + dw, 309 + dh);
				var once = MiniPlayerGeometry.LockAspect(proposed, edge, 16, 39, Work2K, 1.0);
				Assert.Equal(once, MiniPlayerGeometry.LockAspect(once, edge, 16, 39, Work2K, 1.0));
			}
		}
	}

	[Fact]
	public void ACorner_FollowsTheLargerMove_AndTheOtherSideStays()
	{
		var start = new PixelRect(1000, 600, 496, 309);
		var wideMove = MiniPlayerGeometry.LockAspect(start with { Width = 696, Height = 311 }, SizingEdge.BottomRight, 16, 39, Work2K, 1.0);
		Assert.Equal(680, wideMove.Width - 16); // the width the pointer asked for
		var tallMove = MiniPlayerGeometry.LockAspect(start with { Width = 498, Height = 509 }, SizingEdge.BottomRight, 16, 39, Work2K, 1.0);
		Assert.Equal(470, tallMove.Height - 39); // the height the pointer asked for
		Assert.Equal((1000, 600), (wideMove.X, wideMove.Y));
	}

	[Fact]
	public void AWheelStep_IsTenPercent_AtLeastEightEpx_AndZeroIsNothing()
	{
		Assert.Equal(480, MiniPlayerGeometry.Stepped(480, 0));
		Assert.Equal(528, MiniPlayerGeometry.Stepped(480, 1));
		Assert.Equal(436.364, MiniPlayerGeometry.Stepped(480, -1), 3);
		Assert.Equal(264, MiniPlayerGeometry.Stepped(240, 1));
		Assert.Equal(58, MiniPlayerGeometry.Stepped(50, 1)); // 10 % is 5: never under 8 a notch
		Assert.True(MiniPlayerGeometry.Stepped(100, 3) > MiniPlayerGeometry.Stepped(100, 2));
	}

	// ---- snap, place, anchoring ----------------------------------------------------------------------------------------------

	[Fact]
	public void ADropNearAnEdge_SnapsToIt_EachAxisOnItsOwn_AndTheSizeIsKept()
	{
		Assert.Equal(new PixelRect(0, 500, 496, 309), MiniPlayerGeometry.Snap(new PixelRect(10, 500, 496, 309), Work1080, 1.0));
		Assert.Equal(new PixelRect(1424, 500, 496, 309), MiniPlayerGeometry.Snap(new PixelRect(1414, 500, 496, 309), Work1080, 1.0));
		Assert.Equal(new PixelRect(300, 731, 496, 309), MiniPlayerGeometry.Snap(new PixelRect(300, 726, 496, 309), Work1080, 1.0));
		Assert.Equal(new PixelRect(0, 0, 496, 309), MiniPlayerGeometry.Snap(new PixelRect(5, 9, 496, 309), Work1080, 1.0)); // a corner: both
		Assert.Equal(new PixelRect(17, 300, 496, 309), MiniPlayerGeometry.Snap(new PixelRect(17, 300, 496, 309), Work1080, 1.0)); // 17 is out of reach
		Assert.Equal(new PixelRect(100, 100, 496, 309), MiniPlayerGeometry.Snap(new PixelRect(100, 100, 496, 309), Work1080, 1.0));
	}

	[Fact]
	public void TheSnapDistance_IsSixteenEpx_AtTheDisplaysScale_AndTheVisibleEdgeIsWhatSnaps()
	{
		Assert.Equal(0, MiniPlayerGeometry.Snap(new PixelRect(24, 300, 496, 309), Work1080, 1.5).X);
		Assert.Equal(25, MiniPlayerGeometry.Snap(new PixelRect(25, 300, 496, 309), Work1080, 1.5).X);
		var inset = new FrameInset(7, 0, 7, 7); // the invisible resize borders
		Assert.Equal(-7, MiniPlayerGeometry.Snap(new PixelRect(3, 300, 510, 316), Work1080, 1.0, inset).X);
		Assert.Equal(1920 + 7 - 510, MiniPlayerGeometry.Snap(new PixelRect(1405, 300, 510, 316), Work1080, 1.0, inset).X);
	}

	[Fact]
	public void ItOpens_AtTheKeptPlaceOfThisMonitor_ElseAtTheBottomRight_AndAlwaysOnTheWorkArea()
	{
		var second = new PixelRect(1920, 0, 2560, 1392);
		var kept = MiniPlayerGeometry.Open(second, 1.0, Wide, 480, 16, 39, 200, 100);
		Assert.Equal(new PixelRect(2120, 100, 496, 309), kept);
		var none = MiniPlayerGeometry.Open(second, 1.0, Wide, 480, 16, 39, null, null);
		Assert.Equal((2560 + 1920 - 496 - 16, 1392 - 309 - 16), (none.X, none.Y));
		// the monitor it was on is gone: the same kept place, moved in on the area there is
		var back = MiniPlayerGeometry.Open(Work1080, 1.0, Wide, 480, 16, 39, 3000, 2000);
		Assert.Equal(new PixelRect(1920 - 496, 1040 - 309, 496, 309), back);
	}

	[Fact]
	public void APlaceKeptAsEpx_IsTheSameWindowPlaceAtAnotherScale()
	{
		var window = new PixelRect(300, 450, 744, 463);
		var (x, y) = MiniPlayerGeometry.PlaceEpx(window, Work2K, 1.5);
		Assert.Equal((200, 300), (x, y));
		var back = MiniPlayerGeometry.Open(Work2K, 1.5, Wide, 480, 24, 58, x, y);
		Assert.Equal((300, 450), (back.X, back.Y));
	}

	[Fact]
	public void AWindowResized_KeepsTheCornerNearerTheWorkAreasCorner()
	{
		Assert.Equal(new PixelRect(1180, 611, 740, 429), MiniPlayerGeometry.Resized(new PixelRect(1424, 731, 496, 309), 740, 429, Work1080));
		Assert.Equal(new PixelRect(10, 10, 740, 429), MiniPlayerGeometry.Resized(new PixelRect(10, 10, 496, 309), 740, 429, Work1080));
		Assert.Equal(new PixelRect(1180, 10, 740, 429), MiniPlayerGeometry.Resized(new PixelRect(1424, 10, 496, 309), 740, 429, Work1080));
	}

	[Theory]
	[InlineData(1.0)]
	[InlineData(1.5)]
	public void AWindowAtTheRightEdge_MadeSmaller_OpensAtThatEdgeAgain(double scale)
	{
		// the review of 1.21: Medium at the right edge, T to Small, Esc, P: it opened 160 epx off the edge
		var (gapW, gapH) = ((int)(16 * scale), (int)(39 * scale));
		var (w, h) = MiniPlayerGeometry.WindowSize((int)(480 * scale), gapW, gapH);
		var dropped = new PixelRect(Work2K.Right - w, 300, w, h);
		var anchor = MiniPlayerGeometry.AnchorOf(dropped, Work2K);
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		var (x, y) = MiniPlayerGeometry.PlaceEpx(dropped, Work2K, scale, anchor);
		model.UserMoved("A", x, y, anchor);

		model.UserSized(320); // T; and the same for Settings' choice made while the mini player is closed
		var (sw, sh) = MiniPlayerGeometry.WindowSize((int)(320 * scale), gapW, gapH);
		var small = MiniPlayerGeometry.Resized(dropped, sw, sh, Work2K, default, anchor);
		Assert.Equal(Work2K.Right, small.Right);

		var settings = new Memory(JsonSerializer.SerializeToNode(model.Saved)!);
		var again = new MiniPlayerSizeModel(MiniPlayerSizeModel.Read(settings), MiniSizeChoice.RememberLast);
		var opened = MiniPlayerGeometry.Open(Work2K, scale, Wide, again.WidthEpx(), gapW, gapH, again.PlaceEpx("A")?.X, again.PlaceEpx("A")?.Y, default, again.AnchorAt("A"));
		Assert.Equal(small, opened);
	}

	[Fact]
	public void TheAnchorOfTheLastDrop_Stays_SoSizeChangesNeverMoveItSideways()
	{
		// dropped just left of the middle: at Large its middle is past the screen's, and a corner chosen afresh would be the right one
		var dropped = new PixelRect(1000, 300, 336, 219);
		var anchor = MiniPlayerGeometry.AnchorOf(dropped, Work2K);
		var large = MiniPlayerGeometry.Resized(dropped, 736, 444, Work2K, default, anchor);
		Assert.NotEqual(anchor, MiniPlayerGeometry.AnchorOf(large, Work2K));
		Assert.Equal(dropped, MiniPlayerGeometry.Resized(large, 336, 219, Work2K, default, anchor));
	}

	[Theory]
	[InlineData(496, 309, 480, 270, 1.0, 16, 39)]
	[InlineData(744, 463, 480, 270, 1.5, 24, 58)]
	[InlineData(160, 28, 480, 270, 1.0, null, null)] // minimized: the content is larger than the window
	[InlineData(496, 309, 500, 270, 1.0, null, null)]
	[InlineData(496, 309, 0, 0, 1.0, null, null)] // no layout yet
	public void AFrameGap_IsTakenOnlyFromASettledWindow(int w, int h, double cw, double ch, double scale, int? gapW, int? gapH) =>
		Assert.Equal(gapW is { } a && gapH is { } b ? (a, b) : null, MiniPlayerGeometry.FrameGap(w, h, cw, ch, scale));

	[Fact]
	public void ItOpens_OnTheMonitorItWasLastPutOn_WhileThatIsConnected()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		Assert.Equal("A", model.MonitorFor("A", ["A", "B"])); // never moved: where the big window is
		model.UserMoved("B", 20, 30);
		Assert.Equal("B", model.MonitorFor("A", ["A", "B"]));
		Assert.Equal("A", model.MonitorFor("A", ["A"])); // unplugged
	}

	// ---- the model: what is kept, per monitor ------------------------------------------------------------------------------------

	[Fact]
	public void ItOpensMedium_TheFirstTime_AndWhereItWasLeftAfterThat()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		Assert.Equal(480, model.WidthEpx());
		model.UserSized(600);
		var restarted = new MiniPlayerSizeModel(model.Saved, MiniSizeChoice.RememberLast);
		Assert.Equal(600, restarted.WidthEpx());
		Assert.Equal(600, restarted.WidthEpx()); // a monitor it was never on: the last size
	}

	[Fact]
	public void TheSize_IsOne_AndEachMonitorKeepsOnlyItsPlace_AcrossRestarts()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		model.UserSized(700); // on A
		model.UserMoved("A", 20, 30);
		model.UserSized(400); // then on B
		model.UserMoved("B", 50, 60);
		// restart, opening on A: the last size made, not A's old one
		var restarted = new MiniPlayerSizeModel(model.Saved, MiniSizeChoice.RememberLast);
		Assert.Equal(400, restarted.WidthEpx());
		Assert.Equal(((double, double)?)(20.0, 30.0), restarted.PlaceEpx("A"));
		Assert.Equal(((double, double)?)(50.0, 60.0), restarted.PlaceEpx("B"));
		Assert.Equal(2, restarted.Saved.Entries.Count);
		Assert.Null(restarted.PlaceEpx("C"));
	}

	[Fact]
	public void AMonitorChange_WritesNothing_AndTheEntriesHoldNoSize()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		model.UserSized(700);
		model.UserMoved("A", 20, 30);
		model.Dirty = false;
		var saved = model.Saved;
		// the window found on B (a drop that kept the size, Win+Shift+Arrow, A unplugged): the page only reads the size
		Assert.Equal(700, model.WidthEpx());
		Assert.Same(saved, model.Saved);
		Assert.False(model.Dirty);
		Assert.DoesNotContain("WidthEpx", JsonSerializer.Serialize(model.Saved.Entries));
		var json = JsonSerializer.Serialize(model.Saved);
		Assert.Contains("\"LastWidthEpx\":700", json, StringComparison.Ordinal);
	}

	[Fact]
	public void AnOldFileWithPerMonitorSizes_StillReads_AndItsOneLastWidthIsTheSize()
	{
		var raw = JsonNode.Parse("""{"LastMonitor":"B","LastWidthEpx":400,"Entries":[{"Monitor":"A","WidthEpx":700,"HasPlace":true,"XEpx":1,"YEpx":2},{"Monitor":"B","WidthEpx":400}]}""");
		var model = new MiniPlayerSizeModel(MiniPlayerSizeModel.Read(new Memory(raw)), MiniSizeChoice.RememberLast);
		Assert.Equal(400, model.WidthEpx());
		Assert.Equal(((double, double)?)(1.0, 2.0), model.PlaceEpx("A"));
	}

	[Fact]
	public void InOneRun_TheSizeTheUserLastMade_StaysWhicheverMonitorItOpensOn()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		model.UserSized(600);
		model.UserSized(400);
		Assert.Equal(400, model.WidthEpx());
	}

	[Theory]
	[InlineData(MiniSizeChoice.Small, 320)]
	[InlineData(MiniSizeChoice.Medium, 480)]
	[InlineData(MiniSizeChoice.Large, 720)]
	public void ASettingsPreset_IsWhatItOpensAt_EvenWithAnotherSizeKept(MiniSizeChoice choice, double epx)
	{
		var kept = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		kept.UserSized(555);
		var model = new MiniPlayerSizeModel(kept.Saved, choice);
		Assert.Equal(epx, model.WidthEpx());
	}

	[Fact]
	public void TheUsersSizeInARun_BeatsSettings_UntilSettingsChangesAgain()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.Small);
		model.UserSized(500);
		Assert.Equal(500, model.WidthEpx()); // Back to full and P again: the size it was
		model.SetChoice(MiniSizeChoice.Large);
		Assert.Equal(720, model.WidthEpx());
		model.SetChoice(MiniSizeChoice.RememberLast);
		Assert.Equal(500, model.WidthEpx()); // the last one made is the one kept
	}

	// ---- the size key ----------------------------------------------------------------------------------------------------------

	private static Func<double, int> Pixels(PixelRect work) => epx => MiniPlayerGeometry.EffectiveWidth(epx, work, 1.0);

	[Fact]
	public void TheSizeKey_GoesSmallMediumLargeCustomSmall()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		var px = Pixels(Work2K);
		Assert.Equal(480, model.Next(320, px));
		Assert.Equal(720, model.Next(480, px));
		Assert.Equal(320, model.Next(720, px)); // no custom size yet
		model.UserSized(600);
		Assert.Equal(600, model.Next(720, px));
		Assert.Equal(320, model.Next(600, px));
		model.UserSized(480);
		Assert.Equal(600, model.Next(720, px)); // the custom size is kept when a preset is chosen
	}

	[Theory]
	[InlineData(100, 320)]
	[InlineData(500, 720)]
	[InlineData(900, 320)]
	public void ASizeThatIsNoStop_GoesToTheNextOneUp_OrTheFirst(double current, double expected) =>
		Assert.Equal(expected, new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast).Next(current, Pixels(Work2K)));

	[Fact]
	public void APressAlwaysChangesWhatIsSeen_ASizeThatLooksTheSameIsPassedOver()
	{
		var model = new MiniPlayerSizeModel(null, MiniSizeChoice.RememberLast);
		var px = Pixels(new PixelRect(0, 0, 700, 400)); // 350 wide at most
		Assert.Equal(480, model.Next(320, px));
		Assert.Equal(320, model.Next(480, px)); // Large looks the same as Medium here: passed over
		Assert.Equal(300, model.Next(300, Pixels(new PixelRect(0, 0, 480, 270)))); // every stop looks the same (240): nothing changes
	}

	[Fact]
	public void AHandEditedFile_NeverReachesTheWindow()
	{
		var raw = JsonNode.Parse("""{"LastWidthEpx": -5, "CustomWidthEpx": 1e9, "Entries": [{"Monitor":"A","WidthEpx":0,"HasPlace":true,"XEpx":1e12,"YEpx":0},{"Monitor":""},null]}""");
		var settings = new Memory(raw);
		var saved = MiniPlayerSizeModel.Read(settings);
		Assert.NotNull(saved);
		var model = new MiniPlayerSizeModel(saved, MiniSizeChoice.RememberLast);
		Assert.Equal(480, model.WidthEpx());
		Assert.Null(model.PlaceEpx("A"));
		Assert.Null(MiniPlayerSizeModel.Read(new Memory(JsonNode.Parse("[1,2]"))));
	}

	[Fact]
	public void TheChoice_IsKeptAsWords_AndAnUnknownWordIsRememberLast()
	{
		var settings = new Memory(null);
		Assert.Equal(MiniSizeChoice.RememberLast, MiniPlayerSizeModel.ReadChoice(settings));
		MiniPlayerSizeModel.SaveChoice(settings, MiniSizeChoice.Large);
		Assert.Equal(MiniSizeChoice.Large, MiniPlayerSizeModel.ReadChoice(settings));
		settings.SaveSetting(MiniPlayerSizeModel.ChoiceKey, "Huge");
		Assert.Equal(MiniSizeChoice.RememberLast, MiniPlayerSizeModel.ReadChoice(settings));
		settings.SaveSetting(MiniPlayerSizeModel.ChoiceKey, "999");
		Assert.Equal(MiniSizeChoice.RememberLast, MiniPlayerSizeModel.ReadChoice(settings));
	}

	[Fact]
	public void SettingsCard_OffersTheFourChoices_InPlainWords_AndSavesWhatIsChosen()
	{
		var settings = new Memory(null);
		var card = new MiniPlayerSizeSettingViewModel(settings);
		Assert.Equal(["Remember last", "Small", "Medium", "Large"], card.Choices.Select(c => c.Label).ToArray());
		Assert.Equal("Remember last", card.Selected.Label);
		MiniSizeChoice? raised = null;
		MiniPlayerSizeSettingViewModel.ChoiceChanged += Hear;
		try
		{
			card.Selected = card.Choices[1];
		}
		finally
		{
			MiniPlayerSizeSettingViewModel.ChoiceChanged -= Hear;
		}

		void Hear(MiniSizeChoice c) => raised = c;
		Assert.Equal(MiniSizeChoice.Small, raised);
		Assert.Equal("Small", card.Selected.Label);
		Assert.DoesNotContain("your server", card.Description, StringComparison.OrdinalIgnoreCase);
	}

	// ---- review round: aspects, snap against the screen's edge, the debounced write, the bar's arithmetic ---------------------------

	public static IEnumerable<object[]> Aspects() => new[] { 1.0, 4 / 3.0, 16 / 9.0, 1.85, 2.0, 2.39, 2.6 }.Select(a => new object[] { a });

	[Theory]
	[MemberData(nameof(Aspects))]
	public void TheLock_IsIdempotent_AtEveryAspect_AtEveryEdge(double aspect)
	{
		foreach (var edge in Enum.GetValues<SizingEdge>())
		{
			for (var dw = -400; dw <= 600; dw += 3)
			{
				for (var dh = -250; dh <= 300; dh += 5)
				{
					var proposed = new PixelRect(900, 500, 540 + dw, 330 + dh);
					var once = MiniPlayerGeometry.LockAspect(proposed, edge, 16, 39, Work2K, 1.0, aspect);
					Assert.Equal(once, MiniPlayerGeometry.LockAspect(once, edge, 16, 39, Work2K, 1.0, aspect));
				}
			}
		}
	}

	[Theory]
	[MemberData(nameof(Aspects))]
	public void ARectangleThatAlreadyHasTheShape_IsReturnedAsItIs(double aspect)
	{
		for (var width = MiniPlayerGeometry.MinWidthPx(1.0, aspect); width < MiniPlayerGeometry.MaxWidth(Work2K, 1.0, aspect); width += 1)
		{
			var rect = new PixelRect(700, 400, width + 16, MiniPlayerGeometry.HeightFor(width, aspect) + 39);
			Assert.Equal(rect, MiniPlayerGeometry.LockAspect(rect, SizingEdge.BottomRight, 16, 39, Work2K, 1.0, aspect));
		}
	}

	private static readonly FrameInset Border = new(7, 0, 7, 7);

	[Theory]
	[InlineData(3, 300)] // the left edge
	[InlineData(1405, 300)] // the right edge
	[InlineData(600, 726)] // the bottom edge
	[InlineData(5, 726)] // the bottom-left corner
	public void ASnappedWindow_IsNotPulledBackIn_ByTheRefitThatFollows(int x, int y)
	{
		var dropped = new PixelRect(x, y, 510, 317);
		var snapped = MiniPlayerGeometry.Snap(dropped, Work1080, 1.0, Border);
		Assert.NotEqual(dropped, snapped);
		// the re-fit at the same size, and the keep-on-screen under it, leave the snapped place alone
		Assert.Equal(snapped, MiniPlayerGeometry.Resized(snapped, snapped.Width, snapped.Height, Work1080, Border));
		Assert.Equal(snapped, MiniPlayerGeometry.KeepOnScreen(snapped, Work1080, Border));
		// the place kept at the drop opens at the same place, at 100 % and at 150 %
		foreach (var scale in new[] { 1.0, 1.5 })
		{
			var (px, py) = MiniPlayerGeometry.PlaceEpx(snapped, Work1080, scale);
			var window = MiniPlayerGeometry.Open(Work1080, scale, Wide, MiniPlayerGeometry.ToEpx(snapped.Width - 16, scale), 16, 39, px, py, Border);
			Assert.Equal((snapped.X, snapped.Y), (window.X, window.Y));
		}
	}

	[Fact]
	public void KeepOnScreen_ClampsTheVisibleFrame_NotTheBorder()
	{
		// without the inset the window would be pulled 7 px in from a snapped edge; with it only a window whose visible frame is off moves
		Assert.Equal(new PixelRect(-7, 300, 510, 316), MiniPlayerGeometry.KeepOnScreen(new PixelRect(-7, 300, 510, 316), Work1080, Border));
		Assert.Equal(new PixelRect(-7, 300, 510, 316), MiniPlayerGeometry.KeepOnScreen(new PixelRect(-40, 300, 510, 316), Work1080, Border));
		Assert.Equal(new PixelRect(1920 + 7 - 510, 300, 510, 316), MiniPlayerGeometry.KeepOnScreen(new PixelRect(1700, 300, 510, 316), Work1080, Border));
		Assert.Equal(new PixelRect(0, 300, 496, 309), MiniPlayerGeometry.KeepOnScreen(new PixelRect(-9, 300, 496, 309), Work1080)); // no inset: as before
	}

	[Fact]
	public void AWriteBehind_IsOneWritePerBurst_AndFlushWritesWhatWaits()
	{
		var writes = 0;
		var timer = new List<TimeSpan>();
		var stopped = 0;
		var behind = new WriteBehind(() => writes++, timer.Add, () => stopped++);
		for (var i = 0; i < 40; i++)
		{
			behind.Changed(); // forty wheel notches
		}

		Assert.Equal(0, writes); // nothing on the UI thread while the burst runs
		Assert.All(timer, d => Assert.Equal(TimeSpan.FromMilliseconds(500), d));
		behind.TimerFired();
		Assert.Equal(1, writes);
		behind.TimerFired();
		behind.Flush();
		Assert.Equal(1, writes); // nothing waits
		behind.Changed();
		behind.Flush(); // leaving the mini player
		Assert.Equal(2, writes);
		Assert.True(stopped >= 3);
	}

	[Fact]
	public void TheTimeColumn_AndTheSeekSlider_FitAt440_SoTheRuleIsTheRealGuard()
	{
		Assert.True(MiniBarLayout.SeekWidth(440) >= MiniBarLayout.SeekLeastWithTime, $"{MiniBarLayout.SeekWidth(440)} px left for the seek slider at 440");
		Assert.True(MiniBarLayout.SeekWidth(300) > 40);
		Assert.Equal(0, MiniBarLayout.SeekWidth(100));
		// the XAML caps the time column at the same width
		string? xamlPath = null;
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && xamlPath is null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, "ui", "FluentFin", "Controls", "MpvPlayerControls.xaml");
			xamlPath = File.Exists(candidate) ? candidate : null;
		}

		var xaml = File.ReadAllText(xamlPath!);
		Assert.Contains($"MaxWidth=\"{MiniBarLayout.TimeMaxWidth}\"", xaml, StringComparison.Ordinal);
	}

	// ---- the bar, the keys, the timings ----------------------------------------------------------------------------------------

	[Theory]
	[InlineData(240, false, false)]
	[InlineData(299, false, false)]
	[InlineData(300, true, false)]
	[InlineData(439, true, false)]
	[InlineData(440, true, true)]
	[InlineData(1200, true, true)]
	public void TheBarsPieces_DropOutInOrder_NeverClip(double epx, bool seek, bool time) =>
		Assert.Equal(new MiniBarLayout(seek, time), MiniBarLayout.For(epx));

	[Fact]
	public void TheSizeKeys_OnlyActInTheMiniPlayer()
	{
		var asked = new List<int>();
		var vm = new MpvControlsViewModel((_, _) => Task.CompletedTask) { SetMiniSize = asked.Add };
		vm.SizeMini(0);
		Assert.Empty(asked); // not the mini player: a T is nothing
		vm.IsMini = true;
		vm.SizeMini(0);
		vm.SizeMini(2);
		vm.SizeMini(-1);
		Assert.Equal([0, 2, -1], asked);
		Assert.Equal(MpvControlsAction.CycleMiniSize, MpvControlsViewModel.ActionFor(MpvControlsViewModel.Keys.T, false, false, false));
		Assert.Null(MpvControlsViewModel.ActionFor(MpvControlsViewModel.Keys.T, true, false, false));
		Assert.Equal(MpvControlsAction.SkipSegment, MpvControlsViewModel.ActionFor(MpvControlsViewModel.Keys.S, false, false, false)); // S stays Skip
	}

	[Fact]
	public void Percentiles_AreNearestRank_AndAnEmptyRunIsZero()
	{
		Assert.Equal(0, ResizeTimings.Percentile([], 95));
		var values = Enumerable.Range(1, 100).Select(i => (double)i).ToList();
		Assert.Equal(95, ResizeTimings.Percentile(values, 95));
		Assert.Equal(50, ResizeTimings.Percentile(values, 50));
		Assert.Equal([2.0, 3.0], ResizeTimings.Intervals([1, 3, 6]).ToArray());
	}

	private sealed class Memory(JsonNode? raw) : ILocalSettingsService
	{
		private readonly Dictionary<string, object?> _values = [];

		public JsonNode? ReadSettingRaw(string key) => key == MiniPlayerSizeModel.PlaceKey ? raw ?? (_values.TryGetValue(key, out var v) ? JsonSerializer.SerializeToNode(v) : null) : null;

		public T ReadSetting<T>(string key, T defaultValue) => _values.TryGetValue(key, out var v) && v is T t ? t : defaultValue;

		public void SaveSetting<T>(string key, T value) => _values[key] = value;

		public void RemoveSetting(string key) => _values.Remove(key);

		public byte[] GetEntropyBytes() => [];
	}
}
