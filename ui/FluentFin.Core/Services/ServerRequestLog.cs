using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Services;

/// <summary>
/// devlogs (2026-12-06): one Debug line per request the app's clients send to a server (<see cref="AnswerWatch"/> under the Jellyfin
/// clients, <see cref="SiloApi"/> for Silo's own): <c>[http] GET /Users/Me 200 in 12 ms, 1234 bytes</c>. The method, the path without
/// its query (a query can carry a token or a search), the status, the time and the answer's length: never the server's address, a
/// header or a body. Written only when the log is detailed (<see cref="Start"/> asks first, so an installed run pays nothing).
/// </summary>
public static class ServerRequestLog
{
	/// <summary>Where the lines go; set by the app at its start (nothing before, and in tests unless one sets it).</summary>
	public static ILogger Log { get; set; } = NullLogger.Instance;

	/// <summary>The moment a request starts, to time it; 0 when no line will be written.</summary>
	public static long Start() => Log.IsEnabled(LogLevel.Debug) ? Stopwatch.GetTimestamp() : 0;

	/// <summary>A request answered (any status).</summary>
	public static void Answered(long started, HttpMethod method, string? address, int status, long? bytes)
	{
		if (started == 0)
		{
			return;
		}

		Log.LogDebug("[http] {Method} {Path} {Status} in {Ms} ms, {Bytes} bytes", method.Method, PathOf(address), status, Ms(started),
			bytes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?");
	}

	/// <summary>A request with no answer: the exception's type only (its message can name the address).</summary>
	public static void Failed(long started, HttpMethod method, string? address, Exception failure)
	{
		if (started == 0)
		{
			return;
		}

		Log.LogDebug("[http] {Method} {Path} {Outcome} in {Ms} ms: {Error}", method.Method, PathOf(address),
			failure is OperationCanceledException ? "cancelled" : "failed", Ms(started), failure.GetType().Name);
	}

	/// <summary>The path of <paramref name="address"/> (a full URL, or a path with its query) without the host, the query or a fragment.</summary>
	public static string PathOf(string? address)
	{
		if (string.IsNullOrEmpty(address))
		{
			return "/";
		}

		if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
		{
			return uri.AbsolutePath;
		}

		var end = address.IndexOfAny(['?', '#']);
		return end >= 0 ? address[..end] : address;
	}

	private static long Ms(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
}
