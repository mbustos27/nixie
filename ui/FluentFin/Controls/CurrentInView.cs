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
/// Nixie 1.23.7 (Drive-in's tubes): but for the keyboard on the current season's own tube, when it did not come there by a click:
/// a season picked with the keyboard is where the strip rests (at a new width too). After a click nothing moves under the mouse.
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
		// 1.23.7: and when the seasons themselves are others (StripReveal.Key): a refresh that added a season left the strip
		// where it was, the current season moved along it (out of view) and the room at its ends that of the old seasons.
		string? shown = null;

		void Show(bool always)
		{
			var list = pills();
			var index = list?.FindIndex(p => p.IsCurrent) ?? -1;
			if (index < 0)
			{
				return;
			}

			var key = StripReveal.Key(list![index].Dto.Id, list.Select(p => p.Dto.Id));
			if (!always && key == shown)
			{
				return;
			}

			picker.UpdateLayout();
			if (Reveal(scroller, picker.ContainerFromIndex(index) as FrameworkElement, Siblings(picker)))
			{
				shown = key;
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
	/// 1.23.7: where no place in such a strip will do (the first or the last season current: the strip is at its end), the strip's
	/// content gets room at that end (<see cref="StripReveal.Rest"/>: its margin, so the scroller's own size never changes).
	/// False when the item is not laid out yet (nothing was decided: ask again).
	/// </summary>
	public static bool Reveal(ScrollViewer scroller, FrameworkElement? item, IReadOnlyList<FrameworkElement>? siblings = null)
	{
		if (item is null || scroller.Content is not UIElement content || !(item.ActualWidth > 0) || !(scroller.ViewportWidth > 0))
		{
			return false;
		}

		if (siblings is not null && content is FrameworkElement strip)
		{
			return RevealAmong(scroller, strip, item, siblings);
		}

		if (!(scroller.ScrollableWidth > 0) || HasKeyboard(scroller))
		{
			return true;
		}

		double left;
		try
		{
			left = item.TransformToVisual(content).TransformPoint(default).X;
		}
		catch (ArgumentException)
		{
			return false; // an item left the tree between the change and this pass
		}

		var to = StripReveal.Offset(left, item.ActualWidth, scroller.HorizontalOffset, scroller.ViewportWidth, scroller.ExtentWidth);
		if (Math.Abs(to - scroller.HorizontalOffset) > 0.5)
		{
			scroller.ChangeView(to, null, null, disableAnimation: true);
		}

		return true;
	}

	/// <summary>
	/// Drive-in's tubes: <paramref name="strip"/> (the scroller's content) holds <paramref name="siblings"/>. Places are counted
	/// from the strip's own left edge, so the room it has at its ends (its margin, from an earlier pass) is not part of them.
	/// </summary>
	private static bool RevealAmong(ScrollViewer scroller, FrameworkElement strip, FrameworkElement item, IReadOnlyList<FrameworkElement> siblings)
	{
		var had = strip.Margin;
		var extent = scroller.ExtentWidth - had.Left - had.Right;
		if (!(extent > scroller.ViewportWidth))
		{
			Room(scroller, strip, 0, 0); // the seasons fit: no room at their ends (wherever the keyboard is: room left over is a gap)
			return true;
		}

		// the keyboard in the strip: left alone, but for the keyboard on the current season's own tube when it did not come there by
		// a click (1.23.7: a season picked with the keyboard, or by Narrator, is the one the strip rests on; after a click nothing
		// moves under the mouse)
		if (Focused(scroller) is { } on && !(Holds(item, on) && on is Control { FocusState: not FocusState.Pointer and not FocusState.Unfocused }))
		{
			return true;
		}

		var cells = new List<(double Left, double Width)>();
		try
		{
			foreach (var other in siblings)
			{
				cells.Add((other.TransformToVisual(strip).TransformPoint(default).X, other.ActualWidth));
			}
		}
		catch (ArgumentException)
		{
			return false; // an item left the tree between the change and this pass
		}

		var at = siblings.ToList().IndexOf(item);
		if (at < 0)
		{
			return false;
		}

		var plain = StripReveal.Offset(cells[at].Left, cells[at].Width, Math.Clamp(scroller.HorizontalOffset - had.Left, 0, extent - scroller.ViewportWidth), scroller.ViewportWidth, extent);
		var rest = StripReveal.Rest(plain, scroller.ViewportWidth, extent, cells, at);
		Room(scroller, strip, rest.Lead, rest.Trail);
		if (Math.Abs(rest.Offset - scroller.HorizontalOffset) > 0.5)
		{
			scroller.ChangeView(rest.Offset, null, null, disableAnimation: true);
		}

		return true;
	}

	/// <summary>The strip's room before its first item and after its last (laid out at once, so the offset that follows is in range).</summary>
	private static void Room(ScrollViewer scroller, FrameworkElement strip, double lead, double trail)
	{
		var had = strip.Margin;
		if (Math.Abs(had.Left - lead) > 0.5 || Math.Abs(had.Right - trail) > 0.5)
		{
			strip.Margin = new Thickness(lead, had.Top, trail, had.Bottom);
			scroller.UpdateLayout();
		}
	}

	private static bool HasKeyboard(ScrollViewer scroller) => Focused(scroller) is not null;

	/// <summary>The element with the keyboard when it is inside <paramref name="scroller"/>; null otherwise.</summary>
	private static DependencyObject? Focused(ScrollViewer scroller)
	{
		if (scroller.XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not DependencyObject focused)
		{
			return null;
		}

		return Holds(scroller, focused) ? focused : null;
	}

	/// <summary>Whether <paramref name="inner"/> is <paramref name="outer"/> or inside it.</summary>
	private static bool Holds(DependencyObject outer, DependencyObject inner)
	{
		for (var node = inner; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, outer))
			{
				return true;
			}
		}

		return false;
	}
}
