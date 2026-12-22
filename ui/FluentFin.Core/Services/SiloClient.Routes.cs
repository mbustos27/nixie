using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22 (silo routes): how a call of one of Silo's newer routes ended, told apart so a screen can say the right thing or hide itself.
/// A server of another build can lack any of these routes: that is <see cref="NotOnServer"/>, a normal outcome, never an error.
/// </summary>
public enum SiloRouteOutcome
{
	/// <summary>Silo answered; the value is set.</summary>
	Ok,

	/// <summary>No native Silo sign-in on this PC (nothing was sent), or Silo answered 401: the session is over.</summary>
	SignedOut,

	/// <summary>403: Silo has the route, and this profile may not use it (a capability that says <c>allowed: false</c> too).</summary>
	NotAllowed,

	/// <summary>
	/// The server in use doesn't offer it: a 404, 405 or 501 on a route that names nothing, <c>capability_unavailable</c>, or a capability read
	/// that says so (absent, <c>unsupported</c>, <c>not_configured</c>, <c>disabled</c>). The screen hides itself.
	/// </summary>
	NotOnServer,

	/// <summary>404 on a route that names something (a notification, a show, a file) the server has no such one of, or this profile may not see.</summary>
	NotFound,

	/// <summary>Silo refused what was asked as not valid (400, 406, 413, 415, 422), or it was out of the contract's bounds and never sent.</summary>
	Invalid,

	/// <summary>429 or 503: Silo asked for a pause (<see cref="SiloRouteResult{T}.RetryAfter"/>), or the account's pause is on and nothing was sent.</summary>
	Busy,

	/// <summary>Another 5xx: the fault is on the server's side.</summary>
	ServerFault,

	/// <summary>No answer (offline, timed out, the connection dropped).</summary>
	Unreachable,

	/// <summary>An answer that isn't the contract's.</summary>
	Malformed,

	/// <summary>426, or 410 <c>client_upgrade_required</c>: the server needs a newer Nixie.</summary>
	UpdateNixie,
}

/// <summary>
/// Nixie 1.22 (silo routes): a call's outcome with its value. <see cref="Status"/> is Silo's (0 when nothing was sent or nothing answered),
/// <see cref="Code"/> its problem identifier or, for a capability, its <c>state</c>.
/// </summary>
public readonly record struct SiloRouteResult<T>(SiloRouteOutcome Outcome, T? Value = default, TimeSpan? RetryAfter = null, int Status = 0, string? Code = null)
{
	public bool Ok => Outcome == SiloRouteOutcome.Ok;

	/// <summary>The screen built on this call has nothing to offer on this server or for this profile: it hides itself.</summary>
	public bool Hide => Outcome is SiloRouteOutcome.NotOnServer or SiloRouteOutcome.NotAllowed;

	/// <summary>The same outcome for a call that depended on this one (a capability read that failed).</summary>
	public SiloRouteResult<TOther> As<TOther>() => new(Outcome, default, RetryAfter, Status, Code);

	/// <summary>Never the value (it can hold titles and names): the outcome, the status and the problem's code.</summary>
	public override string ToString() => $"SiloRouteResult {{ {Outcome}, status: {Status.ToString(CultureInfo.InvariantCulture)}, code: {Code ?? "none"} }}";
}

/// <summary>Nixie 1.22 (silo routes): the rules the new routes share: what a refusal means, and how their answers are read.</summary>
public static class SiloRoutes
{
	/// <summary>The problem a removed or switched-off operation answers with, whatever its status.</summary>
	public const string CapabilityUnavailable = "capability_unavailable";

	/// <summary>
	/// What a refusal means. <paramref name="named"/>: the request names something (an id in its path or body), so a 404 is that thing's
	/// (<see cref="SiloRouteOutcome.NotFound"/>), asked only after a capability read said the route is there; otherwise a 404 is the route's.
	/// </summary>
	public static SiloRouteOutcome Outcome(SiloException refused, bool named)
	{
		ArgumentNullException.ThrowIfNull(refused);
		if (refused.Code == CapabilityUnavailable)
		{
			return SiloRouteOutcome.NotOnServer;
		}

		return refused.Failure switch
		{
			SiloFailure.Refused => SiloRouteOutcome.SignedOut,
			SiloFailure.Busy => SiloRouteOutcome.Busy,
			SiloFailure.UpgradeRequired => SiloRouteOutcome.UpdateNixie,
			SiloFailure.Unreachable => SiloRouteOutcome.Unreachable,
			SiloFailure.Malformed => SiloRouteOutcome.Malformed,
			_ => refused.Status switch
			{
				401 => SiloRouteOutcome.SignedOut,
				403 => SiloRouteOutcome.NotAllowed,
				404 => named ? SiloRouteOutcome.NotFound : SiloRouteOutcome.NotOnServer,
				405 or 501 => SiloRouteOutcome.NotOnServer,
				408 => SiloRouteOutcome.Unreachable,
				429 => SiloRouteOutcome.Busy,
				>= 500 => SiloRouteOutcome.ServerFault,
				_ => SiloRouteOutcome.Invalid,
			},
		};
	}

	/// <summary>A refusal as a result.</summary>
	public static SiloRouteResult<T> Failed<T>(SiloException refused, bool named) =>
		new(Outcome(refused, named), default, refused.RetryAfter, refused.Status, refused.Code);

	/// <summary>
	/// What a capability document's <c>state</c> and <c>allowed</c> mean: null when it can be used; else not on this server (the state says why)
	/// or not allowed for this profile.
	/// </summary>
	public static SiloRouteOutcome? Standing(string? state, bool allowed) =>
		!string.Equals(state, "available", StringComparison.Ordinal) ? SiloRouteOutcome.NotOnServer
		: !allowed ? SiloRouteOutcome.NotAllowed
		: null;

	/// <summary>
	/// The answers' reading: Silo's field names as they are, members Nixie doesn't know ignored, missing ones at their defaults, a number where
	/// a string is expected read as its text (<see cref="SiloPlayback.Read"/>), and an instant that isn't one read as none.
	/// </summary>
	internal static readonly JsonSerializerOptions Json = new(SiloPlayback.Read) { Converters = { new LenientInstant() } };

	/// <summary>The answer as <typeparamref name="T"/>; throws <see cref="SiloException"/> (<see cref="SiloFailure.Malformed"/>) for one that isn't.</summary>
	internal static T Parse<T>(JsonElement root)
	{
		try
		{
			return root.ValueKind == JsonValueKind.Object && root.Deserialize<T>(Json) is { } value ? value : throw new SiloException(SiloFailure.Malformed, 200);
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
		{
			throw new SiloException(SiloFailure.Malformed, 200, inner: ex);
		}
	}

	/// <summary>A day as Silo writes it (<c>YYYY-MM-DD</c>).</summary>
	public static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

	/// <summary>A day Silo wrote (<c>YYYY-MM-DD</c>); null for anything else.</summary>
	public static DateOnly? DayOf(string? text) =>
		DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

	// an RFC 3339 instant, or none for a null or anything that isn't one (one odd instant doesn't lose the whole answer)
	private sealed class LenientInstant : JsonConverter<DateTimeOffset?>
	{
		public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			if (reader.TokenType == JsonTokenType.String)
			{
				return DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
			}

			reader.Skip();
			return null;
		}

		public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
		{
			if (value is { } at)
			{
				writer.WriteStringValue(SiloClient.Instant(at));
			}
			else
			{
				writer.WriteNullValue();
			}
		}
	}
}

/// <summary>
/// Nixie 1.22 (silo routes): the one way the new routes' calls (speed, subtitles, the calendar, notifications, the household's sessions) are
/// asked: through Home's session (<see cref="ISiloHomeSession"/>: the profile's headers, the refresh, the account's budget and its pauses,
/// <see cref="AskAsync"/>), each ending as a <see cref="SiloRouteResult{T}"/>. Nothing throws but cancellation. A line of the log names the
/// call, its outcome, Silo's status and its problem code: never an address, a token, an id or a title.
/// </summary>
public sealed partial class SiloClient
{
	/// <summary>How long a capability document read from Silo is used before it is read again.</summary>
	public static readonly TimeSpan RouteCapabilityKept = TimeSpan.FromMinutes(10);

	/// <summary>
	/// One call. <paramref name="repeatable"/>: Silo's contract lets it be sent again (a read, a <c>natural_idempotent</c> write), so a short
	/// pause is waited out and it is asked once more; else it is sent once. <paramref name="named"/>: see <see cref="SiloRoutes.Outcome"/>.
	/// </summary>
	private async Task<SiloRouteResult<T>> RouteAsync<T>(string what, HttpMethod method, string path, object? body, bool repeatable, bool named, Func<JsonElement, T> read,
		CancellationToken cancellationToken, bool optional = false)
	{
		if (HomeSession is not { } session)
		{
			return new(SiloRouteOutcome.SignedOut, Code: "no_session");
		}

		var began = Stopwatch.GetTimestamp();
		try
		{
			using var doc = await AskAsync(session, method, path, body, repeatable, cancellationToken, optional).ConfigureAwait(false);
			var value = read(doc.RootElement);
			_logger.LogDebug("[silo] {What}: read in {Ms} ms", what, (long)Stopwatch.GetElapsedTime(began).TotalMilliseconds);
			return new(SiloRouteOutcome.Ok, value, Status: 200);
		}
		catch (Exception ex) when (ex is SiloException or JsonException && cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(cancellationToken);
		}
		catch (SiloException ex)
		{
			return RouteFailed<T>(what, SiloRoutes.Failed<T>(ex, named));
		}
		catch (JsonException)
		{
			return RouteFailed<T>(what, new(SiloRouteOutcome.Malformed, Status: 200));
		}
	}

	// one line per call that didn't answer: what a screen hides for is the log's normal level, a fault a warning
	private SiloRouteResult<T> RouteFailed<T>(string what, SiloRouteResult<T> result)
	{
		var level = result.Outcome is SiloRouteOutcome.NotOnServer or SiloRouteOutcome.NotAllowed or SiloRouteOutcome.NotFound or SiloRouteOutcome.SignedOut or SiloRouteOutcome.Busy
			? LogLevel.Information
			: LogLevel.Warning;
		_logger.Log(level, "[silo] {What}: {Outcome} ({Status} {Code})", what, result.Outcome, result.Status, result.Code ?? "");
		return result;
	}

	// a capability document kept for one sign-in (HomeKey) for RouteCapabilityKept; only an answer that was read is kept
	private sealed class KeptCapability<T>
	{
		private readonly Lock _lock = new();
		private (string Key, long At, T Value)? _kept;

		public bool TryGet(string key, long now, out T value)
		{
			lock (_lock)
			{
				if (_kept is { } kept && kept.Key == key && now - kept.At < (long)RouteCapabilityKept.TotalMilliseconds && now >= kept.At)
				{
					value = kept.Value;
					return true;
				}
			}

			value = default!;
			return false;
		}

		public void Keep(string key, long now, T value)
		{
			lock (_lock)
			{
				_kept = (key, now, value);
			}
		}
	}

	/// <summary>Tests: the clock the kept capability documents age by (milliseconds).</summary>
	internal Func<long> RouteTicks { get; set; } = () => Environment.TickCount64;

	private async Task<SiloRouteResult<T>> CapabilityAsync<T>(KeptCapability<T> kept, string what, string path, Func<JsonElement, T> read, CancellationToken cancellationToken)
	{
		var key = HomeKey;
		if (kept.TryGet(key, RouteTicks(), out var known))
		{
			return new(SiloRouteOutcome.Ok, known, Status: 200);
		}

		var result = await RouteAsync(what, HttpMethod.Get, path, null, repeatable: true, named: false, read, cancellationToken).ConfigureAwait(false);
		if (result is { Ok: true, Value: { } value } && HomeKey == key)
		{
			kept.Keep(key, RouteTicks(), value);
		}

		return result;
	}
}
