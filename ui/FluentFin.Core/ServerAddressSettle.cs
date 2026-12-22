using System.Collections.Concurrent;
using System.Text.Json;

namespace FluentFin.Core;

/// <summary>Where a server's address settled: the address to use, whether it changed, or the words for a refusal.</summary>
/// <param name="Leads">With a refusal: the https address on the SAME host that answered, but not as a Jellyfin server. It may
/// be a Silo server's own address, which the server page then looks at there (never set for another host).</param>
public sealed record SettledAddress(string Url, bool Changed = false, string? Refused = null, string? Leads = null);

/// <summary>
/// The first update after 1.21.1 (the security review, redirects). A Jellyfin client no longer follows a redirect to another
/// host, port or scheme (a typed password went along in the request's body). Many servers sit behind a proxy that sends
/// http://server on to https://server, so the address is SETTLED first, before any password or token goes out: requests
/// that carry nothing secret (the public info request), never following a redirect by themselves.
/// <list type="bullet">
/// <item>The address sends on to https on the same host (from http, or from https on another port): the https address is
/// used and saved ONLY when it answers 200 with a Jellyfin server's public info, and with THIS server's id when one is
/// known. Its path is the one the person typed, not the redirect's. Anything else there (no answer, a certificate
/// problem, another page, another server): refused. Once an address says "go to https", no password goes to it.</item>
/// <item>http to http on another port, https to http, another host: refused, in plain words. Nothing is sent there.</item>
/// <item>the same host, port and scheme (another path), any other answer, or no answer: the address stays; the sign-in
/// itself says what is wrong.</item>
/// </list>
/// </summary>
public static class ServerAddressSettle
{
	/// <summary>The request made: Jellyfin's public info (no sign-in, nothing secret).</summary>
	internal const string ProbePath = "/System/Info/Public";

	/// <summary>How long the check may take in all (the start allows for it: <c>DefaultActivationHandler.SignInTimeout</c>).</summary>
	public static TimeSpan ProbeTime { get; set; } = TimeSpan.FromSeconds(3);

	// addresses that answered without sending Nixie on, this run: asked once, not before every sign-in
	private static readonly ConcurrentDictionary<string, byte> s_direct = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Every address is asked again (tests: a run of the app asks an address that answered once only once).</summary>
	public static void ForgetAnswers() => s_direct.Clear();

	/// <summary>This address is asked again (a sign-in there was just answered with a redirect).</summary>
	public static void Forget(string url) => s_direct.TryRemove(url.TrimEnd('/'), out _);

	// ---- the words (the coordinator's, 2026-12-22: short and exact; addresses in full; the app's name from AppIdentity)

	/// <summary>Another host. Not called the server's new address: it may be a sign-in portal or any other site.</summary>
	public static string AnotherSite(string from, string to) =>
		$"{from} leads to another site, {to}. {AppIdentity.Name} didn't send your sign-in there. If the server moved, enter its new address on the server list.";

	/// <summary>The same host on another port, without encryption: it may well be the server; the person decides, by entering it.</summary>
	public static string AnswersAt(string from, string to) =>
		$"This server is at {to} now. Enter that address on the server list to use it.";

	public static string LessSecure(string from, string to) =>
		$"{from} leads to {to}, which isn't encrypted. {AppIdentity.Name} didn't send your sign-in.";

	/// <summary>The address says "go to https", and the https address did not answer (no answer, time, a certificate problem).</summary>
	public static string SecureAddressSilent(string from, string to) =>
		$"{from} leads to {to}, but the secure connection failed. {AppIdentity.Name} didn't send your sign-in. Try again later.";

	/// <summary>The https address answered, but not as a Jellyfin server (nor, on the server page, as a Silo server).</summary>
	public static string SecureAddressNotAServer(string from, string to) =>
		$"{from} leads to {to}, but no Jellyfin or Silo server answered there. {AppIdentity.Name} didn't send your sign-in. Try again later.";

	/// <summary>The https address answered as another server than the saved one.</summary>
	public static string SecureAddressAnotherServer(string from, string to) =>
		$"{from} leads to {to}, which is a different server. {AppIdentity.Name} didn't send your sign-in. To use that one, add it on the server list.";

	private static bool IsRedirect(int status) => status is 301 or 302 or 303 or 307 or 308;

	/// <summary>
	/// One answer's meaning: null when the address stays as it is (not a redirect, or one on the same server); refused; or
	/// (Changed) an https address on the same host that still has to prove itself (<see cref="SettleAsync"/> asks it).
	/// </summary>
	public static SettledAddress? Decide(Uri asked, int status, Uri? location)
	{
		if (!IsRedirect(status) || location is null)
		{
			return null;
		}

		var from = Base(asked);
		var to = location.IsAbsoluteUri ? location : new Uri(asked, location);
		if (to.Scheme is not ("http" or "https") || !string.Equals(asked.Host, to.Host, StringComparison.OrdinalIgnoreCase))
		{
			return new(from, Refused: AnotherSite(from, to.Scheme is "http" or "https" ? $"{to.Scheme}://{to.Authority}" : to.Scheme + ":"));
		}

		// the same host from here on. Its address there: the redirect's scheme, host and port, with the path the person typed
		var there = $"{to.Scheme}://{to.Authority}{BasePath(asked)}";
		if (asked.Scheme == to.Scheme && asked.Port == to.Port)
		{
			return null; // the same server, another path: the client follows that itself
		}

		if (to.Scheme == Uri.UriSchemeHttps)
		{
			return new(there, Changed: true); // encrypted, on the same host (whatever its port): used once it proves itself
		}

		return asked.Scheme == Uri.UriSchemeHttps
			? new(from, Refused: LessSecure(from, there))
			: new(from, Refused: AnswersAt(from, there)); // http to http on another port: said, not followed
	}

	private static string BasePath(Uri probe)
	{
		var path = probe.AbsolutePath;
		if (path.EndsWith(ProbePath, StringComparison.OrdinalIgnoreCase))
		{
			path = path[..^ProbePath.Length];
		}

		return path.TrimEnd('/');
	}

	private static string Base(Uri probe) => $"{probe.Scheme}://{probe.Authority}{BasePath(probe)}";

	/// <summary>
	/// Settles <paramref name="url"/>. <paramref name="serverId"/>: the saved server's id, which the https address must answer
	/// with (null for an address just typed: any Jellyfin server's public info). <paramref name="onlyUnencrypted"/>: an https
	/// address is not asked (a saved sign-in, before it is tried: the client refuses a redirect off it anyway).
	/// </summary>
	public static async Task<SettledAddress> SettleAsync(string url, string? serverId = null, bool onlyUnencrypted = false, HttpMessageHandler? network = null, CancellationToken ct = default)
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
		SettledAddress? decided;
		try
		{
			var asked = new Uri(start + ProbePath);
			using var request = new HttpRequestMessage(HttpMethod.Get, asked); // no Authorization, no cookies, no body
			using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, time.Token);
			decided = Decide(asked, (int)response.StatusCode, response.Headers.Location);
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
		{
			return new(url); // no answer (or the caller's cancel): the address stays, and the sign-in says what is wrong
		}

		if (decided is null)
		{
			if (network is null)
			{
				s_direct.TryAdd(start, 0);
			}

			return new(url);
		}

		if (decided.Refused is not null)
		{
			return new(url, Refused: decided.Refused);
		}

		// the address says "go to https": from here on nothing goes to it. The https address must prove itself
		var there = decided.Url;
		try
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(there + ProbePath));
			using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, time.Token);
			if ((int)response.StatusCode != 200 || await ServerIdOf(response, time.Token) is not { } id)
			{
				return new(url, Refused: SecureAddressNotAServer(start, there), Leads: there);
			}

			if (serverId is { Length: > 0 } && !string.Equals(Compact(id), Compact(serverId), StringComparison.OrdinalIgnoreCase))
			{
				return new(url, Refused: SecureAddressAnotherServer(start, there));
			}

			return new(there, Changed: true);
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
		{
			return new(url, Refused: SecureAddressSilent(start, there)); // a certificate problem too
		}
	}

	private static string Compact(string id) => id.Replace("-", "", StringComparison.Ordinal).Trim();

	// Jellyfin's public info: a JSON object with the server's Id and its Version (a page, or another service's JSON, has neither)
	private static async Task<string?> ServerIdOf(HttpResponseMessage response, CancellationToken ct)
	{
		try
		{
			var text = await response.Content.ReadAsStringAsync(ct);
			if (text.Length > 64 * 1024)
			{
				return null;
			}

			using var doc = JsonDocument.Parse(text);
			var root = doc.RootElement;
			return root.ValueKind == JsonValueKind.Object
				&& root.TryGetProperty("Id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } value
				&& root.TryGetProperty("Version", out var version) && version.ValueKind == JsonValueKind.String
				? value
				: null;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
