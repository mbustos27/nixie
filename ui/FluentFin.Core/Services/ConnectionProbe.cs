using System.Buffers;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using Microsoft.Kiota.Abstractions;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.21 (the connection-speed check): something the server in use already serves, read only to be timed.</summary>
public interface IConnectionProbe
{
	/// <summary>What it reads is small files: a fast link spends part of the time waiting, so the rate can be below the real one.</summary>
	bool CanReadLow => false;

	/// <summary>1.21.1: enough is found to read, so finding more can stop.</summary>
	bool HasSomethingToRead => true;

	/// <summary>Finds what to read, before anything is timed.</summary>
	Task PrepareForSpeedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

	/// <summary>
	/// Reads about <paramref name="bytes"/> from the server, telling <paramref name="came"/> of each piece as it arrives (from any thread).
	/// Nothing is kept. Throws <see cref="HttpRequestException"/> when the server can't be read.
	/// </summary>
	Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken);
}

/// <summary>Runs <see cref="ConnectionSpeedCheck"/> over the server in use.</summary>
public static class ConnectionProbe
{
	/// <summary>The first read; a read that was over too soon to time is followed by one four times as large.</summary>
	public const long FirstBytes = 1 << 20;

	public const long MostBytes = 32 << 20;

	/// <summary>A read is cut here: what came by then is timed all the same, so a slow link is measured too.</summary>
	public static readonly TimeSpan ProbeMost = TimeSpan.FromSeconds(4);

	/// <summary>The whole check, finding what to read included (1.21.1: Silo's could take its time on top).</summary>
	public static readonly TimeSpan Budget = TimeSpan.FromSeconds(12);

	/// <summary>1.21.1: finding what to read stops here once there is something; what was found is read.</summary>
	public static readonly TimeSpan PrepareMost = TimeSpan.FromSeconds(4);

	/// <summary>And here with nothing found yet: a slow server that works is still measured, in the time left.</summary>
	public static readonly TimeSpan PrepareAtLast = TimeSpan.FromSeconds(8);

	private static readonly TimeSpan LongEnough = TimeSpan.FromMilliseconds(250);

	/// <summary>The client in use as a probe, through the app's router; null when it can't be measured.</summary>
	public static IConnectionProbe? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) as IConnectionProbe;

	/// <summary>The link to the server, measured; a rate of 0 when nothing could be learned.</summary>
	public static Task<ConnectionSpeedResult> MeasureAsync(IConnectionProbe probe, CancellationToken cancellationToken = default) =>
		MeasureAsync(probe, Budget, PrepareMost, PrepareAtLast, cancellationToken);

	internal static async Task<ConnectionSpeedResult> MeasureAsync(IConnectionProbe probe, TimeSpan budget, TimeSpan prepareMost, TimeSpan prepareAtLast, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(probe);
		var whole = System.Diagnostics.Stopwatch.StartNew();
		TimeSpan Left() => budget > whole.Elapsed ? budget - whole.Elapsed : TimeSpan.Zero;
		using (var preparing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
		{
			preparing.CancelAfter(prepareAtLast);
			try
			{
				var prepare = probe.PrepareForSpeedAsync(preparing.Token);
				if (await Task.WhenAny(prepare, Task.Delay(prepareMost, preparing.Token)) != prepare && probe.HasSomethingToRead)
				{
					await preparing.CancelAsync();
				}

				await prepare;
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				// what was found by then is read
			}
		}

		var want = FirstBytes;
		return await ConnectionSpeedCheck.MeasureAsync(async ct =>
		{
			long read = 0;
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
			limit.CancelAfter(Left() < ProbeMost ? Left() : ProbeMost);
			var started = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				await probe.ReadForSpeedAsync(want, n => Interlocked.Add(ref read, n), limit.Token);
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
				// cut at ProbeMost: what came counts
			}

			if (started.Elapsed < LongEnough)
			{
				want = Math.Min(MostBytes, want * 4);
			}

			return Interlocked.Read(ref read);
		}, Left(), cancellationToken);
	}

	/// <summary>Reads <paramref name="stream"/> to its end, or until <paramref name="enough"/> says so.</summary>
	internal static async Task DrainAsync(Stream stream, Action<int> came, Func<bool>? enough, CancellationToken cancellationToken)
	{
		var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
		try
		{
			int read;
			while (enough?.Invoke() != true && (read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
			{
				came(read);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}
}

public partial class JellyfinClient : IConnectionProbe
{
	/// <summary>Jellyfin's own speed test (<c>GET /Playback/BitrateTest</c>), which jellyfin-web uses too.</summary>
	public async Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken)
	{
		try
		{
			await using var stream = await _jellyfinApiClient.Playback.BitrateTest.GetAsync(x => x.QueryParameters.Size = (int)Math.Min(bytes, int.MaxValue), cancellationToken).ConfigureAwait(false);
			if (stream is not null)
			{
				await ConnectionProbe.DrainAsync(stream, came, null, cancellationToken).ConfigureAwait(false);
			}
		}
		catch (ApiException ex)
		{
			throw new HttpRequestException("the server refused its speed test", ex, (System.Net.HttpStatusCode)ex.ResponseStatusCode);
		}
	}
}

public sealed partial class SiloClient : IConnectionProbe
{
	private const int SpeedReaders = 6;

	private static readonly Lazy<HttpClient> SpeedHttp = new(SiloArtKeeper.NewHttp);

	/// <summary>Tests: the pictures' client.</summary>
	internal HttpClient? SpeedHttpForTests { get; set; }

	/// <summary>Fewer pictures of Silo's own than this: a title's seek-bar previews are read too.</summary>
	private const int SpeedPicturesFew = 12;

	private const int SpeedTitlesAsked = 8;

	private List<Uri> _speedPictures = [];

	public bool CanReadLow => true;

	public bool HasSomethingToRead => _speedPictures.Count > 0;

	/// <summary>
	/// Silo documents no speed test Nixie knows of, so none is guessed: pictures the pages already have addresses for are read again, only
	/// from Silo's own address (never TMDb's or TVDB's). A Silo that hands out TMDb's addresses has few of its own: then a title's seek-bar
	/// previews are read, which Silo always serves itself.
	/// </summary>
	public async Task PrepareForSpeedAsync(CancellationToken cancellationToken)
	{
		_speedPictures = [];
		if (HomeSession is null || !Uri.TryCreate(BaseUrl, UriKind.Absolute, out var home))
		{
			throw new HttpRequestException("no Silo sign-in to measure");
		}

		List<Uri> Own(IEnumerable<string> urls) => [.. urls.Select(x => ServerImages.Resolve(BaseUrl, x)).OfType<Uri>()
			.Where(x => Uri.Compare(x, home, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)];

		var pictures = Own(Artwork?.SomeUrls(400) ?? []);
		_speedPictures = pictures; // read when the previews take too long
		if (pictures.Count < SpeedPicturesFew && Plays?.Playback is { } playback)
		{
			foreach (var title in (Artwork?.SomeOwners(400) ?? []).Select(PlayContentIdOf).OfType<string>().Distinct(StringComparer.Ordinal).Take(SpeedTitlesAsked))
			{
				if (Own(await PreviewSheetsAsync(playback, title, cancellationToken).ConfigureAwait(false)) is { Count: > 0 } sheets)
				{
					pictures = sheets; // larger than pictures, so the better measure
					break;
				}
			}
		}

		_speedPictures = pictures;
	}

	// a title's seek-bar preview sheets, as the player reads them; none for one with no file (a show) or none made
	private static async Task<IEnumerable<string>> PreviewSheetsAsync(SiloPlayback playback, string title, CancellationToken cancellationToken)
	{
		try
		{
			using var watch = await playback.WatchAsync(title, cancellationToken).ConfigureAwait(false);
			var file = watch.RootElement.TryGetProperty("versions", out var versions) && versions.ValueKind == System.Text.Json.JsonValueKind.Array
				? versions.EnumerateArray().Select(x => SiloTrackMap.Text(x, "file_id")).FirstOrDefault(x => !string.IsNullOrEmpty(x)) : null;
			return file is null ? [] : (await playback.TrickplayAsync(title, file, cancellationToken).ConfigureAwait(false))?.Sheets.Select(x => x.Url) ?? [];
		}
		catch (Exception ex) when (ex is SiloException or System.Text.Json.JsonException && !cancellationToken.IsCancellationRequested)
		{
			return [];
		}
	}

	/// <summary>
	/// Reads what <see cref="PrepareForSpeedAsync"/> found, six at a time as the pages read pictures, with no token. Small files on a fast link
	/// spend part of their time waiting, so the rate can read low, never high.
	/// </summary>
	public async Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken)
	{
		var pictures = _speedPictures;
		if (pictures.Count == 0)
		{
			throw new HttpRequestException("no pictures of Silo's to measure with");
		}

		var http = SpeedHttpForTests ?? SpeedHttp.Value;
		long total = 0;
		var next = -1;
		var failed = 0;
		bool Enough() => Interlocked.Read(ref total) >= bytes || Volatile.Read(ref failed) >= SpeedReaders * 2;
		async Task Read()
		{
			while (!Enough())
			{
				using var request = new HttpRequestMessage(HttpMethod.Get, pictures[Interlocked.Increment(ref next) % pictures.Count]);
				request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
				try
				{
					using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
					if (!response.IsSuccessStatusCode)
					{
						Interlocked.Increment(ref failed); // an address whose signature ran out: the next one
						continue;
					}

					await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
					await ConnectionProbe.DrainAsync(stream, n =>
					{
						Interlocked.Add(ref total, n);
						came(n);
					}, Enough, cancellationToken).ConfigureAwait(false);
				}
				catch (Exception ex) when (ex is HttpRequestException or IOException)
				{
					Interlocked.Increment(ref failed);
				}
			}
		}

		await Task.WhenAll(Enumerable.Range(0, SpeedReaders).Select(_ => Read())).ConfigureAwait(false);
		if (Interlocked.Read(ref total) == 0)
		{
			throw new HttpRequestException("none of Silo's pictures could be read");
		}
	}
}
