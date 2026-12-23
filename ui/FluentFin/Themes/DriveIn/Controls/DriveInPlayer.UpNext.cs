using System.ComponentModel;
using FluentFin.Controls;
using FluentFin.Core.Mpv;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Themes.DriveIn.Controls;

/// <summary>
/// Nixie 1.23.1, Drive-in: the player's Up next board (<see cref="UpNextMarquee"/>), set by the theme's PlayerPromptRowStyle
/// (DriveIn.xaml) on the shared player's prompt row. Near an item's end the shared Next prompt was two small buttons with the
/// next item's name only in a tooltip; here a marquee stands over them, on the same right edge, with the name and the count.
/// The row, its buttons, their keys and the countdown stay the shared player's (MpvPlayerControls, MpvControlsViewModel):
/// the board only reads them. Everything it hooks is taken back when the row leaves the window or the theme goes.
/// </summary>
public static partial class DriveInPlayer
{
	public static readonly DependencyProperty UpNextProperty =
		DependencyProperty.RegisterAttached("UpNext", typeof(bool), typeof(DriveInPlayer), new PropertyMetadata(false, (d, e) => ToggleUpNext(d, (bool)e.NewValue)));

	public static bool GetUpNext(DependencyObject d) => (bool)d.GetValue(UpNextProperty);

	public static void SetUpNext(DependencyObject d, bool value) => d.SetValue(UpNextProperty, value);

	private static readonly DependencyProperty NextDressProperty =
		DependencyProperty.RegisterAttached("NextDress", typeof(NextDress), typeof(DriveInPlayer), new PropertyMetadata(null));

	/// <summary>The board's gap over the prompt's buttons.</summary>
	private const double NextGap = 10;

	/// <summary>The board on a prompt row, and what it listens to while the row is in the window.</summary>
	private sealed class NextDress(FrameworkElement row)
	{
		public readonly FrameworkElement Row = row;
		public UpNextMarquee? Board;
		public Panel? Host;
		public MpvPlayerControls? Player;
		public MpvControlsViewModel? Controls;
		public PropertyChangedEventHandler? Handler;
		public SizeChangedEventHandler? Sized;
		public RoutedEventHandler? Loaded, Unloaded;
		public long ControlsToken, MarginToken;
		public bool Hooked, Stood;
	}

	private static void ToggleUpNext(DependencyObject d, bool on)
	{
		if (d is not FrameworkElement row)
		{
			return;
		}

		if (!on)
		{
			if (row.GetValue(NextDressProperty) is NextDress old)
			{
				row.Loaded -= old.Loaded;
				row.Unloaded -= old.Unloaded;
				UnhookNext(old);
				row.ClearValue(NextDressProperty);
			}

			return;
		}

		if (row.GetValue(NextDressProperty) is NextDress)
		{
			return;
		}

		var dress = new NextDress(row);
		row.SetValue(NextDressProperty, dress);
		dress.Loaded = (_, _) => HookNext(dress);
		// a page that leaves the window: nothing of the board stays on its player or its view model
		dress.Unloaded = (_, _) =>
		{
			if (!row.IsLoaded)
			{
				UnhookNext(dress);
			}
		};
		row.Loaded += dress.Loaded;
		row.Unloaded += dress.Unloaded;
		if (row.IsLoaded)
		{
			HookNext(dress);
		}
	}

	private static void HookNext(NextDress dress)
	{
		var row = dress.Row;
		if (dress.Hooked || row.Parent is not Panel host || Owner(row) is not { } player)
		{
			return;
		}

		dress.Hooked = true;
		dress.Host = host;
		dress.Player = player;
		// (the board itself is built when it first stands, RaiseBoard: nothing of it is made while a play starts)

		// the player's view model can come a moment after its row is loaded, and another one with another player page
		dress.ControlsToken = player.RegisterPropertyChangedCallback(MpvPlayerControls.ControlsProperty, (_, _) => BindNext(dress));
		// the row moves over the bottom bar while the bars show (MpvPlayerControls.PlaceSkipButton): the board keeps its place over it
		dress.MarginToken = row.RegisterPropertyChangedCallback(FrameworkElement.MarginProperty, (_, _) => UpdateNext(dress));
		dress.Sized = (_, _) => UpdateNext(dress);
		row.SizeChanged += dress.Sized;
		host.SizeChanged += dress.Sized;
		BindNext(dress);
	}

	private static void BindNext(NextDress dress)
	{
		if (dress.Controls is { } old && dress.Handler is { } handler)
		{
			old.PropertyChanged -= handler;
		}

		dress.Controls = dress.Hooked ? dress.Player?.Controls : null;
		dress.Handler = null;
		if (dress.Controls is { } controls)
		{
			dress.Handler = (_, e) =>
			{
				if (e.PropertyName is nameof(MpvControlsViewModel.ShowsNextPill) or nameof(MpvControlsViewModel.IsMini) or nameof(MpvControlsViewModel.IsSuggestionVisible)
					or nameof(MpvControlsViewModel.NextItemTitle) or nameof(MpvControlsViewModel.NextButtonName) or nameof(MpvControlsViewModel.NextCountdown)
					or nameof(MpvControlsViewModel.IsPaused))
				{
					var queue = dress.Row.DispatcherQueue;
					if (queue.HasThreadAccess)
					{
						UpdateNext(dress);
					}
					else
					{
						queue.TryEnqueue(() => UpdateNext(dress));
					}
				}
			};
			controls.PropertyChanged += dress.Handler;
		}

		UpdateNext(dress);
	}

	private static void UnhookNext(NextDress dress)
	{
		if (!dress.Hooked)
		{
			return;
		}

		dress.Hooked = false;
		BindNext(dress); // takes the view model's handler back
		if (dress.Player is { } player)
		{
			player.UnregisterPropertyChangedCallback(MpvPlayerControls.ControlsProperty, dress.ControlsToken);
		}

		dress.Row.UnregisterPropertyChangedCallback(FrameworkElement.MarginProperty, dress.MarginToken);
		dress.Row.SizeChanged -= dress.Sized;
		if (dress.Host is { } host)
		{
			host.SizeChanged -= dress.Sized;
			if (dress.Board is { } board)
			{
				host.Children.Remove(board);
			}
		}

		dress.Board = null;
		dress.Host = null;
		dress.Player = null;
		dress.Sized = null;
		dress.Stood = false;
	}

	/// <summary>
	/// Nixie 1.23.1 (Play's start): the board, built the first time it stands (near an item's end), not as the player opens: a
	/// letter board with its bulbs and tubes was made on every play's start, in this theme alone, to stay hidden for the whole
	/// episode. Under the row in the same layer: the prompt's buttons and their focus rings are never under the board.
	/// </summary>
	private static UpNextMarquee RaiseBoard(FrameworkElement row, Panel host)
	{
		var board = new UpNextMarquee { Visibility = Visibility.Collapsed };
		Canvas.SetZIndex(board, Canvas.GetZIndex(row));
		host.Children.Insert(Math.Max(0, host.Children.IndexOf(row)), board);
		return board;
	}

	private static void UpdateNext(NextDress dress)
	{
		if (!dress.Hooked || dress.Host is not { } host)
		{
			return;
		}

		var row = dress.Row;
		if (dress.Controls is not { } c || row.Visibility != Visibility.Visible
			|| !DriveInNext.Stands(c.ShowsNextPill, c.IsMini, c.IsSuggestionVisible, host.ActualWidth, host.ActualHeight))
		{
			if (dress.Board is { } down)
			{
				down.Visibility = Visibility.Collapsed;
			}

			dress.Stood = false;
			return;
		}

		var board = dress.Board ??= RaiseBoard(row, host);

		board.Show(DriveInNext.Title(c.NextItemTitle, c.NextButtonName), c.NextCountdown, c.IsPaused);
		board.Zoom(DriveInNext.Zoom(host.ActualWidth, host.ActualHeight)); // Nixie 1.23.1: larger in a large player (the host's SizeChanged comes here)
		var margin = new Thickness(0, 0, row.Margin.Right, row.Margin.Bottom + row.ActualHeight + NextGap);
		if (board.Margin != margin)
		{
			board.Margin = margin;
		}

		board.Visibility = Visibility.Visible;
		if (!dress.Stood)
		{
			// the marquee's bulbs chase once as it comes up (never while motion is off)
			dress.Stood = true;
			board.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, board.Chase);
		}
	}
}
