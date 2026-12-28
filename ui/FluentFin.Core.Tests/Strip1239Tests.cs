namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.9: the season strip and the season list after a mouse pick, the queue 1.23.8's reviews left.
/// A strip left where the user browsed it is still tidied for its new width (<see cref="StripReveal.Kept"/>), and a wheel notch
/// over a list that moves it is the user's own scroll, whatever glide it joins (<see cref="StripReveal.WheelMoves"/>).
/// The running app: tools\ui-harness\offscreen\then-1236-overlap.ps1, parts seasonbrowse and seasonglide.
/// </summary>
public sealed class Strip1239Tests
{
	// item 3: a strip the user browsed keeps only the room that shows, and nothing in it moves
	[Theory]
	[InlineData(-260, 866, 391, 260, 0, 0)]    // browsed to its middle: the room it had after the last season is out of view, and gone
	[InlineData(-480, 866, 386, 480, 0, 0)]    // at its end with no room: as it is
	[InlineData(-520, 866, 386, 520, 0, 40)]   // browsed into the room after the last season: only the 40 px of it that show stay
	[InlineData(20, 866, 386, 0, 20, 0)]       // at its start with 20 px of room before the first season showing: they stay
	[InlineData(-100, 866, 386, 100, 0, 0)]    // room before the first season scrolled out of view: gone, the offset less by as much
	public void AStripLeftWhereItWasBrowsed_KeepsOnlyTheRoomThatShows(double place, double extent, double viewport, double offset, double lead, double trail)
	{
		var kept = StripReveal.Kept(place, extent, viewport);

		Assert.Equal(new StripReveal.Resting(offset, lead, trail), kept);
		Assert.Equal(place, kept.Lead - kept.Offset);                                 // the first season is where it was: nothing moved
		Assert.InRange(kept.Offset, 0, kept.Lead + extent + kept.Trail - viewport);   // an offset the scroller can hold
		Assert.Equal(0, kept.Trim);                                                   // and all of the strip shows
	}

	[Theory]
	[InlineData(-60)]   // the wider strip holds every season now: no room, no offset (it was scrolled 60 px)
	[InlineData(23)]    // room before the first season, for a resting place the strip no longer has
	[InlineData(0)]
	public void AStripThatFitsNow_HasNoRoomLeft(double place)
	{
		Assert.Equal(new StripReveal.Resting(0, 0, 0), StripReveal.Kept(place, 386, 460));
		Assert.Equal(new StripReveal.Resting(0, 0, 0), StripReveal.Kept(place, 460, 460));
	}

	[Fact]
	public void AStripLeftWhereItWasBrowsed_NeverMovesASeason_WhateverRoomItHad()
	{
		// every place a strip of 866 px can be browsed to in a 386 px viewport with up to 124 px of room either side
		for (var lead = 0d; lead <= 124; lead += 31)
		{
			for (var trail = 0d; trail <= 124; trail += 31)
			{
				for (var offset = 0d; offset <= lead + 866 + trail - 386; offset += 7)
				{
					var kept = StripReveal.Kept(lead - offset, 866, 386);
					Assert.Equal(lead - offset, kept.Lead - kept.Offset, 6);
					Assert.True(kept.Lead <= lead + 1e-6 && kept.Trail <= trail + 1e-6, $"lead {lead} trail {trail} offset {offset}: {kept}");
					// what stays is what shows: no room is kept out of view
					Assert.True(kept.Lead == 0 || kept.Offset == 0, $"room before the first season out of view at {offset}: {kept}");
					Assert.True(kept.Trail == 0 || Math.Abs(kept.Offset - (kept.Lead + 866 + kept.Trail - 386)) < 1e-6, $"room after the last season out of view at {offset}: {kept}");
				}
			}
		}
	}

	// item 2: a scroll of the user's own after the press that picked, before the pick is taken in: nothing waits and nothing settles
	[Theory]
	[InlineData(true, true, true, StripReveal.AfterPick.Browsed)]                  // a click, the wheel at once, the mouse still over the seasons
	[InlineData(true, false, true, StripReveal.AfterPick.Browsed)]                 // the same after a tap
	[InlineData(true, true, false, StripReveal.AfterPick.WhenThePointerLeaves)]    // no scroll since the press: 1.23.8's wait
	[InlineData(true, false, false, StripReveal.AfterPick.AfterAMoment)]
	[InlineData(false, true, true, StripReveal.AfterPick.Settle)]                  // a pick with the keyboard settles at once, whatever was scrolled before
	[InlineData(false, false, true, StripReveal.AfterPick.Settle)]
	public void AScrollAfterThePressThatPicked_LeavesTheSeasonsWhereTheUserTookThem(bool pickedByPointer, bool pointerOver, bool scrolledSince, StripReveal.AfterPick does)
	{
		Assert.Equal(does, StripReveal.AfterAPick(pickedByPointer, pointerOver, scrolledSince));
	}

	// the review's M1: only an input that moves the row is the user's scroll (a notch, an arrow or a drag against its end is none)
	[Theory]
	[InlineData(0, -120, 320, false)]     // the strip at its start, a notch toward the start: nothing moves
	[InlineData(320, 440, 320, false)]    // at its end, a notch on
	[InlineData(0, 120, 320, true)]       // from its start, on
	[InlineData(320, 200, 320, true)]     // from its end, back
	[InlineData(300, 420, 320, true)]     // 20 px short of its end: those 20 px
	[InlineData(319.8, 440, 320, false)]  // at its end but for a rounding
	[InlineData(150, 150, 320, false)]    // a drag's step that asks for where the strip is
	[InlineData(150, 150.4, 320, false)]
	[InlineData(-10, -50, 320, false)]    // asked from before the start to further before it
	[InlineData(0, 120, 0, false)]        // the seasons fit: nothing scrolls
	[InlineData(0, 120, 0.4, false)]
	[InlineData(0, double.NaN, 320, false)]
	[InlineData(double.NaN, 120, 320, false)]
	[InlineData(0, double.PositiveInfinity, 320, false)]
	public void OnlyAScrollThatMovesTheRow_IsTheUsersScroll(double from, double to, double scrollable, bool moves)
	{
		Assert.Equal(moves, StripReveal.ScrollMoves(from, to, scrollable));
	}

	// the review's m2: a browsed strip is tidied only while it rests
	[Theory]
	[InlineData(false, false, true)]
	[InlineData(true, false, false)]   // the user's glide still runs: tidying would stop it where it is
	[InlineData(false, true, false)]   // a drag is under way: its next step would jump by the room taken away
	[InlineData(true, true, false)]
	public void ABrowsedStrip_IsTidiedOnlyAtRest(bool gliding, bool dragging, bool now)
	{
		Assert.Equal(now, StripReveal.TidiesNow(gliding, dragging));
	}

	// item 2: a wheel notch over a list that scrolls by itself is the user's scroll when the list can move that way
	[Theory]
	[InlineData(-120, 0, 546, true)]      // down from the start
	[InlineData(-120, 300, 546, true)]    // down in the middle (a glide may be under way: the notch is still the user's)
	[InlineData(-120, 546, 546, false)]   // down at the end: the page takes it, the list does not move
	[InlineData(-120, 545.8, 546, false)]
	[InlineData(120, 546, 546, true)]     // up from the end
	[InlineData(120, 0, 546, false)]      // up at the start
	[InlineData(120, 0.3, 546, false)]
	[InlineData(0, 300, 546, false)]      // no notch
	[InlineData(-120, 0, 0, false)]       // a list that does not scroll
	public void AWheelNotchOverAList_IsTheUsersScroll_WhenTheListCanMoveThatWay(int delta, double offset, double scrollable, bool moves)
	{
		Assert.Equal(moves, StripReveal.WheelMoves(delta, offset, scrollable));
	}
}
