using CommunityToolkit.WinUI;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentFin.Controls;

/// <summary>Seaglass: Home's hero, see HomeHero.xaml.</summary>
public sealed partial class HomeHero : UserControl
{
	public static readonly TimeSpan AdvanceEvery = TimeSpan.FromSeconds(7);
	public static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(600);
	private const int BackdropWidth = 1920;

	private readonly DispatcherTimer _timer = new() { Interval = AdvanceEvery };
	private IReadOnlyList<HeroSlide> _slides = [];
	private int _index = -1;
	private bool _pointerIn;
	private bool _focusIn;
	private bool _paused;
	private Uri? _shown;
	private string? _shownHash;

	[GeneratedDependencyProperty]
	public partial IReadOnlyList<HeroSlide>? Slides { get; set; }

	/// <summary>1.25.1: Play was pressed on this slide: Home keeps it where it is while its title is under way (<see cref="HomeViewModel.PlayedFromHero"/>).</summary>
	public event Action<HeroSlide>? Played;

	public HomeHero()
	{
		InitializeComponent();
		PlayAhead.SetPlays(PlayButton, true); // play start (124): the backend starts ahead when the pointer or the keyboard comes here
		HeroKeys.Attach(this); // Nixie 1.12.2 (rows, F4): the keyboard on the hero shows it whole; Down to the rows
		Visibility = Visibility.Collapsed;
		_timer.Tick += (_, _) =>
		{
			if (!App.IsClosing) // 1.7.3 fix round (the close crash's class): nothing in the window's teardown
			{
				Advance();
			}
		};
		Loaded += (_, _) =>
		{
			// 1.2.0: a share of the window's height, as the item pages' hero (HeroLayout)
			if (XamlRoot is { } root)
			{
				root.Changed += OnRootChanged;
			}

			Resize();
			SafeMotion.Subscribe(OnGlassModeChanged);
			UpdateTimer();
			// the backdrop is set only while the hero is on screen (Show), so coming back to Home puts its slide behind it again
			if (_shown is not null)
			{
				AmbientBackdrop.Set(_shown, _shownHash);
			}
		};
		Unloaded += (_, _) =>
		{
			if (XamlRoot is { } root)
			{
				root.Changed -= OnRootChanged;
			}

			SafeMotion.Unsubscribe(OnGlassModeChanged);
			_timer.Stop();
			if (AmbientBackdrop.Current is { } current && current == _shown)
			{
				AmbientBackdrop.Set(null);
			}
		};
		// Nixie 1.12.3 (the window hunt's W-m2): the pager on a line of its own when the buttons would reach it
		Root.SizeChanged += (_, _) => FitPager();
		Actions.SizeChanged += (_, _) => FitPager();
		SlideControls.SizeChanged += (_, _) => FitPager();
	}

	/// <summary>The words' own bottom margin (HomeHero.xaml).</summary>
	private const double WordsBottom = 36;

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-m2): at 500 px the pager (pause, previous, the dots, next) lay over More info, and a click on
	/// its left half landed on the pager. When Play and More info would reach it, the words stand above it (HeroLayout.PagerBelow).
	/// </summary>
	private void FitPager()
	{
		if (App.IsClosing)
		{
			return;
		}

		var pager = SlideControls.Visibility == Visibility.Visible ? SlideControls.ActualWidth : 0;
		var below = HeroLayout.PagerBelow(Root.ActualWidth, Words.Margin.Left, Actions.ActualWidth, pager, SlideControls.Margin.Right);
		var bottom = HeroLayout.WordsBottom(WordsBottom, below, SlideControls.Margin.Bottom, SlideControls.ActualHeight);
		if (Words.Margin.Bottom != bottom)
		{
			Words.Margin = new Thickness(Words.Margin.Left, Words.Margin.Top, Words.Margin.Right, bottom);
		}
	}

	partial void OnSlidesChanged(IReadOnlyList<HeroSlide>? newValue)
	{
		if (_index >= 0 && _index < _slides.Count && newValue is not null && HeroSlides.SameButPlaces(_slides, newValue))
		{
			_slides = newValue;
			ShowPlay(_slides[_index]); // 1.25.1: only where a title was stopped changed: the slide stays as it is, and the keyboard
			return;
		}

		var previousKey = _index >= 0 && _index < _slides.Count ? _slides[_index].Key : (Guid?)null; // 1.25.1: by its show: its next episode is the same slide
		_slides = newValue ?? [];
		Visibility = _slides.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		BuildDots();
		if (_slides.Count == 0)
		{
			_index = -1;
			_timer.Stop();
			return;
		}

		// keep the slide the viewer is on when a refresh still has it
		var keep = previousKey is null ? -1 : _slides.ToList().FindIndex(s => s.Key == previousKey);
		Show(keep >= 0 ? keep : 0, animate: _index >= 0);
		UpdateTimer();
	}

	private void OnGlassModeChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(UpdateTimer);

	private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

	private void Resize()
	{
		var height = HeroLayout.Height(XamlRoot?.Size.Height ?? 0, HeroLayout.HomeShare);
		Root.Height = height;
		var compact = HeroLayout.IsCompact(height);
		Logo.MaxHeight = compact ? 88 : 120;
		Words.Spacing = compact ? 8 : 12;
	}

	/// <summary>Auto-advance runs only with several slides, motion allowed, and no pointer or focus in the hero.</summary>
	private void UpdateTimer()
	{
		if (_slides.Count > 1 && SafeMotion.Allowed && !_paused && !_pointerIn && !_focusIn && IsLoaded)
		{
			_timer.Stop();
			_timer.Start();
		}
		else
		{
			_timer.Stop();
		}
	}

	private void Advance() => Show((_index + 1) % _slides.Count, animate: true);

	private void BuildDots()
	{
		Dots.Children.Clear();
		Dots.Visibility = PauseButton.Visibility = PreviousButton.Visibility = NextButton.Visibility =
			_slides.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
		Dots.KeyDown -= Dots_KeyDown;
		Dots.KeyDown += Dots_KeyDown;
		for (var i = 0; i < _slides.Count; i++)
		{
			var at = i;
			// 1.2.0: a 32 px target (Nixie button review, I20; it was 22) with no gap between dots
			var dot = new Button
			{
				Width = HeroDots.TargetSize, Height = HeroDots.TargetSize, Padding = new Thickness(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
				BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(HeroDots.TargetSize / 2),
				Content = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Microsoft.UI.Colors.White), Opacity = 0.45 },
			};
			AutomationProperties.SetName(dot, $"Slide {i + 1} of {_slides.Count}: {_slides[i].Title}");
			dot.IsTabStop = false;
			dot.Click += (_, _) => { Show(at, animate: true); UpdateTimer(); };
			Dots.Children.Add(dot);
		}
	}

	private void Show(int index, bool animate)
	{
		if (index < 0 || index >= _slides.Count)
		{
			return;
		}

		var slide = _slides[index];
		_index = index;
		for (var i = 0; i < Dots.Children.Count; i++)
		{
			var ellipse = (Microsoft.UI.Xaml.Shapes.Ellipse)((Button)Dots.Children[i]).Content;
			((Button)Dots.Children[i]).IsTabStop = i == index;
			ellipse.Opacity = i == index ? 1 : 0.45;
			ellipse.Width = ellipse.Height = i == index ? 10 : 8;
			// 1.2.0 (Nixie button review, I20): Narrator hears which slide is shown, not only the eye (the dot's size)
			AutomationProperties.SetItemStatus(Dots.Children[i], i == index ? "Current slide" : "");
		}

		var baseUrl = SessionInfo.BaseUrl ?? "";
		var backdrop = slide.BackdropUri(baseUrl, BackdropWidth);
		var next = Services.SiloPictures.Bitmap(backdrop, BackdropWidth); // 1.11 (S9): a Silo picture from Nixie's cache
		if (next is null)
		{
			next = new BitmapImage { DecodePixelWidth = BackdropWidth };
			next.UriSource = backdrop;
		}
		_shown = backdrop;
		_shownHash = slide.BackdropBlurHash;
		if (IsLoaded) // a hero that is off screen must not overwrite another page's backdrop; Loaded sets it again
		{
			AmbientBackdrop.Set(backdrop, slide.BackdropBlurHash);
		}

		// the new image fades in over the old one; the old one then takes its place
		var fade = animate ? FadeTime : TimeSpan.Zero;
		BackdropTop.Opacity = 0;
		BackdropTop.Source = next;
		// fade in once the picture has arrived, so a slow server shows the old backdrop, not a blank
		// 1.7.5 (fx3): nothing once the app is closing (a picture that arrives in the window's teardown)
		next.ImageOpened += UiDispatch.Routed("Home's hero's backdrop", () =>
		{
			if (ReferenceEquals(BackdropTop.Source, next))
			{
				Fade(BackdropTop, 0, 1, fade, () => { BackdropBottom.Source = next; BackdropTop.Opacity = 0; });
			}
		});

		TitleText.Text = slide.Title;
		// 1.13 (D1): Home's top pick says why (Narrator hears it as "Made by Nixie · More like Heat")
		PickLine.Visibility = slide.IsPick ? Visibility.Visible : Visibility.Collapsed;
		PickReason.Text = slide.Reason ?? "";
		AutomationProperties.SetName(PickReason, slide.IsPick ? HeroSlides.PickLine(slide.Reason!) : "");
		MetaText.Text = slide.Meta;
		MetaText.Visibility = string.IsNullOrEmpty(slide.Meta) ? Visibility.Collapsed : Visibility.Visible;
		OverviewText.Text = slide.Overview;
		OverviewText.Visibility = string.IsNullOrEmpty(slide.Overview) ? Visibility.Collapsed : Visibility.Visible;
		ShowPlay(slide);
		AutomationProperties.SetName(MoreInfoButton, $"More info about {slide.Title}");

		if (slide.LogoUri(baseUrl, 600) is { } logo)
		{
			Logo.Source = Services.SiloPictures.Bitmap(logo, 600) ?? new BitmapImage { DecodePixelWidth = 600, UriSource = logo }; // 1.11 (S9)
			Logo.Visibility = Visibility.Visible;
			// the logo stands for the title; Narrator still gets it from the buttons and the landmark
			TitleText.Visibility = Visibility.Collapsed;
		}
		else
		{
			Logo.Source = null;
			Logo.Visibility = Visibility.Collapsed;
			TitleText.Visibility = Visibility.Visible;
		}

		if (animate)
		{
			Fade(Words, 0, 1, fade, null);
		}
	}

	private void ShowPlay(HeroSlide slide)
	{
		// 1.2.0 (Nixie button review, I16): the item pages' words, "Resume at 12:34" or "Play"; named as a card's Play is
		PlayText.Text = ItemLabels.PlayLabel(slide.Dto);
		AutomationProperties.SetName(PlayButton, ItemLabels.PlayAction(slide.Dto) is { Length: > 4 } name ? name : $"Play {slide.Title}");
	}

	private static void Fade(UIElement target, double from, double to, TimeSpan duration, Action? done)
	{
		if (duration == TimeSpan.Zero)
		{
			target.Opacity = to;
			done?.Invoke();
			return;
		}

		var animation = new DoubleAnimation { From = from, To = to, Duration = duration, EnableDependentAnimation = true };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Opacity");
		var board = new Storyboard();
		board.Children.Add(animation);
		// 1.7.5 (fx3): a fade that ends in the window's teardown sets nothing there
		board.Completed += UiDispatch.Frame("Home's hero's fade", () =>
		{
			target.Opacity = to;
			done?.Invoke();
		});
		board.Begin();
	}

	private void Play_Click(object sender, RoutedEventArgs e)
	{
		if (_index >= 0)
		{
			Played?.Invoke(_slides[_index]);
			_ = App.Commands.PlayDto(_slides[_index].Dto);
		}
	}

	private void MoreInfo_Click(object sender, RoutedEventArgs e)
	{
		if (_index >= 0)
		{
			App.Commands.DisplayDto(_slides[_index].Dto);
		}
	}

	/// <summary>
	/// 1.2.0 (1.1.3 UX audit, interaction item 13): a click on the artwork, the title or the words opens the slide's
	/// item, as More info does (and as a streaming app's billboard does); the buttons and the dots do their own thing.
	/// </summary>
	private void Root_Tapped(object sender, TappedRoutedEventArgs e)
	{
		if (_index < 0 || HeroClick.OnAControl(e.OriginalSource as DependencyObject, Root))
		{
			return;
		}

		App.Commands.DisplayDto(_slides[_index].Dto);
		e.Handled = true;
	}

	// a click between the dots is not a click on the artwork
	private void SlideControls_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

	private void PreviousButton_Click(object sender, RoutedEventArgs e) => Step(-1);

	private void NextButton_Click(object sender, RoutedEventArgs e) => Step(1);

	private void Step(int delta)
	{
		if (_slides.Count > 1)
		{
			Show(HeroDots.Step(_index, _slides.Count, delta), animate: true);
			UpdateTimer();
		}
	}

	/// <summary>Seaglass scrolling: the dots are one control: the Tab stop is the dot of the slide shown (see <see cref="Show"/>), Left/Right/Home/End pick a slide.</summary>
	private void Dots_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		var target = HeroDots.KeyTarget(e.Key, _index, _slides.Count);
		if (target is not { } index)
		{
			return;
		}

		e.Handled = true;
		Show(index, animate: true);
		UpdateTimer();
		if (Dots.Children[index] is Button dot)
		{
			dot.Focus(FocusState.Keyboard);
		}
	}

	private void PauseButton_Click(object sender, RoutedEventArgs e)
	{
		_paused = !_paused;
		PauseIcon.Glyph = _paused ? "" : "";
		var name = _paused ? "Play slideshow" : "Pause slideshow";
		AutomationProperties.SetName(PauseButton, name);
		ToolTipService.SetToolTip(PauseButton, name);
		UpdateTimer();
	}

	private void Root_PointerEntered(object sender, PointerRoutedEventArgs e) { _pointerIn = true; UpdateTimer(); }

	private void Root_PointerExited(object sender, PointerRoutedEventArgs e) { _pointerIn = false; UpdateTimer(); }

	private void Root_GotFocus(object sender, RoutedEventArgs e) { _focusIn = true; UpdateTimer(); }

	private void Root_LostFocus(object sender, RoutedEventArgs e)
	{
		_focusIn = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is DependencyObject focused && IsInside(focused);
		UpdateTimer();
	}

	private bool IsInside(DependencyObject element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, Root))
			{
				return true;
			}
		}
		return false;
	}
}

/// <summary>1.2.0: whether a click on the hero landed on one of its controls (a button: Play, More info, the dots, pause, the arrows).</summary>
internal static class HeroClick
{
	public static bool OnAControl(DependencyObject? source, DependencyObject hero) =>
		OnAControl(source, hero, VisualTreeHelper.GetParent, node => node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase);

	/// <summary>174-sessions (BS-m4): the walk on any tree (the tests walk one of their own: a real pointer's click can't be made off-screen).</summary>
	internal static bool OnAControl<T>(T? source, T hero, Func<T, T?> parent, Func<T, bool> isButton) where T : class
	{
		for (var node = source; node is not null && !ReferenceEquals(node, hero); node = parent(node))
		{
			if (isButton(node))
			{
				return true;
			}
		}

		return false;
	}
}

/// <summary>Seaglass scrolling: which slide a key picks on the hero's dots (Left/Right by one, no wrap; Home/End).</summary>
internal static class HeroDots
{
	/// <summary>1.2.0: the previous or next slide's index for the arrow buttons, round from the last to the first and back.</summary>
	public static int Step(int current, int count, int delta) =>
		count <= 0 ? -1 : (((current + delta) % count) + count) % count;

	/// <summary>1.2.0: each dot's target (Nixie button review, I20: 32 px, above the WCAG 2.5.8 floor of 24; the dot drawn
	/// in it stays 8 px, 10 for the slide shown); the dots have no gap (HomeHero.xaml).</summary>
	public const double TargetSize = 32;

	public static int? KeyTarget(Windows.System.VirtualKey key, int current, int count)
	{
		if (count <= 1)
		{
			return null;
		}

		return key switch
		{
			Windows.System.VirtualKey.Left => Math.Max(0, current - 1),
			Windows.System.VirtualKey.Right => Math.Min(count - 1, current + 1),
			Windows.System.VirtualKey.Home => 0,
			Windows.System.VirtualKey.End => count - 1,
			_ => null,
		};
	}
}
