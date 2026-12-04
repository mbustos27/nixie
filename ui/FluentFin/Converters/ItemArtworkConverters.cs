using FluentFin.Core;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentFin.Converters;

/// <summary>
/// Seaglass: the pictures of the item pages, each decoded at the width it is drawn at (a 4K backdrop decoded in full costs
/// tens of megabytes). Which picture and where it is on the server is <see cref="ItemArtwork"/>'s; these only load it.
/// </summary>
public static class ItemArtworkConverters
{
	// 1.5 qacheck: one join for every address (a sub-path, a "/" at its end). 1.11 (silo, S0): ServerImages.Resolve, which is that join for
	// a path and takes an absolute URL (a Silo picture's signed one) as it is
	private static Uri? ToUri(string? path) => ServerImages.Resolve(SessionInfo.BaseUrl, path);

	// 1.11 (silo, S9): a Silo picture from Nixie's own cache (signed again when its URL expired)
	private static BitmapImage? Load(string? path, int decodeWidth) =>
		ToUri(path) is { } uri ? Services.SiloPictures.Bitmap(uri, decodeWidth) ?? new BitmapImage { DecodePixelWidth = decodeWidth, UriSource = uri } : null;

	/// <summary>
	/// Nixie 1.5 (season stream, review M1): <paramref name="next"/>, unless <paramref name="shown"/> is already that picture
	/// (the same address, decoded at the same width): a page that shows an item, then the server's copy of it (a season page
	/// opened from a pill), or the item again after a toggle, keeps its pictures instead of loading them again.
	/// </summary>
	public static ImageSource? Keep(ImageSource? shown, BitmapImage? next) =>
		shown is BitmapImage current && next is not null && Services.SiloPictures.SameSource(current, next) && current.DecodePixelWidth == next.DecodePixelWidth // 1.11 (S9): a Silo picture signed again is the same
			? current
			: next;

	public static BitmapImage? Backdrop(BaseItemDto? dto, int width) => Load(ItemArtwork.BackdropPath(dto, width), width);

	public static BitmapImage? Logo(BaseItemDto? dto, int width) => Load(ItemArtwork.LogoPath(dto, width), width);

	public static BitmapImage? Thumb(BaseItemDto? dto, int width) => Load(ItemArtwork.ThumbPath(dto, width), width);

	public static BitmapImage? Person(BaseItemPerson? person, int width) => Load(ItemArtwork.PersonPath(person, width), width);

	/// <summary>The small copy of the backdrop the window's ambient layer blurs (it is drawn about 64 px wide).</summary>
	public static Uri? AmbientBackdrop(BaseItemDto? dto) => ToUri(ItemArtwork.BackdropPath(dto, 400));

	public static Visibility HasLogo(BaseItemDto? dto) => ItemArtwork.HasLogo(dto) ? Visibility.Visible : Visibility.Collapsed;

	public static Visibility NoLogo(BaseItemDto? dto) => ItemArtwork.HasLogo(dto) ? Visibility.Collapsed : Visibility.Visible;
}
