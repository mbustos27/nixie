namespace FluentFin.Core;

/// <summary>
/// Nixie 1.23.6 (the overlap hunt's SEASON-1): where a strip that scrolls sideways (a show's seasons) rests so that the item that
/// says where you are is on screen. On a show of 14 seasons in a 1100 px window the strip showed seasons 1 to 6 while the page
/// was season 12's: nothing on screen said which season the episodes under it belonged to.
/// </summary>
public static class StripReveal
{
	/// <summary>
	/// The room kept either side of the item: its neighbor's edge shows (there is more that way), and the strip's arrow at that
	/// end (32 px and its margin) is not over the item.
	/// </summary>
	public const double Peek = 44;

	/// <summary>
	/// The strip's offset that shows the item at <paramref name="left"/>, <paramref name="width"/> wide, with <see cref="Peek"/>
	/// either side: the least move from <paramref name="offset"/>. An item already in view with that room moves nothing; a strip
	/// that fits (nothing hidden) stays at 0; a viewport not laid out yet leaves the offset alone.
	/// </summary>
	public static double Offset(double left, double width, double offset, double viewport, double extent, double peek = Peek)
	{
		if (!(viewport > 0) || !double.IsFinite(left) || !double.IsFinite(width))
		{
			return offset;
		}

		var hidden = Math.Max(0, extent - viewport);
		// a viewport too small for the item and its room: the item alone, from its left edge
		peek = Math.Max(0, Math.Min(peek, (viewport - width) / 2));
		var from = left - peek;
		var to = left + width + peek;
		var at = from < offset ? from : to > offset + viewport ? to - viewport : offset;
		return Math.Clamp(Math.Min(at, left), 0, hidden);
	}

	/// <summary>
	/// 1.23.6 (the release review's m3): <paramref name="offset"/> moved by the least that leaves no item cut to another item's
	/// look at either edge of the viewport. Drive-in's seasons are tubes, one a digit: season 13 cut after its first tube read as
	/// season 1. An item of more than one cell (the narrowest item is one cell) shows whole at an edge, or by less than most of a
	/// cell (<see cref="CutShare"/>), which nobody reads as a number. Item <paramref name="current"/> stays whole in view; an
	/// offset that has no such place nearby is returned as it came.
	/// </summary>
	public static double Settle(double offset, double viewport, double extent, IReadOnlyList<(double Left, double Width)> items, int current) =>
		Place(offset, viewport, extent, items, current, room: 0) ?? offset;

	/// <summary>
	/// Where a strip rests: its offset, the room it needs before its first item and after its last one, and (1.23.8) how much
	/// less of itself it shows at its far end (<see cref="Rest"/>).
	/// </summary>
	public readonly record struct Resting(double Offset, double Lead, double Trail, double Trim = 0);

	/// <summary>
	/// 1.23.7: <see cref="Settle"/> for a strip that may get room at its ends. With the last season current the strip is at its
	/// end and cannot move on, so a season cut to another number at the other edge stayed cut (season 14 current in a 386 px
	/// strip: season 10 showed 34 of its 82 px); the same at the start with the first season current. Where no place inside
	/// the strip will do, the nearest one up to an item past either end is taken: <see cref="Resting.Lead"/> is the room that
	/// needs before the first item, <see cref="Resting.Trail"/> after the last, and <see cref="Resting.Offset"/> the offset in
	/// the strip with that room in it. <paramref name="offset"/> and <paramref name="extent"/> are those of the items alone.
	/// 1.23.8: a season in the middle of a long show has neither end to give room at, and for about three in ten widths of a
	/// strip of two-tube seasons no offset leaves both edges clean (the seasons are a fixed step apart: where the left edge is
	/// clean the right one cuts a number). There the strip shows a little less of itself at its far end
	/// (<see cref="Resting.Trim"/>: the least that gives a place, a season's width at most), which moves the right edge alone.
	/// </summary>
	public static Resting Rest(double offset, double viewport, double extent, IReadOnlyList<(double Left, double Width)> items, int current)
	{
		if (Place(offset, viewport, extent, items, current, room: 0) is { } inside)
		{
			return new(inside, 0, 0);
		}

		if (!(viewport > 0) || items.Count == 0 || !(extent > viewport))
		{
			return new(offset, 0, 0);
		}

		var room = Math.Ceiling(items.Max(i => i.Width) + items.Min(i => i.Width));
		if (Place(offset, viewport, extent, items, current, room) is { } at)
		{
			var lead = Math.Max(0, -at);
			return new(at + lead, lead, Math.Max(0, at - (extent - viewport)));
		}

		if (current < 0 || current >= items.Count)
		{
			return new(offset, 0, 0);
		}

		// no narrower than the current item and a cell beside it (the item stays whole, with something of its neighbor)
		var most = Math.Min(Math.Ceiling(items.Max(i => i.Width)), viewport - items[current].Width - items.Min(i => i.Width));
		for (var trim = 1d; trim <= most; trim++)
		{
			if (Place(offset, viewport - trim, extent, items, current, room: 0) is { } narrower)
			{
				return new(narrower, 0, 0, trim);
			}
		}

		return new(offset, 0, 0);
	}

	/// <summary>
	/// 1.23.8: the strip kept where it was at a pointer's press, until the pointer has left it. A pick changes the words beside
	/// the strip (the season's summary), and with them the strip's width: a strip at its end was moved along by the scroller (a
	/// click on Season 14 at 1100 px moved the tubes 74 px, and a second click at the same place picked Season 13).
	/// <paramref name="place"/> is where the first item's left edge was in the viewport at the press (the room before it less
	/// the offset); the result is the offset and the room at the strip's ends that put it there again in a viewport now
	/// <paramref name="viewport"/> wide: room after the last item where the strip would have to scroll past its end, before
	/// the first where it would have to scroll before its start. <paramref name="extent"/> is that of the items alone.
	/// </summary>
	public static Resting Pin(double place, double lead, double trail, double extent, double viewport)
	{
		if (!double.IsFinite(place))
		{
			return new(0, lead, trail);
		}

		if (!(viewport > 0) || !(extent > 0))
		{
			return new(Math.Max(0, lead - place), lead, trail); // not laid out: the offset it had, nothing more
		}

		var offset = lead - place;
		if (offset < 0)
		{
			lead -= offset; // the first item starts further in than the room before it: that much more room, at offset 0
			offset = 0;
		}

		var most = lead + extent + trail - viewport; // how far the strip scrolls as it is (under 0: it fits, with space to spare)
		if (offset > most)
		{
			trail += offset - most;
		}

		return new(offset, lead, trail);
	}

	/// <summary>
	/// 1.23.9: a strip left where the user browsed it (<see cref="StaysBrowsed"/>), tidied for the width it has now without a
	/// season moving. The pass that would have brought it to the current season also took back what an earlier resting place
	/// needed: the room at the strip's ends and what it showed less of itself; left where it was, the strip kept them, and
	/// dragged on to its end showed that room as nothing after its last season. <paramref name="place"/> is where the first
	/// item's left edge is in the viewport now (the room before it less the offset). The result is the offset and the room
	/// that keep it there with all of the strip showing (<see cref="Resting.Trim"/> 0): only the room that shows stays, the
	/// rest goes, and a strip whose items all fit now has none. <paramref name="extent"/> is that of the items alone.
	/// </summary>
	public static Resting Kept(double place, double extent, double viewport) =>
		!(extent > viewport) ? new(0, 0, 0) : Pin(place, 0, 0, extent, viewport);

	/// <summary>
	/// 1.23.9: whether a wheel notch of <paramref name="delta"/> (over 0: toward the start) moves a list that takes the wheel
	/// itself, at <paramref name="offset"/> of <paramref name="scrollable"/>. It does while the list can go that way; at its
	/// end the notch is the page's. A notch that moves the list is the user's own scroll, also while an earlier glide still
	/// runs: 1.23.8 took everything up to a glide's last change for the glide (<see cref="AfterAScroll"/>), so a list scrolled
	/// on without a pause after a click went back to the picked season when the mouse left.
	/// </summary>
	public static bool WheelMoves(int delta, double offset, double scrollable) =>
		scrollable > 0.5 && (delta > 0 ? offset > 0.5 : delta < 0 && offset < scrollable - 0.5);

	/// <summary>
	/// 1.23.9 (the review's M1): whether a scroll asked of a row, from <paramref name="from"/> to <paramref name="to"/> (as
	/// asked: it may be past either end), moves it at all, with <paramref name="scrollable"/> to go from its start to its end.
	/// Only an input that moves the row is the user's scroll: a wheel notch, an arrow or a drag against the row's end moves
	/// nothing, and taken for a scroll it ended a pick's wait, so the picked season stayed cut at the strip's edge when the
	/// mouse left (1.23.8 went by the view's change, and there was none).
	/// </summary>
	public static bool ScrollMoves(double from, double to, double scrollable) =>
		scrollable > 0.5 && double.IsFinite(from) && double.IsFinite(to)
		&& Math.Abs(Math.Clamp(to, 0, scrollable) - Math.Clamp(from, 0, scrollable)) > 0.5;

	/// <summary>
	/// 1.23.10: a press on the seasons' own scroll bar, for as long as the button is down. It is the user's scroll once it
	/// moves the seasons (<see cref="ScrollMoves"/>, from where they were at the press), and it is over when the button is let
	/// go. 1.23.9 kept a press that moved nothing (the bar at its end) until the next move, however much later: a layout that
	/// then shifted the list was read as the user's scroll, and ended a pick's wait with no settle.
	/// </summary>
	public sealed class BarPress
	{
		private bool _down;
		private double _at;

		/// <summary>Whether a press on the bar is down and has not moved the seasons yet.</summary>
		public bool Down => _down;

		/// <summary>A pointer was pressed: <paramref name="onTheBar"/> or anywhere else on the seasons, which are at <paramref name="offset"/>.</summary>
		public void Pressed(bool onTheBar, double offset)
		{
			_down = onTheBar;
			_at = offset;
		}

		/// <summary>The seasons' view changed. True, once, when the press on the bar has moved them: the user's scroll.</summary>
		public bool Scrolled(double offset, double scrollable)
		{
			if (!_down || !ScrollMoves(_at, offset, scrollable))
			{
				return false;
			}

			_down = false;
			return true;
		}

		/// <summary>
		/// The button was let go (or the pointer taken away). True when the press moved the seasons and no change of the view
		/// has said so yet; what moves them from here on is not this press.
		/// </summary>
		public bool Released(double offset, double scrollable)
		{
			var moved = Scrolled(offset, scrollable);
			_down = false;
			return moved;
		}

		/// <summary>The page was left: no press is down.</summary>
		public void Left() => _down = false;
	}

	/// <summary>
	/// 1.23.9 (the review's m2): whether a strip left where it was browsed is tidied now (<see cref="Kept"/>). Not while it
	/// moves: <paramref name="gliding"/> (a glide of the user's wheel or arrow still runs, or one was just asked) or
	/// <paramref name="dragging"/> (a drag is under way). Tidying sets the strip's place at once, which stopped the glide
	/// where it was and made a drag, counted from its start, jump by the room taken away. It is owed until the strip rests.
	/// </summary>
	public static bool TidiesNow(bool gliding, bool dragging) => !gliding && !dragging;

	/// <summary>What a strip (or a list) of seasons does at the pass right after one of them was picked.</summary>
	public enum AfterPick
	{
		/// <summary>It goes to the picked season now.</summary>
		Settle,

		/// <summary>The mouse that picked is still over it: nothing moves under the mouse; it settles when the mouse leaves.</summary>
		WhenThePointerLeaves,

		/// <summary>A press with no pointer over it afterwards (a finger): it settles <see cref="PickMoment"/> later, past a second tap.</summary>
		AfterAMoment,

		/// <summary>
		/// 1.23.9: the user scrolled it after the press that picked, before the pick was taken in: it stays where they took it;
		/// nothing moves now and nothing waits.
		/// </summary>
		Browsed,
	}

	/// <summary>How long a strip waits after a tap before it settles: longer than the time a double tap or double click takes.</summary>
	public static readonly TimeSpan PickMoment = TimeSpan.FromMilliseconds(700);

	/// <summary>
	/// 1.23.8: what the pass right after a pick does. 1.23.7 moved nothing for as long as the picked season kept the pointer's
	/// focus, so a strip left with a number cut at its edge stayed that way, at every later window width too. Only the pass
	/// right after the pick waits: for the pointer to leave (<paramref name="pointerOver"/>), or a moment after a tap; a season
	/// picked with the keyboard or a screen reader (<paramref name="pickedByPointer"/> false) settles at once, as before.
	/// 1.23.9: <paramref name="scrolledSince"/>: the user scrolled the seasons by an input of their own (the wheel, the strip's
	/// arrow, a drag, the scroll bar) after the press that picked. The pick is taken in a moment after the click (the page shows
	/// the season first), and a scroll made in that moment was neither a browse during the wait (none had begun) nor, if it still
	/// glided, anything but the glide the pick was made in: the seasons went back to the picked one when the mouse left.
	/// </summary>
	public static AfterPick AfterAPick(bool pickedByPointer, bool pointerOver, bool scrolledSince = false) =>
		!pickedByPointer ? AfterPick.Settle : scrolledSince ? AfterPick.Browsed : pointerOver ? AfterPick.WhenThePointerLeaves : AfterPick.AfterAMoment;

	/// <summary>
	/// The second review's Major: where the user browsed the seasons to after a pick: among which seasons with which one current
	/// (<see cref="Key"/>), and at which page width.
	/// </summary>
	public readonly record struct Browse(string Key, double Wide);

	/// <summary>
	/// Whether seasons the user browsed stay where they are at a pass that would bring the strip to the current season. They
	/// do while the current season and the seasons are the same and the page is as wide: the strip's own width also changes
	/// when the picked season's episodes arrive (the summary beside it is other words), and that pass pulled the browsed strip
	/// back under the mouse. Another pick, other seasons or another window width bring the strip to the current season again.
	/// </summary>
	public static bool StaysBrowsed(Browse? browsed, string key, double wide) =>
		browsed is { } b && b.Key == key && Math.Abs(b.Wide - wide) <= 0.5;

	/// <summary>Where a scroller is: its offset, how much it shows and how long its content is, along the way it scrolls.</summary>
	public readonly record struct View(double Offset, double Viewport, double Extent);

	/// <summary>What a change of a scroller's view was, while a pick's settle waits (<see cref="AfterAScroll"/>).</summary>
	public enum Scroll
	{
		/// <summary>Nothing moved.</summary>
		None,

		/// <summary>The scroller was laid out anew (the pick's own doing, or the window's): not the user's scroll.</summary>
		LaidOut,

		/// <summary>The strip's own move (the pin's) is still on its way.</summary>
		OnItsWay,

		/// <summary>The strip's own move has arrived.</summary>
		Arrived,

		/// <summary>The user scrolled (the wheel, an arrow, a drag, the scroll bar): the seasons stay where they were browsed to.</summary>
		Browsed,

		/// <summary>A glide that was under way when the season was picked is still running: not a browse after the pick.</summary>
		Gliding,

		/// <summary>That glide has ended: changes are measured from here.</summary>
		Glided,
	}

	/// <summary>
	/// 1.23.8 (the review's M1): while a pick with the pointer waits for it to leave, what a change of the scroller's view was.
	/// As first written nothing the user did to the strip ended the wait: seasons browsed after a click (the wheel, the strip's
	/// arrow, a drag) were pulled back to the picked season when the mouse left, which 1.23.7 never did. <paramref name="was"/>
	/// is the view when the wait began (or after the last change), <paramref name="now"/> the view now,
	/// <paramref name="expected"/> the offset the strip itself asked for and has not reached yet (null: none). Another viewport
	/// or extent is a layout (the picked season's summary changes the strip's width), never the user's scroll.
	/// The second review's Minor 1: <paramref name="gliding"/>: the scroller was already moving when the season was picked (the
	/// wheel's glide, the arrow's), so the view the wait began with was taken mid-glide and the glide's tail read as a browse:
	/// a line clicked while the list still glided stayed half shown. Until the glide's last change (the first that is not
	/// <paramref name="intermediate"/>) nothing is a browse.
	/// </summary>
	public static Scroll AfterAScroll(View was, View now, double? expected, bool gliding = false, bool intermediate = false)
	{
		if (gliding)
		{
			return intermediate ? Scroll.Gliding : Scroll.Glided;
		}

		if (expected is { } to)
		{
			return Math.Abs(now.Offset - to) <= 0.5 ? Scroll.Arrived : Scroll.OnItsWay;
		}

		if (Math.Abs(now.Viewport - was.Viewport) > 0.5 || Math.Abs(now.Extent - was.Extent) > 0.5)
		{
			return Scroll.LaidOut;
		}

		return Math.Abs(now.Offset - was.Offset) > 0.5 ? Scroll.Browsed : Scroll.None;
	}

	/// <summary>
	/// The place nearest <paramref name="offset"/> where item <paramref name="current"/> is whole and neither edge misleads, from
	/// <paramref name="room"/> before the strip's start to as much past its end; null when there is none nearby, or nothing to do.
	/// </summary>
	private static double? Place(double offset, double viewport, double extent, IReadOnlyList<(double Left, double Width)> items, int current, double room)
	{
		if (!(viewport > 0) || items.Count == 0 || current < 0 || current >= items.Count)
		{
			return null;
		}

		var hidden = Math.Max(0, extent - viewport);
		var cell = items.Min(i => i.Width);
		if (!(cell > 0) || !(hidden > 0))
		{
			return null;
		}

		bool Misleads(double edge, bool right)
		{
			foreach (var (left, width) in items)
			{
				if (width <= 1.5 * cell || edge <= left || edge >= left + width)
				{
					continue;
				}

				var shows = right ? edge - left : left + width - edge;
				if (shows > CutShare * cell && shows < width - 1)
				{
					return true;
				}
			}

			return false;
		}

		bool Rests(double at) =>
			at >= -room && at <= hidden + room && IsInView(items[current].Left, items[current].Width, at, viewport) && !Misleads(at, right: false) && !Misleads(at + viewport, right: true);

		if (Rests(offset))
		{
			return offset;
		}

		var reach = Math.Ceiling(items.Max(i => i.Width) + cell);
		for (var by = 1d; by <= reach; by++)
		{
			foreach (var at in new[] { offset + by, offset - by })
			{
				var held = Math.Clamp(at, -room, hidden + room);
				if (Rests(held))
				{
					return held;
				}
			}
		}

		return null;
	}

	/// <summary>
	/// 1.23.7: what a strip was last brought to: the current season and the seasons it is among, in order. The seasons are made
	/// anew at every change of an episode (the same key: a strip browsed with the mouse stays where it is, 1.23.6's m5); a
	/// refresh that adds or removes a season gives another key, and the strip goes to the current season again (its place in
	/// the strip moved, and the room at the strip's ends is for the old seasons).
	/// </summary>
	public static string Key(Guid? current, IEnumerable<Guid?> items) => $"{current:N}|{string.Join(',', items.Select(i => $"{i:N}"))}";

	/// <summary>The most of one cell that may show of an item cut at the viewport's edge without its reading as a whole cell.</summary>
	public const double CutShare = 0.6;

	/// <summary>Whether the item is whole inside the viewport at <paramref name="offset"/> (what the page's reader sees).</summary>
	public static bool IsInView(double left, double width, double offset, double viewport) =>
		left >= offset - 0.5 && left + width <= offset + viewport + 0.5;
}
