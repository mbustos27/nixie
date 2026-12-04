using CommunityToolkit.WinUI;
using DevWinUI;

namespace FluentFin.Controls;

public partial class LoadingImage : ImageEx
{
	[GeneratedDependencyProperty(DefaultValue = "")]
	public partial string Glyph { get; set; }

	public LoadingImage()
	{
		DefaultStyleKey = typeof(LoadingImage);
		Services.HarnessFrames.Track(this); // Nixie 1.9 (the scroll stream): counted by the harness's frame clock (dev builds only)
	}

	// 1.11 (silo, S9): a Silo picture given as an address (not a bitmap) comes from Nixie's own cache too; anything else as before
	protected override Task<Microsoft.UI.Xaml.Media.ImageSource> ProvideCachedResourceAsync(Uri imageUri, CancellationToken token) =>
		Services.SiloPictures.Bitmap(imageUri) is { } silo ? Task.FromResult<Microsoft.UI.Xaml.Media.ImageSource>(silo) : base.ProvideCachedResourceAsync(imageUri, token);
}
