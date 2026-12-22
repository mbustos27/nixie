namespace FluentFin.Core.Mpv;

/// <summary>Which edge or corner of the mini player the user drags (WM_SIZING's wParam).</summary>
public enum SizingEdge
{
	Left = 1,
	Right = 2,
	Top = 3,
	TopLeft = 4,
	TopRight = 5,
	Bottom = 6,
	BottomLeft = 7,
	BottomRight = 8,
}

/// <summary>The invisible part of a window's rectangle on each side (the resize borders Windows counts in it): the visible edge is that far in.</summary>
public readonly record struct FrameInset(int Left, int Top, int Right, int Bottom);

/// <summary>
/// The corner of the mini player that stays where it is when its size changes (default: the top left). Chosen by where the user drops
/// it and kept until the next drop, so a run of size changes never makes the window jump to the other side.
/// </summary>
public readonly record struct MiniAnchor(bool Right, bool Bottom);

/// <summary>
/// Nixie 1.18, sizes in 1.21 (the owner: "making the mini player more usable, variable sizing"): the mini player's sizes and places.
/// Pure, so 150% DPI, a tiny work area, an odd aspect, a dragged corner and a drop near an edge are tested without a window.
/// <list type="bullet">
/// <item>The picture's width is the size: kept in device-independent units (epx) and made into pixels once, at the display's scale
/// (<see cref="EffectiveWidth"/>), so nothing drifts over repeated trips, a DPI change or a new video; the height follows the aspect.</item>
/// <item>The aspect is the video's own (<see cref="AspectOf"/>, from 1:1 to 2.6:1; outside that the picture is letterboxed, never the
/// window stretched into a sliver); 16:9 until the video says.</item>
/// <item>Never under 240 epx wide nor 112 epx tall (the bar's four buttons fit), never over half the monitor's work area, so the window is
/// always inside it.</item>
/// <item>The window's own frame gap (the spike measured a 31 px caption AppWindow still counts with the title bar hidden) is added so the
/// picture fills the panel with no letterbox.</item>
/// </list>
/// </summary>
public static class MiniPlayerGeometry
{
	/// <summary>The three presets' client widths in epx (Medium was the only size before 1.21).</summary>
	public const int SmallWidth = 320;
	public const int DefaultWidth = 480;
	public const int LargeWidth = 720;

	/// <summary>The least, in epx: the width a row of Play, Back to full, Size and Close fits in, and the height the bar needs.</summary>
	public const int MinWidth = 240;
	public const int MinClientHeight = 112;

	public const int Margin = 16;

	/// <summary>How near a work-area edge a drop snaps to it, in epx.</summary>
	public const int SnapDistance = 16;

	public const double AspectWidth = 16;
	public const double AspectHeight = 9;
	public const double DefaultAspect = AspectWidth / AspectHeight;
	public const double LeastAspect = 1.0;
	public const double MostAspect = 2.6;

	/// <summary>The window's aspect for a video's display aspect: its own within 1:1 and 2.6:1, else the nearest limit; 16:9 when unknown.</summary>
	public static double AspectOf(double videoAspect) =>
		double.IsFinite(videoAspect) && videoAspect > 0 ? Math.Clamp(videoAspect, LeastAspect, MostAspect) : DefaultAspect;

	/// <summary>The height of a picture <paramref name="width"/> wide (rounded once, to the nearest pixel).</summary>
	public static int HeightFor(int width, double aspect = DefaultAspect) =>
		(int)Math.Floor((aspect == DefaultAspect ? width * AspectHeight / AspectWidth : width / aspect) + 0.5);

	/// <summary>The least client width in pixels: 240 epx wide and 112 epx tall at this aspect.</summary>
	public static int MinWidthPx(double scale, double aspect = DefaultAspect) =>
		Math.Max((int)Math.Round(MinWidth * Sane(scale)), (int)Math.Ceiling((int)Math.Round(MinClientHeight * Sane(scale)) * aspect));

	/// <summary>The most: half the work area's width, and no taller than half its height (never under the least).</summary>
	public static int MaxWidth(PixelRect work, double scale, double aspect = DefaultAspect) =>
		Math.Max(MinWidthPx(scale, aspect), (int)Math.Min(work.Width / 2.0, work.Height / 2.0 * aspect));

	/// <summary>
	/// The client width in pixels for a width kept in epx: made into pixels once at <paramref name="scale"/>, then held between the
	/// least and the most this work area and aspect allow. The kept width is never changed by this: a smaller monitor shows less, and
	/// the bigger one shows it all again.
	/// </summary>
	public static int EffectiveWidth(double widthEpx, PixelRect work, double scale, double aspect = DefaultAspect) =>
		Math.Clamp((int)Math.Round(widthEpx * Sane(scale)), MinWidthPx(scale, aspect), MaxWidth(work, scale, aspect));

	/// <summary>Pixels to epx, kept to a thousandth (a value that comes back to the same pixels at the same scale).</summary>
	public static double ToEpx(int pixels, double scale) => Math.Round(pixels / Sane(scale), 3);

	/// <summary>
	/// The window rectangle for a client of <paramref name="clientWidth"/> at <paramref name="aspect"/>: the client plus the frame gap
	/// (<paramref name="gapWidth"/> x <paramref name="gapHeight"/>, measured from the window's Size and ClientSize, never assumed).
	/// </summary>
	public static (int Width, int Height) WindowSize(int clientWidth, int gapWidth, int gapHeight, double aspect = DefaultAspect) =>
		(clientWidth + gapWidth, HeightFor(clientWidth, aspect) + gapHeight);

	/// <summary>The window sizes (outer) the system may allow while the mini player is on: WM_GETMINMAXINFO's track limits.</summary>
	public static (int MinWidth, int MinHeight, int MaxWidth, int MaxHeight) WindowLimits(PixelRect work, double scale, double aspect, int gapWidth, int gapHeight)
	{
		var min = WindowSize(MinWidthPx(scale, aspect), gapWidth, gapHeight, aspect);
		var max = WindowSize(MaxWidth(work, scale, aspect), gapWidth, gapHeight, aspect);
		return (min.Width, min.Height, max.Width, max.Height);
	}

	/// <summary>The bottom-right place of a window of this size in the work area, a margin (16 epx) from both edges.</summary>
	public static (int X, int Y) BottomRight(PixelRect work, int width, int height, double scale)
	{
		var margin = (int)Math.Round(Margin * Sane(scale));
		return (Math.Max(work.X, work.Right - width - margin), Math.Max(work.Y, work.Bottom - height - margin));
	}

	/// <summary>
	/// A remembered place put back inside a work area (the monitor may have changed since): moved in until fully visible, the
	/// size kept unless it is larger than the area. It is the visible frame that must be inside: <paramref name="inset"/> is the
	/// invisible border on each side, so a window snapped to an edge (its border past the edge) is already inside and stays.
	/// </summary>
	public static PixelRect KeepOnScreen(PixelRect place, PixelRect work, FrameInset inset = default)
	{
		var width = Math.Min(place.Width, work.Width + inset.Left + inset.Right);
		var height = Math.Min(place.Height, work.Height + inset.Top + inset.Bottom);
		var x = Math.Clamp(place.X, work.X - inset.Left, Math.Max(work.X - inset.Left, work.Right + inset.Right - width));
		var y = Math.Clamp(place.Y, work.Y - inset.Top, Math.Max(work.Y - inset.Top, work.Bottom + inset.Bottom - height));
		return new PixelRect(x, y, width, height);
	}

	/// <summary>
	/// The window as it opens: <paramref name="widthEpx"/> wide (see <see cref="EffectiveWidth"/>), at the place kept for this monitor
	/// (<paramref name="xEpx"/>, <paramref name="yEpx"/> from the work area's corner; moved in when the area is smaller now), else at
	/// the bottom right.
	/// </summary>
	public static PixelRect Open(PixelRect work, double scale, double aspect, double widthEpx, int gapWidth, int gapHeight, double? xEpx, double? yEpx, FrameInset inset = default, MiniAnchor anchor = default)
	{
		var (w, h) = WindowSize(EffectiveWidth(widthEpx, work, scale, aspect), gapWidth, gapHeight, aspect);
		if (xEpx is { } x && yEpx is { } y)
		{
			var (px, py) = ((int)Math.Round(x * Sane(scale)), (int)Math.Round(y * Sane(scale)));
			return KeepOnScreen(new PixelRect(anchor.Right ? work.Right + px - w : work.X + px, anchor.Bottom ? work.Bottom + py - h : work.Y + py, w, h), work, inset);
		}

		var (bx, by) = BottomRight(work, w, h, scale);
		return new PixelRect(bx, by, w, h);
	}

	/// <summary>
	/// The kept place of a window: its <paramref name="anchor"/> corner as epx from the same corner of the work area. So another size, a
	/// video of another shape or Settings' choice opens it at the same corner, never away from the edge it was at.
	/// </summary>
	public static (double X, double Y) PlaceEpx(PixelRect window, PixelRect work, double scale, MiniAnchor anchor = default) =>
		(Math.Round((anchor.Right ? window.Right - work.Right : window.X - work.X) / Sane(scale), 3),
			Math.Round((anchor.Bottom ? window.Bottom - work.Bottom : window.Y - work.Y) / Sane(scale), 3));

	/// <summary>
	/// 1.21.1: where the window goes first, in the middle half of the monitor it is to open on: wholly on that one, whatever the size
	/// it comes from. Moved by its corner alone, a large window put on a smaller monitor was mostly over the one beside it, and
	/// Windows says the window is where most of it is: it opened there.
	/// </summary>
	public static PixelRect Landing(PixelRect work) => new(work.X + work.Width / 4, work.Y + work.Height / 4, work.Width / 2, work.Height / 2);

	/// <summary>The corner a window dropped here keeps: the one nearer to a corner of the work area.</summary>
	public static MiniAnchor AnchorOf(PixelRect window, PixelRect work) =>
		new(window.X + window.Width / 2.0 > work.X + work.Width / 2.0, window.Y + window.Height / 2.0 > work.Y + work.Height / 2.0);

	/// <summary>
	/// The frame gap: the window's size less its content's (<paramref name="contentWidth"/> x <paramref name="contentHeight"/>, epx). Null
	/// for a layout that has not settled (content larger than the window, as when it is minimized, or over a quarter of it missing).
	/// </summary>
	public static (int Width, int Height)? FrameGap(int width, int height, double contentWidth, double contentHeight, double scale)
	{
		var gapW = width - (int)Math.Round(contentWidth * scale);
		var gapH = height - (int)Math.Round(contentHeight * scale);
		return gapW < 0 || gapH < 0 || gapW > width / 4 || gapH > height / 4 ? null : (gapW, gapH);
	}

	/// <summary>
	/// A window made another size (a preset, the wheel, a new aspect, a DPI change): its <paramref name="anchor"/> corner stays where it is
	/// (none given: the one nearer to a corner of the work area), so a window at the bottom right grows up and to the left, and the result
	/// is kept on screen.
	/// </summary>
	public static PixelRect Resized(PixelRect current, int width, int height, PixelRect work, FrameInset inset = default, MiniAnchor? anchor = null)
	{
		var keep = anchor ?? AnchorOf(current, work);
		var x = keep.Right ? current.Right - width : current.X;
		var y = keep.Bottom ? current.Bottom - height : current.Y;
		return KeepOnScreen(new PixelRect(x, y, width, height), work, inset);
	}

	/// <summary>
	/// WM_SIZING: the rectangle the user is dragging, brought back to the aspect (the client; the frame gap added) and to the least and
	/// the most. The edge opposite the one dragged stays where it is. One rule for every message of a drag, so the window never jitters
	/// at an edge: a left or right edge keeps the width the pointer asked for, a top or bottom edge the height, a corner whichever
	/// axis the pointer moved further along.
	/// </summary>
	public static PixelRect LockAspect(PixelRect proposed, SizingEdge edge, int gapWidth, int gapHeight, PixelRect work, double scale, double aspect = DefaultAspect)
	{
		var clientW = proposed.Width - gapWidth;
		var clientH = proposed.Height - gapHeight;
		// a rectangle that already has the shape (its height is the one its width makes) is left as it is: a lock locked again comes out the
		// same, at any aspect and edge, so nothing flips between two widths; otherwise the edge says which axis leads (a corner: the one the
		// pointer moved further along)
		var fromWidth = clientH == HeightFor(clientW, aspect) || edge switch
		{
			SizingEdge.Left or SizingEdge.Right => true,
			SizingEdge.Top or SizingEdge.Bottom => false,
			_ => clientW >= clientH * aspect,
		};
		var width = fromWidth ? clientW : (int)Math.Floor(clientH * aspect + 0.5);
		width = Math.Clamp(width, MinWidthPx(scale, aspect), MaxWidth(work, scale, aspect));
		var (w, h) = WindowSize(width, gapWidth, gapHeight, aspect);
		var x = edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft ? proposed.Right - w : proposed.X;
		var y = edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight ? proposed.Bottom - h : proposed.Y;
		return new PixelRect(x, y, w, h);
	}

	/// <summary>
	/// A window dropped near a work-area edge snaps to it (the visible edge: <paramref name="inset"/> is the invisible border each
	/// side), within 16 epx; each axis on its own, so a drop near a corner snaps to both. The size is never changed.
	/// </summary>
	public static PixelRect Snap(PixelRect window, PixelRect work, double scale, FrameInset inset = default)
	{
		var distance = (int)Math.Round(SnapDistance * Sane(scale));
		var x = window.X;
		var y = window.Y;
		if (Math.Abs(window.X + inset.Left - work.X) <= distance)
		{
			x = work.X - inset.Left;
		}
		else if (Math.Abs(window.Right - inset.Right - work.Right) <= distance)
		{
			x = work.Right + inset.Right - window.Width;
		}

		if (Math.Abs(window.Y + inset.Top - work.Y) <= distance)
		{
			y = work.Y - inset.Top;
		}
		else if (Math.Abs(window.Bottom - inset.Bottom - work.Bottom) <= distance)
		{
			y = work.Bottom + inset.Bottom - window.Height;
		}

		return window with { X = x, Y = y };
	}

	/// <summary>The width after <paramref name="notches"/> wheel notches (Ctrl and the wheel): 10 % each way, never under 8 epx a notch.</summary>
	public static double Stepped(double widthEpx, int notches)
	{
		if (notches == 0)
		{
			return widthEpx;
		}

		var next = widthEpx * Math.Pow(notches > 0 ? 1.1 : 1 / 1.1, Math.Abs(notches));
		var least = 8.0 * Math.Abs(notches);
		var change = Math.Max(Math.Abs(next - widthEpx), least);
		return Math.Round(widthEpx + Math.Sign(notches) * change, 3);
	}

	private static double Sane(double scale) => scale is > 0.5 and < 8 ? scale : 1;
}
