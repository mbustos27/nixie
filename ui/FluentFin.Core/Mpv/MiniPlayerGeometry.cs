namespace FluentFin.Core.Mpv;

/// <summary>A rectangle in physical pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
	public int Right => X + Width;

	public int Bottom => Y + Height;
}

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

/// <summary>
/// Nixie 1.18: the mini player's sizes and places (the spike's design, <c>briefs\spike-pip-2026-12-11.md</c>): 480 x 270 epx at the
/// bottom right of the monitor's work area with a 16 epx margin, never under 320 x 180 nor over half the work area, always
/// 16:9, and the window's own frame gap (the spike measured a 31 px caption AppWindow still counts with the title bar hidden)
/// added so the picture fills the panel with no letterbox. Pure, so 150% DPI, a tiny work area and a dragged corner are tested
/// without a window.
/// </summary>
public static class MiniPlayerGeometry
{
	public const int DefaultWidth = 480;
	public const int MinWidth = 320;
	public const int Margin = 16;
	public const double AspectWidth = 16;
	public const double AspectHeight = 9;

	/// <summary>The height of a 16:9 picture <paramref name="width"/> wide.</summary>
	public static int HeightFor(int width) => (int)Math.Round(width * AspectHeight / AspectWidth);

	/// <summary>The widest the mini player gets: half the work area's width, and no taller than half its height.</summary>
	public static int MaxWidth(PixelRect work, double scale) =>
		Math.Max(MinWidthPx(scale), (int)Math.Min(work.Width / 2.0, work.Height / 2.0 * AspectWidth / AspectHeight));

	public static int MinWidthPx(double scale) => (int)Math.Round(MinWidth * Sane(scale));

	/// <summary>The starting client width in pixels: 480 epx at the display's scale, inside the least and the most.</summary>
	public static int StartWidth(PixelRect work, double scale) =>
		Math.Clamp((int)Math.Round(DefaultWidth * Sane(scale)), MinWidthPx(scale), MaxWidth(work, scale));

	/// <summary>
	/// The window rectangle for a client of <paramref name="clientWidth"/> (16:9): the client plus the frame gap
	/// (<paramref name="gapWidth"/> x <paramref name="gapHeight"/>, measured from the window's Size and ClientSize, never assumed).
	/// </summary>
	public static (int Width, int Height) WindowSize(int clientWidth, int gapWidth, int gapHeight) =>
		(clientWidth + gapWidth, HeightFor(clientWidth) + gapHeight);

	/// <summary>The bottom-right place of a window of this size in the work area, a margin (16 epx) from both edges.</summary>
	public static (int X, int Y) BottomRight(PixelRect work, int width, int height, double scale)
	{
		var margin = (int)Math.Round(Margin * Sane(scale));
		return (Math.Max(work.X, work.Right - width - margin), Math.Max(work.Y, work.Bottom - height - margin));
	}

	/// <summary>
	/// A remembered place put back inside a work area (the monitor may have changed since): moved in until fully visible, the
	/// size kept unless it is larger than the area.
	/// </summary>
	public static PixelRect KeepOnScreen(PixelRect place, PixelRect work)
	{
		var width = Math.Min(place.Width, work.Width);
		var height = Math.Min(place.Height, work.Height);
		var x = Math.Clamp(place.X, work.X, Math.Max(work.X, work.Right - width));
		var y = Math.Clamp(place.Y, work.Y, Math.Max(work.Y, work.Bottom - height));
		return new PixelRect(x, y, width, height);
	}

	/// <summary>
	/// WM_SIZING: the rectangle the user is dragging, brought back to 16:9 (the client; the frame gap added) and to the least and
	/// the most. The edge opposite the one dragged stays where it is.
	/// </summary>
	public static PixelRect LockAspect(PixelRect proposed, SizingEdge edge, int gapWidth, int gapHeight, PixelRect work, double scale)
	{
		var clientW = proposed.Width - gapWidth;
		var clientH = proposed.Height - gapHeight;
		// the dragged side decides: a left or right edge keeps the width, a top or bottom edge keeps the height; a corner the larger change
		var fromWidth = edge switch
		{
			SizingEdge.Left or SizingEdge.Right => true,
			SizingEdge.Top or SizingEdge.Bottom => false,
			_ => clientW * AspectHeight >= clientH * AspectWidth,
		};
		var width = fromWidth ? clientW : (int)Math.Round(clientH * AspectWidth / AspectHeight);
		width = Math.Clamp(width, MinWidthPx(scale), MaxWidth(work, scale));
		var (w, h) = WindowSize(width, gapWidth, gapHeight);
		var x = edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft ? proposed.Right - w : proposed.X;
		var y = edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight ? proposed.Bottom - h : proposed.Y;
		return new PixelRect(x, y, w, h);
	}

	private static double Sane(double scale) => scale is > 0.5 and < 8 ? scale : 1;
}
