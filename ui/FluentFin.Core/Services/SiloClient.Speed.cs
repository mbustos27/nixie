using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.22 (silo routes): what <c>GET /api/v2/playback/capabilities</c> (PlaybackCapabilities) says of Silo's speed test: the members
/// <see cref="SiloPlaybackCapabilities"/> doesn't read.
/// </summary>
public sealed record SiloSpeedCapabilities
{
	/// <summary>The feature name the contract ties the speed test's members to.</summary>
	public const string Feature = "connection_speed_v1";

	[JsonPropertyName("allowed")] public bool Allowed { get; init; }

	/// <summary><c>available</c>, <c>disabled</c>, <c>not_configured</c> or <c>unsupported</c>.</summary>
	[JsonPropertyName("state")] public string State { get; init; } = "";

	[JsonPropertyName("features")] public IReadOnlyList<string> Features { get; init; } = [];

	/// <summary>Where the speed test is (a URI); absent on a server without one.</summary>
	[JsonPropertyName("bandwidth_probe_url")] public string? ProbeUrl { get; init; }

	/// <summary>The rate a quick test has to prove: the highest bitrate Silo would plan for this viewer plus 25%. Absent when Silo has no bitrates to set it from.</summary>
	[JsonPropertyName("bandwidth_probe_target_kbps")] public long? TargetKbps { get; init; }

	/// <summary>How long a speed reading stays current.</summary>
	[JsonPropertyName("bandwidth_probe_max_age_seconds")] public long? MaxAgeSeconds { get; init; }

	/// <summary>False when the server's owner turned automatic speed tests off (Test speed still works); null when not said.</summary>
	[JsonPropertyName("bandwidth_probe_automatic")] public bool? Automatic { get; init; }

	/// <summary>The server says it has the speed test: the feature is listed, or its address is given.</summary>
	[JsonIgnore] public bool HasProbe => Features.Contains(Feature, StringComparer.Ordinal) || !string.IsNullOrWhiteSpace(ProbeUrl);

	/// <summary>Never the probe's address.</summary>
	public override string ToString() => $"SiloSpeedCapabilities {{ state: {State}, allowed: {Allowed}, probe: {HasProbe} }}";
}

/// <summary>The connection a speed reading was taken over (PlaybackProbeResultsInputBody's <c>transport</c>).</summary>
public static class SiloTransports
{
	public const string Wifi = "wifi";
	public const string Ethernet = "ethernet";
	public const string Cellular = "cellular";
	public const string Other = "other";

	public static bool IsOne(string? transport) => transport is Wifi or Ethernet or Cellular or Other;

	/// <summary>A network adapter's kind as Silo names it.</summary>
	public static string Of(NetworkInterfaceType kind) => kind switch
	{
		NetworkInterfaceType.Wireless80211 => Wifi,
		NetworkInterfaceType.Ethernet or NetworkInterfaceType.Ethernet3Megabit or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx
			or NetworkInterfaceType.GigabitEthernet => Ethernet,
		NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 or NetworkInterfaceType.Wman => Cellular,
		_ => Other,
	};

	/// <summary>
	/// This PC's connection, read from its adapters (not guessed): the first one that is up and has a gateway; <see cref="Other"/> when none
	/// is, when two kinds are (which one reaches the server isn't known), or when Windows can't say. Never throws.
	/// </summary>
	public static string Current(Func<IEnumerable<(NetworkInterfaceType Kind, bool Up, bool Gateway)>>? adapters = null)
	{
		try
		{
			var kinds = (adapters ?? Adapters)().Where(x => x.Up && x.Gateway && x.Kind is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
				.Select(x => Of(x.Kind)).Distinct(StringComparer.Ordinal).ToList();
			return kinds.Count == 1 ? kinds[0] : Other;
		}
		catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
		{
			return Other;
		}
	}

	private static IEnumerable<(NetworkInterfaceType Kind, bool Up, bool Gateway)> Adapters() =>
		NetworkInterface.GetAllNetworkInterfaces().Select(x => (Kind: x.NetworkInterfaceType, Up: x.OperationalStatus == OperationalStatus.Up, Gateway: x.GetIPProperties().GatewayAddresses.Count > 0));
}

/// <summary>
/// Nixie 1.22 (silo routes): a measured connection speed as Silo takes it (PlaybackProbeResultsInputBody). <see cref="Of"/> makes one inside
/// the contract's bounds from what was read.
/// </summary>
public sealed record SiloSpeedReading
{
	public const long KbpsLeast = 100;
	public const long KbpsMost = 1_000_000;
	public const long DurationMostMs = 60_000;

	[JsonPropertyName("bytes")] public required long Bytes { get; init; }

	[JsonPropertyName("duration_ms")] public required long DurationMs { get; init; }

	[JsonPropertyName("kbps")] public required long Kbps { get; init; }

	/// <summary><see cref="SiloTransports"/>.</summary>
	[JsonPropertyName("transport")] public required string Transport { get; init; }

	/// <summary>The test proved only that the link carries at least <see cref="Kbps"/>: it stopped once its target was reached, or the rate is above the bound.</summary>
	[JsonPropertyName("lower_bound")] public bool? LowerBound { get; init; }

	/// <summary>The viewer started it (Test speed); never set for an automatic one.</summary>
	[JsonPropertyName("manual")] public bool? Manual { get; init; }

	/// <summary>Inside the contract's bounds (what Silo would answer 422 to is never sent).</summary>
	[JsonIgnore]
	public bool IsValid => Bytes is >= 1 and <= SiloApi.ProbeMost && DurationMs is >= 1 and <= DurationMostMs && Kbps is >= KbpsLeast and <= KbpsMost && SiloTransports.IsOne(Transport);

	/// <summary>
	/// The reading for <paramref name="bytes"/> read in <paramref name="took"/>, at <paramref name="bitsPerSecond"/> when the caller has a steadier
	/// rate than bytes over time (the check's median), else at that. A rate above the contract's most is sent as the most, as a lower bound.
	/// Null when it can't be sent: nothing read, no time, longer than a minute, or slower than <see cref="KbpsLeast"/> kbps.
	/// </summary>
	public static SiloSpeedReading? Of(long bytes, TimeSpan took, string transport, bool manual, long? bitsPerSecond = null, bool reachedTarget = false)
	{
		var ms = (long)Math.Round(took.TotalMilliseconds);
		if (bytes < 1 || ms < 1 || ms > DurationMostMs)
		{
			return null;
		}

		var kbps = bitsPerSecond is { } rate and > 0 ? rate / 1000 : bytes * 8 / ms; // bits a millisecond are kilobits a second
		if (kbps < KbpsLeast)
		{
			return null;
		}

		var above = kbps > KbpsMost;
		return new SiloSpeedReading
		{
			Bytes = Math.Min(bytes, SiloApi.ProbeMost),
			DurationMs = ms,
			Kbps = Math.Min(kbps, KbpsMost),
			Transport = SiloTransports.IsOne(transport) ? transport : SiloTransports.Other,
			LowerBound = above || reachedTarget ? true : null,
			Manual = manual ? true : null,
		};
	}
}

/// <summary>Nixie 1.22 (silo routes): a measured rate a start or a replan may send (<c>bandwidth_estimate_kbps</c> with <c>bandwidth_estimate_source</c>).</summary>
public sealed record SiloSpeedEstimate(long Kbps, DateTimeOffset MeasuredAt)
{
	/// <summary><c>bandwidth_estimate_source</c> for a speed test's reading.</summary>
	public const string Source = "probe";
}

/// <summary>
/// Nixie 1.22 (silo routes): Silo's own speed test, for Check speed: the capability, the bytes, the result's report, and the reading kept
/// for the next start. A Jellyfin server has none of it (<see cref="SiloSpeed.Of"/> is null there).
/// </summary>
public interface ISiloSpeed
{
	/// <summary>
	/// Whether the server in use has the speed test and this viewer may use it (<c>GET /api/v2/playback/capabilities</c>, kept
	/// <see cref="SiloClient.RouteCapabilityKept"/>). <see cref="SiloRouteOutcome.NotOnServer"/> for a server that lists neither the feature
	/// nor the probe's address, or whose playback isn't <c>available</c>; the value is set then too, for what it said.
	/// </summary>
	Task<SiloRouteResult<SiloSpeedCapabilities>> SpeedCapabilitiesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads about <paramref name="bytes"/> of the speed test (<c>GET /api/v2/playback/bandwidth-probe?size=</c>), telling
	/// <paramref name="came"/> of each piece, until they end or <paramref name="enough"/> says so. Asked only when the capability says it is
	/// there. A 429's <c>Retry-After</c> is in the result; it holds nothing else.
	/// </summary>
	Task<SiloRouteResult<SiloProbeRead>> ReadSpeedProbeAsync(long bytes, Action<int> came, Func<bool>? enough = null, bool mediaPath = false, CancellationToken cancellationToken = default);

	/// <summary>
	/// Tells Silo the reading (<c>POST /api/v2/playback/bandwidth-probe/results</c>, 204), once: the contract marks it <c>non_retryable</c>.
	/// The reading is kept for the next start whether or not Silo took it (<see cref="SpeedEstimate"/>). One outside the contract's bounds
	/// is <see cref="SiloRouteOutcome.Invalid"/>, with nothing sent.
	/// </summary>
	Task<SiloRouteResult<bool>> ReportSpeedAsync(SiloSpeedReading reading, CancellationToken cancellationToken = default);

	/// <summary>The last reading of this sign-in while it is current (the capability's <c>bandwidth_probe_max_age_seconds</c>); null otherwise: "omit it rather than send a guess".</summary>
	SiloSpeedEstimate? SpeedEstimate { get; }
}

/// <summary>Nixie 1.22 (silo routes): the speed test of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloSpeed
{
	public static ISiloSpeed? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloSpeed own => own,
		_ => null,
	};
}

public sealed partial class SiloClient : ISiloSpeed
{
	/// <summary>How long a reading is used when the server doesn't say (<c>bandwidth_probe_max_age_seconds</c> absent).</summary>
	public static readonly TimeSpan SpeedEstimateKept = TimeSpan.FromMinutes(30);

	private readonly KeptCapability<SiloSpeedCapabilities> _speedCapabilities = new();
	private readonly Lock _speedLock = new();
	private (string Key, SiloSpeedEstimate Estimate, TimeSpan Current)? _speedEstimate;

	/// <summary>Tests: the speed test's bytes (in the app, the native session's: <see cref="SiloSessions.ProbeAsync"/>).</summary>
	internal Func<long, bool, Action<int>, Func<bool>?, CancellationToken, Task<SiloProbeRead>>? SpeedBytesForTests { get; set; }

	public async Task<SiloRouteResult<SiloSpeedCapabilities>> SpeedCapabilitiesAsync(CancellationToken cancellationToken = default)
	{
		var read = await CapabilityAsync(_speedCapabilities, "the speed test's capabilities", "/api/v2/playback/capabilities", SiloRoutes.Parse<SiloSpeedCapabilities>, cancellationToken)
			.ConfigureAwait(false);
		if (read is not { Ok: true, Value: { } said })
		{
			return read;
		}

		if (!said.HasProbe)
		{
			return new(SiloRouteOutcome.NotOnServer, said, Status: 200, Code: "no_" + SiloSpeedCapabilities.Feature);
		}

		return SiloRoutes.Standing(said.State, said.Allowed) is { } standing ? new(standing, said, Status: 200, Code: said.State) : read;
	}

	public async Task<SiloRouteResult<SiloProbeRead>> ReadSpeedProbeAsync(long bytes, Action<int> came, Func<bool>? enough = null, bool mediaPath = false, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(came);
		var can = await SpeedCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
		if (!can.Ok)
		{
			return can.As<SiloProbeRead>();
		}

		var key = SessionKey;
		var read = SpeedBytesForTests;
		if (read is null && _sessions is { } sessions)
		{
			read = (size, media, piece, stop, ct) => sessions.ProbeAsync(key, size, media, piece, stop, ct);
		}

		if (read is null)
		{
			return new(SiloRouteOutcome.SignedOut, Code: "no_session");
		}

		const string What = "the speed test";
		try
		{
			var done = await read(Math.Clamp(bytes, 1, SiloApi.ProbeMost), mediaPath, came, enough, cancellationToken).ConfigureAwait(false);
			_logger.LogDebug("[silo] {What}: {Bytes} bytes in {Ms} ms{Proxy}", What, done.Bytes, (long)done.Took.TotalMilliseconds, done.Redirected ? ", by a media proxy" : "");
			return new(SiloRouteOutcome.Ok, done, Status: 200);
		}
		catch (Exception ex) when (ex is SiloException or HttpRequestException or IOException && cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(cancellationToken);
		}
		catch (SiloException ex)
		{
			return RouteFailed(What, SiloRoutes.Failed<SiloProbeRead>(ex, named: false));
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException)
		{
			return RouteFailed<SiloProbeRead>(What, new(SiloRouteOutcome.Unreachable));
		}
	}

	public async Task<SiloRouteResult<bool>> ReportSpeedAsync(SiloSpeedReading reading, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(reading);
		if (!reading.IsValid)
		{
			return new(SiloRouteOutcome.Invalid, Code: "out_of_bounds");
		}

		var can = await SpeedCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
		if (!can.Ok)
		{
			return can.As<bool>();
		}

		var current = can.Value?.MaxAgeSeconds is { } seconds and > 0 ? TimeSpan.FromSeconds(Math.Min(seconds, 7 * 24 * 3600)) : SpeedEstimateKept;
		lock (_speedLock)
		{
			_speedEstimate = (HomeKey, new SiloSpeedEstimate(reading.Kbps, HomeTime.GetUtcNow()), current);
		}

		return await RouteAsync("the speed test's result", HttpMethod.Post, "/api/v2/playback/bandwidth-probe/results", reading, repeatable: false, named: false, _ => true, cancellationToken)
			.ConfigureAwait(false);
	}

	public SiloSpeedEstimate? SpeedEstimate
	{
		get
		{
			lock (_speedLock)
			{
				return _speedEstimate is { } kept && kept.Key == HomeKey && HomeSession is not null && HomeTime.GetUtcNow() - kept.Estimate.MeasuredAt is var age
					&& age >= TimeSpan.Zero && age < kept.Current
					? kept.Estimate
					: null;
			}
		}
	}
}

/// <summary>
/// Nixie 1.22 (silo routes): Check speed's probe (<see cref="IConnectionProbe"/>) on Silo's own speed test. A server without it (or a
/// profile that may not use it) is measured as 1.21 did, with pictures Silo serves (<see cref="SiloClient.ReadForSpeedAsync"/>), and says
/// so (<see cref="CanReadLow"/>). After the check, <see cref="ReportAsync"/> tells Silo what was measured.
/// </summary>
public sealed class SiloSpeedProbe(SiloClient client) : IConnectionProbe
{
	private bool _native;
	private long _bytes;
	private long _ticks;

	/// <summary>Silo's own speed test is what is read (known once <see cref="PrepareForSpeedAsync"/> ran).</summary>
	public bool Native => _native;

	/// <summary>Only the pictures' way can read low; the speed test's bytes are one stream.</summary>
	public bool CanReadLow => !_native;

	public async Task PrepareForSpeedAsync(CancellationToken cancellationToken)
	{
		Interlocked.Exchange(ref _bytes, 0);
		Interlocked.Exchange(ref _ticks, 0);
		_native = (await client.SpeedCapabilitiesAsync(cancellationToken).ConfigureAwait(false)).Ok;
		if (!_native)
		{
			await client.PrepareForSpeedAsync(cancellationToken).ConfigureAwait(false);
		}
	}

	public async Task ReadForSpeedAsync(long bytes, Action<int> came, CancellationToken cancellationToken)
	{
		if (!_native)
		{
			await client.ReadForSpeedAsync(bytes, came, cancellationToken).ConfigureAwait(false);
			return;
		}

		var began = Stopwatch.GetTimestamp();
		SiloRouteResult<SiloProbeRead> read;
		try
		{
			read = await client.ReadSpeedProbeAsync(bytes, n =>
			{
				Interlocked.Add(ref _bytes, n);
				came(n);
			}, null, false, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			Interlocked.Add(ref _ticks, Stopwatch.GetElapsedTime(began).Ticks); // a read cut short counts: its bytes came
		}

		if (read.Ok)
		{
			return;
		}

		if (read.Hide && Interlocked.Read(ref _bytes) == 0)
		{
			// the capability said yes and the route said no (another build): measured the pictures' way, from now on
			_native = false;
			await client.PrepareForSpeedAsync(cancellationToken).ConfigureAwait(false);
			await client.ReadForSpeedAsync(bytes, came, cancellationToken).ConfigureAwait(false);
			return;
		}

		throw new HttpRequestException("Silo's speed test didn't answer");
	}

	/// <summary>
	/// Tells Silo what the check measured: the bytes and the time of its reads, at <paramref name="bitsPerSecond"/> (the check's steady rate).
	/// <paramref name="manual"/>: the viewer pressed Check speed. <see cref="SiloRouteOutcome.NotOnServer"/> with nothing sent when the
	/// pictures' way was used (Silo is told only what its own test measured); <see cref="SiloRouteOutcome.Invalid"/> when nothing was read.
	/// </summary>
	public Task<SiloRouteResult<bool>> ReportAsync(long bitsPerSecond, bool manual, CancellationToken cancellationToken = default, string? transport = null)
	{
		if (!_native)
		{
			return Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.NotOnServer, Code: "pictures"));
		}

		var took = TimeSpan.FromTicks(Math.Min(Interlocked.Read(ref _ticks), TimeSpan.FromMilliseconds(SiloSpeedReading.DurationMostMs).Ticks));
		return SiloSpeedReading.Of(Interlocked.Read(ref _bytes), took, transport ?? SiloTransports.Current(), manual, bitsPerSecond) is { } reading
			? client.ReportSpeedAsync(reading, cancellationToken)
			: Task.FromResult(new SiloRouteResult<bool>(SiloRouteOutcome.Invalid, Code: "out_of_bounds"));
	}
}
