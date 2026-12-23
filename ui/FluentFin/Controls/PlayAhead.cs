using FluentFin.Core.Mpv;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>play start (124): a card or a still whose press plays its title (a Continue watching card), as a Play button would.</summary>
public interface IPlaysOnPress
{
	/// <summary>Whether a press plays what it shows now (read when the pointer or the keyboard comes to it).</summary>
	bool PlaysOnPress { get; }
}

/// <summary>play start (124): <see cref="PlayAhead"/>'s rule for a focus, on its own (no XAML type: unit tests read it).</summary>
public static class PlayIntent
{
	/// <summary>A focus that came to a Play control this soon after a key, a gamepad button or a click is the person's own move.</summary>
	public const long FocusWithinMs = 1000;

	/// <summary>
	/// Whether a focus that came to a Play control is the person's own move: an input within <see cref="FocusWithinMs"/> before it,
	/// made more than <paramref name="graceMs"/> after the page arrived (the key or click that opened the page is not a move on it).
	/// The focus a page gives itself on arrival follows no such input, so it never counts. Times are tick counts in milliseconds.
	/// </summary>
	public static bool FocusCounts(bool focused, long userActedAt, long arrivedAt, long now, long graceMs) =>
		focused && userActedAt > arrivedAt + graceMs && now >= userActedAt && now - userActedAt <= FocusWithinMs;

	/// <summary>What an intent does (tests count them): the app's <see cref="MpvPrewarm.PlayIntended"/>.</summary>
	internal static Action Intended { get; set; } = static () => App.GetService<MpvPrewarm>().PlayIntended();

	/// <summary>
	/// The person is about to press Play, or just did (a player page is opening: the backend then starts while the page reads
	/// what it plays, not after). Starting ahead is a help, never a failure of the page: never throws.
	/// </summary>
	public static void Say()
	{
		try
		{
			Intended();
		}
		catch (Exception)
		{
			// no app (a unit test), or it is closing
		}
	}

	/// <summary>
	/// Home's probe of libmpv (<see cref="MpvPrewarm.Probe"/>): done already, never begun, or under way on the thread pool. A
	/// player page waits for it before it asks whether Nixie's controls can be had (the same answer, a blocking one: asked on the
	/// UI thread while the probe ran, the window waited for the rest of it). Never faults, never throws.
	/// </summary>
	public static Task Probe()
	{
		try
		{
			return App.GetService<MpvPrewarm>().Probe;
		}
		catch (Exception)
		{
			return Task.CompletedTask; // no app (a unit test), or it is closing
		}
	}
}

/// <summary>
/// play start (124): Home starts the mpv backend ahead when the person shows they are about to press Play, so the press finds it
/// started or starting (a Play from Home was always a cold start: Nixie 1.16 keeps no backend at Home, to save its 24 to 32 MB).
/// A Home page of any theme is watched (<see cref="Watch"/>) for:
/// <list type="bullet">
/// <item>the pointer resting <see cref="DwellMs"/> on a Play control (one crossed on the way elsewhere starts nothing);</item>
/// <item>the keyboard or a gamepad moved to one by the person (<see cref="FocusCounts"/>): never the focus a page gives itself on
/// arrival (Drive-in puts it on the screen's Play as Home opens), which would start the backend at every Home.</item>
/// </list>
/// A Play control: a button marked <c>PlayAhead.Plays="True"</c> (each theme's hero Play), a button whose command is the app's Play,
/// and a card or still whose press plays (<see cref="IPlaysOnPress"/>); a button inside such a card that does something else
/// (Watched, Favorite, the menu) is not one. <see cref="MpvPrewarm.PlayIntended"/> does the rest, and ends a backend no Play
/// followed. Nothing here holds a page: the handlers are static, the control under the pointer is held weakly.
/// </summary>
public static class PlayAhead
{
	/// <summary>How long the pointer rests on a Play control before the backend is started ahead.</summary>
	public const int DwellMs = 150;

	/// <summary>A focus that came to a Play control this soon after a key, a gamepad button or a click is the person's own move.</summary>
	public const long FocusWithinMs = PlayIntent.FocusWithinMs;

	/// <summary>The pointer still on the same Play control says so again this often (the backend started ahead waits on).</summary>
	public const long AgainMs = 5000;

	public static readonly DependencyProperty PlaysProperty =
		DependencyProperty.RegisterAttached("Plays", typeof(bool), typeof(PlayAhead), new PropertyMetadata(false));

	public static bool GetPlays(DependencyObject element) => (bool)element.GetValue(PlaysProperty);

	public static void SetPlays(DependencyObject element, bool value) => element.SetValue(PlaysProperty, value);

	private static readonly DependencyProperty WatchedProperty =
		DependencyProperty.RegisterAttached("Watched", typeof(bool), typeof(PlayAhead), new PropertyMetadata(false));

	private static WeakReference<DependencyObject>? s_over;
	private static long s_saidAt;
	private static Microsoft.UI.Dispatching.DispatcherQueueTimer? s_dwell;

	/// <summary>Watches <paramref name="home"/> (a Home page; once, from its constructor).</summary>
	public static void Watch(Page home)
	{
		if ((bool)home.GetValue(WatchedProperty))
		{
			return;
		}

		home.SetValue(WatchedProperty, true);
		home.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnPointerMoved), true);
		home.PointerExited += static (_, _) => Over(null);
		home.GotFocus += OnGotFocus;
		home.Unloaded += static (_, _) => Over(null); // leaving Home ends a dwell under way
	}

	/// <summary>
	/// Whether a focus that came to a Play control is the person's own move: a key, a gamepad button or a click within
	/// <see cref="FocusWithinMs"/> before it, made after the page arrived (past the arrival's grace: the key or click that opened the
	/// page is not a move on it). The focus a page gives itself on arrival follows no such input, so it never counts.
	/// </summary>
	public static bool FocusCounts(bool focused, long userActedAt, long arrivedAt, long now) =>
		PlayIntent.FocusCounts(focused, userActedAt, arrivedAt, now, ArrivalFocus.GraceMs);

	/// <summary>
	/// The Play control <paramref name="source"/> is, or is in, on a watched Home page; null for anything else: another page, no
	/// Play control, or a button of a card that does something else.
	/// </summary>
	internal static DependencyObject? Find(DependencyObject? source)
	{
		DependencyObject? play = null;
		var decided = false;
		for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (!decided)
			{
				if (GetPlays(node) || node is IPlaysOnPress { PlaysOnPress: true } || (node is ButtonBase { Command: { } command } && IsPlayCommand(command)))
				{
					play = node;
					decided = true;
				}
				else if (node is ButtonBase or IPlaysOnPress)
				{
					decided = true; // a press here does something else, whatever holds it
				}
			}

			if (node is Page page)
			{
				return (bool)page.GetValue(WatchedProperty) ? play : null;
			}
		}

		return null;
	}

	private static bool IsPlayCommand(System.Windows.Input.ICommand command)
	{
		try
		{
			return ReferenceEquals(command, App.Commands.PlayDtoCommand);
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static void OnPointerMoved(object sender, PointerRoutedEventArgs e) => Over(Find(e.OriginalSource as DependencyObject));

	private static void OnGotFocus(object sender, RoutedEventArgs e)
	{
		if (e.OriginalSource is not UIElement source || Find(source) is null)
		{
			return;
		}

		if (FocusCounts(source.FocusState != FocusState.Unfocused, ArrivalFocus.UserActedAt, ArrivalFocus.ArrivedAt, Environment.TickCount64))
		{
			Say();
		}
	}

	/// <summary>The dev build's harness pointer moved to <paramref name="hit"/> (HarnessPointer's Move): what a real move over it does.</summary>
	internal static void HarnessHover(DependencyObject? hit) => Over(Find(hit));

	// the pointer is on this Play control now (null: on none)
	private static void Over(DependencyObject? play)
	{
		if (play is null)
		{
			s_over = null;
			s_dwell?.Stop();
			return;
		}

		if (s_over?.TryGetTarget(out var was) == true && ReferenceEquals(was, play))
		{
			// still on it: said again now and then while the pointer moves there, never on every move
			if (s_dwell?.IsRunning != true && Environment.TickCount64 - s_saidAt >= AgainMs)
			{
				Say();
			}

			return;
		}

		s_over = new WeakReference<DependencyObject>(play);
		if (s_dwell is null)
		{
			if (Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is not { } queue)
			{
				return;
			}

			s_dwell = queue.CreateTimer();
			s_dwell.IsRepeating = false;
			s_dwell.Interval = TimeSpan.FromMilliseconds(DwellMs);
			s_dwell.Tick += (timer, _) =>
			{
				timer.Stop();
				if (!App.IsClosing && s_over is { } over && over.TryGetTarget(out DependencyObject? _)) // nothing is started once the window is closing
				{
					Say();
				}
			};
		}

		s_dwell.Stop();
		s_dwell.Start();
	}

	private static void Say()
	{
		s_saidAt = Environment.TickCount64;
		PlayIntent.Say();
	}
}
