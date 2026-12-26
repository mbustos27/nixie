using FluentFin.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Themes.Editorial.Controls;

/// <summary>
/// Nixie 1.23.7: Home's tile shades its words, not the wordless rest of its picture (<see cref="EditorialHeroShade"/>). The
/// tile's side scrim, stretched to its words by WordsScrimFollow, is cut at the words' right edge; a second element painted with
/// the same brush, as wide, draws the part past the words, made narrower about that edge. The two meet on a whole pixel. Nothing
/// changes while the scrim is not stretched (a wide window), and nothing under a brush that is no gradient (high contrast's
/// plain one covers the picture whole, as before).
/// </summary>
internal static class EditorialHeroFade
{
	/// <summary>
	/// <paramref name="fade"/> (in a Canvas, so the layout does not cut it at the tile's width before it is made narrower) draws
	/// <paramref name="scrim"/>'s part past <paramref name="words"/> on <paramref name="surface"/>, from now on.
	/// </summary>
	public static void Follow(Border scrim, Border fade, FrameworkElement words, FrameworkElement surface)
	{
		void Plain()
		{
			if (scrim.Clip is not null)
			{
				scrim.Clip = null;
			}

			fade.Visibility = Visibility.Collapsed;
		}

		void Fit()
		{
			var width = surface.ActualWidth;
			var height = surface.ActualHeight;
			var wide = scrim.Width; // WordsScrimFollow's: not a number while the scrim is as drawn
			if (!(width > 0) || !(height > 0) || double.IsNaN(wide) || !(wide > width) || scrim.Background is not LinearGradientBrush
				|| words.Visibility != Visibility.Visible || !(words.ActualWidth > 0))
			{
				Plain();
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

			// on a whole pixel of the screen: the two parts meet there, and a part of a pixel would show as a line
			var scale = scrim.XamlRoot?.RasterizationScale is > 0 and var s ? s : 1;
			right = Math.Round(right * scale) / scale;
			var narrower = EditorialHeroShade.TailScale(right, width, wide);
			if (!(narrower < 1) || !(right > 0) || !(right < width))
			{
				Plain();
				return;
			}

			scrim.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, right, height) };
			fade.Width = wide;
			fade.Height = height;
			fade.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(right, 0, wide - right, height) };
			fade.RenderTransform = new ScaleTransform { CenterX = right, ScaleX = narrower };
			fade.Visibility = Visibility.Visible;
		}

		// now, and once more after the pass (WordsScrimFollow sets the scrim's width in the same events, and again after them)
		void FitTwice()
		{
			Fit();
			words.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Fit);
		}

		words.SizeChanged += (_, _) => FitTwice();
		surface.SizeChanged += (_, _) => FitTwice();
		scrim.SizeChanged += (_, _) => FitTwice();
		words.Loaded += (_, _) => FitTwice();
		// another brush under the same key (high contrast on or off): no size changes then
		scrim.RegisterPropertyChangedCallback(Border.BackgroundProperty, (_, _) => FitTwice());
	}
}
