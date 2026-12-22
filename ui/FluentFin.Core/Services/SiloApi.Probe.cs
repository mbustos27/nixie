using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22 (silo routes): one read of Silo's speed test: the bytes that came, how long they took, and whether Silo sent it to a media proxy.</summary>
public sealed record SiloProbeRead(long Bytes, TimeSpan Took, bool Redirected);

/// <summary>
/// Nixie 1.22 (silo routes): Silo's speed test (getPlaybackBandwidthProbe: <c>GET /api/v2/playback/bandwidth-probe</c>), the one route of
/// Silo's own API whose answer is not JSON: random bytes, read only to be timed, never kept.
/// </summary>
public sealed partial class SiloApi
{
	/// <summary>The most bytes one read may ask for (the contract's most).</summary>
	public const long ProbeMost = 1_000_000_000;

	/// <summary>The route and its query: <c>size</c> (1 to <see cref="ProbeMost"/>), and <c>media_path=true</c> for the route media takes.</summary>
	internal static string ProbePath(long size, bool mediaPath) =>
		"/api/v2/playback/bandwidth-probe?size=" + Math.Clamp(size, 1, ProbeMost).ToString(CultureInfo.InvariantCulture) + (mediaPath ? "&media_path=true" : "");

	/// <summary>
	/// Reads the speed test's bytes, telling <paramref name="came"/> of each piece as it arrives, until they end or <paramref name="enough"/>
	/// says so (the contract lets a client close early). A <c>307</c> (also 302, 303, 308) to a short-lived probe URL is followed once: to
	/// http or https only, never from https to http, and the session's token goes with it only when the URL is on Silo's own address (a media
	/// proxy's URL is its own credential). Not counted in the account's budget and never holding it: Silo's quota leaves <c>/playback</c> out,
	/// and a 429 here is the speed test's own limit (4 at once a server, 2 an account, 2,000,000,000 bytes in 10 minutes an account).
	/// Throws <see cref="SiloException"/> (or cancellation): <see cref="SiloFailure.Busy"/> with its <c>Retry-After</c> for a 429 or 503.
	/// </summary>
	public async Task<SiloProbeRead> ProbeAsync(long size, bool mediaPath, string token, Action<int> came, Func<bool>? enough = null, CancellationToken ct = default)
	{
		ArgumentNullException.ThrowIfNull(came);
		var path = ProbePath(size, mediaPath);
		var asked = new Uri(_base + path);
		try
		{
			var response = await ProbeSendAsync(asked, path, token, ct).ConfigureAwait(false);
			var redirected = false;
			try
			{
				var status = (int)response.StatusCode;
				if (status is 302 or 303 or 307 or 308)
				{
					if (response.Headers.Location is not { } location)
					{
						throw new SiloException(SiloFailure.Malformed, status);
					}

					var next = location.IsAbsoluteUri ? location : new Uri(asked, location);
					if (!ProbeMayFollow(asked, next))
					{
						throw new SiloException(SiloFailure.Other, status, code: "foreign_probe_url");
					}

					response.Dispose();
					// the log's address of a followed URL is a fixed word: its query is its credential
					response = await ProbeSendAsync(next, "(the speed test's probe URL)", SameOrigin(asked, next) ? token : null, ct).ConfigureAwait(false);
					status = (int)response.StatusCode;
					redirected = true;
				}

				if (status is 429 or 503)
				{
					throw new SiloException(SiloFailure.Busy, status, RetryAfterHeader.Parse(response.Headers.RetryAfter), code: await ProblemCode(response, ct).ConfigureAwait(false));
				}

				if (status == 401)
				{
					throw new SiloException(SiloFailure.Refused, status, code: await ProblemCode(response, ct).ConfigureAwait(false));
				}

				if (status is 410 or 426)
				{
					var gone = await ProblemCode(response, ct).ConfigureAwait(false);
					throw new SiloException(status == 426 || gone == UpgradeCode ? SiloFailure.UpgradeRequired : SiloFailure.Other, status, code: gone);
				}

				if (!response.IsSuccessStatusCode)
				{
					// a second redirect too: one hop is the contract's
					throw new SiloException(SiloFailure.Other, status, code: await ProblemCode(response, ct).ConfigureAwait(false));
				}

				long bytes = 0;
				var began = Stopwatch.GetTimestamp();
				await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
				await ConnectionProbe.DrainAsync(stream, n =>
				{
					bytes += n;
					came(n);
				}, enough, ct).ConfigureAwait(false);
				return new SiloProbeRead(bytes, Stopwatch.GetElapsedTime(began), redirected);
			}
			finally
			{
				response.Dispose(); // closes the connection of a read stopped early
			}
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
		{
			throw new SiloException(SiloFailure.Unreachable, inner: ex);
		}
	}

	// the answer's headers only: the bytes are read as they come
	private async Task<HttpResponseMessage> ProbeSendAsync(Uri address, string logged, string? token, CancellationToken ct)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, address);
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
		request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
		if (token is not null)
		{
			request.Headers.TryAddWithoutValidation("X-Silo-Device-Id", InstallDeviceId.Current);
			request.Headers.TryAddWithoutValidation("X-Silo-Device-Name", Environment.MachineName);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		}

		var started = ServerRequestLog.Start();
		try
		{
			var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
			ServerRequestLog.Answered(started, HttpMethod.Get, logged, (int)response.StatusCode, response.Content.Headers.ContentLength);
			return response;
		}
		catch (Exception ex)
		{
			ServerRequestLog.Failed(started, HttpMethod.Get, logged, ex);
			throw;
		}
	}

	/// <summary>Whether the speed test's redirect is followed: http or https, no user info, and never from https down to http.</summary>
	internal static bool ProbeMayFollow(Uri from, Uri to) =>
		to.IsAbsoluteUri && to.Scheme is "http" or "https" && to.UserInfo.Length == 0 && !(from.Scheme == Uri.UriSchemeHttps && to.Scheme == Uri.UriSchemeHttp);

	private static bool SameOrigin(Uri a, Uri b) =>
		string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;
}
