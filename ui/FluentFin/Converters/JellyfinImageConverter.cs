using FluentFin.Core.Contracts.Services;
using Flurl;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentFin.Converters;

public partial class JellyfinImageConverter : IValueConverter
{
	public ImageType TypeRequest { get; set; } = ImageType.Primary;
	public double ImageHeight { get; set; } = 300;

	public object? Convert(object value, Type targetType, object parameter, string language)
	{
		if (value is not BaseItemDto { } dto)
		{
			return null;
		}

		return BaseItemDtoConverters.GetImage(dto, TypeRequest, ImageHeight);
	}

	public object ConvertBack(object value, Type targetType, object parameter, string language)
	{
		throw new NotSupportedException();
	}
}

public partial class JellyfinVirtualFolderImageConverter : IValueConverter
{
	private static IJellyfinClient _jellyfinClient = App.GetService<IJellyfinClient>();

	public object? Convert(object value, Type targetType, object parameter, string language)
	{
		if (value is not VirtualFolderInfo { } info)
		{
			return null;
		}
		var uri = Core.ServerImages.ItemImage(_jellyfinClient.BaseUrl, info.ItemId, "Primary"); // 1.11 (silo, S0)

		if (uri is null)
		{
			return null;
		}

		return Services.SiloPictures.Bitmap(uri) ?? new BitmapImage(uri); // 1.11 (silo, S9): a Silo picture from Nixie's cache
	}

	public object ConvertBack(object value, Type targetType, object parameter, string language)
	{
		throw new NotSupportedException();
	}
}

public partial class JellyfinPersonImageConverter : IValueConverter
{
	public double ImageHeight { get; set; } = 300;

	public object? Convert(object value, Type targetType, object parameter, string language)
	{
		if (value is not BaseItemPerson { } dto)
		{
			return null;
		}

		return BaseItemDtoConverters.GetImage(dto, ImageHeight);
	}

	public object ConvertBack(object value, Type targetType, object parameter, string language)
	{
		throw new NotSupportedException();
	}
}
