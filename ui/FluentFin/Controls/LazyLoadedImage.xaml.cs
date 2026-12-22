using CommunityToolkit.WinUI;
using FluentFin.Core.Services;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;


namespace FluentFin.Controls;

#nullable disable

public sealed partial class LazyLoadedImage : UserControl
{
	public LazyLoadedImage()
	{
		InitializeComponent();

		// 1.7.5 (fx3): a fade that ends in the window's teardown sets nothing there
		ImageFadeIn.Completed += Services.UiDispatch.Frame("a picture's fade in", () =>
		{
			EnableBlurHash = false;
			BlurHashImageSource = null;
		});
		Loaded += (_, _) => Wait(); // one that failed while it was away
		Unloaded += (_, _) => _again?.Stop();
	}

	/// <summary>1.22: the title's name, drawn when there is no picture of it (empty: nothing is).</summary>
	[GeneratedDependencyProperty(DefaultValue = "")]
	public partial string Caption { get; set; }

	/// <summary>1.22: false where the card writes the name on its picture itself (Cinematic's title art).</summary>
	[GeneratedDependencyProperty(DefaultValue = true)]
	public partial bool ShowsName { get; set; }

	// 1.22: a picture that didn't come (a busy server, a dropped connection) is asked for twice more while its card shows; before, the
	// card stayed blank until the page was made again
	private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];
	private Microsoft.UI.Dispatching.DispatcherQueueTimer _again;
	private int _tries;
	private ImageSource _asked; // the picture asked for last
	private bool _failed;

	partial void OnImageSourceChanged(ImageSource newValue)
	{
		_again?.Stop();
		(_tries, _failed, _asked) = (0, false, newValue);
		Say(newValue is null ? PictureTally.Picture.None : PictureTally.Picture.Coming);
		Follow(newValue);
	}

	partial void OnCaptionChanged(string newValue) => Say(ImageSource is null ? PictureTally.Picture.None : PictureTally.Picture.Coming);

	partial void OnShowsNameChanged(bool newValue) => ShowName();

	partial void OnBlurHashImageSourceChanged(WriteableBitmap newValue) => ShowName();

	private void Say(PictureTally.Picture picture)
	{
		PictureTally.Note(Caption, picture);
		ShowName();
	}

	private void ShowName()
	{
		var show = ShowsName && Caption is { Length: > 0 } && (ImageSource is null || _failed);
		if (show)
		{
			FindName(nameof(NamePlate));
		}

		if (NamePlate is not null)
		{
			NamePlate.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
			NameGround.Opacity = EnableBlurHash && BlurHashImageSource is not null ? 0.6 : 1;
		}
	}

	// a Silo picture is filled by Nixie: its Image says nothing when none comes
	private async void Follow(ImageSource source)
	{
		if (SiloPictures.Came(source) is { } came && !await came && !App.IsClosing && ReferenceEquals(_asked, source))
		{
			Failed();
		}
	}

	private void ImageFailed(object sender, ExceptionRoutedEventArgs e)
	{
		if (!App.IsClosing)
		{
			Failed();
		}
	}

	private void Failed()
	{
		_failed = true;
		Say(PictureTally.Picture.Failed);
		Wait();
	}

	private void Wait()
	{
		if (!_failed || !IsLoaded || _tries >= Waits.Length)
		{
			return;
		}

		if (_again is null)
		{
			_again = DispatcherQueue.CreateTimer();
			_again.IsRepeating = false;
			_again.Tick += UiDispatch.WeakTick(this, "a picture asked for again", static (image, _) => image.Again());
		}

		_again.Interval = Waits[_tries];
		_again.Start();
	}

	private void Again()
	{
		if (!IsLoaded || SiloPictures.Again(ImageSource) is not { } next)
		{
			return;
		}

		_tries++;
		_asked = next;
		Image.Source = next; // the card's own source stays: a new one from it still replaces this
		Follow(next);
	}

	[GeneratedDependencyProperty]
	public partial ImageSource ImageSource { get; set; }

	[GeneratedDependencyProperty]
	public partial bool EnableBlurHash { get; set; }

	[GeneratedDependencyProperty]
	public partial WriteableBitmap BlurHashImageSource { get; set; }

	[GeneratedDependencyProperty(DefaultValue = Stretch.UniformToFill)]
	public partial Stretch Stretch { get; set; }

	private void ImageOpened(object sender, RoutedEventArgs e)
	{
		if (App.IsClosing)
		{
			return; // 1.7.5 (fx3): nothing in the window's teardown (a picture that arrives there)
		}

		_failed = false; // 1.22
		Say(_tries > 0 ? PictureTally.Picture.DrawnLater : PictureTally.Picture.Drawn);
		ImageFadeIn.Begin();
	}
}

#nullable restore