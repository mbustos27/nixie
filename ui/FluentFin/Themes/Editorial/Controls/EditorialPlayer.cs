using System.ComponentModel;
using FluentFin.Controls;
using FluentFin.Core.Mpv;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentFin.Themes.Editorial.Controls;

/// <summary>
/// Nixie 1.18: Editorial's paused chapter column. While the player is paused with its bars up, a column on the right lists the
/// item's chapters (the one playing lit, a click or Enter goes there, the video stays paused), so a paused player reads like a
/// page, as 1.3.0 promised. Set by the theme's PlayerTopBarStyle (<see cref="ColumnProperty"/>) on the shared top bar; the column
/// is added beside the bars in the player's own grid and taken off again with the style (a theme switch, leaving the page).
/// It shows by <see cref="ChapterBulbs.ColumnShows"/>; unpausing, a new item without chapters and a narrow window hide it, and
/// the keyboard goes back to the player if it was inside. Space still plays and pauses and Enter presses the focused chapter
/// (the router's rule for a bar button), so there is no focus trap.
/// </summary>
public static class EditorialPlayer
{
	/// <summary>The shared player parts this reads (MpvPlayerControls.xaml); EditorialThemeTests fails if they are renamed.</summary>
	public static readonly string[] Parts = ["TopBar", "BottomBar"];

	public static readonly DependencyProperty ColumnProperty =
		DependencyProperty.RegisterAttached("Column", typeof(bool), typeof(EditorialPlayer), new PropertyMetadata(false, (d, e) => Toggle(d, (bool)e.NewValue)));

	public static bool GetColumn(DependencyObject d) => (bool)d.GetValue(ColumnProperty);

	public static void SetColumn(DependencyObject d, bool value) => d.SetValue(ColumnProperty, value);

	private static readonly DependencyProperty ColumnHostProperty =
		DependencyProperty.RegisterAttached("ColumnHost", typeof(ChapterColumn), typeof(EditorialPlayer), new PropertyMetadata(null));

	private static void Toggle(DependencyObject d, bool on)
	{
		if (d is not FrameworkElement bar)
		{
			return;
		}

		if (!on)
		{
			(bar.GetValue(ColumnHostProperty) as ChapterColumn)?.Detach();
			bar.ClearValue(ColumnHostProperty);
			return;
		}

		void Attach()
		{
			if (!GetColumn(bar) || bar.GetValue(ColumnHostProperty) is not null)
			{
				return;
			}

			var column = new ChapterColumn(bar);
			bar.SetValue(ColumnHostProperty, column);
			column.Attach();
		}

		if (bar.IsLoaded)
		{
			Attach();
		}
		else
		{
			void Loaded(object sender, RoutedEventArgs e)
			{
				bar.Loaded -= Loaded;
				Attach();
			}

			bar.Loaded += Loaded;
		}
	}

	/// <summary>The column: a night panel, a heading, and one button per chapter in a scroller.</summary>
	internal sealed class ChapterColumn(FrameworkElement bar)
	{
		private MpvPlayerControls? _owner;
		private Panel? _parent;
		private Border? _root;
		private StackPanel? _list;
		private PropertyChangedEventHandler? _changed;
		private EventHandler? _chaptersChanged;
		private SizeChangedEventHandler? _resized;
		private int _current = -2;
		private string _key = "";

		public void Attach()
		{
			_owner = Find(bar);
			_parent = bar.Parent as Panel;
			if (_owner is null || _parent is null)
			{
				return;
			}

			_list = new StackPanel { Spacing = 2 };
			var heading = new TextBlock
			{
				Text = "CHAPTERS",
				FontSize = 12,
				CharacterSpacing = 140,
				FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
				Margin = new Thickness(0, 0, 0, 10),
				Foreground = (Brush)Application.Current.Resources["EditorialKickerBrush"],
			};
			AutomationProperties.SetAccessibilityView(heading, AccessibilityView.Raw);
			var stack = new Grid { RowSpacing = 0 };
			stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
			stack.Children.Add(heading);
			var scroller = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false };
			Grid.SetRow(scroller, 1);
			stack.Children.Add(scroller);
			_root = new Border
			{
				Width = ChapterBulbs.ColumnWidth,
				HorizontalAlignment = HorizontalAlignment.Right,
				VerticalAlignment = VerticalAlignment.Top,
				Margin = new Thickness(0, 112, 48, 176),
				Padding = new Thickness(20, 16, 12, 16),
				CornerRadius = new CornerRadius(8),
				Background = (Brush)Application.Current.Resources["EditorialPanelBrush"],
				Child = stack,
				Visibility = Visibility.Collapsed,
			};
			AutomationProperties.SetName(_root, "Chapters");
			// the player's root pauses on a click, toggles full screen on a double click and turns the wheel into the volume: on the
			// column a click is the chapter's, and the wheel scrolls the list
			_root.Tapped += (_, e) => e.Handled = true;
			_root.DoubleTapped += (_, e) => e.Handled = true;
			_root.PointerWheelChanged += (_, e) => e.Handled = true;
			_parent.Children.Add(_root);

			_changed = (_, e) =>
			{
				if (e.PropertyName is nameof(Core.Mpv.MpvControlsViewModel.IsPaused) or nameof(Core.Mpv.MpvControlsViewModel.ControlsVisible)
					or nameof(Core.Mpv.MpvControlsViewModel.PositionTicks) or nameof(Core.Mpv.MpvControlsViewModel.IsMini))
				{
					bar.DispatcherQueue.TryEnqueue(Refresh);
				}
			};
			_chaptersChanged = (_, _) => bar.DispatcherQueue.TryEnqueue(Refresh);
			_resized = (_, _) => Refresh();
			if (_owner.Controls is { } controls)
			{
				controls.PropertyChanged += _changed;
			}

			_owner.ChaptersChanged += _chaptersChanged;
			_owner.SizeChanged += _resized;
			Refresh();
		}

		public void Detach()
		{
			if (_owner is { } owner)
			{
				if (owner.Controls is { } controls && _changed is not null)
				{
					controls.PropertyChanged -= _changed;
				}

				if (_chaptersChanged is not null)
				{
					owner.ChaptersChanged -= _chaptersChanged;
				}

				if (_resized is not null)
				{
					owner.SizeChanged -= _resized;
				}
			}

			Hide();
			if (_root is not null)
			{
				_parent?.Children.Remove(_root);
			}

			_root = null;
			_owner = null;
		}

		private void Hide()
		{
			if (_root is not { } root || root.Visibility == Visibility.Collapsed)
			{
				return;
			}

			// the keyboard was inside: back to the player, so it has somewhere to be (Space and the keys work at once)
			var inside = root.XamlRoot is { } xaml && FocusManager.GetFocusedElement(xaml) is DependencyObject focused && IsInside(focused, root);
			root.Visibility = Visibility.Collapsed;
			if (inside)
			{
				_owner?.Focus(FocusState.Programmatic);
			}
		}

		private void Refresh()
		{
			if (_root is null || _owner?.Controls is not { } c || _list is null)
			{
				return;
			}

			var chapters = _owner.Chapters;
			if (c.IsMini || !ChapterBulbs.ColumnShows(c.IsPaused, c.ControlsVisible, chapters.Count, _owner.ActualWidth))
			{
				Hide();
				return;
			}

			// as tall as its chapters, never into the bars (112 above, 176 below), the list scrolling past that
			_root.MaxHeight = ChapterBulbs.ColumnMaxHeight(_owner.ActualHeight);
			var current = ChapterBulbs.CurrentIndex(chapters, c.PositionTicks);
			var key = string.Join('|', chapters.Select(ch => ch.StartTicks));
			if (key != _key)
			{
				_key = key;
				_current = -2;
				_list.Children.Clear();
				for (var i = 0; i < chapters.Count; i++)
				{
					_list.Children.Add(Row(chapters[i], i, chapters.Count));
				}
			}

			if (current != _current)
			{
				_current = current;
				for (var i = 0; i < _list.Children.Count; i++)
				{
					var lit = i == current;
					var button = (Button)_list.Children[i];
					((TextBlock)((Grid)button.Content).Children[1]).FontWeight = lit ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
					button.Background = lit ? LitRow() : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
					AutomationProperties.SetName(button, chapters[i].SpokenName.Replace(", playing now", "") + (lit ? ", playing now" : ""));
				}
			}

			if (_root.Visibility != Visibility.Visible)
			{
				_root.Visibility = Visibility.Visible;
			}
		}

		/// <summary>The chapter playing: the kicker's color (it follows the accent) at a quarter strength.</summary>
		private static SolidColorBrush LitRow()
		{
			var kicker = Application.Current.Resources["EditorialKickerBrush"] is SolidColorBrush b ? b.Color : Color.FromArgb(255, 255, 255, 255);
			return new SolidColorBrush(Color.FromArgb(0x40, kicker.R, kicker.G, kicker.B));
		}

		private Button Row(PlayerChapter chapter, int index, int count)
		{
			var time = new TextBlock { Text = chapter.Time, FontSize = 13, Width = 56 };
			var name = new TextBlock { Text = chapter.Name, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap };
			Grid.SetColumn(name, 1);
			var content = new Grid();
			content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			content.Children.Add(time);
			content.Children.Add(name);
			var button = new Button
			{
				Content = content,
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				Padding = new Thickness(8, 6, 8, 6),
				AllowFocusOnInteraction = false,
				Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
				BorderThickness = new Thickness(0),
			};
			AutomationProperties.SetName(button, chapter.SpokenName);
			AutomationProperties.SetPositionInSet(button, index + 1);
			AutomationProperties.SetSizeOfSet(button, count);
			var start = chapter.StartTicks;
			button.Click += (_, _) => _ = _owner?.Controls?.SeekTo(start);
			return button;
		}

		private static bool IsInside(DependencyObject node, DependencyObject root)
		{
			for (var n = node; n is not null; n = VisualTreeHelper.GetParent(n))
			{
				if (ReferenceEquals(n, root))
				{
					return true;
				}
			}

			return false;
		}

		private static MpvPlayerControls? Find(DependencyObject element)
		{
			for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node is MpvPlayerControls controls)
				{
					return controls;
				}
			}

			return null;
		}
	}
}
