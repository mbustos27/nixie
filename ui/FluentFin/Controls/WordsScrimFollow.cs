using FluentFin.Core;
using Microsoft.UI.Xaml;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.6 (the overlap hunt's DI-2, CI-1 and ED-1): keeps a side scrim under its words (<see cref="WordsScrim"/>). The
/// scrim is an element that fills its picture, painted with the theme's own gradient; it is laid out wider from the left, so the
/// same gradient (the palette's, the light theme's, high contrast's plain one) reaches further and the part past the picture is
/// clipped by the layout. Nothing about the brush changes, and nothing at all where the words end inside the scrim already.
/// </summary>
internal static class WordsScrimFollow
{
	/// <summary>
	/// <paramref name="scrim"/> follows <paramref name="words"/> inside <paramref name="surface"/> (the picture both lie on),
	/// from now on: at every new size of the words or the picture.
	/// </summary>
	public static void Follow(FrameworkElement scrim, FrameworkElement words, FrameworkElement surface, double reach)
	{
		void Fit()
		{
			var width = surface.ActualWidth;
			if (!(width > 0) || !(words.ActualWidth > 0) || words.Visibility != Visibility.Visible)
			{
				return;
			}

			double right;
			try
			{
				right = words.TransformToVisual(surface).TransformPoint(new Windows.Foundation.Point(words.ActualWidth, 0)).X;
			}
			catch (ArgumentException)
			{
				return; // not in the tree with the picture yet
			}

			var stretch = WordsScrim.Stretch(right, width, reach);
			if (stretch <= 1)
			{
				if (!double.IsNaN(scrim.Width))
				{
					scrim.ClearValue(FrameworkElement.WidthProperty);
					scrim.ClearValue(FrameworkElement.HorizontalAlignmentProperty);
				}

				return;
			}

			var wide = Math.Ceiling(width * stretch);
			if (double.IsNaN(scrim.Width) || Math.Abs(scrim.Width - wide) >= 1)
			{
				scrim.HorizontalAlignment = HorizontalAlignment.Left;
				scrim.Width = wide;
			}
		}

		// now, and once more after the pass: the words' margins change at a breakpoint (the control's own SizeChanged, which may
		// run after this one) without their size changing
		void FitTwice()
		{
			Fit();
			words.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Fit);
		}

		words.SizeChanged += (_, _) => FitTwice();
		surface.SizeChanged += (_, _) => FitTwice();
		words.Loaded += (_, _) => FitTwice();
	}

	/// <summary>
	/// Drive-in's screen: the scrim keeps its place and its own gradient is shaped to the words (<see cref="WordsScrim.DriveInStops"/>),
	/// so the wordless part of the picture past them is not shaded. <paramref name="brush"/> is the scrim's own, made in its XAML
	/// for it alone, with its six stops and their strengths; only where the stops lie changes here. Their colors are the
	/// palette's to paint (PaletteTheme.FollowsDark writes them by place on every load and palette change), so no stop is ever
	/// added, removed or recolored.
	/// </summary>
	public static void FollowDriveIn(Microsoft.UI.Xaml.Media.LinearGradientBrush brush, FrameworkElement words, FrameworkElement surface)
	{
		double shown = double.NaN;
		void Fit()
		{
			var width = surface.ActualWidth;
			if (!(width > 0) || !(words.ActualWidth > 0) || words.Visibility != Visibility.Visible)
			{
				return;
			}

			double right;
			try
			{
				right = words.TransformToVisual(surface).TransformPoint(new Windows.Foundation.Point(words.ActualWidth, 0)).X;
			}
			catch (ArgumentException)
			{
				return; // not in the tree with the picture yet
			}

			var share = Math.Round(right / width, 3);
			if (share == shown)
			{
				return;
			}

			var offsets = WordsScrim.DriveInOffsets(share);
			var stops = brush.GradientStops;
			if (stops.Count != offsets.Count)
			{
				return; // not the six stops this shapes: left as drawn
			}

			shown = share;
			for (var i = 0; i < offsets.Count; i++)
			{
				if (stops[i].Offset != offsets[i])
				{
					stops[i].Offset = offsets[i];
				}
			}
		}

		void FitTwice()
		{
			Fit();
			words.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Fit);
		}

		words.SizeChanged += (_, _) => FitTwice();
		surface.SizeChanged += (_, _) => FitTwice();
		words.Loaded += (_, _) => FitTwice();
	}
}
