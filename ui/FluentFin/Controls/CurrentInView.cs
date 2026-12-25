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
		// 1.23.6 (the release review's m5): the season the strip was last brought to. The pills are made anew at every change of
		// an episode (one marked watched), and a strip browsed with the mouse jumped back to the current season each time: it
		// goes there when the current season is another one, at a new width, and when the page is shown.
		Guid? shown = null;

		void Show(bool always)
		{
			var list = pills();
			var index = list?.FindIndex(p => p.IsCurrent) ?? -1;
			if (index < 0 || (!always && list![index].Dto.Id == shown))
			{
				return;
			}

			picker.UpdateLayout();
			if (Reveal(scroller, picker.ContainerFromIndex(index) as FrameworkElement, Siblings(picker)))
			{
				shown = list![index].Dto.Id;
			}
		}

		void Later(bool always) => page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Show(always));

		System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
		{
			if (e.PropertyName == nameof(SeriesViewModel.SeasonPills))
			{
				Later(always: false); // the pills are made anew: once they are laid out
			}
		};
		SizeChangedEventHandler resized = (_, e) =>
		{
			if (e.NewSize.Width != e.PreviousSize.Width)
			{
				Later(always: true);
			}
		};
		// only while the page is shown (SeasonPillFocus's rule: Back hands the kept view model to a new page)
		Services.WhileLoaded.Hold(page,
			() =>
			{
				viewModel.PropertyChanged += changed;
				scroller.SizeChanged += resized;
				Later(always: true);
			},
			() =>
			{
				viewModel.PropertyChanged -= changed;
				scroller.SizeChanged -= resized;
			});
	}

	/// <summary>The picker's items as they are laid out, in order (those not made yet left out).</summary>
	private static List<FrameworkElement> Siblings(ItemsControl picker)
	{
		var found = new List<FrameworkElement>();
		for (var i = 0; i < picker.Items.Count; i++)
		{
			if (picker.ContainerFromIndex(i) is FrameworkElement element)
			{
				found.Add(element);
			}
		}

		return found;
	}

	/// <summary>
	/// Scrolls <paramref name="scroller"/> sideways, at once, so that <paramref name="item"/> is on screen; nothing when it is, when
	/// the strip fits, or when the keyboard is inside the strip. With the strip's items in <paramref name="siblings"/> (Drive-in's
	/// tubes), the strip rests where none of them is cut to another's look at its edges (<see cref="StripReveal.Settle"/>).
	/// False when the item is not laid out yet (nothing was decided: ask again).
	/// </summary>
	public static bool Reveal(ScrollViewer scroller, FrameworkElement? item, IReadOnlyList<FrameworkElement>? siblings = null)
	{
		if (item is null || scroller.Content is not UIElement content || !(item.ActualWidth > 0) || !(scroller.ViewportWidth > 0))
		{
			return false;
		}

		if (!(scroller.ScrollableWidth > 0) || HasKeyboard(scroller))
		{
			return true;
		}

		double left;
		var cells = new List<(double Left, double Width)>();
		try
		{
			left = item.TransformToVisual(content).TransformPoint(default).X;
			foreach (var other in siblings ?? [])
			{
				cells.Add((other.TransformToVisual(content).TransformPoint(default).X, other.ActualWidth));
			}
		}
		catch (ArgumentException)
		{
			return false; // an item left the tree between the change and this pass
		}

		var to = StripReveal.Offset(left, item.ActualWidth, scroller.HorizontalOffset, scroller.ViewportWidth, scroller.ExtentWidth);
		if (siblings is not null)
		{
			to = StripReveal.Settle(to, scroller.ViewportWidth, scroller.ExtentWidth, cells, siblings.ToList().IndexOf(item));
		}

		if (Math.Abs(to - scroller.HorizontalOffset) > 0.5)
		{
			scroller.ChangeView(to, null, null, disableAnimation: true);
		}

		return true;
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
