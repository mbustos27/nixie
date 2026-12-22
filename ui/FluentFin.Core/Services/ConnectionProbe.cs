using System.Buffers;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using Microsoft.Kiota.Abstractions;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.21 (the connection-speed check): something the server in use already serves, read only to be timed.</summary>
public interface IConnectionProbe
{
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

	public static readonly TimeSpan Budget = TimeSpan.FromSeconds(12);

	private static readonly TimeSpan LongEnough = TimeSpan.FromMilliseconds(250);

	/// <summary>The client in use as a probe, through the app's router; null when it can't be measured.</summary>
	public static IConnectionProbe? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) as IConnectionProbe;

	/// <summary>The link to the server, measured; a rate of 0 when nothing could be learned.</summary>
	public static Task<ConnectionSpeedResult> MeasureAsync(IConnectionProbe probe, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(probe);
		var want = FirstBytes;
		return ConnectionSpeedCheck.MeasureAsync(async ct =>
		{
			long read = 0;
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
			limit.CancelAfter(ProbeMost);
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
		}, Budget, cancellationToken);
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

	/// <summary>
	/// Silo documents no speed test Nixie knows of, so none is guessed: pictures the pages already have signed addresses for are read again,
	/// six at a time as the pages read them, only from Silo's own address (never TMDb's or TVDB's) and with no token. Small files on a fast
	/// link spend part of their time waiting, so the rate can read low, never high.
	/// </summary>
	public async Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken)
	{
		if (HomeSession is null || !Uri.TryCreate(BaseUrl, UriKind.Absolute, out var home))
		{
			throw new HttpRequestException("no Silo sign-in to measure");
		}

		var pictures = (Artwork?.SomeUrls(400) ?? []).Select(x => ServerImages.Resolve(BaseUrl, x)).OfType<string>()
			.Select(x => Uri.TryCreate(x, UriKind.Absolute, out var uri) ? uri : null).OfType<Uri>()
			.Where(x => Uri.Compare(x, home, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0).ToList();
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
