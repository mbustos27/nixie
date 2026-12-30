using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace FluentFin.Plugins.Social.Views;

/// <summary>
/// A part of the Friends page that each layout theme draws in its own way (Styles\Friends.xaml, and the theme's dictionary over it): a friend's
/// card (FriendsHeroStyle), a section with a heading (FriendsBoardStyle), and what stands behind the page's top (FriendsStageStyle).
/// </summary>
public sealed partial class FriendFrame : ContentControl
{
	public static readonly DependencyProperty ArtProperty = DependencyProperty.Register(nameof(Art), typeof(ImageSource), typeof(FriendFrame), new PropertyMetadata(null, (d, _) => ((FriendFrame)d).OnArt()));

	public static readonly DependencyProperty ArtOfProperty = DependencyProperty.Register(nameof(ArtOf), typeof(Jellyfin.Sdk.Generated.Models.BaseItemDto), typeof(FriendFrame), new PropertyMetadata(null, (d, e) => ((FriendFrame)d).Art = FriendPictures.Backdrop(e.NewValue as Jellyfin.Sdk.Generated.Models.BaseItemDto)));

	public static readonly DependencyProperty ArtVisibilityProperty = DependencyProperty.Register(nameof(ArtVisibility), typeof(Visibility), typeof(FriendFrame), new PropertyMetadata(Visibility.Collapsed));

	public static readonly DependencyProperty NoArtVisibilityProperty = DependencyProperty.Register(nameof(NoArtVisibility), typeof(Visibility), typeof(FriendFrame), new PropertyMetadata(Visibility.Visible));

	public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(nameof(Heading), typeof(string), typeof(FriendFrame), new PropertyMetadata(""));

	public static readonly DependencyProperty IsDarkOverArtProperty = DependencyProperty.Register(nameof(IsDarkOverArt), typeof(bool), typeof(FriendFrame), new PropertyMetadata(false, (d, _) => ((FriendFrame)d).OnArt()));

	public static readonly DependencyProperty IsHeroProperty = DependencyProperty.Register(nameof(IsHero), typeof(bool), typeof(FriendFrame), new PropertyMetadata(true, (d, _) => ((FriendFrame)d).OnHero()));

	public static readonly DependencyProperty HeroInsideProperty = DependencyProperty.Register(nameof(HeroInside), typeof(Thickness), typeof(FriendFrame), new PropertyMetadata(new Thickness(32, 36, 32, 28), (d, _) => ((FriendFrame)d).OnHero()));

	public static readonly DependencyProperty InsideProperty = DependencyProperty.Register(nameof(Inside), typeof(Thickness), typeof(FriendFrame), new PropertyMetadata(new Thickness(32, 36, 32, 28)));

	public static readonly DependencyProperty CardVisibilityProperty = DependencyProperty.Register(nameof(CardVisibility), typeof(Visibility), typeof(FriendFrame), new PropertyMetadata(Visibility.Collapsed));

	public FriendFrame()
	{
		IsTabStop = false;
		HorizontalContentAlignment = HorizontalAlignment.Stretch;
	}

	/// <summary>The page's hero (one or two friends), or one card of many.</summary>
	public bool IsHero { get => (bool)GetValue(IsHeroProperty); set => SetValue(IsHeroProperty, value); }

	/// <summary>A theme's room around a hero's words (Cinematic: none at the sides, they stand on the page).</summary>
	public Thickness HeroInside { get => (Thickness)GetValue(HeroInsideProperty); set => SetValue(HeroInsideProperty, value); }

	public Thickness Inside { get => (Thickness)GetValue(InsideProperty); private set => SetValue(InsideProperty, value); }

	/// <summary>For a theme that draws a plate behind a card of many, and none behind a hero.</summary>
	public Visibility CardVisibility { get => (Visibility)GetValue(CardVisibilityProperty); private set => SetValue(CardVisibilityProperty, value); }

	private void OnHero() => (Inside, CardVisibility) = IsHero ? (HeroInside, Visibility.Collapsed) : (new Thickness(20), Visibility.Visible);

	/// <summary>The title whose backdrop is <see cref="Art"/>.</summary>
	public Jellyfin.Sdk.Generated.Models.BaseItemDto? ArtOf { get => (Jellyfin.Sdk.Generated.Models.BaseItemDto?)GetValue(ArtOfProperty); set => SetValue(ArtOfProperty, value); }

	/// <summary>The backdrop of what the friend watches; null: the theme's calm version.</summary>
	public ImageSource? Art { get => (ImageSource?)GetValue(ArtProperty); set => SetValue(ArtProperty, value); }

	public Visibility ArtVisibility { get => (Visibility)GetValue(ArtVisibilityProperty); private set => SetValue(ArtVisibilityProperty, value); }

	public Visibility NoArtVisibility { get => (Visibility)GetValue(NoArtVisibilityProperty); private set => SetValue(NoArtVisibilityProperty, value); }

	/// <summary>A section's name, as it is said; the theme writes it its own way.</summary>
	public string Heading { get => (string)GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }

	/// <summary>Set by a theme whose shade over the picture is dark in Light too: the words on it are the dark side's then.</summary>
	public bool IsDarkOverArt { get => (bool)GetValue(IsDarkOverArtProperty); set => SetValue(IsDarkOverArtProperty, value); }

	private void OnArt()
	{
		(ArtVisibility, NoArtVisibility) = Art is null ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
		if (IsDarkOverArt)
		{
			RequestedTheme = Art is null ? ElementTheme.Default : ElementTheme.Dark;
		}
	}
}

/// <summary>One of a row of choices: a plain button (no arrow key picks it on the way past) that shows which one holds.</summary>
public sealed partial class FriendChoice : Button
{
	public static readonly DependencyProperty IsChosenProperty = DependencyProperty.Register(nameof(IsChosen), typeof(bool), typeof(FriendChoice), new PropertyMetadata(false, (d, _) => ((FriendChoice)d).Show()));

	public bool IsChosen { get => (bool)GetValue(IsChosenProperty); set => SetValue(IsChosenProperty, value); }

	protected override void OnApplyTemplate()
	{
		base.OnApplyTemplate();
		Show();
	}

	private void Show() => VisualStateManager.GoToState(this, IsChosen ? "Chosen" : "NotChosen", false);
}

/// <summary>
/// A line whose theme may write it in capitals (Drive-in's boards have no small letters): the style says so with <c>FriendText.Upper</c>, and the
/// line keeps its own words for Narrator.
/// </summary>
public static class FriendText
{
	public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(FriendText), new PropertyMetadata("", (d, _) => Write(d)));

	public static readonly DependencyProperty UpperProperty = DependencyProperty.RegisterAttached("Upper", typeof(bool), typeof(FriendText), new PropertyMetadata(false, (d, _) =>
	{
		if (GetText(d) is { Length: > 0 }) // a line that gives its words the plain way keeps them
		{
			Write(d);
		}
	}));

	public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

	public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

	public static bool GetUpper(DependencyObject element) => (bool)element.GetValue(UpperProperty);

	public static void SetUpper(DependencyObject element, bool value) => element.SetValue(UpperProperty, value);

	private static void Write(DependencyObject element)
	{
		if (element is TextBlock line)
		{
			var text = GetText(line) ?? "";
			line.Text = GetUpper(line) ? text.ToUpper(CultureInfo.CurrentCulture) : text;
			AutomationProperties.SetName(line, text);
		}
	}
}

/// <summary>
/// A friend's card inside: who they are and what they do, then what they see. Under each other, the second at the bottom; beside each other in
/// a hero without a picture, where the right half would stand empty.
/// </summary>
public sealed partial class HeroParts : Panel
{
	private const double Down = 20, Across = 40, Second = 480;

	public static readonly DependencyProperty IsCalmProperty = DependencyProperty.Register(nameof(IsCalm), typeof(bool), typeof(HeroParts), new PropertyMetadata(false, (d, _) => ((HeroParts)d).InvalidateMeasure()));

	public bool IsCalm { get => (bool)GetValue(IsCalmProperty); set => SetValue(IsCalmProperty, value); }

	private bool _beside;

	protected override Size MeasureOverride(Size availableSize)
	{
		var room = double.IsInfinity(availableSize.Width) ? Second : availableSize.Width;
		_beside = IsCalm && Children.Count == 2 && Children[1].Visibility == Visibility.Visible && FluentFin.Core.Social.FriendsLayout.ChoicesBeside(room);
		double height = 0;
		for (var i = 0; i < Children.Count; i++)
		{
			Children[i].Measure(new Size(!_beside ? room : i == 0 ? room - Second - Across : Second, double.PositiveInfinity));
			var one = Children[i].DesiredSize.Height;
			height = _beside ? Math.Max(height, one) : height + one + (i > 0 && one > 0 ? Down : 0);
		}

		return new Size(room, height);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		if (_beside)
		{
			Children[0].Arrange(new Rect(0, 0, finalSize.Width - Second - Across, finalSize.Height));
			Children[1].Arrange(new Rect(finalSize.Width - Second, 0, Second, finalSize.Height));
			return finalSize;
		}

		var under = Children.Count > 1 ? Children[1].DesiredSize.Height : 0;
		if (Children.Count > 0)
		{
			Children[0].Arrange(new Rect(0, 0, finalSize.Width, Math.Max(0, finalSize.Height - under - (under > 0 ? Down : 0))));
		}

		if (Children.Count > 1)
		{
			Children[1].Arrange(new Rect(0, finalSize.Height - under, finalSize.Width, under));
		}

		return finalSize;
	}
}

/// <summary>A poster's place: as wide as it is given, and half again as high.</summary>
public sealed partial class PosterBox : Grid
{
	protected override Size MeasureOverride(Size availableSize)
	{
		var width = double.IsInfinity(availableSize.Width) ? FluentFin.Core.Social.FriendsLayout.MinPoster : availableSize.Width;
		var size = new Size(width, Math.Round(width * 1.5));
		base.MeasureOverride(size);
		return size;
	}
}

/// <summary>Posters in rows of whole columns that fill the width; an item takes as many columns as it holds titles.</summary>
public sealed partial class PosterRows : Panel
{
	public double Gap { get; set; } = FluentFin.Core.Social.FriendsLayout.PosterGap;

	private System.Collections.Generic.IReadOnlyList<(int Row, int Column, int Span)> _places = [];
	private double _width;

	private static int SpanOf(UIElement child) => (child as ContentPresenter)?.Content is FluentFin.Core.Social.SuggestionRow row ? row.Span : 1;

	private double WidthOf(int span) => (_width * span) + (Gap * (span - 1));

	protected override Size MeasureOverride(Size availableSize)
	{
		var room = double.IsInfinity(availableSize.Width) ? FluentFin.Core.Social.FriendsLayout.MinPoster : availableSize.Width;
		(var columns, _width) = FluentFin.Core.Social.FriendsLayout.Posters(room, gap: Gap);
		var spans = new int[Children.Count];
		for (var i = 0; i < spans.Length; i++)
		{
			spans[i] = SpanOf(Children[i]);
		}

		_places = FluentFin.Core.Social.FriendsLayout.Place(spans, columns);
		for (var i = 0; i < spans.Length; i++)
		{
			Children[i].Measure(new Size(WidthOf(_places[i].Span), double.PositiveInfinity));
		}

		return new Size(room, Lay(null));
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		Lay((child, at) => child.Arrange(at));
		return finalSize;
	}

	/// <summary>Goes over the rows, each as high as its highest item; the whole height.</summary>
	private double Lay(Action<UIElement, Rect>? put)
	{
		double y = 0;
		for (var first = 0; first < _places.Count && first < Children.Count;)
		{
			var end = first;
			double height = 0;
			for (; end < _places.Count && end < Children.Count && _places[end].Row == _places[first].Row; end++)
			{
				height = Math.Max(height, Children[end].DesiredSize.Height);
			}

			for (var i = first; i < end; i++)
			{
				put?.Invoke(Children[i], new Rect(_places[i].Column * (_width + Gap), y, WidthOf(_places[i].Span), height));
			}

			y += height + (end < Children.Count ? Gap : 0);
			first = end;
		}

		return y;
	}
}

/// <summary>The page's two columns (friends and the page's details, beside what friends sent: the second child), or all of it one under the other where there is no room for both (<see cref="FluentFin.Core.Social.FriendsLayout"/>).</summary>
public sealed partial class PageColumns : Panel
{
	private double _side, _lead;

	public static readonly DependencyProperty HasSideProperty = DependencyProperty.Register(nameof(HasSide), typeof(bool), typeof(PageColumns), new PropertyMetadata(true, (d, _) => ((PageColumns)d).InvalidateMeasure()));

	/// <summary>The second column has something in it.</summary>
	public bool HasSide { get => (bool)GetValue(HasSideProperty); set => SetValue(HasSideProperty, value); }

	private const double Gap = FluentFin.Core.Social.FriendsLayout.ColumnGap;

	protected override Size MeasureOverride(Size availableSize)
	{
		var room = double.IsInfinity(availableSize.Width) ? FluentFin.Core.Social.FriendsLayout.TwoColumnsFrom : availableSize.Width;
		_side = FluentFin.Core.Social.FriendsLayout.SideWidth(room, HasSide);
		_lead = _side > 0 ? room - _side - Gap : room;
		foreach (var child in Children)
		{
			child.Measure(new Size(IsBeside(child) ? _side : _lead, double.PositiveInfinity));
		}

		return new Size(room, Lay(null));
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		Lay((child, at) => child.Arrange(at));
		return finalSize;
	}

	private bool IsBeside(UIElement child) => _side > 0 && Children.Count > 1 && ReferenceEquals(child, Children[1]);

	/// <summary>Goes down the columns; the whole height.</summary>
	private double Lay(Action<UIElement, Rect>? put)
	{
		double y = 0, beside = 0;
		foreach (var child in Children)
		{
			var one = child.DesiredSize.Height;
			if (IsBeside(child))
			{
				put?.Invoke(child, new Rect(_lead + Gap, 0, _side, one));
				beside = one;
				continue;
			}

			y += y > 0 && one > 0 ? Gap : 0;
			put?.Invoke(child, new Rect(0, y, _lead, one));
			y += one;
		}

		return Math.Max(y, beside);
	}
}
