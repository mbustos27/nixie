using System.Globalization;
using System.Numerics;
using FluentFin.Converters;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentFin.Themes.DriveIn.Controls;

/// <summary>Drive-in: the motel sign (see ComingUpSign.xaml): NOW SHOWING, and the Up next board (Next Up; an entry opens its episode).</summary>
public sealed partial class ComingUpSign : UserControl
{
	public static readonly DependencyProperty ItemsProperty =
		DependencyProperty.Register(nameof(Items), typeof(IReadOnlyList<BaseItemViewModel>), typeof(ComingUpSign), new PropertyMetadata(null, (d, _) => ((ComingUpSign)d).BuildEntries()));

	public static readonly DependencyProperty IsNextUpKnownProperty =
		DependencyProperty.Register(nameof(IsNextUpKnown), typeof(bool), typeof(ComingUpSign), new PropertyMetadata(false, (d, _) => ((ComingUpSign)d).UpdateLink()));

	/// <summary>
	/// Next Up, in the server's order: the sign shows the first three or four, and "All of Up next (N)" counts and opens all of
	/// them (Nixie 1.7.3: the link's count comes from this list, so it never counts what the sign doesn't list).
	/// </summary>
	public IReadOnlyList<BaseItemViewModel>? Items { get => (IReadOnlyList<BaseItemViewModel>?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }

	/// <summary>
	/// Next Up is known: it has answered, and Home loaded with no problem (<see cref="KnowsNextUp"/>). Only then does an empty
	/// board say "Nothing up next"; until then it says nothing.
	/// </summary>
	public bool IsNextUpKnown { get => (bool)GetValue(IsNextUpKnownProperty); set => SetValue(IsNextUpKnownProperty, value); }

	// Nixie 1.13 (F5): Next up holds more than the sign's entries (its read stopped at its size): the link says "(24+)"
	public static readonly DependencyProperty HoldsMoreProperty =
		DependencyProperty.Register(nameof(HoldsMore), typeof(bool), typeof(ComingUpSign), new PropertyMetadata(false, (d, _) => ((ComingUpSign)d).UpdateLink()));

	/// <summary>Next up holds more than <see cref="Items"/> (Nixie 1.13: what "All of Up next" opens goes past them).</summary>
	public bool HoldsMore { get => (bool)GetValue(HoldsMoreProperty); set => SetValue(HoldsMoreProperty, value); }

	/// <summary>
	/// Nixie 1.7.3: the board's link and its empty line for <paramref name="count"/> items of Next Up: "All of Up next (N)" when
	/// there are any, "Nothing up next" when Next Up is known to be empty, neither while it isn't known.
	/// </summary>
	public static (string? Link, string? Empty) BoardText(int count, bool known, bool more = false) =>
		count > 0 ? (DriveInHome.AllUpNextText(count, more), null) : (null, known ? NothingUpNext : null);

	/// <summary>
	/// Whether an empty Next Up is known to be empty: it has answered, and Home's load is done with no problem (Loaded with
	/// nothing said, or Empty). A Next Up request that failed leaves the list empty too: then Home says "Some of Home couldn't
	/// be loaded", and the board doesn't claim there is nothing up next.
	/// </summary>
	public static bool KnowsNextUp(bool nextUpLoading, LoadStatus home, bool homeHasProblem) =>
		!nextUpLoading && (home == LoadStatus.Loaded && !homeHasProblem || home == LoadStatus.Empty);

	/// <summary>The board's line when Next Up is in and empty.</summary>
	public const string NothingUpNext = "Nothing up next";

	/// <summary>"All of Up next" was clicked.</summary>
	public event EventHandler? AllRequested;

	/// <summary>The arrow was clicked: the screen shows its next feature.</summary>
	public event EventHandler? NextFeatureRequested;

	private DriveInLayout? _layout;
	private bool _chased;
	private SpriteVisual? _glow;

	public ComingUpSign()
	{
		InitializeComponent();
		AutomationProperties.SetName(Arrow, "Now showing: next feature");
		Loaded += (_, _) =>
		{
			ApplyLayout(_layout);
			if (!_chased)
			{
				_chased = true;
				DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Board.Bulbs?.Chase());
			}
		};
		ArrowText.SizeChanged += (_, _) => UpdateGlow();
		Unloaded += (_, _) => { _glow?.Dispose(); _glow = null; Services.AccentTheme.Changed -= OnAccentChanged; };
		Loaded += (_, _) =>
		{
			Services.AccentTheme.Changed -= OnAccentChanged;
			Services.AccentTheme.Changed += OnAccentChanged;
			UpdateGlow(); // the review: a choice made while this page was away (Settings) shows when it comes back
		};
	}

	/// <summary>The keyboard on the first entry (Home's "N", Next Up).</summary>
	public bool FocusFirst() => Entries.Children.OfType<Button>().FirstOrDefault() is { } first && first.Focus(FocusState.Keyboard);

	/// <summary>Places the arrow and the board from the lot's layout (the control sits at the arrow's top left).</summary>
	public void ApplyLayout(DriveInLayout? layout)
	{
		_layout = layout;
		if (layout is null || !layout.HasSign)
		{
			Visibility = Visibility.Collapsed;
			return;
		}

		Visibility = Visibility.Visible;
		var arrow = layout.Arrow;
		var board = layout.Board;
		Width = Math.Max(arrow.Right, board.Right) - Math.Min(arrow.X, board.X);
		Height = board.Bottom - arrow.Y;
		Root.Width = Width;
		Root.Height = Height;
		// Nixie 1.23.1: in a large window the sign shows larger (layout.SignZoom): the arrow and the board are laid out at their
		// drawn size and shown that many times it, each from its top left corner, in the places the layout gives them
		var zoom = layout.SignZoom > 0 ? layout.SignZoom : 1;
		var scale = zoom == 1 ? null : new ScaleTransform { ScaleX = zoom, ScaleY = zoom };
		Arrow.RenderTransform = scale;
		Board.RenderTransform = zoom == 1 ? null : new ScaleTransform { ScaleX = zoom, ScaleY = zoom };
		arrow = new Windows.Foundation.Rect(arrow.X, arrow.Y, arrow.Width / zoom, arrow.Height / zoom);
		Arrow.Width = arrow.Width;
		Arrow.Height = arrow.Height;
		Canvas.SetLeft(Board, board.X - arrow.X);
		Canvas.SetTop(Board, board.Y - arrow.Y);
		Board.Width = board.Width / zoom;
		Board.Height = board.Height / zoom;
		Board.Padding = layout.Wide ? new Thickness(20, 34, 20, 30) : new Thickness(16, 30, 16, 24);
		Heading.FontSize = layout.Wide ? 26 : 20;
		Heading.Margin = new Thickness(0, 0, 0, layout.Wide ? 12 : 8);
		ArrowText.FontSize = layout.Wide ? 42 : 30;
		ArrowWords.Margin = new Thickness(arrow.Height / 2, 0, 0, 0);

		var tube = Tube(arrow.Width, arrow.Height);
		ArrowFace.Data = Geo(tube);
		ArrowHalo.Data = Geo(tube);
		ArrowGlow.Data = Geo(tube);
		ArrowCore.Data = Geo(tube);
		BuildEntries();
	}

	/// <summary>The arrow's outline: a sign pointing left at the screen (the concept's tube path).</summary>
	public static string Tube(double w, double h) => string.Create(CultureInfo.InvariantCulture,
		$"M{h / 2:0.#},2 L{w - 6:0.#},2 Q{w - 2:0.#},2 {w - 2:0.#},6 L{w - 2:0.#},{h - 6:0.#} Q{w - 2:0.#},{h - 2:0.#} {w - 6:0.#},{h - 2:0.#} L{h / 2:0.#},{h - 2:0.#} L4,{h / 2:0.#} Z");

	private static Geometry Geo(string data) => (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);

	private void UpdateLink()
	{
		var (link, empty) = BoardText(Items?.Count ?? 0, IsNextUpKnown, HoldsMore);
		AllLink.Content = link ?? "";
		AllLink.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
		EmptyText.Text = empty ?? "";
		EmptyText.Visibility = empty is null ? Visibility.Collapsed : Visibility.Visible;
	}

	/// <summary>
	/// The board's entries from <see cref="Items"/>. Nixie 1.12 (silo, B8: the review's Minor 4): the entries already on the board are filled
	/// again in place, as a row's repeater reuses its cards, so an entry that leaves (a show hidden from its menu) hands the keyboard to the one
	/// that takes its place: the menu, closing, gives the keyboard back to the same button, now that entry. When the board gets shorter, the
	/// entry with the keyboard is kept (at the new last place) and another one goes. They were made again each time, so the keyboard, given
	/// back to a button no longer on the board, went to the screen's Resume.
	/// </summary>
	private void BuildEntries()
	{
		var wide = _layout?.Wide ?? true;
		var items = (Items ?? []).Take(DriveInHome.SignEntries(wide)).ToList();
		var shown = Entries.Children.OfType<Button>().ToList();
		while (shown.Count > items.Count)
		{
			var gone = GoneIndex(shown.Count, items.Count, _keyboardAt);
			Entries.Children.Remove(shown[gone]);
			shown.RemoveAt(gone);
			if (_keyboardAt > gone)
			{
				_keyboardAt--;
			}
		}

		for (var i = 0; i < items.Count; i++)
		{
			var entry = i < shown.Count ? shown[i] : NewEntry();
			Fill(entry, items[i].Dto, wide);
			AutomationProperties.SetPositionInSet(entry, i + 1);
			AutomationProperties.SetSizeOfSet(entry, items.Count);
			if (i >= shown.Count)
			{
				Entries.Children.Add(entry);
			}
		}

		UpdateLink();
	}

	// 1.12 (B8): the entry the keyboard is on, or whose menu is open (its place on the board); -1 once the keyboard went elsewhere on the page
	private int _keyboardAt = -1;

	/// <summary>
	/// 1.12 (B8): which of <paramref name="shown"/> entries goes when the board is to show <paramref name="wanted"/> (fewer): the last, unless the
	/// keyboard is on an entry past the new end (<paramref name="keyboardAt"/>): then the one at the new last place goes, and the entry with the
	/// keyboard, filled again, takes that place.
	/// </summary>
	internal static int GoneIndex(int shown, int wanted, int keyboardAt) =>
		keyboardAt >= wanted && keyboardAt < shown && wanted > 0 ? wanted - 1 : shown - 1;

	/// <summary>The keyboard on the entry of <paramref name="id"/> (an Undo that put it back, from the notice); false when it isn't on the board.</summary>
	public bool FocusItem(Guid? id)
	{
		if (id is null || Entries.Children.OfType<Button>().FirstOrDefault(x => (x.Tag as Jellyfin.Sdk.Generated.Models.BaseItemDto)?.Id == id) is not { } entry)
		{
			return false;
		}

		entry.UpdateLayout();
		return entry.Focus(FocusState.Keyboard);
	}

	private Button NewEntry()
	{
		var button = new Button { Style = (Style)Application.Current.Resources["DriveInEntryButtonStyle"] };
		button.Click += (sender, _) =>
		{
			if ((sender as Button)?.Tag is Jellyfin.Sdk.Generated.Models.BaseItemDto dto)
			{
				App.Commands.DisplayDto(dto);
			}
		};
		button.GotFocus += (sender, _) => _keyboardAt = Entries.Children.IndexOf(sender as UIElement);
		// to another entry, or into its menu (a popup, not on the page): still the sign's; anywhere else on the page: not any more
		button.LosingFocus += (_, args) =>
		{
			if (args.NewFocusedElement is DependencyObject next && XamlRoot?.Content is { } page && IsUnder(next, page) && !IsUnder(next, Entries))
			{
				_keyboardAt = -1;
			}
		};
		return button;
	}

	private static bool IsUnder(DependencyObject element, DependencyObject ancestor)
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

	private static void Fill(Button button, Jellyfin.Sdk.Generated.Models.BaseItemDto dto, bool wide)
	{
		var grid = new Grid { ColumnSpacing = 14 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

		if (wide)
		{
			var thumb = new Grid { Width = 104, Height = 58, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(255, 0x2A, 0x10, 0x18)) };
			Services.PaletteTheme.Follow(thumb, (thumb.Background, false)); // 1.14: the placeholder in the palette shown, as the showtimes'
			thumb.Children.Add(new Image { Source = ItemArtworkConverters.Thumb(dto, 208), Stretch = Stretch.UniformToFill });
			thumb.Children.Add(new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)) });
			AutomationProperties.SetAccessibilityView(thumb, AccessibilityView.Raw);
			grid.Children.Add(thumb);
		}

		var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 5 };
		Grid.SetColumn(words, 1);
		words.Children.Add(new TextBlock
		{
			Text = DriveInHome.EntryTitle(dto),
			FontSize = wide ? 17 : 15,
			FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
			TextTrimming = TextTrimming.CharacterEllipsis,
			TextWrapping = TextWrapping.NoWrap,
		});
		// Nixie 1.23.1 (a long episode name): the tubes, then the name in the room that is left. In a horizontal StackPanel the
		// name was given all the width it asked for, so a long one never got its "…": it ran under the chevron and was cut there
		var second = new Grid { ColumnSpacing = 8 };
		second.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		second.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		var code = DriveInText.NixieCode(dto);
		if (code.Length > 0)
		{
			second.Children.Add(new NixieReadout { Text = code, DigitHeight = 22, Spoken = Core.ItemLabels.EpisodeCode(dto) });
		}

		var detail = new TextBlock
		{
			Text = DriveInHome.EntryDetail(dto),
			FontSize = 14,
			VerticalAlignment = VerticalAlignment.Center,
			Foreground = (Brush)Application.Current.Resources["DriveInBoardTextSecondaryBrush"],
			TextTrimming = TextTrimming.CharacterEllipsis,
			TextWrapping = TextWrapping.NoWrap,
		};
		Grid.SetColumn(detail, code.Length > 0 ? 1 : 0);
		Grid.SetColumnSpan(detail, code.Length > 0 ? 1 : 2);
		second.Children.Add(detail);
		words.Children.Add(second);
		grid.Children.Add(words);

		if (wide)
		{
			// what a click does, drawn (the whole entry is the button): the button system's 32 px square. Nixie 1.4.0 (the UX
			// review's X12): an entry opens its episode, as Home's next-up item does in every theme, so a chevron, not Play
			var cue = new Border
			{
				Width = 32,
				Height = 32,
				CornerRadius = new CornerRadius(8),
				BorderThickness = new Thickness(1),
				BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
				Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
				VerticalAlignment = VerticalAlignment.Center,
				Child = new FontIcon { Glyph = "", FontSize = 14 },
			};
			AutomationProperties.SetAccessibilityView(cue, AccessibilityView.Raw);
			Grid.SetColumn(cue, 2);
			grid.Children.Add(cue);
		}

		button.Content = grid;
		button.Padding = wide ? new Thickness(12, 9, 12, 9) : new Thickness(10, 7, 10, 7);
		var name = DriveInHome.UpNextName(dto);
		AutomationProperties.SetName(button, name);
		ToolTipService.SetToolTip(button, name);
		if (!ReferenceEquals(button.Tag, dto) || button.ContextFlyout is null)
		{
			button.ContextFlyout = new JellyfinFlyoutConverter { IncludePlay = true }.Convert(dto, typeof(object), null!, "") as FlyoutBase;
		}

		button.Tag = dto;
	}

	private void AllLink_Click(object sender, RoutedEventArgs e) => AllRequested?.Invoke(this, EventArgs.Empty);

	private void Arrow_Tapped(object sender, TappedRoutedEventArgs e) => NextFeatureRequested?.Invoke(this, EventArgs.Empty);

	/// <summary>The NOW SHOWING letters' one glow: a drop shadow of their own shape in coral (none in high contrast).</summary>
	// 1.14.2: the neon's glow follows Settings > Appearance > Accent color, live
	private void OnAccentChanged(object? sender, EventArgs e) => UpdateGlow();

	private void UpdateGlow()
	{
		if (BulbFrame.HighContrast() || ArrowText.ActualWidth <= 0)
		{
			ElementCompositionPreview.SetElementChildVisual(ArrowGlowHost, null);
			return;
		}

		// two glows of the letters' own shape (the theme guide allows four on a screen): a tight one and a wide one
		var compositor = ElementCompositionPreview.GetElementVisual(ArrowGlowHost).Compositor;
		var mask = ArrowText.GetAlphaMask();
		_glow?.Dispose();
		_glow = compositor.CreateSpriteVisual();
		_glow.RelativeSizeAdjustment = Vector2.One;
		foreach (var (blur, opacity) in new[] { (ArrowText.FontSize * 0.55, 0.85f), (ArrowText.FontSize * 0.16, 1f) })
		{
			var shadow = compositor.CreateDropShadow();
			shadow.Mask = mask;
			shadow.Color = Services.AccentTheme.InAccentHue(Color.FromArgb(255, 0xF0, 0x6A, 0x7E)); // 1.14.2: the neon follows the accent
			shadow.BlurRadius = (float)blur;
			shadow.Opacity = opacity;
			shadow.Offset = Vector3.Zero;
			var layer = compositor.CreateSpriteVisual();
			layer.RelativeSizeAdjustment = Vector2.One;
			layer.Shadow = shadow;
			_glow.Children.InsertAtTop(layer);
		}

		ElementCompositionPreview.SetElementChildVisual(ArrowGlowHost, _glow);
	}
}
