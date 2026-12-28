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
/// Nixie 1.23.7 (Drive-in's tubes): but for the keyboard on the current season's own tube: a season picked with the keyboard is
/// where the strip rests (at a new width too).
/// Nixie 1.23.8: a season picked with the mouse too, once the mouse has left the strip (<see cref="PointerRest"/>): only the pass
/// right after the click moves nothing under the mouse. 1.23.7 left the strip alone for as long as the clicked tube kept the
/// mouse's focus, with a number cut at its edge, at every later window width.
/// </summary>
internal static class CurrentInView
{
	/// <param name="area">What a pointer is over when it is over the seasons (the strip and its arrows); the scroller when null.</param>
	public static void Keep(Page page, SeriesViewModel viewModel, ScrollViewer scroller, ItemsControl picker, FrameworkElement? area = null) =>
		Keep(page, viewModel, () => viewModel.SeasonPills, scroller, picker, area);

	/// <inheritdoc cref="Keep(Page, SeriesViewModel, ScrollViewer, ItemsControl, FrameworkElement?)"/>
	public static void Keep(Page page, SeasonViewModel viewModel, ScrollViewer scroller, ItemsControl picker, FrameworkElement? area = null) =>
		Keep(page, viewModel, () => viewModel.SeasonPills, scroller, picker, area);

	private static void Keep(Page page, ObservableObject viewModel, Func<List<SeasonPill>?> pills, ScrollViewer scroller, ItemsControl picker, FrameworkElement? area)
	{
		// 1.23.6 (the release review's m5): the season the strip was last brought to. The pills are made anew at every change of
		// an episode (one marked watched), and a strip browsed with the mouse jumped back to the current season each time: it
		// goes there when the current season is another one, at a new width, and when the page is shown.
		// 1.23.7: and when the seasons themselves are others (StripReveal.Key): a refresh that added a season left the strip
		// where it was, the current season moved along it (out of view) and the room at its ends that of the old seasons.
		string? shown = null;
		PointerRest? rest = null;
		// 1.23.8: where the seasons were in the strip at the pointer's last press (the first one's left edge), for Pin
		double? pressedAt = null;
		var pressedWide = 0.0; // the page's width then: at another one the window was resized, and nothing is where it was
		// 1.23.8 (the second review's Major): where the user browsed the seasons to while a pick waited (StripReveal.StaysBrowsed).
		// The picked season's episodes can arrive after that: the summary beside the strip is other words, the strip gets another
		// width, and that pass (always) found nothing waiting and pulled the browsed strip back to the picked season under the mouse.
		StripReveal.Browse? browsed = null;
		EdgeScroller? row = null; // the strip's row (its arrows, wheel and drag), while the page is shown
		// 1.23.9 (the review's m2): a browsed strip is tidied only while it rests (StripReveal.TidiesNow): a pass that came while
		// the user's glide still ran, or mid-drag, set the strip's place at once, which stopped the glide and made the drag
		// jump. Owed until the strip rests (its last change, a button let go), for as long as it stays browsed.
		var tidyOwed = false;

		void TidyAtRest()
		{
			if (!StripReveal.TidiesNow((rest?.Moving ?? false) || (row?.Gliding ?? false), row?.Dragging ?? false))
			{
				tidyOwed = true;
				return;
			}

			tidyOwed = false;
			Tidy(scroller);
		}

		void TidyOwed()
		{
			if (tidyOwed)
			{
				tidyOwed = false;
				if (browsed is not null)
				{
					TidyAtRest();
				}
			}
		}

		void Show(bool always)
		{
			var list = pills();
			var index = list?.FindIndex(p => p.IsCurrent) ?? -1;
			if (index < 0)
			{
				return;
			}

			var key = StripReveal.Key(list![index].Dto.Id, list.Select(p => p.Dto.Id));
			if (rest is { Waiting: true })
			{
				// 1.23.8: a pick with the pointer still waits for it to leave (PointerRest ends the wait before it asks for the
				// settle): no pass moves the strip under it, not the new width the pick itself brings either (the season's
				// summary beside the strip is other words); the strip is kept where it was at the press
				if (Math.Abs(page.ActualWidth - pressedWide) <= 0.5)
				{
					Pin(scroller, pressedAt, rest);
					return;
				}

				// the window itself has another width (snapped or resized with the keyboard, the mouse still over the strip): no
				// second click is on the same place any more, and the strip settles as at any new width
				rest.Release();
				always = true;
			}

			if (StripReveal.StaysBrowsed(browsed, key, page.ActualWidth))
			{
				// browsed, and neither the season nor the window is another: left where the user put it. 1.23.9: but tidied for the
				// width it has now (the room at its ends and what it shows less of itself were an earlier resting place's)
				TidyAtRest();
				return;
			}

			browsed = null;
			if (!always && key == shown)
			{
				return;
			}

			picker.UpdateLayout();
			var item = picker.ContainerFromIndex(index) as FrameworkElement;
			if (!always && item is not null && rest is not null && rest.Hold(HasPointerFocus(scroller, item)))
			{
				// 1.23.8: the pass right after a pick with the mouse: nothing moves under it (a second click lands on the same
				// season); the strip settles when the mouse has left it, or a moment after a tap (PointerRest: Show again)
				shown = key;
				if (!rest.Waiting)
				{
					// 1.23.9: the user scrolled the strip after the press that picked this season, before this pass: nothing waits,
					// and the strip stays where they took it, noted with this season's key
					pressedAt = null;
					browsed = new StripReveal.Browse(key, page.ActualWidth);
					TidyAtRest();
					return;
				}

				Pin(scroller, pressedAt, rest);
				return;
			}

			pressedAt = null;
			if (Reveal(scroller, item, Siblings(picker)))
			{
				shown = key;
			}
		}

		rest = new PointerRest(area ?? scroller, () => Show(always: true),
			pressed: on =>
			{
				// only a press on a season: one on the strip's arrow (inside the area too) is the start of a scroll, and the place
				// noted before it would pull the strip back at the next pass (the review's M1, second path)
				if (on is not null && Holds(picker, on))
				{
					pressedAt = scroller.Content is FrameworkElement strip ? strip.Margin.Left - scroller.HorizontalOffset : null;
					pressedWide = page.ActualWidth;
				}
			},
			scroller: scroller,
			vertical: false,
			// the review's M1: the user's own scroll after a pick (the wheel, the arrow, a drag): the seasons stay where they were
			// browsed to, with nothing to put back
			browsed: () =>
			{
				pressedAt = null;
				// (shown is the picked season's key: the wait began at its pass)
				browsed = shown is null ? null : new StripReveal.Browse(shown, page.ActualWidth);
			});
		// a key pressed in the strip ends the wait too (the mouse may rest over the strip for long, and a key is no click): once
		// the key has moved the keyboard, the strip settles, or stays with the keyboard on another tube (RevealAmong)
		var keyed = new KeyEventHandler((_, _) =>
		{
			browsed = null; // the keyboard is in use in the strip: its own rules again (RevealAmong)
			if (rest.Waiting)
			{
				page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, rest.Now);
			}
		});

		// 1.23.9 (1.23.8's known issue): the user's own scroll of the strip at any time, not only while a pick waits: its arrow,
		// the wheel, a drag (EdgeScroller's own handlers: nothing but the user runs them, so the strip's own moves need no
		// telling apart). A season picked, the mouse away and back, the strip scrolled while the season's episodes still
		// loaded: no pick waited any more, nothing was noted, and the strip's new width when they came took it back to the
		// picked season. And a pick that does wait is over at once, whatever glide the scroll joins (PointerRest took a wheel
		// that went on without a pause after the click for the glide the click was made in); one not taken in yet will not wait.
		Action scrolled = () =>
		{
			rest.UserScrolled(); // no settle to come: the seasons stay where the user takes them
			pressedAt = null;
			browsed = shown is null ? null : new StripReveal.Browse(shown, page.ActualWidth);
		};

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
		// the review's m2: the strip came to rest (a glide's last change, the mouse's button let go after a drag): what was owed
		// to it then, once this event is over
		void AtRest() => page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, TidyOwed);
		EventHandler<ScrollViewerViewChangedEventArgs> stilled = (_, e) =>
		{
			if (tidyOwed && !e.IsIntermediate)
			{
				AtRest();
			}
		};
		var letGo = new PointerEventHandler((_, _) =>
		{
			if (tidyOwed)
			{
				AtRest();
			}
		});

		// only while the page is shown (SeasonPillFocus's rule: Back hands the kept view model to a new page)
		Services.WhileLoaded.Hold(page,
			() =>
			{
				viewModel.PropertyChanged += changed;
				scroller.SizeChanged += resized;
				scroller.ViewChanged += stilled;
				scroller.AddHandler(UIElement.PointerReleasedEvent, letGo, true);
				scroller.AddHandler(UIElement.PointerCaptureLostEvent, letGo, true);
				scroller.AddHandler(UIElement.KeyDownEvent, keyed, true);
				row = EdgeScroller.Of(area ?? scroller);
				if (row is not null)
				{
					row.UserScrolled += scrolled;
				}

				Later(always: true);
			},
			() =>
			{
				viewModel.PropertyChanged -= changed;
				scroller.SizeChanged -= resized;
				scroller.ViewChanged -= stilled;
				scroller.RemoveHandler(UIElement.PointerReleasedEvent, letGo);
				scroller.RemoveHandler(UIElement.PointerCaptureLostEvent, letGo);
				tidyOwed = false;
				scroller.RemoveHandler(UIElement.KeyDownEvent, keyed);
				if (row is not null)
				{
					row.UserScrolled -= scrolled;
					row = null;
				}

				browsed = null; // the page shown again brings the strip to the current season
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
		// the strip's whole width: what it shows and what an earlier pass took off its far end (1.23.8, the scroller's padding)
		var viewport = scroller.ViewportWidth + scroller.Padding.Right;
		if (!(extent > viewport))
		{
			// the seasons fit: no room at their ends, and all of the strip shows (wherever the keyboard is: room left over is a gap)
			Trim(scroller, 0);
			Room(scroller, strip, 0, 0);
			return true;
		}

		// the keyboard in the strip: left alone, but for the keyboard on the current season's own tube (1.23.7: a season picked with
		// the keyboard, or by Narrator, is the one the strip rests on; 1.23.8: one picked with the mouse too, at every pass but the
		// one right after the click, which Keep puts off until the mouse has left)
		if (Focused(scroller) is { } on && !Holds(item, on))
		{
			// the review's m2: all of the strip shows there. What an earlier pass took off its far end was for another width and
			// another resting place; left as it was, the strip stayed that much short after a resize.
			Trim(scroller, 0);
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

		var plain = StripReveal.Offset(cells[at].Left, cells[at].Width, Math.Clamp(scroller.HorizontalOffset - had.Left, 0, extent - viewport), viewport, extent);
		var rest = StripReveal.Rest(plain, viewport, extent, cells, at);
		Trim(scroller, rest.Trim);
		Room(scroller, strip, rest.Lead, rest.Trail);
		if (Math.Abs(rest.Offset - scroller.HorizontalOffset) > 0.5)
		{
			scroller.ChangeView(rest.Offset, null, null, disableAnimation: true);
		}

		return true;
	}

	/// <summary>
	/// 1.23.8: how much less of itself the strip shows at its far end (<see cref="StripReveal.Resting.Trim"/>): the scroller's
	/// padding there. Its content is cut that much sooner; the scroller's own size, which the page lays out, does not change
	/// (no new width, no loop). Laid out at once, so the offset that follows is in range.
	/// </summary>
	private static void Trim(ScrollViewer scroller, double trim)
	{
		var had = scroller.Padding;
		if (Math.Abs(had.Right - trim) > 0.5)
		{
			scroller.Padding = new Thickness(had.Left, had.Top, trim, had.Bottom);
			scroller.UpdateLayout();
		}
	}

	/// <summary>
	/// 1.23.8: the strip put back where it was at the pointer's press (<paramref name="place"/>: its first item's left edge in
	/// the viewport then; <see cref="StripReveal.Pin"/>), while a pick with the pointer waits for it to leave. The pick itself
	/// changes the strip's width (the season's summary beside it), and the scroller moves a strip at its end along with it.
	/// </summary>
	private static void Pin(ScrollViewer scroller, double? place, PointerRest rest)
	{
		if (place is not { } at || scroller.Content is not FrameworkElement strip)
		{
			return;
		}

		scroller.UpdateLayout();
		if (!(scroller.ViewportWidth > 0))
		{
			return;
		}

		var had = strip.Margin;
		var pin = StripReveal.Pin(at, had.Left, had.Right, scroller.ExtentWidth - had.Left - had.Right, scroller.ViewportWidth);
		Room(scroller, strip, pin.Lead, pin.Trail);
		// the strip's own move, not the user's scroll (PointerRest tells them apart: a scroll of the user's ends the wait)
		var moves = Math.Abs(pin.Offset - scroller.HorizontalOffset) > 0.5 && scroller.ChangeView(pin.Offset, null, null, disableAnimation: true);
		rest.Expect(moves ? pin.Offset : null);
	}

	/// <summary>
	/// 1.23.9: a strip left where the user browsed it, at a pass that would have brought it to the current season
	/// (<see cref="StripReveal.Kept"/>): all of it shows again, and of the room at its ends only what shows stays (a strip whose
	/// seasons all fit now has none). No season moves: the first one's place in the viewport is read before anything changes
	/// and held.
	/// </summary>
	private static void Tidy(ScrollViewer scroller)
	{
		if (scroller.Content is not FrameworkElement strip)
		{
			return;
		}

		scroller.UpdateLayout();
		if (!(scroller.ViewportWidth > 0))
		{
			return;
		}

		var had = strip.Margin;
		var place = had.Left - scroller.HorizontalOffset;
		Trim(scroller, 0);
		var kept = StripReveal.Kept(place, scroller.ExtentWidth - had.Left - had.Right, scroller.ViewportWidth);
		Room(scroller, strip, kept.Lead, kept.Trail);
		if (Math.Abs(kept.Offset - scroller.HorizontalOffset) > 0.5)
		{
			scroller.ChangeView(kept.Offset, null, null, disableAnimation: true);
		}
	}

	/// <summary>Whether the keyboard is on <paramref name="item"/> (or inside it) in <paramref name="scroller"/>, taken there by a pointer's press.</summary>
	private static bool HasPointerFocus(ScrollViewer scroller, FrameworkElement item) =>
		Focused(scroller) is Control { FocusState: FocusState.Pointer } on && Holds(item, on);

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
