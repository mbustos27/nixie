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
	public static double Settle(double offset, double viewport, double extent, IReadOnlyList<(double Left, double Width)> items, int current)
	{
		if (!(viewport > 0) || items.Count == 0 || current < 0 || current >= items.Count)
		{
			return offset;
		}

		var hidden = Math.Max(0, extent - viewport);
		var cell = items.Min(i => i.Width);
		if (!(cell > 0) || !(hidden > 0))
		{
			return offset;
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
			at >= 0 && at <= hidden && IsInView(items[current].Left, items[current].Width, at, viewport) && !Misleads(at, right: false) && !Misleads(at + viewport, right: true);

		if (Rests(offset))
		{
			return offset;
		}

		var reach = Math.Ceiling(items.Max(i => i.Width) + cell);
		for (var by = 1d; by <= reach; by++)
		{
			foreach (var at in new[] { offset + by, offset - by })
			{
				var held = Math.Clamp(at, 0, hidden);
				if (Rests(held))
				{
					return held;
				}
			}
		}

		return offset;
	}

	/// <summary>The most of one cell that may show of an item cut at the viewport's edge without its reading as a whole cell.</summary>
	public const double CutShare = 0.6;

	/// <summary>Whether the item is whole inside the viewport at <paramref name="offset"/> (what the page's reader sees).</summary>
	public static bool IsInView(double left, double width, double offset, double viewport) =>
		left >= offset - 0.5 && left + width <= offset + viewport + 0.5;
}
