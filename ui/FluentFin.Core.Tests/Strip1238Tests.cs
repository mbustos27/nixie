namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.8: Drive-in's season strip. A season in the middle of a long show has no end to give room at, and for some strip
/// widths no offset leaves both edges clean: the strip shows a little less of itself at its far end
/// (<see cref="StripReveal.Resting.Trim"/>). And a season picked with a pointer puts off only the pass right after the pick
/// (<see cref="StripReveal.AfterAPick"/>). The running app: tools\ui-harness\offscreen\then-1236-overlap.ps1, parts
/// seasonmiddle and seasonmouse.
/// </summary>
public sealed class Strip1238Tests
{
	/// <summary>Drive-in's seasons as the app lays them out: a tube is 42 px, two are 82, 6 px between seasons.</summary>
	private static List<(double Left, double Width)> Tubes(int seasons)
	{
		var items = new List<(double Left, double Width)>();
		var left = 0d;
		for (var season = 1; season <= seasons; season++)
		{
			var width = season < 10 ? 42d : 82d;
			items.Add((left, width));
			left += width + 6;
		}

		return items;
	}

	/// <summary>What shows of a season of two tubes cut by <paramref name="edge"/>; 0 when the edge cuts none.</summary>
	private static double Cut(List<(double Left, double Width)> items, double edge, bool right)
	{
		foreach (var (left, width) in items.Where(i => i.Width > 60))
		{
			if (edge > left && edge < left + width)
			{
				return right ? edge - left : left + width - edge;
			}
		}

		return 0;
	}

	private static bool Reads(double shows) => shows > StripReveal.CutShare * 42 && shows < 81;

	[Fact]
	public void AMiddleSeason_WhereNoOffsetLeavesBothEdgesClean_ShowsALittleLessOfTheStrip()
	{
		// 24 seasons, season 17 current, a 420 px strip: both edges are among seasons of two tubes, 88 px apart. Where the left
		// edge is clean (the gap before a season, or under most of a tube of the one before) the right edge, 420 px on, shows 49
		// to 80 px of a season: its first tube whole, another number
		var items = Tubes(24);
		var extent = items[^1].Left + items[^1].Width;
		const double viewport = 420;
		var (left, width) = items[16];
		var plain = StripReveal.Offset(left, width, 0, viewport, extent);

		var settled = StripReveal.Settle(plain, viewport, extent, items, 16); // 1.23.7: no place, left as it came
		Assert.Equal(plain, settled);
		Assert.True(Reads(Cut(items, settled, right: false)) || Reads(Cut(items, settled + viewport, right: true)));

		var rest = StripReveal.Rest(plain, viewport, extent, items, 16);

		Assert.Equal(0, rest.Lead);
		Assert.Equal(0, rest.Trail);
		Assert.InRange(rest.Trim, 1, 30); // the bad widths are 26 px of every 88
		var shows = viewport - rest.Trim;
		Assert.True(StripReveal.IsInView(left, width, rest.Offset, shows));
		Assert.False(Reads(Cut(items, rest.Offset, right: false)));
		Assert.False(Reads(Cut(items, rest.Offset + shows, right: true)));
		// the least that does: a pixel less of a trim has no place
		Assert.True(rest.Trim == 1 || StripReveal.Rest(plain, viewport - (rest.Trim - 1), extent, items, 16).Trim > 0);
	}

	[Fact]
	public void EverySeason_RestsWhole_WithNoNumberCut_AtEveryWidth()
	{
		var cases = 0;
		var trimmed = 0;
		var most = 0d;
		foreach (var seasons in new[] { 14, 20 })
		{
			var items = Tubes(seasons);
			var extent = items[^1].Left + items[^1].Width;
			// a strip from 200 px (the show's page at 1000 gives it about 290) to as wide as a 2560 px window could give it
			for (var viewport = 200d; viewport < extent && viewport <= 2400; viewport += 1)
			{
				for (var current = 0; current < seasons; current++)
				{
					var (left, width) = items[current];
					var from = current % 2 == 0 ? 0d : extent - viewport; // the strip comes to the season from either side
					var plain = StripReveal.Offset(left, width, from, viewport, extent);
					var rest = StripReveal.Rest(plain, viewport, extent, items, current);
					cases++;
					var where = $"{seasons} seasons, season {current + 1} current, {viewport} px";

					var shows = viewport - rest.Trim;
					var at = rest.Offset - rest.Lead; // the view along the seasons alone: the room before them moves them right
					Assert.True(StripReveal.IsInView(left, width, at, shows), where);
					Assert.False(Reads(Cut(items, at, right: false)), where);
					Assert.False(Reads(Cut(items, at + shows, right: true)), where);
					// less of the strip only where neither a place inside nor room at an end will do; never more than a season
					Assert.InRange(rest.Trim, 0, 82);
					Assert.True(rest.Trim == 0 || (rest.Lead == 0 && rest.Trail == 0), where);
					Assert.InRange(rest.Offset, 0, extent + rest.Lead + rest.Trail - shows);
					if (rest.Trim > 0)
					{
						trimmed++;
						most = Math.Max(most, rest.Trim);
						// 1.23.7 had no place there: the strip stayed as it came, a number cut at one of its edges
						var before = StripReveal.Settle(plain, viewport, extent, items, current);
						Assert.True(Reads(Cut(items, before, right: false)) || Reads(Cut(items, before + viewport, right: true)), where);
					}
				}
			}
		}

		Assert.True(cases > 30_000, $"{cases} cases");
		// the cases with no place that leaves both edges clean (667 of 33,204 when this was written: 1.23.7's rule had nothing
		// for them, and the gate's seasonmiddle part shows a number cut there on that build), and how much of the strip the
		// worst of them gives up (23 px)
		Assert.True(trimmed > 0, "no case needed less of the strip: the sweep does not reach the bug");
		Assert.InRange(most, 1, 30);
	}

	[Theory]
	[InlineData(false, false, StripReveal.AfterPick.Settle)]                // the keyboard, a screen reader: at once, as before
	[InlineData(false, true, StripReveal.AfterPick.Settle)]                 // and with a mouse resting over the strip
	[InlineData(true, true, StripReveal.AfterPick.WhenThePointerLeaves)]    // a click: nothing moves under the mouse
	[InlineData(true, false, StripReveal.AfterPick.AfterAMoment)]           // a tap: past a second tap
	public void OnlyThePassRightAfterAPointersPick_Waits(bool pickedByPointer, bool pointerOver, StripReveal.AfterPick does) =>
		Assert.Equal(does, StripReveal.AfterAPick(pickedByPointer, pointerOver));

	[Fact]
	public void AStripAtItsEnd_StaysWhereItWasAtThePress_WhenThePickMakesItWider()
	{
		// the harness's case on 1.23.7: 14 seasons, the show's page at 1100 px, the strip (386 px) at its end, Season 14 clicked.
		// Its summary is shorter than Season 12's, so the strip is 460 px wide after the click: the scroller moved the tubes 74 px
		// to the right under the mouse, and a second click at the same place picked Season 13
		var items = Tubes(14);
		var extent = items[^1].Left + items[^1].Width;
		var offset = extent - 386;
		var place = 0 - offset; // the first season's left edge, in the viewport, at the press

		var pin = StripReveal.Pin(place, lead: 0, trail: 0, extent, viewport: 460);

		Assert.Equal(offset, pin.Offset);                  // the same offset: every tube where it was
		Assert.Equal(0, pin.Lead);
		Assert.Equal(74, pin.Trail);                       // the room that lets the strip stay there
		Assert.Equal(offset, extent + pin.Trail - 460);    // and it is the strip's end, as before
	}

	[Theory]
	[InlineData(-100, 0, 0, 866, 460, 100, 0, 0)]      // not at its end: a wider strip shows more to the right, nothing moves
	[InlineData(-480, 0, 0, 866, 300, 480, 0, 0)]      // a narrower strip: the same offset, in range
	[InlineData(23, 23, 0, 866, 480, 0, 23, 0)]        // the first season with room before it (1.23.7), at the strip's start
	[InlineData(-457, 23, 0, 866, 500, 480, 23, 91)]   // room before and the strip at its end: 23 + 866 + trail - 500 = 480
	[InlineData(-480, 0, 9, 866, 460, 480, 0, 74)]     // room after it already (the last season, 1.23.7): only what is missing
	[InlineData(30, 0, 0, 866, 400, 0, 30, 0)]         // further in than its room: room before it
	[InlineData(-50, 0, 0, 300, 500, 50, 0, 250)]      // the seasons fit now: still where they were until the pointer leaves
	public void TheStrip_IsPutBackWhereItWasAtThePress(double place, double lead, double trail, double extent, double viewport, double offset, double leadAfter, double trailAfter)
	{
		var pin = StripReveal.Pin(place, lead, trail, extent, viewport);

		Assert.Equal(new StripReveal.Resting(offset, leadAfter, trailAfter), pin);
		Assert.Equal(place, pin.Lead - pin.Offset);                             // the first season's left edge is where it was
		Assert.InRange(pin.Offset, 0, pin.Lead + extent + pin.Trail - viewport); // an offset the scroller can hold
	}

	[Fact]
	public void AStripNotLaidOut_IsLeftAsItIs()
	{
		Assert.Equal(new StripReveal.Resting(120, 0, 0), StripReveal.Pin(-120, 0, 0, 866, 0));
		Assert.Equal(new StripReveal.Resting(0, 0, 0), StripReveal.Pin(double.NaN, 0, 0, 866, 400));
	}

	// the review's M1: while a pick waits for the mouse to leave, the user's own scroll ends the wait (the seasons stay where
	// they were browsed to); a layout and the strip's own move do not
	[Theory]
	[InlineData(480, 386, 866, 480, 386, 866, null, StripReveal.Scroll.None)]        // nothing moved
	[InlineData(480, 386, 866, 480.3, 386, 866, null, StripReveal.Scroll.None)]      // a rounding's worth
	[InlineData(480, 386, 866, 120, 386, 866, null, StripReveal.Scroll.Browsed)]     // the wheel, the arrow, a drag
	[InlineData(0, 300, 868, 568, 300, 868, null, StripReveal.Scroll.Browsed)]       // a list scrolled to its end
	[InlineData(480, 386, 866, 406, 460, 866, null, StripReveal.Scroll.LaidOut)]     // the pick's own doing: a wider strip at its end moves
	[InlineData(480, 386, 866, 480, 386, 940, null, StripReveal.Scroll.LaidOut)]     // room given at the strip's end (the pin)
	[InlineData(406, 460, 940, 406, 460, 940, 480.0, StripReveal.Scroll.OnItsWay)]   // the pin asked for 480: not there yet
	[InlineData(406, 460, 940, 480, 460, 940, 480.0, StripReveal.Scroll.Arrived)]    // there
	[InlineData(406, 460, 940, 480.4, 460, 940, 480.0, StripReveal.Scroll.Arrived)]
	public void WhileAPickWaits_OnlyTheUsersOwnScrollIsABrowse(double offset, double viewport, double extent, double offsetNow, double viewportNow, double extentNow, double? expected, StripReveal.Scroll what)
	{
		Assert.Equal(what, StripReveal.AfterAScroll(new(offset, viewport, extent), new(offsetNow, viewportNow, extentNow), expected));
	}

	// the second review's Minor 1: a season picked while the list still glides (the wheel's glide, the arrow's): the view the
	// wait began with was taken mid-glide, and the glide's tail read as a browse, so the picked line stayed half shown
	[Theory]
	[InlineData(true, StripReveal.Scroll.Gliding)]   // the glide goes on: not a browse, whatever the offset
	[InlineData(false, StripReveal.Scroll.Glided)]   // its last change: measured from here
	public void AGlideUnderWayAtThePick_IsNoBrowse(bool intermediate, StripReveal.Scroll what)
	{
		var was = new StripReveal.View(120, 300, 868);
		var now = new StripReveal.View(190, 300, 868); // 70 px on: a browse, were it not the glide
		Assert.Equal(StripReveal.Scroll.Browsed, StripReveal.AfterAScroll(was, now, null));
		Assert.Equal(what, StripReveal.AfterAScroll(was, now, null, gliding: true, intermediate));
		Assert.Equal(what, StripReveal.AfterAScroll(was, now, 480, gliding: true, intermediate)); // the pin's own move too
		// and once it has ended, a later scroll is the user's again
		Assert.Equal(StripReveal.Scroll.Browsed, StripReveal.AfterAScroll(now, new(400, 300, 868), null, gliding: false, intermediate: true));
	}

	// the second review's Major: seasons browsed after a pick stay where they are when the strip only gets another width (the
	// picked season's episodes arrive late and the summary beside the strip changes), until another pick or another window width
	[Theory]
	[InlineData("s10|a,b,c", 1084, "s10|a,b,c", 1084, true)]      // the same season among the same seasons, the same page width
	[InlineData("s10|a,b,c", 1084, "s10|a,b,c", 1084.4, true)]    // a rounding's worth
	[InlineData("s10|a,b,c", 1084, "s11|a,b,c", 1084, false)]     // another season picked
	[InlineData("s10|a,b,c", 1084, "s10|a,b,c,d", 1084, false)]   // a season added by a refresh
	[InlineData("s10|a,b,c", 1084, "s10|a,b,c", 1164, false)]     // the window resized
	public void SeasonsTheUserBrowsed_StayUntilAnotherPickOrAnotherWindowWidth(string key, double wide, string keyNow, double wideNow, bool stays)
	{
		Assert.Equal(stays, StripReveal.StaysBrowsed(new StripReveal.Browse(key, wide), keyNow, wideNow));
	}

	[Fact]
	public void SeasonsNotBrowsed_GoToTheCurrentSeason()
	{
		Assert.False(StripReveal.StaysBrowsed(null, "s10|a,b,c", 1084));
	}

	[Fact]
	public void AfterATap_TheStripWaitsLongerThanADoubleTapTakes()
	{
		// Windows' double-click time is 500 ms by default
		Assert.InRange(StripReveal.PickMoment.TotalMilliseconds, 600, 1500);
	}

	[Fact]
	public void AStripThatFitsOrRestsWell_ShowsAllOfItself()
	{
		var items = Tubes(14);
		var extent = items[^1].Left + items[^1].Width;
		Assert.Equal(0, StripReveal.Rest(0, 900, extent, items, 13).Trim);    // it fits
		Assert.Equal(0, StripReveal.Rest(92, 426, extent, items, 5).Trim);    // rests well as it is
		Assert.Equal(0, StripReveal.Rest(120, 386, extent, items, 99).Trim);  // no such season
		// the first and the last season get room at their end, as in 1.23.7, not a narrower strip
		Assert.Equal(new StripReveal.Resting(0, 23, 0), StripReveal.Rest(0, 480, extent, items, 0));
	}
}
