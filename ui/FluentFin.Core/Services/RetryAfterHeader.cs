using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware.Options;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.9.1 (silo): the wait a 429 or 503 asked for (<c>Retry-After</c>, jellycompat-api.md 1006-1008, 977-984), and how the
/// client's own retries are set so the app's handling is reached.
/// </summary>
/// <remarks>
/// Kiota's retry handler waits out a <c>Retry-After</c> up to three times before the app sees the answer: a locked sign-in name
/// (900 s) outlasted the 100 s HTTP timeout, and an index page (45 s) timed out first, so the words and waits never showed.
/// <see cref="Options"/> keeps the handler for a short ask (<see cref="KiotaLongest"/> or less, and a busy answer with no
/// <c>Retry-After</c> as ever) and lets a longer one through as it is: an <see cref="ApiException"/> with its headers.
/// </remarks>
public static class RetryAfterHeader
{
	/// <summary>The longest wait the app's own handling (the index's reads) waits for one answer.</summary>
	public static readonly TimeSpan Most = TimeSpan.FromSeconds(60);

	/// <summary>The longest <c>Retry-After</c> Kiota's retry handler still waits out itself.</summary>
	public static readonly TimeSpan KiotaLongest = TimeSpan.FromSeconds(5);

	// a value past this is read as this (a header of 9999999999999999 seconds must not overflow a TimeSpan)
	private static readonly TimeSpan s_cap = TimeSpan.FromDays(1);

	/// <summary>An HTTP client with Kiota's default handlers and <see cref="Options"/>: what the sign-in's API client uses.</summary>
	public static HttpClient CreateClient(HttpMessageHandler? network = null) => Microsoft.Kiota.Http.HttpClientLibrary.KiotaClientFactory.Create(
		new AnswerWatch { InnerHandler = network ?? Microsoft.Kiota.Http.HttpClientLibrary.KiotaClientFactory.GetDefaultHttpMessageHandler() }, Options()); // 1.9.1 (leftovers): AnswerWatch reads a refused sign-in's body

	/// <summary>The request options (the retry handler's) the sign-in's HTTP client is made with.</summary>
	public static IRequestOption[] Options() => [RequestOption, SameServer];

	/// <summary>
	/// 1.22 (the security review, redirects): a redirect is followed only on the server's own host, port and scheme. Kiota's
	/// handler drops the Authorization header for another host, but sends the body again on a 307 or 308, so a password typed
	/// for one server went to the host a redirect named; and with only the port changed the token went along too.
	/// </summary>
	public static readonly RedirectHandlerOption SameServer = new() { ShouldRedirect = FollowOrNote };

	/// <summary>
	/// A caller's note that a redirect was not followed (Kiota then hands back the redirect's own answer, which for a
	/// sign-in reads as "no session", not as an error with a status): set before the request, read after it.
	/// </summary>
	public sealed class RedirectNote
	{
		public bool Refused { get; set; }
	}

	public static readonly AsyncLocal<RedirectNote?> Noting = new();

	private static bool FollowOrNote(HttpResponseMessage response)
	{
		var follow = StaysOnTheServer(response);
		if (!follow && Noting.Value is { } note)
		{
			note.Refused = true;
		}

		return follow;
	}

	internal static bool StaysOnTheServer(HttpResponseMessage response)
	{
		if (response.Headers.Location is not { } to)
		{
			return false;
		}

		if (!to.IsAbsoluteUri)
		{
			return true; // a path on the same server
		}

		return response.RequestMessage?.RequestUri is { } from
			&& string.Equals(from.Scheme, to.Scheme, StringComparison.OrdinalIgnoreCase)
			&& string.Equals(from.Host, to.Host, StringComparison.OrdinalIgnoreCase)
			&& from.Port == to.Port;
	}

	/// <summary>
	/// The retry option of one request (<c>x.Options.Add(RetryAfterHeader.RequestOption)</c> in its configuration): the index's reads and
	/// the sign-in hand a long <c>Retry-After</c> to the app. Every other read keeps Kiota's own waits (a proxy's 30 s is waited out, as
	/// it was, not failed at once).
	/// </summary>
	public static readonly RetryHandlerOption RequestOption = new() { ShouldRetry = (_, _, response) => ShouldRetry(response) };

	/// <summary>
	/// Kiota's own retry set (429, 503, 504) but a busy answer that asks for more than <see cref="KiotaLongest"/>, which goes to the
	/// app. (This predicate replaces the handler's status test, so it carries it: any other answer is not retried.)
	/// </summary>
	internal static bool ShouldRetry(HttpResponseMessage response) =>
		(IsBusy(response.StatusCode) || response.StatusCode == HttpStatusCode.GatewayTimeout)
		&& !(IsBusy(response.StatusCode) && Parse(response.Headers.RetryAfter) is { } asked && asked > KiotaLongest);

	private static bool IsBusy(HttpStatusCode status) => status is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;

	/// <summary>A <c>Retry-After</c> value (seconds or a date), from 0 to a day; null when there is none or it is not one.</summary>
	public static TimeSpan? Parse(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return null;
		}

		value = value.Trim();
		if (value.All(char.IsAsciiDigit))
		{
			return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds <= s_cap.TotalSeconds
				? TimeSpan.FromSeconds(seconds)
				: s_cap; // too long to be a number of seconds that fits: a day
		}

		return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
			? Day(at - DateTimeOffset.UtcNow)
			: null;
	}

	internal static TimeSpan? Parse(System.Net.Http.Headers.RetryConditionHeaderValue? header) =>
		header is null ? null : header.Delta is { } delta ? Day(delta) : header.Date is { } at ? Day(at - DateTimeOffset.UtcNow) : null;

	private static TimeSpan Day(TimeSpan wait) => wait < TimeSpan.Zero ? TimeSpan.Zero : wait > s_cap ? s_cap : wait;

	// The last wait a busy answer with a Retry-After asked for, per server (noted by AnswerWatch, under Kiota's retries): Kiota
	// retries a busy answer three times, waiting what it asks, and then throws an exception that no longer carries the header
	private static readonly ConcurrentDictionary<string, (TimeSpan Asked, long At)> s_noted = new(StringComparer.OrdinalIgnoreCase);

	private static string? Key(string? serverUrl) => Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) ? uri.Authority : null;

	internal static void Note(HttpResponseMessage response)
	{
		if (IsBusy(response.StatusCode) && Parse(response.Headers.RetryAfter) is { } asked && response.RequestMessage?.RequestUri?.Authority is { } key)
		{
			s_noted[key] = (asked, Environment.TickCount64);
		}
	}

	/// <summary>Forgets what was noted (another server or user is signed in: it was for the one before).</summary>
	public static void Forget() => s_noted.Clear();

	/// <summary>The wait the last busy answer of that server asked for (not cut to <see cref="Most"/>), when it came in the last three minutes.</summary>
	internal static TimeSpan? Recent(string? serverUrl) =>
		Key(serverUrl) is { } key && s_noted.TryGetValue(key, out var noted) && Environment.TickCount64 - noted.At < 180_000 ? noted.Asked : null;

	/// <summary>
	/// A busy server whose answer asked for a wait the app waits out: a 429 or 503 with <c>Retry-After</c> (or Kiota's "too many
	/// retries" after such answers), from one second to <see cref="Most"/>. Null for any other failure, and for a busy answer that
	/// named no wait: that is as it was.
	/// </summary>
	internal static TimeSpan? BusyWait(Exception ex, string? serverUrl) =>
		Busy(ex, serverUrl) is { Asked: { } asked } ? Clamp(asked) : null;

	private static TimeSpan Clamp(TimeSpan wait) => wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > Most ? Most : wait;

	/// <summary>
	/// Whether the failure is a busy server (429, 503), and the wait it asked for when that is known (not cut to
	/// <see cref="Most"/>: a locked sign-in name asks for 15 minutes). Kiota's "too many retries" names the status of the answers
	/// but no longer carries their header: <paramref name="serverUrl"/>'s last noted one stands for it.
	/// </summary>
	public static (int Status, TimeSpan? Asked)? Busy(Exception ex, string? serverUrl = null)
	{
		for (var e = ex; e is not null; e = e.InnerException)
		{
			if (e is ApiException { ResponseStatusCode: 429 or 503 } api)
			{
				return (api.ResponseStatusCode, Asked(api));
			}

			if (e.Message.Contains("Too many retries", StringComparison.OrdinalIgnoreCase))
			{
				var status = e.Message.Contains("TooManyRequests", StringComparison.Ordinal) ? 429 : e.Message.Contains("ServiceUnavailable", StringComparison.Ordinal) ? 503 : 0;
				if (status != 0)
				{
					return (status, Recent(serverUrl));
				}
			}
		}

		return null;
	}

	/// <summary>The answer's <c>Retry-After</c> as it came (seconds, or a date, at most a day); null without one.</summary>
	public static TimeSpan? Asked(ApiException ex)
	{
		string? value = null;
		if (ex.ResponseHeaders is { } headers)
		{
			foreach (var h in headers)
			{
				if (h.Key.Equals("Retry-After", StringComparison.OrdinalIgnoreCase))
				{
					value = h.Value.FirstOrDefault();
				}
			}
		}

		return Parse(value);
	}
}
