using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.6 (the overlap hunt's SEASON-1): a strip of seasons that scrolls sideways rests with the current season on screen
/// (<see cref="StripReveal"/>). It only moves the strip: the keyboard stays where it is (no focus call, no bring-into-view request, which
/// would scroll the page too). When the keyboard is on one of the strip's own items the strip is left alone: the item with the
/// keyboard is the one the user is reading.
/// </summary>
internal static class CurrentInView
{
	public static void Keep(Page page, SeriesViewModel viewModel, ScrollViewer scroller, ItemsControl picker) => Keep(page, viewModel, () => viewModel.SeasonPills, scroller, picker);

	public static void Keep(Page page, SeasonViewModel viewModel, ScrollViewer scroller, ItemsControl picker) => Keep(page, viewModel, () => viewModel.SeasonPills, scroller, picker);

	private static void Keep(Page page, ObservableObject viewModel, Func<List<SeasonPill>?> pills, ScrollViewer scroller, ItemsControl picker)
	{
		void Show()
		{
			var index = pills()?.FindIndex(p => p.IsCurrent) ?? -1;
			if (index < 0)
			{
				return;
			}

			picker.UpdateLayout();
			Reveal(scroller, picker.ContainerFromIndex(index) as FrameworkElement);
		}

		void Later() => page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Show);

		System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
		{
			if (e.PropertyName == nameof(SeriesViewModel.SeasonPills))
			{
				Later(); // the pills are made anew: once they are laid out
			}
		};
		SizeChangedEventHandler resized = (_, e) =>
		{
			if (e.NewSize.Width != e.PreviousSize.Width)
			{
				Later();
			}
		};
		// only while the page is shown (SeasonPillFocus's rule: Back hands the kept view model to a new page)
		Services.WhileLoaded.Hold(page,
			() =>
			{
				viewModel.PropertyChanged += changed;
				scroller.SizeChanged += resized;
				Later();
			},
			() =>
			{
				viewModel.PropertyChanged -= changed;
				scroller.SizeChanged -= resized;
			});
	}

	/// <summary>
	/// Scrolls <paramref name="scroller"/> sideways, at once, so that <paramref name="item"/> is on screen; nothing when it is, when
	/// the strip fits, or when the keyboard is inside the strip.
	/// </summary>
	public static void Reveal(ScrollViewer scroller, FrameworkElement? item)
	{
		if (item is null || scroller.Content is not UIElement content || !(scroller.ScrollableWidth > 0) || !(item.ActualWidth > 0) || HasKeyboard(scroller))
		{
			return;
		}

		double left;
		try
		{
			left = item.TransformToVisual(content).TransformPoint(default).X;
		}
		catch (ArgumentException)
		{
			return; // the item left the tree between the change and this pass
		}

		var to = StripReveal.Offset(left, item.ActualWidth, scroller.HorizontalOffset, scroller.ViewportWidth, scroller.ExtentWidth);
		if (Math.Abs(to - scroller.HorizontalOffset) > 0.5)
		{
			scroller.ChangeView(to, null, null, disableAnimation: true);
		}
	}

	private static bool HasKeyboard(ScrollViewer scroller)
	{
		if (scroller.XamlRoot is not { } root)
		{
			return false;
		}

		for (var node = FocusManager.GetFocusedElement(root) as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, scroller))
			{
				return true;
			}
		}

		return false;
	}
}
