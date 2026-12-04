using System.Text.Json;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S5): playback's requests, as the current session's profile, refreshed as every read is. They go through S1's one
/// <see cref="SiloSessions.SendAsync"/> (S10 kept one copy of the two; S5's rule that <c>/playback</c> isn't counted against the budget is
/// there, <see cref="IsPlaybackRoute"/>).
/// </summary>
public sealed partial class SiloSessions
{
	/// <summary>Silo's playback routes (<c>/api/v2/playback/...</c>), which its request quota leaves out.</summary>
	internal static bool IsPlaybackRoute(string pathAndQuery) => pathAndQuery.StartsWith("/api/v2/playback/", StringComparison.Ordinal);

	/// <summary>Nixie 1.11 (silo, S5): the current session's Silo address for <paramref name="key"/>; null when none.</summary>
	public string? SiloUrlOf(string key)
	{
		lock (_lock)
		{
			return _current is { } c && c.Key == key ? c.Session.SiloUrl : null;
		}
	}
}

/// <summary>
/// Nixie 1.11 (silo, S5): playback's requests through the kept native session of one account (<see cref="SiloSessions.SendAsync"/>): its
/// profile's headers, its refresh, its budget. <paramref name="key"/> names the account (<see cref="HomeCache.FileKey"/>).
/// </summary>
public sealed class SiloSessionTransport(SiloSessions sessions, Func<string?> key) : ISiloTransport
{
	public string BaseAddress => (key() is { } k ? sessions.SiloUrlOf(k) : null) ?? "";

	public string ProfileId => (key() is { } k ? sessions.ProfileIdOf(k) : null) ?? "";

	public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken = default) =>
		key() is { } k ? sessions.SendAsync(k, method, pathAndQuery, body, cancellationToken) : throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
}
