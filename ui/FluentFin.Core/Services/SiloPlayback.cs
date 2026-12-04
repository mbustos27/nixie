using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S5): how playback reaches Silo's own API: one authenticated request with a JSON body (or none), as the signed-in profile.
/// In the app it is the kept native session (<see cref="SiloSessionTransport"/>: its refresh and budget); tests and the live check give a
/// plain one (<see cref="SiloApiTransport"/>). <see cref="BaseAddress"/> is Silo's own address, which the plan's root-relative URLs join.
/// </summary>
public interface ISiloTransport
{
	/// <summary>Silo's own address (no trailing slash), the one requests go to.</summary>
	string BaseAddress { get; }

	/// <summary>The household profile the requests act as (<c>X-Profile-Id</c>; a start's <c>profile_id</c> must be it); "" when none.</summary>
	string ProfileId { get; }

	/// <summary>The answer's JSON object, to dispose. Throws <see cref="SiloException"/> (or cancellation).</summary>
	Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.11 (silo, S5): a transport over one token, with no refresh (the live check and tests).</summary>
public sealed class SiloApiTransport(SiloApi api, string token, string profileId, string? profileToken = null) : ISiloTransport
{
	public string BaseAddress => api.BaseAddress;

	public string ProfileId => profileId;

	public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken = default) =>
		api.SendJsonAsync(method, pathAndQuery, body, token, profileId, profileToken, cancellationToken);

	/// <summary>Never the token.</summary>
	public override string ToString() => "SiloApiTransport";
}

/// <summary>
/// Nixie 1.11 (silo, S5): <see cref="ISiloPlayback"/> on Silo's own API, protocol v3 (briefs\111-plan.md "Playback"; Silo's playback-api.md
/// and the v3 protocol). The requests and their retries, nothing of a play's state (that is <see cref="SiloPlaySession"/>'s):
/// <list type="bullet">
/// <item><b>Capabilities</b> are read once and kept (with the <c>installation_id</c> every mutation carries) until
/// <see cref="ForgetCapabilities"/> (a <c>409 installation_changed</c>).</item>
/// <item><b>Start and replan</b> are idempotent on their ids and body: a request whose answer didn't arrive (no answer, a 5xx, a 429 or 503
/// with a Retry-After that fits) is sent again unchanged, the same body, within <see cref="StartBudget"/> (Silo's web player allows 60 s).
/// A 4xx ends it.</item>
/// <item><b>Progress</b> is sent once: the next sample is 5 s away, and a <c>409 progress_conflict</c> is resent under the next sequence by
/// the session, which owns the sequence.</item>
/// <item><b>Stop</b> keeps its <see cref="SiloStopRequest.StopId"/> and is sent again within <see cref="StopBudget"/> (30 s) while Silo can't
/// be reached or is busy: the first stop Silo takes wins and every later one replays its receipt.</item>
/// </list>
/// Never logs a URL's signed reference (<c>st</c>), a header's value or a token: a line names the route, the status and the problem's code.
/// </summary>
public sealed class SiloPlayback(ISiloTransport transport, ILogger? logger = null) : ISiloPlayback
{
	private readonly ILogger _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
	private readonly SemaphoreSlim _capsGate = new(1, 1);
	private SiloPlaybackCapabilities? _caps;

	/// <summary>How long a start or a replan is asked again while its answer doesn't arrive.</summary>
	public static readonly TimeSpan StartBudget = TimeSpan.FromSeconds(60);

	/// <summary>How long a stop is sent again while Silo can't be reached or is busy (Silo's web player: 30 s).</summary>
	public static readonly TimeSpan StopBudget = TimeSpan.FromSeconds(30);

	// ---- seams (tests) ----

	/// <summary>The wait between tries (tests: none, with a clock that moves).</summary>
	internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>The transport (its <see cref="ISiloTransport.BaseAddress"/> joins the plan's URLs).</summary>
	public ISiloTransport Transport => transport;

	/// <summary>The answers' reading: Silo's field names as they are; a number where a string is expected (an id) reads as its text.</summary>
	internal static readonly JsonSerializerOptions Read = new()
	{
		PropertyNameCaseInsensitive = false,
		NumberHandling = JsonNumberHandling.AllowReadingFromString,
		Converters = { new LenientString() },
	};

	// ---- capabilities ----

	public async Task<SiloPlaybackCapabilities> CapabilitiesAsync(CancellationToken cancellationToken = default)
	{
		if (_caps is { } kept)
		{
			return kept;
		}

		await _capsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (_caps is { } read)
			{
				return read;
			}

			using var doc = await transport.SendAsync(HttpMethod.Get, "/api/v2/playback/capabilities", null, cancellationToken).ConfigureAwait(false);
			var caps = Parse<SiloPlaybackCapabilities>(doc);
			_logger.LogInformation("[silo] playback capabilities: {State}, allowed {Allowed}, protocol {Protocols}, {Deliveries} deliveries",
				caps.State, caps.Allowed, string.Join(",", caps.ProtocolVersions), caps.Deliveries.Count);
			return _caps = caps;
		}
		finally
		{
			_capsGate.Release();
		}
	}

	/// <summary>The kept capabilities are stale (a <c>409 installation_changed</c>): the next <see cref="CapabilitiesAsync"/> reads them again.</summary>
	public void ForgetCapabilities() => _caps = null;

	// ---- start, replan ----

	public async Task<SiloPlaybackDecision> StartAsync(SiloStartRequest request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		var decision = await RetriedAsync("start", () => transport.SendAsync(HttpMethod.Post, "/api/v2/playback/start", request, cancellationToken), StartBudget, cancellationToken)
			.ConfigureAwait(false);
		return Decision(decision, "start");
	}

	public async Task<SiloPlaybackDecision> ReplanAsync(string sessionId, SiloReplanRequest request, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
		ArgumentNullException.ThrowIfNull(request);
		var decision = await RetriedAsync("replan", () => transport.SendAsync(HttpMethod.Post, $"/api/v2/playback/{Uri.EscapeDataString(sessionId)}/replan", request, cancellationToken),
			StartBudget, cancellationToken).ConfigureAwait(false);
		return Decision(decision, "replan");
	}

	private SiloPlaybackDecision Decision(JsonDocument doc, string what)
	{
		using (doc)
		{
			var decision = Parse<SiloPlaybackDecision>(doc);
			if (decision.Plan is { } plan)
			{
				_logger.LogInformation("[silo] {What}: {Delivery} ({Reason}), offset {Offset}s, seek anywhere {Seek}, {Rungs} quality rungs",
					what, plan.Delivery, plan.DecisionReason, plan.Timeline.TimelineOffsetSeconds.ToString(CultureInfo.InvariantCulture), plan.Timeline.CanSeekAnywhere, plan.AvailableQualities.Count);
			}
			else if (decision.Terminal is { } terminal)
			{
				_logger.LogWarning("[silo] {What}: Silo won't play it ({Reason}, retryable {Retryable})", what, terminal.Reason, terminal.Retryable);
			}

			return decision;
		}
	}

	// ---- progress, stop ----

	public async Task<SiloPlaybackMutation> ProgressAsync(string sessionId, SiloProgressSample sample, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
		ArgumentNullException.ThrowIfNull(sample);
		using var doc = await transport.SendAsync(HttpMethod.Post, $"/api/v2/playback/{Uri.EscapeDataString(sessionId)}/progress", sample, cancellationToken).ConfigureAwait(false);
		return Parse<SiloPlaybackMutation>(doc);
	}

	/// <summary>
	/// 1.11 (S10, S7's contract): a play session ended: Silo took its stop, or said it had ended it (a <c>404</c>, a <c>410</c>, a
	/// <c>409 installation_changed</c>). Once per session (<see cref="SiloPlays"/> raises it: it knows the session and its item); never for a
	/// stop that didn't get through.
	/// </summary>
	public event EventHandler<SiloPlaybackStopped>? Stopped;

	/// <summary>Raises <see cref="Stopped"/>; a listener that throws is logged, never the stop's problem.</summary>
	internal void RaiseStopped(SiloPlaybackStopped stopped)
	{
		try
		{
			Stopped?.Invoke(this, stopped);
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[silo] a listener to a play's end failed ({Error})", ex.GetType().Name);
		}
	}

	public async Task<SiloPlaybackMutation> StopAsync(string sessionId, SiloStopRequest stop, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
		ArgumentNullException.ThrowIfNull(stop);
		using var doc = await RetriedAsync("stop", () => transport.SendAsync(HttpMethod.Delete, $"/api/v2/playback/{Uri.EscapeDataString(sessionId)}", stop, cancellationToken),
			StopBudget, cancellationToken).ConfigureAwait(false);
		var mutation = Parse<SiloPlaybackMutation>(doc);
		_logger.LogInformation("[silo] stop: {Outcome}{History}", mutation.Outcome, mutation.HistoryId is null ? "" : ", a watch-history row");
		return mutation;
	}

	// ---- stream credentials ----

	/// <summary>
	/// A stream's credentials made fresh. Silo's answer today: a plan's URLs carry their own signed reference (<c>st</c>), which lives as long
	/// as the play session and its sign-in do (24 h at most) and outlives any refresh of the access token (checked on the QA server: an open
	/// GET read to its end, and a new range GET, across a refresh), so <c>header_refresh: "none"</c> needs no request: the URL and headers stay.
	/// <c>header_refresh: "session"</c> reads <see cref="SiloStream.HeaderRefreshUrl"/> (only ever on Silo's own address: the session's
	/// token is never sent elsewhere).
	/// </summary>
	public async Task<SiloStreamCredentials> RefreshStreamAsync(SiloStream stream, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(stream);
		if (!string.Equals(stream.HeaderRefresh, "session", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(stream.HeaderRefreshUrl))
		{
			return new SiloStreamCredentials(SiloUrls.Resolve(transport.BaseAddress, stream.Url) ?? stream.Url, stream.Headers, null);
		}

		var path = SiloUrls.PathOnSilo(transport.BaseAddress, stream.HeaderRefreshUrl) ?? throw new SiloException(SiloFailure.Other, 0, code: "foreign_refresh_url");
		using var doc = await transport.SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
		var root = doc.RootElement;
		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (root.TryGetProperty("headers", out var h) && h.ValueKind == JsonValueKind.Object)
		{
			foreach (var p in h.EnumerateObject())
			{
				if (p.Value.ValueKind == JsonValueKind.String)
				{
					headers[p.Name] = p.Value.GetString()!;
				}
			}
		}

		var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString()! : stream.Url;
		DateTimeOffset? expires = root.TryGetProperty("expires_at", out var e) && e.ValueKind == JsonValueKind.String
			&& DateTimeOffset.TryParse(e.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
		_logger.LogInformation("[silo] the stream's headers were made fresh ({Count})", headers.Count);
		return new SiloStreamCredentials(SiloUrls.Resolve(transport.BaseAddress, url) ?? url, headers, expires);
	}

	// ---- trickplay ----

	/// <summary>
	/// <c>GET /api/v2/watch/{id}/trickplay?file_id=</c> (getWatchTrickplay): a file's seek-bar previews, signed sheet URLs until their
	/// <c>expires_at</c>; null when it has none (404).
	/// </summary>
	public async Task<SiloTrickplay?> TrickplayAsync(string contentId, string fileId, CancellationToken cancellationToken = default)
	{
		try
		{
			using var doc = await transport.SendAsync(HttpMethod.Get, $"/api/v2/watch/{Uri.EscapeDataString(contentId)}/trickplay?file_id={Uri.EscapeDataString(fileId)}", null, cancellationToken)
				.ConfigureAwait(false);
			var t = Parse<SiloTrickplay>(doc);
			return t with { Sheets = [.. t.Sheets.Select(s => s with { Url = SiloUrls.Resolve(transport.BaseAddress, s.Url) ?? s.Url }).OrderBy(s => s.Index)] };
		}
		catch (SiloException missing) when (missing.Status == 404)
		{
			return null;
		}
	}

	/// <summary><c>GET /api/v2/watch/{id}</c> (getWatchState): the item's files, their tracks and markers, as JSON, to dispose.</summary>
	public Task<JsonDocument> WatchAsync(string contentId, CancellationToken cancellationToken = default) =>
		transport.SendAsync(HttpMethod.Get, $"/api/v2/watch/{Uri.EscapeDataString(contentId)}", null, cancellationToken);

	// ---- the retries ----

	/// <summary>Whether a failed request may be sent again unchanged: no answer, a 5xx, or a pause asked for.</summary>
	internal static bool Transient(SiloException failed) =>
		failed.Failure is SiloFailure.Unreachable or SiloFailure.Busy || failed.Status is 500 or 502 or 503 or 504;

	private async Task<JsonDocument> RetriedAsync(string what, Func<Task<JsonDocument>> send, TimeSpan budget, CancellationToken cancellationToken)
	{
		var until = Now() + budget;
		var wait = TimeSpan.FromSeconds(1);
		for (var attempt = 1; ; attempt++)
		{
			try
			{
				return await send().ConfigureAwait(false);
			}
			catch (SiloException failed) when (Transient(failed))
			{
				var pause = failed.RetryAfter is { } asked && asked > TimeSpan.Zero ? asked : wait;
				if (Now() + pause > until)
				{
					_logger.LogWarning("[silo] {What} didn't get through within {Seconds}s ({Status}, {Code}): given up after {Attempts} tries",
						what, (int)budget.TotalSeconds, failed.Status, failed.Code ?? failed.Failure.ToString(), attempt);
					throw;
				}

				_logger.LogInformation("[silo] {What} is asked again in {Seconds}s ({Status}, {Code})", what, pause.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture),
					failed.Status, failed.Code ?? failed.Failure.ToString());
				await Delay(pause, cancellationToken).ConfigureAwait(false);
				wait = TimeSpan.FromSeconds(Math.Min(wait.TotalSeconds * 2, 8));
			}
		}
	}

	internal static T Parse<T>(JsonDocument doc)
	{
		try
		{
			return doc.RootElement.Deserialize<T>(Read) ?? throw new SiloException(SiloFailure.Malformed, 200);
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
		{
			throw new SiloException(SiloFailure.Malformed, 200, inner: ex);
		}
	}

	/// <summary>A string, or a number's text where Silo's own fixtures send an id as a number (<c>file_id: 42</c>).</summary>
	private sealed class LenientString : JsonConverter<string>
	{
		public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
		{
			JsonTokenType.String => reader.GetString(),
			JsonTokenType.Number => System.Text.Encoding.UTF8.GetString(reader.HasValueSequence ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan),
			JsonTokenType.True => "true",
			JsonTokenType.False => "false",
			JsonTokenType.Null => null,
			_ => throw new JsonException("not a string"),
		};

		public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
	}
}

/// <summary>Nixie 1.11 (silo, S5): a file's seek-bar previews (WatchTrickplay).</summary>
public sealed record SiloTrickplay
{
	[JsonPropertyName("file_id")] public string FileId { get; init; } = "";

	[JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; init; }

	[JsonPropertyName("interval_ms")] public long IntervalMs { get; init; }

	[JsonPropertyName("thumbnail_count")] public int ThumbnailCount { get; init; }

	[JsonPropertyName("thumbnail_width")] public int ThumbnailWidth { get; init; }

	[JsonPropertyName("thumbnail_height")] public int ThumbnailHeight { get; init; }

	[JsonPropertyName("tile_columns")] public int TileColumns { get; init; }

	[JsonPropertyName("tile_rows")] public int TileRows { get; init; }

	[JsonPropertyName("sheets")] public IReadOnlyList<SiloTrickplaySheet> Sheets { get; init; } = [];

	/// <summary>Never a sheet's signed URL.</summary>
	public override string ToString() => $"SiloTrickplay {{ {ThumbnailCount} thumbnails, {Sheets.Count} sheets }}";
}

/// <summary>A sheet of previews: its signed URL (absolute once read).</summary>
public sealed record SiloTrickplaySheet
{
	[JsonPropertyName("index")] public int Index { get; init; }

	[JsonPropertyName("url")] public string Url { get; init; } = "";

	/// <summary>Never the signed URL.</summary>
	public override string ToString() => $"SiloTrickplaySheet {{ {Index} }}";
}

/// <summary>Nixie 1.11 (silo, S5): where a plan's URL points, and how it is told in a log without its signed reference.</summary>
public static class SiloUrls
{
	/// <summary>
	/// A plan's URL made absolute on Silo's address: absolute ones as they are; <c>/api/...</c> joined to the address; another root-relative
	/// one (relative to the API root, as Silo's fixtures write <c>/stream/{id}</c>) under <c>/api/v2</c>. Byte for byte otherwise: the query
	/// (its <c>st</c>) is never decoded or re-encoded. Null for nothing.
	/// </summary>
	public static string? Resolve(string baseAddress, string? url)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return null;
		}

		if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https")
		{
			return url;
		}

		var root = baseAddress.TrimEnd('/');
		return url.StartsWith("/api/", StringComparison.Ordinal) ? root + url
			: url.StartsWith('/') ? root + "/api/v2" + url
			: root + "/api/v2/" + url;
	}

	/// <summary>The path and query of a URL on Silo's own address (to send with the session's token); null for one on any other origin.</summary>
	public static string? PathOnSilo(string baseAddress, string url)
	{
		var full = Resolve(baseAddress, url);
		if (full is null || !Uri.TryCreate(full, UriKind.Absolute, out var u) || !Uri.TryCreate(baseAddress, UriKind.Absolute, out var b)
			|| !string.Equals(u.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) || !string.Equals(u.Host, b.Host, StringComparison.OrdinalIgnoreCase) || u.Port != b.Port)
		{
			return null;
		}

		var prefix = b.AbsolutePath.TrimEnd('/');
		var path = u.PathAndQuery;
		return prefix.Length > 0 && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path[prefix.Length..] : path;
	}

	/// <summary>A URL for a log: its path only, never its query (the signed reference <c>st</c>, a token).</summary>
	public static string ForLog(string? url)
	{
		if (string.IsNullOrEmpty(url))
		{
			return "";
		}

		var cut = url.IndexOfAny(['?', '#']);
		return cut < 0 ? url : url[..cut] + "?…";
	}
}
