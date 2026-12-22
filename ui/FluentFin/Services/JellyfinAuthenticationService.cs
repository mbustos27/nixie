using System.Net.Security;
using System.Reflection;
using System.Security.Authentication;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Helpers;
using FluentFin.ViewModels;
using Jellyfin.Sdk;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;

namespace FluentFin.Services;

public partial class JellyfinAuthenticationService(IJellyfinClient jellyfinClient,
										   ITitleBarViewModel titleBarViewModel,
										   ILocalSettingsService settingsService,
										   [FromKeyedServices(NavigationRegions.InitialSetup)] INavigationService setupNavigationService,
										   ILogger<JellyfinAuthenticationService> logger,
										   ISettings? settings = null, // 174-sessions: the saved servers (null: tests)
										   SiloSessions? silo = null) : IJellyfinAuthenticationService // 1.10 (silo, B0): the kept native sessions (null: tests)
{

	// 1.22 (the review's M1): the Silo sessions ask this service's rule before a kept session's token is sent to end it
	private readonly bool _siloAsks = HoldSiloAway(silo, settings);

	private static bool HoldSiloAway(SiloSessions? silo, ISettings? settings)
	{
		if (silo is null || settings is null)
		{
			return false;
		}

		// the review's Major 1: the server itself when the caller has it. A server being removed is off the list by then, so
		// the lookup by address found nothing and the token was posted
		silo.HeldAt = (server, url) => (server ?? SavedServerAt(settings, url)) is { } known && known.HoldsSecretAt(url);
		// 1.22: a kept Silo session beside a Jellyfin sign-in, held (SiloSessions.Held.cs): the Settings card's yes, and its
		// "Remember this network", by the same rule as the server list's
		silo.AllowAt = (of, url) =>
		{
			var now = SavedServerExtensions.NetworkNow();
			Core.ServerAddressChoice.Allow(of.AddressKey(), now);
			if (of.NoteChosenNetwork(now, url))
			{
				settings.SaveServerDetails();
			}
		};
		silo.OffersAt = (server, url) => server.OffersToRemember(SavedServerExtensions.NetworkNow(), url);
		silo.TrustAt = (server, url) =>
		{
			if (!server.TrustNetwork(SavedServerExtensions.NetworkNow()))
			{
				return false;
			}

			settings.SaveServerDetails();
			return true;
		};
		return true;
	}

	/// <summary>
	/// The saved server a Silo address is of: the one saved with it, else one on the same host (a 1.10 server added by its
	/// Jellyfin address keeps a Silo session beside it and no Silo address).
	/// </summary>
	internal static SavedServer? SavedServerAt(ISettings settings, string url)
	{
		static string Trimmed(string? address) => (address ?? "").Trim().TrimEnd('/');
		static string HostOf(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var parsed) ? parsed.Host : "";
		var servers = settings.Servers.ToList();
		if (servers.FirstOrDefault(s => s.SiloUrl.Length > 0 && string.Equals(Trimmed(s.SiloUrl), Trimmed(url), StringComparison.OrdinalIgnoreCase)) is { } saved)
		{
			return saved;
		}

		var host = HostOf(url);
		return host.Length == 0 ? null : servers.FirstOrDefault(s => new[] { s.SiloUrl, s.LocalUrl, s.PublicUrl }.Any(x => string.Equals(HostOf(x), host, StringComparison.OrdinalIgnoreCase)));
	}

	public static Uri GetSplashScreen(string url)
	{
		var client = GetClient(url);

		return client.Branding.Splashscreen.ToGetRequestInformation(x =>
		{
			var query = x.QueryParameters;
			query.Format = Jellyfin.Sdk.Generated.Branding.Splashscreen.ImageFormat.Jpg;
		}).URI;
	}

	/// <summary>
	/// Nixie 1.9.1 (silo): what the failure of <see cref="GetPublicInfo"/> was, for the caller that decides whether one more request is
	/// worth making (the Silo check): set by the caller through <see cref="Noting"/>, filled by the failure. A busy answer (429, 503), any
	/// timeout and a TLS failure say the address is slow, pausing or not plain: no second request goes to it.
	/// </summary>
	public sealed class PublicInfoNote
	{
		public bool SkipSilo { get; set; }

		/// <summary>
		/// Nixie 1.11 (silo, S1; the owner's b1 test): the address answered with a page that is clearly Silo's (<see cref="HtmlAnswer.IsSilo"/>):
		/// the server page opens Silo's own sign-in, whatever Silo's <c>system/info</c> then does. No :8096 probe is made for it.
		/// </summary>
		public bool SiloPage { get; set; }

		/// <summary>1.11 (silo, S1; the review of b2): the address answered with a web page (Silo's or another's).</summary>
		public bool WebPage { get; set; }

		/// <summary>
		/// The first update after 1.21.1 (redirects): the address the typed one settled to (http to https on the same host), which
		/// the server page saves and signs in at; null when the typed address stays.
		/// </summary>
		public string? SettledUrl { get; set; }
	}

	/// <summary>
	/// The first update after 1.21.1 (redirects): where an address settles (<see cref="ServerAddressSettle"/>), asked before
	/// anything secret goes out. A saved sign-in asks only for an address without encryption, once a run.
	/// </summary>
	internal static Task<SettledAddress> Settle(string url, string? serverId, bool onlyUnencrypted, CancellationToken ct) =>
		SettleForTests.Value is { } fake ? fake(url, onlyUnencrypted, ct) : ServerAddressSettle.SettleAsync(url, serverId, onlyUnencrypted, ct: ct);

	/// <summary>A test's own answer for <see cref="Settle"/> (per test: classes run side by side).</summary>
	internal static readonly AsyncLocal<Func<string, bool, CancellationToken, Task<SettledAddress>>?> SettleForTests = new();

	/// <summary>
	/// A saved server's address, settled before a password, a token or a Quick Connect request goes to it: an address that
	/// now sends on to https on the same host becomes that https address, saved, once THIS server (its id) answers there;
	/// one that sends elsewhere gets the refusal's words (returned), and nothing is sent.
	/// <para>ORDER (for whoever merges this with the "ask first away from home" gate of 1.22): the AskFirst gate comes FIRST,
	/// then this, then <c>GetServerUrl()</c> and the Quick Connect pin. Settling first would ask, and could rewrite, a home
	/// address while away. This is called only where it is written: the three sign-in entry points, and after a sign-in
	/// that was answered with a redirect (<see cref="AfterRedirect"/>). Nothing calls it earlier in a path.</para>
	/// </summary>
	private async Task<string?> SettleSaved(SavedServer server, CancellationToken cancellationToken, bool afterRedirect = false)
	{
		var url = server.GetServerUrl();
		if (afterRedirect)
		{
			ServerAddressSettle.Forget(url); // it answered directly earlier this run; it doesn't now
		}

		// before a sign-in only an address without encryption is asked; after a redirect, an https one too
		var settled = await Settle(url, server.Id, !afterRedirect, cancellationToken);
		if (settled.Refused is { } words)
		{
			logger.LogWarning("[sign-in] {Url} sends on to another place; nothing was sent there", BridgeRedaction.ServerForLog(url));
			return words;
		}

		if (!settled.Changed)
		{
			return null;
		}

		var changed = false;
		if (server.LocalUrl.TrimEnd('/') == url.TrimEnd('/'))
		{
			server.LocalUrl = settled.Url;
			changed = true;
		}

		if (server.PublicUrl.TrimEnd('/') == url.TrimEnd('/'))
		{
			server.PublicUrl = settled.Url;
			changed = true;
		}

		if (changed)
		{
			logger.LogInformation("[sign-in] the server's address now answers with encryption on the same host: {Url} is saved", BridgeRedaction.ServerForLog(settled.Url));
			try
			{
				settings?.SaveServerDetails();
			}
			catch (Exception ex)
			{
				logger.LogWarning(ex, "The server's settled address could not be saved in the settings");
			}
		}

		return null;
	}

	internal static readonly AsyncLocal<PublicInfoNote?> Noting = new();

	internal static bool IsSlowOrPausing(Exception ex, string url)
	{
		if (RetryAfterHeader.Busy(ex, url) is not null || IsSecureConnectionFailure(ex))
		{
			return true;
		}

		for (var e = ex; e is not null; e = e.InnerException)
		{
			if (e is TimeoutException or OperationCanceledException or System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.TimedOut })
			{
				return true;
			}
		}

		return false;
	}

	// fluentfin-mpv: cancellable, so the server page can give up on an address that does not answer (a 10 s timeout)
	public static async Task<(PublicSystemInfo? Info, string? Error)> GetPublicInfo(string url, CancellationToken cancellationToken = default)
	{
		var page = new HtmlAnswer(); // 1.9.1 (silo): what a web page answer says, from the answer itself

		// the first update after 1.21.1 (redirects): the address is settled first, with a request that carries nothing secret
		var settled = await Settle(url, null, false, cancellationToken);
		string? neither = null;
		if (settled.Refused is { } refused)
		{
			if (settled.Leads is not { Length: > 0 } leads)
			{
				if (Noting.Value is { } refusedNote)
				{
					refusedNote.SkipSilo = true; // nothing more is asked of an address that sends elsewhere
				}

				return (null, refused);
			}

			// the review of 451b6f08 (Major, Silo): https on the SAME host answered, but not as a Jellyfin server. It may be a Silo
			// server's own address (1.21.1 opened Silo's sign-in for it): looked at there, as any typed address is, and the Silo
			// check is not skipped. Neither Jellyfin nor Silo: the refusal's words.
			neither = refused;
			if (Noting.Value is { } leadsNote)
			{
				leadsNote.SettledUrl = leads;
			}

			url = leads;
		}

		if (settled.Changed)
		{
			if (Noting.Value is { } settledNote)
			{
				settledNote.SettledUrl = settled.Url;
			}

			url = settled.Url;
		}

		try
		{
			var client = GetClient(url, http: HtmlWatchedClient(page));
			return (await client.System.Info.Public.GetAsync(cancellationToken: cancellationToken), null);
		}
		catch (Exception ex) when (page.Head is not null)
		{
			Serilog.Log.Warning(ex, "The server page's address {Url} answered with a web page, not a Jellyfin server", BridgeRedaction.ServerForLog(url));
			if (Noting.Value is { } webNote)
			{
				webNote.WebPage = true;
			}

			if (Noting.Value is { } siloNote && page.IsSilo)
			{
				// 1.11 (silo, S1; the owner's b1 test): the server page opens Silo's own sign-in for it: no :8096 probe (it took up to 4 s of
				// the page's 10), and none of 1.9.1's words about another address (they contradict native Silo)
				siloNote.SiloPage = true;
				Serilog.Log.Information("[silo] the page is Silo's own: Silo's sign-in opens for it");
				return (null, null);
			}

			return (null, neither ?? await DescribeWebPage(url, page, cancellationToken));
		}
		catch (Exception ex)
		{
			// 1.1.4 (states): the technical detail goes to the log (the address without what a pasted user:password@ or
			// ?api_key= would add); the page says what happened and what to do
			Serilog.Log.Warning(ex, "The server page's address {Url} did not answer as a Jellyfin server", BridgeRedaction.ServerForLog(url));
			if (Noting.Value is { } note)
			{
				note.SkipSilo = IsSlowOrPausing(ex, url);
			}

			var https = IsSecureConnectionFailure(ex) ? await DiagnoseHttps(url, cancellationToken) : HttpsProblem.None;
			return (null, neither ?? DescribeFailure(ex, url, https, serverPage: true));
		}
	}

	private static HttpClient HtmlWatchedClient(HtmlAnswer page) =>
		Microsoft.Kiota.Http.HttpClientLibrary.KiotaClientFactory.Create(
			new HtmlPageWatch(page) { InnerHandler = Microsoft.Kiota.Http.HttpClientLibrary.KiotaClientFactory.GetDefaultHttpMessageHandler() }, RetryAfterHeader.Options());

	internal const string WebPageText = "This address answered with a web page, not a Jellyfin server. Check the address with whoever runs the server.";

	internal const string SiloPageText = "This is a Silo server's own address. Nixie signs in to Silo through Silo's address for apps like Nixie; ask the server's owner for it (often the address the server had before Silo).";

	/// <summary>
	/// Nixie 1.9.1 (silo): the words for an address that answered HTML. A page that is clearly Silo's (not on :8096 already) may
	/// have the Jellyfin-compatible API on the same host's port 8096: one GET of /System/Info/Public, made only here, offered
	/// ("Use ... instead") and never switched to. Any other page gets the plain line and no request.
	/// </summary>
	internal static async Task<string> DescribeWebPage(string url, HtmlAnswer page, CancellationToken cancellationToken, Func<string, CancellationToken, Task<bool>>? answersAsJellyfin = null)
	{
		if (!page.IsSilo)
		{
			return WebPageText;
		}

		if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Port != 8096 && uri.UserInfo.Length == 0)
		{
			var alternative = new UriBuilder(uri.Scheme, uri.Host, 8096).Uri.GetLeftPart(UriPartial.Authority);
			if (await (answersAsJellyfin ?? Probe ?? AnswersAsJellyfin)(alternative, cancellationToken))
			{
				return $"This is a Silo server's own address, and the same host answers as a Jellyfin server on port 8096. Use {alternative} instead.";
			}
		}

		return SiloPageText;
	}

	/// <summary>The tests' stand-in for the one GET of the :8096 offer (no test touches a real port).</summary>
	internal static Func<string, CancellationToken, Task<bool>>? Probe { get; set; }

	// one GET of /System/Info/Public: Jellyfin-shaped JSON (a version and a server id) or not
	private static async Task<bool> AnswersAsJellyfin(string address, CancellationToken cancellationToken)
	{
		try
		{
			using var http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4) };
			using var response = await http.GetAsync(new Uri(address + "/System/Info/Public"), cancellationToken);
			if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
			{
				return false;
			}

			using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
			return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("Version", out _) && doc.RootElement.TryGetProperty("Id", out _);
		}
		catch (Exception)
		{
			return false;
		}
	}

	/// <summary>What a failed HTTPS connection was (<see cref="DiagnoseHttps"/>).</summary>
	internal enum HttpsProblem
	{
		/// <summary>Not looked into (not an HTTPS failure, or not an https:// address).</summary>
		None,

		/// <summary>The server sent a certificate that Windows does not trust (self-signed, wrong name, expired).</summary>
		Certificate,

		/// <summary>The port answers plain HTTP: https:// was typed for an http:// port.</summary>
		PlainHttp,

		/// <summary>Something else ended the secure connection (a hang-up, no common protocol, something in between).</summary>
		Other,
	}

	internal static bool IsSecureConnectionFailure(Exception ex) =>
		ex is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } or HttpRequestException { InnerException: AuthenticationException };

	/// <summary>
	/// 1.1.4 (states): why an https:// address failed. The exception alone does not say: a certificate Windows rejects and a
	/// port that speaks plain HTTP both end in an AuthenticationException, told apart only by its English message. So the
	/// address is asked again, twice at most, a few seconds each: over HTTPS with a certificate check that records whether a
	/// certificate was presented and rejected, then over plain HTTP on the same port. Never throws.
	/// </summary>
	internal static async Task<HttpsProblem> DiagnoseHttps(string url, CancellationToken cancellationToken = default)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
		{
			return HttpsProblem.None;
		}

		var rejected = false;
		try
		{
			using var handler = new SocketsHttpHandler
			{
				ConnectTimeout = TimeSpan.FromSeconds(4),
				SslOptions = new SslClientAuthenticationOptions
				{
					RemoteCertificateValidationCallback = (_, _, _, errors) =>
					{
						rejected |= errors != SslPolicyErrors.None;
						return false;
					},
				},
			};
			using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4) };
			using var _ = await client.GetAsync(new Uri($"https://{uri.Authority}/"), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		}
		catch (Exception)
		{
			// expected: the certificate check above always says no
		}

		if (rejected)
		{
			return HttpsProblem.Certificate;
		}

		try
		{
			using var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4), AllowAutoRedirect = false };
			using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4) };
			using var _ = await client.GetAsync(new Uri($"http://{uri.Authority}/"), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			return HttpsProblem.PlainHttp;
		}
		catch (Exception)
		{
			return HttpsProblem.Other;
		}
	}

	/// <summary>The address with http:// in place of https:// (same host, port and path), for "use this instead".</summary>
	internal static string PlainHttpAddress(string url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var uri)
			? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttp, Port = uri.Port, UserName = "", Password = "", Query = "", Fragment = "" }.Uri.ToString().TrimEnd('/')
			: url;

	/// <summary>
	/// Why a request to the server page's address or a sign-in failed, and what to do, in words the page shows.
	/// 1.1.4 (states; layout audit #11): a refused password, an account the server will not sign in, a server error and an
	/// unreachable address each say what to do next, in plain words; the exception's own text (Kiota's "unexpected status
	/// code", Windows' "actively refused it") is never shown: the callers log it. On the server page (<paramref name="serverPage"/>)
	/// nothing has asked for a password yet: a 401 or 403 there comes from something in front of the server. An HTTPS failure
	/// says what <paramref name="https"/> found.
	/// </summary>
	internal static string DescribeFailure(Exception ex, string url, HttpsProblem https = HttpsProblem.None, bool serverPage = false) => ex switch
	{
		ApiException { ResponseStatusCode: 401 or 403 } refused when serverPage =>
			$"The server at {url} refused the connection ({refused.ResponseStatusCode}). Something in front of Jellyfin, such as a reverse proxy " +
			"or a sign-in gateway, may want a sign-in of its own, which this app can't give. Use an address that reaches Jellyfin directly, or ask the server's administrator.",
		ApiException { ResponseStatusCode: 401 } => "Wrong username or password. Check both (the password is case-sensitive) and try again, or sign in with Quick Connect.",
		ApiException { ResponseStatusCode: 403 } =>
			$"{url} doesn't let this account sign in (it may be disabled, or not allowed on this device). Ask the server's administrator.",
		// Nixie 1.9.1 (silo): a server that asks for a pause (429: a locked sign-in name, too many requests) or is too busy to
		// check a password (503) says so, with Retry-After; Kiota's own retries end in a "too many retries" error that names the
		// status. It was "answered with an error (429). Check that this is the address of the Jellyfin server you use."
		_ when RetryAfterHeader.Busy(ex, url) is { Status: 429 } busy => TooManyRequests(busy.Asked, serverPage),
		// a 503 with no Retry-After is as it was ("it may be starting up"); with one (or after Kiota's retries) the server is busy
		_ when RetryAfterHeader.Busy(ex, url) is { Status: 503 } busy503 && (busy503.Asked is not null || ex is not ApiException) => "The server is busy right now. Try again in a moment.",
		ApiException { ResponseStatusCode: >= 500 } api =>
			$"{url} answered with an error ({api.ResponseStatusCode}): it may be starting up or have a problem. Wait a moment and try again; if it keeps happening, its owner may need to know.",
		ApiException api =>
			$"{url} answered with an error ({api.ResponseStatusCode}). Check that this is the address of the Jellyfin server you use, then try again.",
		HttpRequestException secure when IsSecureConnectionFailure(secure) => (https, secure.InnerException) switch
		{
			(HttpsProblem.PlainHttp, _) =>
				$"{url} answers plain HTTP on this port, not HTTPS. Use {PlainHttpAddress(url)} instead, or the server's HTTPS port.",
			(HttpsProblem.Certificate, _) or (HttpsProblem.None, AuthenticationException) =>
				$"The HTTPS certificate of {url} isn't trusted by Windows (for example a self-signed certificate). " +
				"Use the server's http:// address, or add its certificate to the Windows certificate store.",
			_ =>
				$"Couldn't set up a secure (HTTPS) connection to {url}. Check that this is the server's HTTPS address and port, " +
				"or use its http:// address, then try again.",
		},
		// 1.7.3 (rule 11): what the user can do on this PC (it said "Check that the server is running", and "check the server's logs" for a 5xx)
		HttpRequestException => $"Can't reach {url}. Check that the address and port are right and that this PC can reach it (VPN, firewall), then try again.",
		// fluentfin-mpv: the server page's timeout (or the HTTP client's own)
		OperationCanceledException => $"{url} didn't answer in time. Check the address and port, and that this PC can reach the server (VPN, firewall), then try again.",
		_ => $"Something went wrong talking to {url}. Try again; if it keeps happening, the app's log has the details.",
	};

	/// <summary>Nixie 1.9.1 (silo): "too many" says how long when the server did (a locked name: 15 minutes).</summary>
	internal static string TooManyRequests(TimeSpan? asked, bool serverPage = false)
	{
		var what = serverPage ? "The server asked this app to slow down." : "Too many sign-in attempts just now.";
		return asked switch
		{
			{ } wait when wait >= TimeSpan.FromMinutes(60) => $"{what} Try again in about an hour.", // a longer ask is not said in hours
			{ } wait when wait >= TimeSpan.FromSeconds(90) => $"{what} Try again in about {(int)Math.Ceiling(wait.TotalMinutes)} minutes.",
			{ } wait => $"{what} Try again in about {Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))} seconds.",
			_ => $"{what} Wait a few minutes, then try again.",
		};
	}

	public string? QuickConnectProblem { get; private set; }

	public async Task<QuickConnectResult?> GetQuickConnectCode(SavedServer server)
	{
		QuickConnectProblem = null;
		// 1.22 (S3, S4; the self-review): no sign-in is begun at an address that may be another device here before the
		// person's yes (the server's row asks): not a Quick Connect code, not a typed password, not a kept session's end
		// (the audit of the recheck: judged by the address the request goes to, the Jellyfin one, also for a server that
		// has a Silo address: SignInChoice judges that one)
		if (server.GetAddressChoice().AskFirst)
		{
			return null;
		}

		// (the merge: only after the gate; see SettleSaved)
		if (await SettleSaved(server, CancellationToken.None) is { } elsewhere)
		{
			QuickConnectProblem = elsewhere; // the address sends elsewhere: no request is begun there, and the page says the same words
			return null;
		}

		var at = (Url: server.GetServerUrl(), Network: SavedServerExtensions.NetworkNow());
		var client = GetClient(at.Url);
		try
		{
			var code = await client.QuickConnect.Initiate.PostAsync();
			_quickConnectAt = code?.Secret is { Length: > 0 } secret ? (secret, at.Url, at.Network) : null;
			return code;
		}
		catch
		{
			return null;
		}
	}

	// 1.22 (the review's Minor 1): where the Quick Connect code under way was asked for. Its secret is sent every few seconds
	// while the sign-in page waits; a laptop that changes network meanwhile must not go on sending it (to another address, or
	// to whatever has the same address on the new network)
	private (string Secret, string Url, Core.NetworkFacts Network)? _quickConnectAt;

	/// <summary>Whether this code's secret may still be sent: the same address and the same network as when it was asked for.</summary>
	private bool QuickConnectStays(SavedServer server, QuickConnectResult result) =>
		_quickConnectAt is not { } at || at.Secret != result.Secret
		|| (at.Url == server.GetServerUrl() && Core.ServerAddressChoice.Same(at.Network, SavedServerExtensions.NetworkNow()));

	public async Task<QuickConnectResult?> CheckQuickConnectStatus(SavedServer server, QuickConnectResult result)
	{
		if (!QuickConnectStays(server, result) || server.GetAddressChoice().AskFirst)
		{
			throw new QuickConnectGoneException(); // the code is over for the page: nothing more is sent
		}

		var client = GetClient(server.GetServerUrl());
		try
		{
			return await client.QuickConnect.Connect.GetAsync(x =>
			{
				x.QueryParameters.Secret = result.Secret;
			});
		}
		catch (ApiException gone) when (gone.ResponseStatusCode == 404)
		{
			throw new QuickConnectGoneException(); // 1.9.1 (silo): "A denied, expired or unknown request is 404, so the app stops polling"
		}
		catch (Exception ex) when (RetryAfterHeader.Busy(ex, server.GetServerUrl()) is { Status: 429 } busy)
		{
			throw new QuickConnectBusyException(busy.Asked is { } asked ? asked : TimeSpan.FromSeconds(5));
		}
		catch
		{
			return null;
		}
	}

	public async Task<bool> Authenticate(SavedServer server, QuickConnectResult result, bool remember)
	{
		if (server.GetAddressChoice().AskFirst || !QuickConnectStays(server, result))
		{
			return false; // 1.22: as GetQuickConnectCode; and never on another network than the code's
		}

		var url = server.GetServerUrl();
		var client = GetClient(url);
		try
		{
			var auth = await client.Users.AuthenticateWithQuickConnect.PostAsync(new QuickConnectDto
			{
				Secret = result.Secret,
			});

			if (auth is not null)
			{
				SessionInfo.CurrentUserCrendentials = null;
				await FinishSignIn(url, auth);
				// Seaglass 1.1.4: as the password sign-ins do: the Account menu and the messages name the server
				titleBarViewModel.CurrentServer = server;
				// 174-signin: "Remember me" keeps it, as a password sign-in's: nothing was saved, so every start asked again. Its
				// password is an empty one, protected: 1.7.3 and earlier read it at the start (an empty array threw there).
				// 174-sessions: off, the next start signs in as nobody (the sign-in page forgets a remembered one, BS-m1)
				if (auth.User?.Name is { Length: > 0 } name)
				{
					SavedUser? keep = null;
					if (remember && auth.AccessToken is { Length: > 0 } token)
					{
						var entropy = settingsService.GetEntropyBytes();
						keep = new SavedUser { Username = name, Password = "".Protect(entropy), Token = token.Protect(entropy) };
					}

					SignedIn(server, name, keep);
				}

				setupNavigationService.NavigateTo<ShellViewModel>();
			}

			return auth is not null;
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Quick Connect sign-in to {Url} failed", BridgeRedaction.ServerForLog(url));
			return false;
		}
	}

	public string? SavedSignInProblem { get; private set; }

	/// <inheritdoc/>
	public (string Name, bool Kept)? CurrentSignIn { get; private set; }

	public bool SavedSignInRefused { get; private set; }

	/// <summary>1.22: the last saved sign-in was not sent (its address may be another device on this network); nothing was forgotten.</summary>
	public bool SavedSignInHeld { get; private set; }

	public Task<bool> Authenticate(SavedServer server, SavedUser user) => Authenticate(server, user, CancellationToken.None);

	public async Task<bool> Authenticate(SavedServer server, SavedUser user, CancellationToken cancellationToken)
	{
		SavedSignInProblem = null;
		SavedSignInRefused = false;
		NativeSignInNeeded = false;
		SavedSignInHeld = false;

		// 1.22 (S3, S4): nothing saved (a password, a token, a kept Silo session) is sent by itself to an unencrypted
		// home-network address on a network that isn't the one it was saved on: whatever device has that address here would
		// get it. Held, kept, and the server list asks the person (its row: the yes is ServerAddressChoice.Allow)
		if (server.SignInChoice() is { AskFirst: true } held)
		{
			logger.LogInformation("A saved sign-in was not sent by itself: its address is an unencrypted local one, and this is not the network it was saved on");
			SavedSignInHeld = true;
			SavedSignInProblem = Core.ServerAddressChoice.NotByItself(NameOf(server), held.Url);
			return false;
		}

		// 1.11 (silo, S1): a Silo server's saved sign-in goes on natively (its kept session), a 1.10 one through Silo's layer included
		// (1.22: unless a Jellyfin address was typed for the server in this run: that sign-in is the typed address's, and a
		// Silo server keeps its Silo address until it worked)
		if (IsSiloNative(server, user) && (user.Kind == ServerSessionKind.Silo || Core.ServerAddressChoice.TypedFor(server.AddressKey(), SavedServerExtensions.NetworkNow()) is null))
		{
			return await ResumeNative(server, user, cancellationToken);
		}

		// the first update after 1.21.1 (redirects): the address is settled before the password or the token goes out
		if (await SettleSaved(server, cancellationToken) is { } elsewhere)
		{
			SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. {elsewhere}";
			return false; // the saved sign-in stays
		}

		// 174-signin: a saved Quick Connect sign-in goes on with its token (there is no password to send)
		if (user.Token.Length > 0)
		{
			return await Resume(server, user, cancellationToken);
		}

		var (error, refusal) = await AuthenticateSettled(server, user.Username, user.Password.Unprotect(settingsService.GetEntropyBytes()), cancellationToken);
		var success = error is null;

		if (success)
		{
			titleBarViewModel.CurrentServer = server;
			SessionInfo.CurrentUserCrendentials = user;
			SignedInAgain(server, user);
		}
		else if (refusal == 401 && server.SignInIsAway())
		{
			// 1.22: a 401 from an address that may be another device here (the person said yes to trying it) forgets nothing
			SavedSignInProblem = Core.ServerAddressChoice.RefusedAway(NameOf(server), server.GetServerUrl());
		}
		else if (refusal == 401)
		{
			// 174-sessions (BS-M4): a saved password the server refuses is never sent again by itself. Jellyfin disables an
			// account after 3 failed sign-ins (5 for an administrator) and only the server's administrator can turn it on again;
			// every start sent it once, and so did Sign in again. Forgotten, the name kept: the sign-in page asks once
			await ForgetAsync(server, user.Username);
			SavedSignInRefused = true;
			SavedSignInProblem = NoLongerWorks(server);
		}
		else if (refusal == 403)
		{
			// the review's m1: Jellyfin answers 403 (the account disabled, remote access off, outside its allowed hours) only
			// once the password is right, and those don't count toward the lockout: the password stays, for the next start
			SavedSignInProblem = NotNow(server);
		}
		else
		{
			// 174-sessions (BS-M3): the reason, naming the server (the server list opened without a word); kept for the next start
			SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. {error}";
		}

		return success;
	}

	public async Task<string?> Authenticate(SavedServer server, string username, string password, bool remember)
	{
		// 1.22: a typed password too. The sign-in page can open without the server's row (Switch user, Sign in again, a
		// refused saved sign-in), and the person can't see there that the address may be another device on this network
		// (the audit of the recheck: judged by the address the password goes to, the Jellyfin one)
		if (server.GetAddressChoice() is { AskFirst: true } asks)
		{
			return Core.ServerAddressChoice.NotSentYet(NameOf(server), asks.Url);
		}

		// (the merge: only after the gate; see SettleSaved)
		if (await SettleSaved(server, CancellationToken.None) is { } elsewhere)
		{
			return elsewhere; // the password was not sent
		}

		var (error, _) = await AuthenticateSettled(server, username, password, CancellationToken.None);

		if (error is null)
		{
			titleBarViewModel.CurrentServer = server;

			var user = new SavedUser
			{
				Username = username,
				Password = password.Protect(settingsService.GetEntropyBytes()),
			};
			SessionInfo.CurrentUserCrendentials = user;

			// 174-signin: one saved user whatever the case of the name. 174-sessions: "Remember me" off, the next start signs in
			// as nobody (the sign-in page forgets a remembered one when its box is unticked for it, BS-m1)
			SignedIn(server, username, remember ? user : null);

			setupNavigationService.NavigateTo<ShellViewModel>();
		}

		return error;
	}

	/// <summary>1.9.1 (leftovers): Silo's 401 for an account that holds a temporary password (its Jellyfin layer cannot run the change).</summary>
	internal const string PasswordChangeNeeded = "This account has to set a new password in Silo first, then sign in here.";

	/// <returns><c>null</c> on success, otherwise a message describing why sign-in failed; a refusal: the server said no (401, 403).</returns>
	private async Task<(string? Error, int? Refusal)> Authenticate(string url, string username, string password, CancellationToken cancellationToken)
	{
		var signInWatch = SignInRefusal.Begin(); // 1.9.1 (leftovers): a 401's body says a temporary password (the SDK's exception has none)
		var sentOn = RetryAfterHeader.Noting.Value = new RetryAfterHeader.RedirectNote(); // a redirect off the server is not followed: noted
		try
		{
			var client = GetClient(url);
			var auth = await client.Users.AuthenticateByName.PostAsync(new AuthenticateUserByName
			{
				Username = username,
				Pw = password
			}, cancellationToken: cancellationToken);

			if (auth is null)
			{
				// (a redirect that was not followed reads as "no session": 301 tells the caller to settle the address, AfterRedirect)
				return ("The server returned no session.", sentOn.Refused ? 301 : null);
			}

			await FinishSignIn(url, auth);
			return (null, null);
		}
		catch (Exception ex)
		{
			// 1.1.4 (states): the address as a log may show it (no user info, no query)
			logger.LogError(ex, "Sign-in to {Url} failed", BridgeRedaction.ServerForLog(url));
			if (ex is ApiException { ResponseStatusCode: 401 } && signInWatch.PasswordChangeNeeded)
			{
				// not a wrong password: nothing is forgotten (no refusal code), and the words say what to do
				return (PasswordChangeNeeded, null);
			}

			// (a redirect's status too: the caller settles the address then, AfterRedirect)
			return (await Describe(ex, url, cancellationToken), ex is ApiException { ResponseStatusCode: 401 or 403 or (>= 300 and < 400) } refused ? refused.ResponseStatusCode : sentOn.Refused ? 301 : null);
		}
		finally
		{
			SignInRefusal.End(); // 1.9.1 leftovers: this sign-in's watch ends with it
			RetryAfterHeader.Noting.Value = null;
		}
	}

	/// <summary>
	/// A sign-in that was answered with a redirect (an https address that sends on; an http one that answered directly
	/// earlier this run): the address is settled now. Retry: it settled to another address, where the sign-in is tried once
	/// more. Words: the refusal, instead of a bare "answered with an error (301)".
	/// </summary>
	private async Task<(bool Retry, string? Words)> AfterRedirect(SavedServer server, string url, CancellationToken cancellationToken)
	{
		var words = await SettleSaved(server, cancellationToken, afterRedirect: true);
		return (words is null && server.GetServerUrl().TrimEnd('/') != url.TrimEnd('/'), words);
	}

	// a password sign-in at the server's address; after a redirect's answer, once more where the address settled
	private async Task<(string? Error, int? Refusal)> AuthenticateSettled(SavedServer server, string username, string password, CancellationToken cancellationToken)
	{
		var url = server.GetServerUrl();
		var (error, refusal) = await Authenticate(url, username, password, cancellationToken);
		if (refusal is not (>= 300 and < 400))
		{
			return (error, refusal);
		}

		var (retry, words) = await AfterRedirect(server, url, cancellationToken);
		if (retry)
		{
			(error, refusal) = await Authenticate(server.GetServerUrl(), username, password, cancellationToken);
			return (error, refusal is 401 or 403 ? refusal : null);
		}

		return (words ?? error, null);
	}

	/// <summary>
	/// Why a sign-in failed, in the page's words (<see cref="DescribeFailure"/>); an HTTPS failure is looked into first, for
	/// up to 10 s and no longer than <paramref name="cancellationToken"/> allows (174-sessions: the start's bound).
	/// </summary>
	private static async Task<string> Describe(Exception ex, string url, CancellationToken cancellationToken)
	{
		HttpsProblem https;
		using (var diagnosis = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
		{
			diagnosis.CancelAfter(TimeSpan.FromSeconds(10));
			https = IsSecureConnectionFailure(ex) ? await DiagnoseHttps(url, diagnosis.Token) : HttpsProblem.None;
		}

		return DescribeFailure(ex, url, https);
	}

	/// <summary>The server as the messages name it: its name, else its address's host (and port).</summary>
	private static string NameOf(SavedServer server) => LoginViewModel.ServerNameOf(server) is { Length: > 0 } name ? name : "the server";

	/// <summary>174-signin: a saved sign-in the server refused (a token, 174-sessions: or a password).</summary>
	internal static string NoLongerWorks(SavedServer server) => $"The saved sign-in to {NameOf(server)} no longer works. Sign in again.";

	/// <summary>
	/// 174-sessions (the review's m1): a 403 to a saved sign-in: the server's own rule for the account (disabled, remote
	/// access off, outside its allowed hours), nothing this PC can change.
	/// </summary>
	internal static string NotNow(SavedServer server) =>
		$"{NameOf(server)} doesn't let this account sign in right now. Try again later; if it keeps happening, the server's owner may need to know.";

	/// <summary>
	/// 174-sessions: what a sign-in that worked leaves on this PC. <paramref name="keep"/> ("Remember me") is saved for the
	/// next start, which signs in to the server signed in to last (BS-M2); none leaves the saved sign-ins as they are, and the
	/// next start signs in as nobody (the review's Major and m2).
	/// The server is saved again when it isn't (BS-m2: removed in Settings while signed in to it, "sign in to add it again"
	/// left none). A settings file that can't be written doesn't undo the sign-in: it is logged.
	/// </summary>
	// 1.22 (the review's M2): a sign-in the person chose to make away from the server's known network worked: noted with
	// the server, so the server list can OFFER to stop asking on this network. Nothing is trusted here
	private void SignedIn(SavedServer server, string userName, SavedUser? keep)
	{
		server.SettleTyped(SavedServerExtensions.NetworkNow()); // (the recheck's Major: an address typed for a saved server is saved only now)
		server.NoteChosenNetwork(SavedServerExtensions.NetworkNow());
		try
		{
			if (settings is { } saved && !saved.Servers.Contains(server) && !saved.Servers.Any(x => x.Id.Length > 0 && x.Id == server.Id))
			{
				saved.Servers.Add(server);
			}

			SavedSignIns.SignedIn(settings?.Servers ?? [server], server, userName, keep is not null);
			if (keep is not null)
			{
				SavedSignIns.Remember(server, keep); // its change saves the server list, the last sign-in with it
			}

			settings?.SaveServerDetails();
			CurrentSignIn = (keep?.Username ?? userName.Trim(), keep is not null); // 1.10 (silo, the review's Major 1)
			if (keep is not null)
			{
				silo?.Restore(server, jellyfinClient.BaseUrl, jellyfinClient.UserId, keep.Username); // 1.10 (silo, B0): the user's kept native session, when there is one
			}
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "The sign-in could not be saved in the settings");
		}
	}

	/// <summary>174-sessions (BS-M2): a saved sign-in used again (the start, Sign in again) is the last one, when it is saved.</summary>
	private void SignedInAgain(SavedServer server, SavedUser user)
	{
		// 1.22 (the review's M2): a sign-in the person chose to make away from the server's known network worked: noted with
		// the server, so the server list can OFFER to stop asking on this network. Nothing is trusted here
		var settled = server.SettleTyped(SavedServerExtensions.NetworkNow()); // (the recheck's Major: saved only after the sign-in worked)
		if (server.NoteChosenNetwork(SavedServerExtensions.NetworkNow()) || settled)
		{
			try
			{
				settings?.SaveServerDetails();
			}
			catch (Exception ex)
			{
				logger.LogWarning("The network of a chosen sign-in couldn't be saved ({Error})", ex.GetType().Name);
			}
		}

		if (!server.Users.Any(x => SavedSignIns.CanSignIn(x) && string.Equals(x.Username.Trim(), user.Username.Trim(), StringComparison.OrdinalIgnoreCase)))
		{
			CurrentSignIn = (user.Username, false); // 1.10 (silo): not kept, so no native session is saved with it
			silo?.Restore(server, jellyfinClient.BaseUrl, jellyfinClient.UserId, null); // and none of another user's stays in use
			return; // a sign-in without "Remember me", signed in again: still not remembered
		}

		try
		{
			SavedSignIns.SignedIn(settings?.Servers ?? [server], server, user.Username, kept: true);
			settings?.SaveServerDetails();
			CurrentSignIn = (user.Username, true); // 1.10 (silo, the review's Major 1)
			silo?.Restore(server, jellyfinClient.BaseUrl, jellyfinClient.UserId, user.Username); // 1.10 (silo, B0): exactly that saved user's kept native session
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "The last sign-in could not be saved in the settings");
		}
	}

	/// <summary>
	/// 174-sessions (BS-M4): a saved sign-in the server refused goes (its password or its token; the name stays as the
	/// server's last user, for the sign-in page), and the session's copy of it, so nothing sends it again.
	/// </summary>
	private async Task ForgetAsync(SavedServer server, string userName)
	{
		if (silo is not null)
		{
			await silo.ForgetUsersAsync(server, userName); // 1.10 (silo, the review's Minor 4): its native session ended on Silo first
		}

		if (SessionInfo.CurrentUserCrendentials is { } current && string.Equals(current.Username.Trim(), userName.Trim(), StringComparison.OrdinalIgnoreCase))
		{
			SessionInfo.CurrentUserCrendentials = null!;
		}

		try
		{
			SavedSignIns.Forget(server, userName);
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "The refused saved password could not be removed from the settings");
		}
	}

	/// <summary>
	/// 174-signin: a saved Quick Connect sign-in (<see cref="SavedUser.Token"/>), at a start: the server says whose the token
	/// is (GET /Users/Me) and the session goes on with it, as a password sign-in's does. A token the server refuses (401:
	/// signed out on another device, the device removed; 174-sessions: a 403 keeps it) is forgotten, and <see cref="SavedSignInProblem"/> says so
	/// (the server list opened without a word, and every start tried the dead token again; 174-sessions: on the server's
	/// sign-in page, <see cref="SavedSignInRefused"/>). No answer (the network, the server down) is no sign-in either, but the
	/// token stays for the next start (174-sessions: and the server list says why).
	/// </summary>
	private async Task<bool> Resume(SavedServer server, SavedUser user, CancellationToken cancellationToken, bool settledAgain = false)
	{
		var url = server.GetServerUrl();
		var sentOn = RetryAfterHeader.Noting.Value = new RetryAfterHeader.RedirectNote(); // a redirect off the server is not followed: noted
		try
		{
			var token = user.Token.Unprotect(settingsService.GetEntropyBytes());
			var me = await GetClient(url, token).Users.Me.GetAsync(cancellationToken: cancellationToken);
			if (me?.Id is null && sentOn.Refused && !settledAgain)
			{
				throw new ApiException("the address sends on") { ResponseStatusCode = 301 }; // settled below, as an error with that status is
			}

			if (me?.Id is not { } userId)
			{
				SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. Try again; if it keeps happening, the app's log has the details."; // 174-sessions (BS-M3)
				return false;
			}

			SessionInfo.CurrentUserCrendentials = null; // as after Quick Connect: no password (Jellyseerr, Sign in again)
			await FinishSignIn(url, new AuthenticationResult { AccessToken = token, User = me, ServerId = me.ServerId ?? server.Id });
			titleBarViewModel.CurrentServer = server;
			SignedInAgain(server, user);
			_ = FindSessionId(url, token, userId); // not waited for: the first screen does not show it
			return true;
		}
		catch (Exception moved) when (!settledAgain && (sentOn.Refused || moved is ApiException { ResponseStatusCode: >= 300 and < 400 }))
		{
			// the first update after 1.21.1 (redirects): the address sends on; settled now, and tried once more where it settled
			var (retry, words) = await AfterRedirect(server, url, cancellationToken);
			if (retry)
			{
				return await Resume(server, user, cancellationToken, settledAgain: true);
			}

			SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. {words ?? await Describe(moved, url, cancellationToken)}";
			return false;
		}
		catch (ApiException notNow) when (notNow.ResponseStatusCode is 403)
		{
			// 174-sessions (the review's m1): the token is good, the account isn't let in now (disabled, remote access off,
			// outside its hours): kept for the next start, as a password is
			logger.LogWarning("The server at {Url} doesn't let the saved Quick Connect sign-in's account in now (403); it is kept", BridgeRedaction.ServerForLog(url));
			SavedSignInProblem = NotNow(server);
			return false;
		}
		catch (ApiException refused) when (refused.ResponseStatusCode is 401 && server.SignInIsAway())
		{
			// 1.22: a 401 from an address that may be another device here (the person said yes to trying it) forgets nothing
			logger.LogWarning("An address away from its network refused the saved Quick Connect sign-in (401); it is kept");
			SavedSignInProblem = Core.ServerAddressChoice.RefusedAway(NameOf(server), url);
			return false;
		}
		catch (ApiException refused) when (refused.ResponseStatusCode is 401)
		{
			logger.LogWarning("The server at {Url} refused the saved Quick Connect sign-in ({Status}); it is forgotten", BridgeRedaction.ServerForLog(url), refused.ResponseStatusCode);
			if (silo is not null)
			{
				await silo.ForgetUsersAsync(server, user.Username, tokenOnly: true); // 1.10 (silo, the review's Minor 4)
			}

			try
			{
				SavedSignIns.ForgetToken(server, user.Username);
			}
			catch (Exception ex)
			{
				logger.LogWarning(ex, "The refused saved sign-in could not be removed from the settings");
			}

			SavedSignInRefused = true; // 174-sessions: the sign-in page next, with the name
			SavedSignInProblem = NoLongerWorks(server);
			return false;
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "The saved Quick Connect sign-in to {Url} didn't work; it is kept for the next start", BridgeRedaction.ServerForLog(url));
			SavedSignInProblem = $"Couldn't sign in to {NameOf(server)}. {await Describe(ex, url, cancellationToken)}"; // 174-sessions (BS-M3): it said nothing
			return false;
		}
	}

	/// <inheritdoc/>
	public async Task EndKeptSessions(SavedServer server, IEnumerable<SavedUser> users)
	{
		// 1.22: a kept session's token is not sent to an address that may be another device here; it is forgotten on this PC
		// all the same (the session then ends on the server by its own age)
		// (the audit of the recheck: judged by the address the tokens go to, the Jellyfin one. SignInChoice judges a Silo
		// server's Silo address, so beside an https Silo address the tokens went to an http home address unasked)
		if (server.HoldsSecretAt(server.GetServerUrl()))
		{
			logger.LogInformation("[sign-in] kept sessions were not ended on the server: its address is an unencrypted local one, and this is not the network it was saved on");
			return;
		}

		var url = server.GetServerUrl();
		foreach (var user in users.Where(x => x.Token.Length > 0).ToList())
		{
			try
			{
				var token = user.Token.Unprotect(settingsService.GetEntropyBytes());
				using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
				await GetClient(url, token).Sessions.Logout.PostAsync(cancellationToken: bound.Token);
				logger.LogInformation("[sign-in] a saved sign-in's kept session on {Url} ended before it is forgotten", BridgeRedaction.ServerForLog(url));
			}
			catch (Exception ex)
			{
				logger.LogWarning("[sign-in] a saved sign-in's kept session on {Url} couldn't be ended ({Error}); it is forgotten all the same", BridgeRedaction.ServerForLog(url), ex.GetType().Name);
			}
		}
	}

	/// <summary>
	/// 174-signin: this device's session on the server, which a sign-in's answer carries and a resumed one's has none of (Play
	/// On leaves it out of its list). Never throws; nothing when it can't be read or the sign-in changed meanwhile.
	/// </summary>
	private async Task FindSessionId(string url, string token, Guid userId)
	{
		try
		{
			var device = Core.InstallDeviceId.Current;
			var sessions = await GetClient(url, token).Sessions.GetAsync(x => x.QueryParameters.DeviceId = device);
			if (sessions?.FirstOrDefault(x => x.UserId == userId)?.Id is { Length: > 0 } id && SessionInfo.AccessToken == token)
			{
				SessionInfo.SessionId = id;
			}
		}
		catch (Exception ex)
		{
			logger.LogDebug(ex, "This device's session on {Url} could not be read", BridgeRedaction.ServerForLog(url));
		}
	}

	/// <summary>
	/// fluentfin-mpv (startup-perf review): FluentFin's session first, then the user in the title bar. The user is what shows
	/// search and the account menu (Log out, Switch user), and the window is shown before an automatic sign-in finishes
	/// (ActivationService): a sign-out in that gap revoked the token, then the sign-in opened the shell on it anyway. Set
	/// last, the menu exists only once the shell is about to open (the callers navigate right after, with no wait between).
	/// A sign-in that fails leaves no user behind.
	/// </summary>
	internal async Task FinishSignIn(string url, AuthenticationResult auth, ServerSessionKind kind = ServerSessionKind.Jellyfin)
	{
		// 1.11 (silo, S0): the sign-in's kind first: the app's client (ServerClient) routes by it from Initialize on. Every sign-in here
		// is a Jellyfin one (Silo's layer included); a native Silo sign-in (S1) says Silo
		SessionInfo.Kind = kind;
		await jellyfinClient.Initialize(url, auth);
		titleBarViewModel.User = auth.User;
	}

	private static JellyfinApiClient GetClient(string url, string? token = null, HttpClient? http = null)
	{
		var id = Core.InstallDeviceId.Current; // 1.5.1 fixes (BH-150-M2): this copy's id, not the PC's (sign-in and the server page alike)
		var settings = new JellyfinSdkSettings();
		settings.SetServerUrl(url);
		settings.Initialize(Core.AppIdentity.ClientName, Core.AppVersion.Current, Environment.MachineName, id);
		if (token is not null)
		{
			settings.SetAccessToken(token); // 174-signin: a saved Quick Connect sign-in (Resume)
		}
		// 1.9.1 (silo): the same retry setting as the app's client: a locked name's 900 s Retry-After reaches the sign-in's words
		return new JellyfinApiClient(new JellyfinRequestAdapter(new JellyfinAuthenticationProvider(settings), settings,
			http ?? RetryAfterHeader.CreateClient()));
	}
}
