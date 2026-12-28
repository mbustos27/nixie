namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.10: the queue 1.23.9's season review left (its round 2, R2-m2). A press on the seasons' scroll bar is the user's
/// scroll once it moves them, and only while the button is down (<see cref="StripReveal.BarPress"/>).
/// The wiring (each real pointer event to its entry point): FluentFin.Tests\Seasons1239Tests.
/// </summary>
public sealed class Strip12310Tests
{
	[Fact]
	public void ABarPressThatMovedNothing_IsOverAtItsRelease_AndALaterShiftOfTheList_IsNotTheUsersScroll()
	{
		var bar = new StripReveal.BarPress();
		bar.Pressed(onTheBar: true, offset: 546); // the bar pressed with the list at its end: nothing can move
		Assert.True(bar.Down);
		Assert.False(bar.Scrolled(546, 546));
		Assert.False(bar.Released(546, 546));     // let go: it moved nothing
		Assert.False(bar.Down);

		// later a new layout shifts the list (the picked season's lines came): not this press, and not the user's scroll
		Assert.False(bar.Scrolled(410, 410));
		Assert.False(bar.Scrolled(0, 410));
	}

	[Fact]
	public void ABarPressThatMovesTheList_IsTheUsersScroll_Once()
	{
		var bar = new StripReveal.BarPress();
		bar.Pressed(onTheBar: true, offset: 100);
		Assert.False(bar.Scrolled(100.3, 546));   // a rounding is no move
		Assert.True(bar.Scrolled(180, 546));      // the thumb dragged: the user's scroll
		Assert.False(bar.Scrolled(260, 546));     // said once
		Assert.False(bar.Released(260, 546));
	}

	[Fact]
	public void ABarPressWhoseMoveNoViewChangeHasShownYet_IsTheUsersScroll_AtItsRelease()
	{
		var bar = new StripReveal.BarPress();
		bar.Pressed(onTheBar: true, offset: 100);
		Assert.True(bar.Released(220, 546));
		Assert.False(bar.Scrolled(300, 546));     // and over: the glide's later changes say nothing more
	}

	[Fact]
	public void APressElsewhere_OrAPageLeft_LeavesNoBarPressDown()
	{
		var bar = new StripReveal.BarPress();
		bar.Pressed(onTheBar: false, offset: 100); // a press on a season's line
		Assert.False(bar.Down);
		Assert.False(bar.Scrolled(300, 546));
		Assert.False(bar.Released(300, 546));

		bar.Pressed(onTheBar: true, offset: 100);
		bar.Pressed(onTheBar: false, offset: 100); // another press, off the bar, takes its place
		Assert.False(bar.Scrolled(300, 546));

		bar.Pressed(onTheBar: true, offset: 100);
		bar.Left();                                // the page was left with the button down
		Assert.False(bar.Down);
		Assert.False(bar.Scrolled(300, 546));
	}
}
