using System.Collections.Concurrent;

namespace FluentFin.Core;

/// <summary>Where a server's address settled: the address to use, whether it changed, or the words for a refusal.</summary>
public sealed record SettledAddress(string Url, bool Changed = false, string? Refused = null);

/// <summary>
/// The first update after 1.21.1 (the security review, redirects). A Jellyfin client no longer follows a redirect to another
/// host, port or scheme (a typed password went along in the request's body). Many servers sit behind a proxy that sends
/// http://server on to https://server, so the address is SETTLED first, before any password or token goes out: one request
/// that carries nothing secret (the public info request), not following redirects by itself.
/// <list type="bullet">
/// <item>http to https on the same host: the https address is the server's address from now on (saved by the caller).</item>
/// <item>https to http: refused, in plain words.</item>
/// <item>another host: refused, in plain words. Nothing is sent there.</item>
/// <item>the same host, port and scheme (another path), any other answer, or no answer: the address stays; the sign-in
/// itself says what is wrong.</item>
/// </list>
/// </summary>
public static class ServerAddressSettle
{
	/// <summary>The request made: Jellyfin's public info (no sign-in, nothing secret).</summary>
	internal const string ProbePath = "/System/Info/Public";

	/// <summary>How long the check may take before the sign-in goes on without it (it is on the start's path).</summary>
	public static TimeSpan ProbeTime { get; set; } = TimeSpan.FromSeconds(3);

	private const int MostSteps = 3;

	// addresses that answered without sending Nixie on, this run: asked once, not before every sign-in
	private static readonly ConcurrentDictionary<string, byte> s_direct = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Every address is asked again (tests: a run of the app asks an address that answered once only once).</summary>
	public static void ForgetAnswers() => s_direct.Clear();

	public static string AnotherHost(string from, string to) =>
		$"{from} sends Nixie on to another address ({to}). Nixie didn't follow it, so nothing was sent there. If that is the server's address now, enter it on the server list.";

	/// <summary>The same host on another port: it may well be the server; the person decides, by entering it.</summary>
	public static string AnswersAt(string from, string to) =>
		$"This server answers at {to}, not at {from}. Nixie sent nothing there. To use that address, enter it on the server list.";

	public static string LessSecure(string from) =>
		$"{from} sends Nixie on from a secure address to one without encryption. Nixie didn't follow it, so nothing was sent there. Try again later; if it keeps happening, the server's owner may need to know.";

	/// <summary>One answer's meaning: null when the address stays as it is (not a redirect, or one on the same server).</summary>
	public static SettledAddress? Decide(Uri asked, int status, Uri? location)
	{
		if (status is not (301 or 302 or 303 or 307 or 308) || location is null)
		{
			return null;
		}

		var to = location.IsAbsoluteUri ? location : new Uri(asked, location);
		var sameHost = string.Equals(asked.Host, to.Host, StringComparison.OrdinalIgnoreCase);
		if (!sameHost || to.Scheme is not ("http" or "https"))
		{
			return new(Base(asked), Refused: AnotherHost(asked.Authority, to.IsAbsoluteUri ? to.Authority : to.ToString()));
		}

		if (asked.Scheme == Uri.UriSchemeHttps && to.Scheme == Uri.UriSchemeHttp)
		{
			return new(Base(asked), Refused: LessSecure(asked.Authority));
		}

		if (asked.Scheme == Uri.UriSchemeHttp && to.Scheme == Uri.UriSchemeHttps)
		{
			return new(Base(to), Changed: true); // the same host, now encrypted (whatever its port)
		}

		if (asked.Port != to.Port)
		{
			return new(Base(asked), Refused: AnswersAt(Base(asked), Base(to))); // another service on that host: said, not followed
		}

		return null; // the same server, another path: the client follows that itself
	}

	// the server's address out of a probe's address: without the probe's own path
	private static string Base(Uri probe)
	{
		var path = probe.AbsolutePath;
		if (path.EndsWith(ProbePath, StringComparison.OrdinalIgnoreCase))
		{
			path = path[..^ProbePath.Length];
		}

		return $"{probe.Scheme}://{probe.Authority}{path.TrimEnd('/')}";
	}

	/// <summary>
	/// Settles <paramref name="url"/>. <paramref name="onlyUnencrypted"/>: an https address is not asked (a saved sign-in: the
	/// client refuses a redirect off it anyway); an added address is always asked, so a refusal has words.
	/// </summary>
	public static async Task<SettledAddress> SettleAsync(string url, bool onlyUnencrypted = false, HttpMessageHandler? network = null, CancellationToken ct = default)
	{
		var start = url.TrimEnd('/');
		if (!Uri.TryCreate(start, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")
			|| (onlyUnencrypted && address.Scheme == Uri.UriSchemeHttps) || (network is null && s_direct.ContainsKey(start)))
		{
			return new(url);
		}

		using var http = new HttpClient(network ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }, disposeHandler: network is null);
		using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
		time.CancelAfter(ProbeTime);
		var current = start;
		var changed = false;
		try
		{
			for (var step = 0; step < MostSteps; step++)
			{
				var asked = new Uri(current + ProbePath);
				using var request = new HttpRequestMessage(HttpMethod.Get, asked); // no Authorization, no cookies, no body
				using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, time.Token);
				var decided = Decide(asked, (int)response.StatusCode, response.Headers.Location);
				if (decided is null)
				{
					if (!changed && network is null)
					{
						s_direct.TryAdd(start, 0);
					}

					return changed ? new(current, Changed: true) : new(url);
				}

				if (decided.Refused is not null)
				{
					return new(url, Refused: decided.Refused);
				}

				current = decided.Url;
				changed = true;
			}
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
		{
			// no answer, the check's time up, or the caller's own cancel: the request that follows says so in its own words
		}

		return new(url); // no answer (or no end to it): the address stays, and the sign-in says what is wrong
	}
}
