using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Themes.DriveIn.Controls;

/// <summary>Drive-in: the player's Up next board (see UpNextMarquee.xaml): what plays next, and in how many seconds.</summary>
public sealed partial class UpNextMarquee : UserControl
{
	public UpNextMarquee() => InitializeComponent();

	/// <summary>
	/// Fills the board: <paramref name="title"/> is what plays next; <paramref name="seconds"/> the countdown, null when the
	/// next item does not start by itself (auto-play off, or the countdown stopped): then the board has no tubes.
	/// </summary>
	public void Show(string title, int? seconds, bool paused)
	{
		if (TitleText.Text != title)
		{
			TitleText.Text = title;
		}

		var count = DriveInNext.Count(seconds);
		CountPanel.Visibility = count.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		if (Tubes.Text != count)
		{
			Tubes.Text = count;
		}

		Tubes.Spoken = DriveInNext.CountSpoken(seconds, paused);
		// the count holds while the video is paused: the tubes rest, and the caption says why
		if (Tubes.IsLit == paused)
		{
			Tubes.IsLit = !paused;
		}

		var caption = DriveInNext.CountCaption(paused);
		if (CountCaption.Text != caption)
		{
			CountCaption.Text = caption;
		}
	}

	private double _zoom = 1;

	/// <summary>
	/// Nixie 1.23.1: the board <paramref name="zoom"/> times its drawn size (<see cref="DriveInNext.Zoom"/>), grown from its bottom
	/// right corner, which stays where the player put it over the prompt. Its words are drawn again at that size (sharp).
	/// </summary>
	public void Zoom(double zoom)
	{
		if (zoom == _zoom)
		{
			return;
		}

		_zoom = zoom;
		Board.RenderTransformOrigin = new Windows.Foundation.Point(1, 1);
		Board.RenderTransform = zoom == 1 ? null : new Microsoft.UI.Xaml.Media.ScaleTransform { ScaleX = zoom, ScaleY = zoom };
	}

	/// <summary>One burst of the marquee's bulbs, as the board comes up (only while motion is allowed).</summary>
	public void Chase() => Board.Bulbs?.Chase();
}
