using System.Runtime.CompilerServices;
using FluentFin.Core;
using FluentFin.Core.Services;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.11 (silo, S9): Silo's pictures drawn from Nixie's own cache (<see cref="SiloArtKeeper"/>), not WinINet's. WinINet keeps a picture
/// under its whole URL, so each new signature was a new download and an expired one a broken tile. Each place that makes a picture asks
/// <see cref="Bitmap"/> first: on Silo, for a picture ServerImages handed out, a bitmap filled from the keeper (the disk, else the server,
/// signed again when its URL expired); anything else is null, and the place loads it as it always did (on Jellyfin, always).
/// <para>
/// While the picture comes, and if it never does, the bitmap stays empty: the card's placeholder (its blur, its title, LoadingImage's
/// glyph) stays, and a hero keeps the backdrop it showed. A picture that can't be decoded is dropped from the disk, to be asked again.
/// </para>
/// </summary>
internal static class SiloPictures
{
	// each of these bitmaps: the address it was made for (a BitmapImage filled from bytes has no UriSource) and how its filling went
	private static readonly ConditionalWeakTable<BitmapImage, Made> s_sources = new();

	/// <summary>How a Silo bitmap's filling went.</summary>
	internal enum Filling
	{
		Loading = 0,
		Shown = 1,
		/// <summary>No picture came (the keeper had none, or its bytes didn't decode): the placeholder stays.</summary>
		Failed = 2,
	}

	private sealed class Made(Uri uri)
	{
		public Uri Uri { get; } = uri;

		private int _state;
		private readonly TaskCompletionSource<bool> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>1.22: whether a picture came, once that is known.</summary>
		public Task<bool> Done => _done.Task;

		public Filling State
		{
			get => (Filling)Volatile.Read(ref _state);
			set
			{
				Volatile.Write(ref _state, (int)value);
				_done.TrySetResult(value == Filling.Shown);
			}
		}
	}

	private static SiloArtKeeper? Keeper => ServerImages.Keeper as SiloArtKeeper;

	/// <summary>
	/// The picture at <paramref name="uri"/> drawn from the keeper, decoded <paramref name="decodeWidth"/> wide (0: as it is); null when it isn't
	/// one of Silo's (the caller loads it as before).
	/// </summary>
	public static BitmapImage? Bitmap(Uri? uri, int decodeWidth = 0)
	{
		if (uri is null || SessionInfo.Kind != ServerSessionKind.Silo || Keeper is not { } keeper || !keeper.Knows(uri))
		{
			return null;
		}

		var bitmap = new BitmapImage();
		if (decodeWidth > 0)
		{
			bitmap.DecodePixelWidth = decodeWidth;
		}

		Interlocked.Increment(ref DrawCounters.PicturesAsked); // 1.14.4 (rule 10)
		var made = new Made(uri);
		s_sources.AddOrUpdate(bitmap, made);
		_ = Fill(bitmap, made, keeper);
		return bitmap;
	}

	/// <summary>The picture's bytes when <paramref name="uri"/> is one of Silo's (the backdrop's colour sampler); null otherwise.</summary>
	public static Task<byte[]?>? Bytes(Uri? uri) =>
		uri is not null && SessionInfo.Kind == ServerSessionKind.Silo && Keeper is { } keeper && keeper.Knows(uri) ? keeper.GetBytesAsync(uri) : null;

	/// <summary>
	/// The stable key of <paramref name="url"/> when it is one of Silo's pictures (<see cref="SiloArtKeeper.KeyOf(Uri)"/>: the same for every
	/// signature); null otherwise.
	/// </summary>
	public static string? KeyOf(string url) =>
		SessionInfo.Kind == ServerSessionKind.Silo && Keeper is { } keeper && Uri.TryCreate(url, UriKind.Absolute, out var uri) && keeper.Knows(uri)
			? SiloArtKeeper.KeyOf(uri)
			: null;

	/// <summary>The address <paramref name="source"/> shows: its <c>UriSource</c>, or the one a Silo picture was made for.</summary>
	public static Uri? SourceOf(ImageSource? source) =>
		source is BitmapImage bitmap ? bitmap.UriSource ?? (s_sources.TryGetValue(bitmap, out var made) ? made.Uri : null) : null;

	/// <summary>1.22: whether a picture came for <paramref name="source"/>, a Silo one (its Image raises nothing when none does); null: not one.</summary>
	public static Task<bool>? Came(ImageSource? source) => source is BitmapImage bitmap && s_sources.TryGetValue(bitmap, out var made) ? made.Done : null;

	/// <summary>1.22: how long the server of <paramref name="source"/>, a Silo picture, still asks to be left alone; null: it doesn't.</summary>
	public static TimeSpan? PauseLeft(ImageSource? source) => source is BitmapImage bitmap && s_sources.TryGetValue(bitmap, out var made) ? Keeper?.PauseLeft(made.Uri) : null;

	/// <summary>1.22: <paramref name="failed"/>'s picture, asked for once more; null when its address isn't known.</summary>
	public static ImageSource? Again(ImageSource? failed) => failed is BitmapImage was && SourceOf(was) is { } uri
		? SiloPictures.Bitmap(uri, was.DecodePixelWidth) ?? new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache, DecodePixelWidth = was.DecodePixelWidth, UriSource = uri }
		: null;

	/// <summary>
	/// Whether <paramref name="shown"/> already shows what <paramref name="next"/> would (Keep keeps it): the same <c>UriSource</c>, as before;
	/// two Silo pictures, the same picture whatever their signatures (<see cref="SiloArtKeeper.KeyOf(Uri)"/>), while the shown one has
	/// pixels or is still coming (<see cref="StillTheSame"/>).
	/// </summary>
	public static bool SameSource(BitmapImage shown, BitmapImage next)
	{
		var shownSilo = s_sources.TryGetValue(shown, out var shownMade);
		var nextSilo = s_sources.TryGetValue(next, out var nextMade);
		return shownSilo || nextSilo
			? shownSilo && nextSilo && StillTheSame(SiloArtKeeper.KeyOf(shownMade!.Uri) == SiloArtKeeper.KeyOf(nextMade!.Uri), shown.PixelWidth, shownMade.State)
			: shown.UriSource == next.UriSource;
	}

	/// <summary>
	/// The review's m3: a shown Silo picture is kept for one signed again only while it is that picture and it has pixels or is still
	/// coming. One that failed (empty: its link had expired, the server was away) gives way to the freshly signed one.
	/// </summary>
	internal static bool StillTheSame(bool samePicture, int shownPixelWidth, Filling shown) =>
		samePicture && (shownPixelWidth > 0 || shown == Filling.Loading);

	private static async Task Fill(BitmapImage bitmap, Made made, SiloArtKeeper keeper)
	{
		var uri = made.Uri;
		var queue = bitmap.DispatcherQueue;
		var bytes = await keeper.GetBytesAsync(uri).ConfigureAwait(false);
		if (bytes is null || queue is null)
		{
			made.State = Filling.Failed;
			return; // the placeholder stays
		}

		queue.TryEnqueue(async () =>
		{
			if (App.IsClosing)
			{
				return;
			}

			try
			{
				using var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
				await bitmap.SetSourceAsync(stream);
				made.State = Filling.Shown;
				Interlocked.Increment(ref DrawCounters.PicturesFilled); // 1.14.4 (rule 10)
				Interlocked.Add(ref DrawCounters.PictureBytes, bytes.Length);
			}
			catch (Exception)
			{
				made.State = Filling.Failed;
				keeper.Forget(uri); // no picture: asked again the next time
			}
		});
	}
}
