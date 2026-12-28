using FluentFin.Controls;

namespace FluentFin.Tests;

public class SmoothScrollTests
{
	[Fact]
	public void AtTheClampNothingMovesAndTheNextByStartsFromTheView()
	{
		var state = new SmoothScroll.Pending();
		Assert.True(state.Begin(900, 1000, 0));       // a real move: the view is going to 900
		Assert.True(state.Moving);
		state.Moving = false;                          // it arrives
		Assert.False(state.Begin(5000, 1000, 1000));  // already at the clamp: ChangeView would change nothing
		Assert.False(state.Moving);                    // so it must not wait for a ViewChanged that never comes
	}

	[Fact]
	public void TargetIsClamped()
	{
		var state = new SmoothScroll.Pending();
		state.Begin(-40, 1000, 300);
		Assert.Equal(0, state.Target);
		state.Begin(5000, 1000, 300);
		Assert.Equal(1000, state.Target);
	}

	/// <summary>
	/// Nixie 1.9 (the scroll stream; the owner: "scrolling the collections page takes a longgg time"): a quick spin over a page
	/// whose glide, asked again before it ends, starts from where the page is (the Collections page's ScrollView): each notch
	/// counts from where the page is going, so 27 notches of 96 px reach the end of a page 1,992 px past its view. Counted from
	/// where the page was (ScrollView.ScrollBy), the same spin got 314 px.
	/// </summary>
	[Fact]
	public void AQuickSpin_CountsEveryNotch_FromWhereThePageIsGoing()
	{
		var state = new SmoothScroll.Pending();
		double offset = 0, max = 1992;
		for (var notch = 0; notch < 27; notch++)
		{
			state.Begin(SmoothScroll.NextFrom(state, offset) + 96, max, offset);
			offset += (state.Target - offset) * 0.05; // the glide's first 40 ms, then the next notch starts it again
		}

		Assert.Equal(max, state.Target);
		Assert.True(state.Moving);

		// the glide ends (ScrollCompleted): the next notch counts from where the page is
		state.Moving = false;
		Assert.Equal(1500, SmoothScroll.NextFrom(state, 1500));
	}

	/// <summary>
	/// Nixie 1.23.10 (the season review's R2-m1): a row's glide target does not outlive its page. The seasons glide to their end
	/// (offset 480), the page is left before the glide's last change and come back to by Back with the row at rest at 120: the
	/// next notch toward the end counts from 120 and moves the row. Counted from the stale target it read as moving nothing, so
	/// the strip did not take it for the user's scroll, and the row read as gliding.
	/// </summary>
	[Fact]
	public void ARowLeftMidGlide_CountsItsNextNotch_FromWhereItIs_WhenItsPageComesBack()
	{
		var state = new SmoothScroll.Pending();
		Assert.True(state.Begin(480, 480, 300)); // gliding to the row's end
		state.Rest();                             // the page left, and shown again: no last change ever came
		Assert.False(state.Moving);
		Assert.Equal(120, SmoothScroll.NextFrom(state, 120));
		Assert.True(FluentFin.Core.StripReveal.ScrollMoves(SmoothScroll.NextFrom(state, 120), SmoothScroll.NextFrom(state, 120) + 96, 480));

		// the row's own scroll viewer says so at both ends of a page's absence, as the Collections page's ScrollView does
		var code = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Controls", "ShelfRow.xaml.cs")).Replace("\r\n", "\n");
		var viewer = code[code.IndexOf("private static Pending StateOf(ScrollViewer viewer, bool horizontal)", StringComparison.Ordinal)..];
		Assert.Contains("viewer.Loaded += (_, _) => state.Rest();", viewer);
		Assert.Contains("viewer.Unloaded += (_, _) => state.Rest();", viewer);
		// and where the row is going is read through that state (EdgeScroller's arrow, wheel and Gliding)
		Assert.Contains("return state.Moving ? state.Target : (horizontal ? viewer.HorizontalOffset : viewer.VerticalOffset);", code);
	}
}