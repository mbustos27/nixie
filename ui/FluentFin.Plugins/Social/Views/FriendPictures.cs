using System;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Plugins.Social.Views;

/// <summary>The pictures on the Friends page: the library's own item's, drawn by the app as everywhere else.</summary>
public static class FriendPictures
{
	/// <summary>Set by the app: an item's picture of one kind, at a height.</summary>
	public static Func<BaseItemDto, ImageType, double, ImageSource?>? Draw { get; set; }

	// Items, not the pictures, are bound: x:Bind doesn't call a function whose argument is null, and the last title's picture would stay
	public static readonly DependencyProperty PosterOfProperty = DependencyProperty.RegisterAttached("PosterOf", typeof(BaseItemDto), typeof(FriendPictures), new PropertyMetadata(null, (d, e) =>
	{
		if (d is Image image)
		{
			image.Source = Poster(e.NewValue as BaseItemDto);
		}
	}));

	public static BaseItemDto? GetPosterOf(DependencyObject element) => element.GetValue(PosterOfProperty) as BaseItemDto;

	public static void SetPosterOf(DependencyObject element, BaseItemDto? value) => element.SetValue(PosterOfProperty, value);

	/// <summary>Null (the plain tile behind it stays) while the title isn't found, and when it has no picture.</summary>
	public static ImageSource? Poster(BaseItemDto? item) => item is null ? null : Draw?.Invoke(item, ImageType.Primary, 420);

	/// <summary>The wide picture behind a friend who watches; null: their card's calm version.</summary>
	public static ImageSource? Backdrop(BaseItemDto? item) => item is { BackdropImageTags.Count: > 0 } || item is { ParentBackdropImageTags.Count: > 0 } ? Draw?.Invoke(item, ImageType.Backdrop, 720) : null;
}

/// <summary>What a friend's card looks like as the page's hero and as one of many, and which button is the page's one accent button.</summary>
public static class FriendLook
{
	public static Style? Button(bool isPrimary) => Style(isPrimary ? "NixiePrimaryButtonStyle" : "NixieButtonStyle");

	private static Style? Style(string key) => Application.Current.Resources.TryGetValue(key, out var style) ? style as Style : null;

	public static Visibility When(bool one, bool other) => one && other ? Visibility.Visible : Visibility.Collapsed;

	public static double Poster(bool hero) => hero ? 200 : 104;

	/// <summary>The initial is large while it is all there is to look at, and small beside a picture.</summary>
	public static double Face(bool hero, bool title) => !hero ? 56 : title ? 64 : 112;

	public static double Letter(bool hero, bool title) => !hero ? 24 : title ? 28 : 48;

	public static double Dot(bool hero) => hero ? 22 : 16;

	public static double NameSize(bool hero, bool title) => !hero ? 22 : title ? 26 : 44;

	public static double TitleSize(bool hero) => hero ? 40 : 20;

	/// <summary>A hero without a title: what they see stands beside who they are, where there is room.</summary>
	public static bool Calm(bool hero, bool title) => hero && !title;

	/// <summary>Room for the picture behind a hero; the calm version is as high as its words.</summary>
	public static double Height(bool hero, bool title) => hero && title ? 520 : 0;
}
