using FluentFin.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.8: a strip or a list of seasons that waits for the pointer before it settles on a season picked with it
/// (<see cref="StripReveal.AfterAPick"/>). Nothing moves under a mouse at its click (a second click lands on the same season);
/// the settle the pick put off runs when the mouse leaves <c>area</c>, or a moment after a press that left no pointer over it
/// (a finger's tap). 1.23.7 put it off for as long as the picked season kept the pointer's focus: Drive-in's strip stayed with a
/// number cut at its edge, at later window widths too, and Editorial's list with the picked line half shown.
/// The review's M1: the user's own scroll while it waits (the wheel, the strip's arrow, a drag, the scroll bar) ends the wait
/// with no settle (<see cref="StripReveal.AfterAScroll"/>): seasons browsed after a click stay where they were browsed to.
/// The review's m1: each pointer event has one entry point here (<see cref="Entered"/>, <see cref="Moved"/>,
/// <see cref="Pressed"/>, <see cref="Exited"/>, <see cref="Canceled"/>), which the real handler and the off-screen harness's
/// pointer both call.
/// </summary>
internal sealed class PointerRest
{
	private static readonly List<WeakReference<PointerRest>> s_all = [];

	private readonly FrameworkElement _area;
	private readonly Action _settle;
	private readonly Action<DependencyObject?>? _pressed;
	private readonly Action? _browsed;
	private readonly ScrollViewer? _scroller;
	private readonly bool _vertical;
	private DispatcherQueueTimer? _moment;
	private bool _over;
	private bool _held;
	private StripReveal.View _was;
	private double? _expected;
	private int _onItsWay;
	private bool _moving;  // the scroller's last change was not its last (a glide is under way)
	private bool _gliding; // such a glide was under way when the wait began: its tail is no browse (StripReveal.AfterAScroll)
	private readonly bool _wheel;
	private bool _scrolledSincePress; // the user scrolled the seasons by their own input since the last press on them (StripReveal.AfterAPick)
	private readonly StripReveal.BarPress _bar = new(); // a press on the seasons' scroll bar, while the button is down

	/// <summary>Whether the scroller's last change was not its last: a glide is under way (1.23.9, the review's m2).</summary>
	public bool Moving => _moving;

	/// <param name="area">What a pointer is over when it is over the seasons.</param>
	/// <param name="settle">The settle a pick put off: the seasons go to the one shown.</param>
	/// <param name="pressed">A pointer was pressed on the seasons, on the element given (before its click).</param>
	/// <param name="scroller">The seasons' scroller: its own scroll by the user ends a wait with no settle.</param>
	/// <param name="vertical">Whether <paramref name="scroller"/> scrolls up and down (a list) or sideways (a strip).</param>
	/// <param name="browsed">The user scrolled while a pick waited: the wait is over, and nothing is to be put back.</param>
	/// <param name="wheel">
	/// 1.23.9: <paramref name="scroller"/> takes the wheel itself (a list: nothing of ours decides where a notch goes), so a notch
	/// over the seasons that moves it is the user's scroll (<see cref="Wheeled"/>). Not for a strip whose wheel is
	/// <see cref="EdgeScroller"/>'s (a plain notch there is often the page's): its owner hears EdgeScroller and calls <see cref="UserScrolled"/>.
	/// </param>
	public PointerRest(FrameworkElement area, Action settle, Action<DependencyObject?>? pressed = null, ScrollViewer? scroller = null, bool vertical = false, Action? browsed = null, bool wheel = false)
	{
		_area = area;
		_settle = settle;
		_pressed = pressed;
		_scroller = scroller;
		_vertical = vertical;
		_browsed = browsed;
		_wheel = wheel;
		// the real pointer: each event goes to its one entry point (the harness's pointer calls the same ones)
		area.PointerEntered += (_, e) => Entered(IsTouch(e));
		area.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => Moved(IsTouch(e))), true);
		area.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => Pressed(IsTouch(e), e.OriginalSource as DependencyObject)), true);
		area.PointerExited += (_, _) => Exited();
		area.PointerCanceled += (_, _) => Canceled();
		// 1.23.10: the button let go, or the pointer taken from what held it (the bar's thumb handles its own release: handled events too)
		area.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Released()), true);
		area.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Released()), true);
		area.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, e) => Wheeled(NotchOf(e))), true);
		if (scroller is not null)
		{
			scroller.ViewChanged += (_, e) => Scrolled(e.IsIntermediate);
		}

		area.Loaded += (_, _) =>
		{
			s_all.RemoveAll(w => !w.TryGetTarget(out _));
			if (!s_all.Any(w => w.TryGetTarget(out var rest) && ReferenceEquals(rest, this)))
			{
				s_all.Add(new WeakReference<PointerRest>(this));
			}
		};
		// a page kept in the history comes back with no pointer over it and nothing put off (it settles as it is shown)
		area.Unloaded += (_, _) =>
		{
			_over = false;
			_moving = false; // 1.23.9: a glide's last change never comes to a page that left mid-glide: the next pick is not made in it
			_scrolledSincePress = false;
			_bar.Left();
			Release();
		};
	}

	private static bool IsTouch(PointerRoutedEventArgs e) => e.Pointer.PointerDeviceType == PointerDeviceType.Touch;

	/// <summary>
	/// The notch of a wheel event that scrolls a list up or down (over 0: up); 0 for one that does not: the tilt wheel, and
	/// Shift or Ctrl held (sideways, and zoom).
	/// </summary>
	private int NotchOf(PointerRoutedEventArgs e)
	{
		var properties = e.GetCurrentPoint(_area).Properties;
		var held = e.KeyModifiers & (Windows.System.VirtualKeyModifiers.Shift | Windows.System.VirtualKeyModifiers.Control);
		return properties.IsHorizontalMouseWheel || held != 0 ? 0 : properties.MouseWheelDelta;
	}

	/// <summary>A pointer came over the seasons. A mouse or a pen is over them while it is inside; a finger is over nothing once it is lifted.</summary>
	internal void Entered(bool touch) => Over(!touch);

	/// <summary>A pointer moved over the seasons.</summary>
	internal void Moved(bool touch) => Over(!touch);

	/// <summary>A pointer was pressed on the seasons, on <paramref name="on"/>.</summary>
	internal void Pressed(bool touch, DependencyObject? on)
	{
		Over(!touch);
		_pressed?.Invoke(on);
		// 1.23.9: a press on the seasons' own scroll bar is the start of the user's scroll, once it moves them (the review's
		// M1: a press on the bar that moves nothing is no scroll; Scrolled); any other press is one a pick may follow: what the
		// user scrolls from here on is after it (Hold)
		_bar.Pressed(OnAScrollBar(on), View().Offset);
		if (!_bar.Down)
		{
			_scrolledSincePress = false;
		}
	}

	/// <summary>
	/// 1.23.10: the pointer's button was let go, or the pointer taken away. A press on the scroll bar is over: what moves the
	/// seasons from here on is not that press (1.23.9 kept a press that had moved nothing until the next move, so a later
	/// layout that shifted the list ended a pick's wait as the user's scroll).
	/// </summary>
	internal void Released()
	{
		var now = View();
		if (_bar.Released(now.Offset, Math.Max(0, now.Extent - now.Viewport)))
		{
			UserScrolled();
		}
	}

	/// <summary>
	/// 1.23.9: a wheel notch over the seasons (<paramref name="delta"/> over 0: toward the start). On a list that takes the wheel
	/// itself, a notch that moves it (<see cref="StripReveal.WheelMoves"/>) is the user's scroll: a pick that waits is over, with no
	/// settle. 1.23.8 knew the user's scroll only by the view's changes, and while a glide ran took them all for the glide: a list
	/// wheeled on without a pause after a click went back to the picked season when the mouse left.
	/// </summary>
	internal void Wheeled(int delta)
	{
		if (_wheel && _scroller is not null && StripReveal.WheelMoves(delta, _vertical ? _scroller.VerticalOffset : _scroller.HorizontalOffset, _vertical ? _scroller.ScrollableHeight : _scroller.ScrollableWidth))
		{
			UserScrolled();
		}
	}

	/// <summary>
	/// 1.23.9: the user scrolled the seasons by an input that is theirs by definition (a wheel notch that moves the list, a
	/// press on its scroll bar; a strip's owner calls this for its arrow, its wheel and a drag): a pick that waits is over, with
	/// no settle, whatever glide the scroll joins; and a pick made by the press before it, not taken in yet, will not wait
	/// (<see cref="Hold"/>).
	/// </summary>
	public void UserScrolled()
	{
		_scrolledSincePress = true;
		if (_held)
		{
			Release();
			_browsed?.Invoke();
		}
	}

	private bool OnAScrollBar(DependencyObject? on)
	{
		for (var node = on; node is not null && !ReferenceEquals(node, _area); node = VisualTreeHelper.GetParent(node))
		{
			if (node is Microsoft.UI.Xaml.Controls.Primitives.ScrollBar)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>The pointer left the seasons.</summary>
	internal void Exited() => Over(false);

	/// <summary>The pointer was taken away (a touch turned into a pan, the window lost it).</summary>
	internal void Canceled()
	{
		Released();
		Over(false);
	}

	/// <summary>
	/// The pass right after a pick: true when the settle is put off (the caller moves nothing now, and <c>settle</c> runs later).
	/// A pick that was not the pointer's settles now, and so does everything put off before it.
	/// 1.23.9: also true, with nothing waiting (<see cref="Waiting"/> false), when the user scrolled the seasons after the press
	/// that picked: the caller moves nothing, and no settle comes.
	/// </summary>
	public bool Hold(bool pickedByPointer)
	{
		Release();
		switch (StripReveal.AfterAPick(pickedByPointer, _over, _scrolledSincePress))
		{
			case StripReveal.AfterPick.Browsed:
				return true;
			case StripReveal.AfterPick.WhenThePointerLeaves:
				_held = true;
				Expect(null);
				_gliding = _moving;
				return true;
			case StripReveal.AfterPick.AfterAMoment:
				_held = true;
				Expect(null);
				_gliding = _moving;
				_moment ??= NewMoment();
				_moment?.Start();
				return _moment is not null; // no timer to be had: it settles now
			default:
				return false;
		}
	}

	/// <summary>Whether a pick's settle is put off now (nothing moves under the pointer until it runs).</summary>
	public bool Waiting => _held;

	/// <summary>The settle a pick put off runs now, if one waits (a key was pressed: the keyboard is in use, no second click comes).</summary>
	public void Now()
	{
		if (_held)
		{
			Settle();
		}
	}

	/// <summary>Nothing is put off any more (the seasons settled another way: a new window width, the page shown again).</summary>
	public void Release()
	{
		_held = false;
		_expected = null;
		_gliding = false;
		_moment?.Stop();
	}

	/// <summary>
	/// The caller moved the seasons itself while a pick waits (the pin): the view as it is now is the one a later change is
	/// measured from, and <paramref name="offset"/> (when given) the offset the scroller is on its way to. Not the user's scroll.
	/// </summary>
	public void Expect(double? offset)
	{
		_was = View();
		_expected = offset;
		_onItsWay = 0;
	}

	private StripReveal.View View() => _scroller is null ? default
		: _vertical ? new(_scroller.VerticalOffset, _scroller.ViewportHeight, _scroller.ExtentHeight)
		: new(_scroller.HorizontalOffset, _scroller.ViewportWidth, _scroller.ExtentWidth);

	/// <summary>The scroller's view changed. While a pick waits: the user's own scroll ends the wait, with no settle.</summary>
	private void Scrolled(bool intermediate)
	{
		_moving = intermediate;
		var now = View();
		// 1.23.9: the scroll bar is pressed, and the seasons are somewhere else than at that press: the user's scroll, whatever
		// glide it joins (1.23.10: only while the button is down; StripReveal.BarPress)
		if (_bar.Scrolled(now.Offset, Math.Max(0, now.Extent - now.Viewport)))
		{
			UserScrolled();
		}

		if (!_held)
		{
			return;
		}

		switch (StripReveal.AfterAScroll(_was, now, _expected, _gliding, intermediate))
		{
			case StripReveal.Scroll.Browsed:
				Release();
				_browsed?.Invoke();
				break;
			case StripReveal.Scroll.Gliding:
				break; // the glide the pick was made in: not a browse after it
			case StripReveal.Scroll.Glided:
				_gliding = false;
				_was = now;
				_expected = null;
				break;
			case StripReveal.Scroll.OnItsWay when ++_onItsWay <= 2:
				break; // the strip's own move, not there yet
			case StripReveal.Scroll.None:
				break;
			default:
				// arrived, laid out anew, or a move of its own that never came: measured from here on
				_was = now;
				_expected = null;
				break;
		}
	}

	private DispatcherQueueTimer? NewMoment()
	{
		if (_area.DispatcherQueue?.CreateTimer() is not { } timer)
		{
			_held = false;
			return null;
		}

		timer.Interval = StripReveal.PickMoment;
		timer.IsRepeating = false;
		// a pointer that came over the seasons meanwhile (a mouse after a tap): when it leaves
		timer.Tick += (_, _) =>
		{
			if (App.IsClosing)
			{
				return; // the window is going: nothing is laid out again
			}

			if (_held && !_over)
			{
				Settle();
			}
		};
		return timer;
	}

	private void Over(bool over)
	{
		if (_over == over)
		{
			return;
		}

		_over = over;
		if (!over && _held)
		{
			Settle();
		}
	}

	private void Settle()
	{
		Release();
		if (App.IsClosing)
		{
			return; // the window is going (a pointer leaves it as it closes): nothing is laid out again
		}

		_settle();
	}

	/// <summary>
	/// The off-screen harness's pointer (HarnessPointer, dev builds only) moved to <paramref name="hit"/>: it came over the
	/// seasons that hold it, or moved over them, and left every other. Through the real handlers' own entry points.
	/// </summary>
	internal static void HarnessHover(DependencyObject? hit)
	{
		s_all.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_all.ToList())
		{
			if (!weak.TryGetTarget(out var rest))
			{
				continue;
			}

			if (hit is null || !IsInside(hit, rest._area))
			{
				rest.Exited();
			}
			else if (!rest._over)
			{
				rest.Entered(touch: false);
			}
			else
			{
				rest.Moved(touch: false);
			}
		}
	}

	/// <summary>
	/// The off-screen harness's pointer is pressed on <paramref name="hit"/> (before its click), through the real handler's entry
	/// point. A press with no pointer over the seasons before it is a finger's (a mouse moves there first).
	/// </summary>
	internal static void HarnessPressed(DependencyObject? hit)
	{
		s_all.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_all.ToList())
		{
			if (weak.TryGetTarget(out var rest) && hit is not null && IsInside(hit, rest._area))
			{
				rest.Pressed(touch: !rest._over, hit);
			}
		}
	}

	/// <summary>
	/// The off-screen harness's wheel (HarnessPointer's kind 20) over <paramref name="hit"/>, a notch of <paramref name="delta"/>:
	/// through the real handler's entry point, for the seasons that hold it.
	/// </summary>
	internal static void HarnessWheeled(DependencyObject? hit, int delta)
	{
		s_all.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_all.ToList())
		{
			if (weak.TryGetTarget(out var rest) && hit is not null && IsInside(hit, rest._area))
			{
				rest.Wheeled(delta);
			}
		}
	}

	/// <summary>
	/// The off-screen harness's pointer let its button go (1.23.10), through the real handler's entry point: no press is down
	/// on any seasons after it.
	/// </summary>
	internal static void HarnessReleased()
	{
		s_all.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_all.ToList())
		{
			if (weak.TryGetTarget(out var rest))
			{
				rest.Released();
			}
		}
	}

	private static bool IsInside(DependencyObject? element, DependencyObject ancestor)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, ancestor))
			{
				return true;
			}
		}

		return false;
	}
}
