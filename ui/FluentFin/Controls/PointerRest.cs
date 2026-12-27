using FluentFin.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.8: a strip or a list of seasons that waits for the pointer before it settles on a season picked with it
/// (<see cref="StripReveal.AfterAPick"/>). Nothing moves under a mouse at its click (a second click lands on the same season);
/// the settle the pick put off runs when the mouse leaves <c>area</c>, or a moment after a press that left no pointer over it
/// (a finger's tap). 1.23.7 put it off for as long as the picked season kept the pointer's focus: Drive-in's strip stayed with a
/// number cut at its edge, at later window widths too, and Editorial's list with the picked line half shown.
/// </summary>
internal sealed class PointerRest
{
	private static readonly List<WeakReference<PointerRest>> s_all = [];

	private readonly FrameworkElement _area;
	private readonly Action _settle;
	private DispatcherQueueTimer? _moment;
	private bool _over;
	private bool _held;

	private readonly Action? _pressed;

	/// <param name="area">What a pointer is over when it is over the seasons.</param>
	/// <param name="settle">The settle a pick put off: the seasons go to the one shown.</param>
	/// <param name="pressed">A pointer was pressed on the seasons (before its click): where they are now is where they stay.</param>
	public PointerRest(FrameworkElement area, Action settle, Action? pressed = null)
	{
		_area = area;
		_settle = settle;
		_pressed = pressed;
		// a mouse or a pen is over the seasons while it is inside them; a finger is over nothing once it is lifted
		area.PointerEntered += (_, e) => Over(e.Pointer.PointerDeviceType != PointerDeviceType.Touch);
		area.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => Over(e.Pointer.PointerDeviceType != PointerDeviceType.Touch)), true);
		area.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
		{
			Over(e.Pointer.PointerDeviceType != PointerDeviceType.Touch);
			_pressed?.Invoke();
		}), true);
		area.PointerExited += (_, _) => Over(false);
		area.PointerCanceled += (_, _) => Over(false);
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
			Release();
		};
	}

	/// <summary>
	/// The pass right after a pick: true when the settle is put off (the caller moves nothing now, and <c>settle</c> runs later).
	/// A pick that was not the pointer's settles now, and so does everything put off before it.
	/// </summary>
	public bool Hold(bool pickedByPointer)
	{
		Release();
		switch (StripReveal.AfterAPick(pickedByPointer, _over))
		{
			case StripReveal.AfterPick.WhenThePointerLeaves:
				_held = true;
				return true;
			case StripReveal.AfterPick.AfterAMoment:
				_held = true;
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
		_moment?.Stop();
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
		_settle();
	}

	/// <summary>
	/// The off-screen harness's pointer (HarnessPointer, dev builds only) moved to <paramref name="hit"/>: it is over the seasons
	/// that hold it and has left every other.
	/// </summary>
	internal static void HarnessHover(DependencyObject? hit)
	{
		s_all.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_all.ToList())
		{
			if (weak.TryGetTarget(out var rest))
			{
				rest.Over(hit is not null && IsInside(hit, rest._area));
			}
		}
	}

	/// <summary>The off-screen harness's pointer is pressed on <paramref name="hit"/> (before its click), as a real press is heard.</summary>
	internal static void HarnessPressed(DependencyObject? hit)
	{
		s_all.RemoveAll(w => !w.TryGetTarget(out _));
		foreach (var weak in s_all.ToList())
		{
			if (weak.TryGetTarget(out var rest) && hit is not null && IsInside(hit, rest._area))
			{
				rest._pressed?.Invoke();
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
