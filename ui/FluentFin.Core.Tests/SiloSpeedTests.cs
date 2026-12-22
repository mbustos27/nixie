using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (silo routes): Silo's own speed test as its contract says (getPlaybackCapabilities' <c>bandwidth_probe_*</c> members,
/// getPlaybackBandwidthProbe, reportPlaybackBandwidthProbe). Capability first: nothing is asked of a server that doesn't say it has the
/// test. The canned answers are built from the contract's schemas; nothing here was seen live.
/// </summary>
public sealed class SiloSpeedTests
{
	private const string CapabilitiesPath = "/api/v2/playback/capabilities";
	private const string ResultsPath = "/api/v2/playback/bandwidth-probe/results";

	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloRouteKit.Clock _clock = new();
	private readonly SiloClient _client;
	private readonly List<(long Size, bool MediaPath)> _probes = [];

	public SiloSpeedTests()
	{
		_client = new SiloClient(_log) { HomeSessionForTests = _silo, HomeTime = _clock };
		_client.SpeedBytesForTests = (size, media, came, _, _) =>
		{
			_probes.Add((size, media));
			came((int)size);
			return Task.FromResult(new SiloProbeRead(size, TimeSpan.FromMilliseconds(400), false));
		};
	}

	// PlaybackCapabilities, every member, and one the contract doesn't have yet
	private const string Capabilities = """
		{"allowed": true, "state": "available", "deliveries": ["original_http", "server_transcode_hls"], "features": ["playback_plan_v3", "connection_speed_v1"],
		 "protocol_versions": [3], "installation_id": "inst-1", "revision": "r7", "bandwidth_probe_url": "/api/v2/playback/bandwidth-probe",
		 "bandwidth_probe_target_kbps": 25000, "bandwidth_probe_max_age_seconds": 900, "bandwidth_probe_automatic": false, "a_member_of_a_later_build": {"x": 1}}
		""";

	// the required members only: a server of a build before the speed test
	private const string CapabilitiesBefore = """{"allowed": true, "state": "available", "deliveries": [], "features": ["playback_plan_v3"], "protocol_versions": [3], "revision": "r1"}""";

	private void Answer(string capabilities, Func<HttpMethod, string, string?, FakeHomeSession.Reply>? rest = null) =>
		_silo.Answer = (method, path, body) => path == CapabilitiesPath ? new(200, capabilities) : rest?.Invoke(method, path, body) ?? new(404, SiloRouteKit.Problem("not_found", 404));

	// ---- the capability

	[Fact]
	public async Task TheCapability_ReadsTheFourMembersNixieDropped_AndIsKept()
	{
		Answer(Capabilities);

		var can = await _client.SpeedCapabilitiesAsync();

		Assert.True(can.Ok);
		Assert.Equal(("/api/v2/playback/bandwidth-probe", 25000L, 900L, false), (can.Value!.ProbeUrl, can.Value.TargetKbps, can.Value.MaxAgeSeconds, can.Value.Automatic));
		Assert.True((await _client.SpeedCapabilitiesAsync()).Ok);
		Assert.Equal(["GET " + CapabilitiesPath], _silo.Paths); // read once
		_client.RouteTicks = () => Environment.TickCount64 + (long)SiloClient.RouteCapabilityKept.TotalMilliseconds + 1;
		await _client.SpeedCapabilitiesAsync();
		Assert.Equal(2, _silo.Sent.Count); // and again once it is old
	}

	[Fact]
	public async Task AServerThatDoesNotSayItHasTheTest_IsNotOnServer_AndNothingMoreIsAsked()
	{
		Answer(CapabilitiesBefore);

		var can = await _client.SpeedCapabilitiesAsync();
		var read = await _client.ReadSpeedProbeAsync(1_000_000, _ => { });
		var told = await _client.ReportSpeedAsync(SiloSpeedReading.Of(1_000_000, TimeSpan.FromSeconds(1), SiloTransports.Ethernet, manual: true)!);

		Assert.Equal(SiloRouteOutcome.NotOnServer, can.Outcome);
		Assert.True(can.Hide);
		Assert.NotNull(can.Value); // what it said, for a log
		Assert.Null(can.Value.TargetKbps);
		Assert.Null(can.Value.Automatic);
		Assert.Equal(SiloRouteOutcome.NotOnServer, read.Outcome);
		Assert.Equal(SiloRouteOutcome.NotOnServer, told.Outcome);
		Assert.Empty(_probes);
		Assert.All(_silo.Paths, x => Assert.Equal("GET " + CapabilitiesPath, x));
	}

	[Theory]
	[InlineData("disabled", true, SiloRouteOutcome.NotOnServer)]
	[InlineData("not_configured", true, SiloRouteOutcome.NotOnServer)]
	[InlineData("unsupported", true, SiloRouteOutcome.NotOnServer)]
	[InlineData("available", false, SiloRouteOutcome.NotAllowed)]
	public async Task PlaybackThatIsOff_OrNotThisViewers_IsToldApart(string state, bool allowed, SiloRouteOutcome outcome)
	{
		Answer(Capabilities.Replace("\"available\"", $"\"{state}\"", StringComparison.Ordinal).Replace("\"allowed\": true", $"\"allowed\": {(allowed ? "true" : "false")}", StringComparison.Ordinal));

		var can = await _client.SpeedCapabilitiesAsync();

		Assert.Equal(outcome, can.Outcome);
		Assert.Equal(state, can.Code);
		Assert.Equal(SiloRouteOutcome.NotAllowed == outcome || SiloRouteOutcome.NotOnServer == outcome, can.Hide);
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusalOfTheCapability_IsToldApart(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(status, retryAfter);

		SiloRouteKit.AssertRefused(await _client.SpeedCapabilitiesAsync(), status, retryAfter, outcome);
		Assert.Empty(_probes);
	}

	[Fact]
	public async Task NoSignIn_AsksNothing()
	{
		var signedOut = new SiloClient(_log);

		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.SpeedCapabilitiesAsync()).Outcome);
		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.ReadSpeedProbeAsync(1, _ => { })).Outcome);
		Assert.Null(signedOut.SpeedEstimate);
		Assert.Null(SiloSpeed.Of(signedOut));
		Assert.Same(_client, SiloSpeed.Of(_client));
	}

	[Fact]
	public async Task AnAnswerThatIsNotTheContracts_IsMalformed()
	{
		Answer("""{"allowed": "yes", "state": 4, "features": {}}""");

		Assert.Equal(SiloRouteOutcome.Malformed, (await _client.SpeedCapabilitiesAsync()).Outcome);
	}

	// ---- the bytes

	[Fact]
	public async Task TheBytes_AreAskedInTheContractsBounds_AndCounted()
	{
		Answer(Capabilities);
		long came = 0;

		var read = await _client.ReadSpeedProbeAsync(4_000_000, n => came += n, mediaPath: true);
		await _client.ReadSpeedProbeAsync(long.MaxValue, _ => { });
		await _client.ReadSpeedProbeAsync(0, _ => { });

		Assert.True(read.Ok);
		Assert.Equal(4_000_000, read.Value!.Bytes);
		Assert.Equal(4_000_000, came);
		Assert.Equal([(4_000_000L, true), (SiloApi.ProbeMost, false), (1L, false)], _probes);
	}

	[Theory]
	[InlineData(SiloFailure.Busy, 429, 300, SiloRouteOutcome.Busy)]
	[InlineData(SiloFailure.Busy, 503, 0, SiloRouteOutcome.Busy)]
	[InlineData(SiloFailure.Refused, 401, 0, SiloRouteOutcome.SignedOut)]
	[InlineData(SiloFailure.Other, 403, 0, SiloRouteOutcome.NotAllowed)]
	[InlineData(SiloFailure.Other, 404, 0, SiloRouteOutcome.NotOnServer)]
	[InlineData(SiloFailure.Other, 422, 0, SiloRouteOutcome.Invalid)]
	[InlineData(SiloFailure.Other, 500, 0, SiloRouteOutcome.ServerFault)]
	[InlineData(SiloFailure.Unreachable, 0, 0, SiloRouteOutcome.Unreachable)]
	[InlineData(SiloFailure.UpgradeRequired, 426, 0, SiloRouteOutcome.UpdateNixie)]
	public async Task EveryRefusalOfTheBytes_IsToldApart_AndItsPauseHoldsNothingElse(SiloFailure failure, int status, int retryAfter, SiloRouteOutcome outcome)
	{
		Answer(Capabilities);
		TimeSpan? asked = retryAfter > 0 ? TimeSpan.FromSeconds(retryAfter) : null;
		_client.SpeedBytesForTests = (_, _, _, _, _) => throw new SiloException(failure, status, asked);

		var read = await _client.ReadSpeedProbeAsync(1_000_000, _ => { });

		Assert.Equal(outcome, read.Outcome);
		Assert.Equal(asked, read.RetryAfter);
		Assert.Equal(TimeSpan.Zero, _silo.Budget.Left); // the speed test's own limit: the account's other reads go on
	}

	[Fact]
	public async Task ACheckTheUserStops_IsACancellation_NotAFailure()
	{
		Answer(Capabilities);
		using var stop = new CancellationTokenSource();
		_client.SpeedBytesForTests = (_, _, _, _, ct) =>
		{
			stop.Cancel();
			throw new IOException("the read was closed");
		};

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.ReadSpeedProbeAsync(1_000_000, _ => { }, cancellationToken: stop.Token));
	}

	// ---- the result

	[Fact]
	public async Task TheResult_IsTheContractsBody_SentOnce_AndKeptForTheNextStart()
	{
		Answer(Capabilities, (_, _, _) => new(204));
		var reading = SiloSpeedReading.Of(8_000_000, TimeSpan.FromMilliseconds(1600), SiloTransports.Ethernet, manual: true)!;

		Assert.Null(_client.SpeedEstimate);
		var told = await _client.ReportSpeedAsync(reading);

		Assert.True(told.Ok);
		Assert.Equal(("POST", ResultsPath, """{"bytes":8000000,"duration_ms":1600,"kbps":40000,"transport":"ethernet","manual":true}"""), _silo.Sent[^1]);
		Assert.Equal(new SiloSpeedEstimate(40000, _clock.Now), _client.SpeedEstimate);
		_clock.Now += TimeSpan.FromSeconds(899);
		Assert.NotNull(_client.SpeedEstimate);
		_clock.Now += TimeSpan.FromSeconds(1); // bandwidth_probe_max_age_seconds: 900
		Assert.Null(_client.SpeedEstimate); // omitted rather than a guess
	}

	[Fact]
	public async Task TheResult_IsNeverSentTwice_EvenWhenSiloAsksForAShortPause()
	{
		Answer(Capabilities, (_, _, _) => new(429, "{}", TimeSpan.FromSeconds(2)));

		var told = await _client.ReportSpeedAsync(SiloSpeedReading.Of(8_000_000, TimeSpan.FromMilliseconds(1600), SiloTransports.Wifi, manual: false)!);

		Assert.Equal(SiloRouteOutcome.Busy, told.Outcome);
		Assert.Equal(TimeSpan.FromSeconds(2), told.RetryAfter);
		Assert.Single(_silo.Sent, x => x.Method == "POST");
		Assert.Equal("""{"bytes":8000000,"duration_ms":1600,"kbps":40000,"transport":"wifi"}""", _silo.Sent[^1].Body); // no manual, no lower_bound: never a null
		Assert.NotNull(_client.SpeedEstimate); // the reading is real whether or not Silo took the report
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusalOfTheResult_IsToldApart(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		Answer(Capabilities, (_, _, _) => SiloRouteKit.Refusal(status, retryAfter));

		var told = await _client.ReportSpeedAsync(SiloSpeedReading.Of(8_000_000, TimeSpan.FromMilliseconds(1600), SiloTransports.Other, manual: true)!);

		SiloRouteKit.AssertRefused(told, status, retryAfter, outcome);
	}

	[Fact]
	public async Task AReadingOutsideTheContractsBounds_IsNeverSent()
	{
		Answer(Capabilities, (_, _, _) => new(204));
		var odd = new SiloSpeedReading { Bytes = 5, DurationMs = 70_000, Kbps = 50, Transport = "satellite" };

		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.ReportSpeedAsync(odd)).Outcome);
		Assert.Empty(_silo.Sent);
	}

	[Fact]
	public void AReading_StaysInsideTheContractsBounds()
	{
		Assert.Null(SiloSpeedReading.Of(0, TimeSpan.FromSeconds(1), SiloTransports.Wifi, false)); // nothing read
		Assert.Null(SiloSpeedReading.Of(1000, TimeSpan.Zero, SiloTransports.Wifi, false)); // no time
		Assert.Null(SiloSpeedReading.Of(1000, TimeSpan.FromSeconds(61), SiloTransports.Wifi, false)); // longer than a minute
		Assert.Null(SiloSpeedReading.Of(1000, TimeSpan.FromSeconds(1), SiloTransports.Wifi, false)); // 8 kbps: under the contract's least

		var fast = SiloSpeedReading.Of(900_000_000, TimeSpan.FromSeconds(1), SiloTransports.Ethernet, true)!; // 7.2 Gbps
		Assert.Equal((1_000_000L, true), (fast.Kbps, fast.LowerBound)); // the most, as "at least"
		Assert.True(fast.IsValid);

		var steady = SiloSpeedReading.Of(8_000_000, TimeSpan.FromSeconds(2), "cable", false, bitsPerSecond: 48_500_000, reachedTarget: true)!;
		Assert.Equal((48_500L, SiloTransports.Other, true, (bool?)null), (steady.Kbps, steady.Transport, steady.LowerBound, steady.Manual));
	}

	[Fact]
	public void TheConnection_IsReadFromTheAdapters_NotGuessed()
	{
		Assert.Equal(SiloTransports.Wifi, SiloTransports.Of(NetworkInterfaceType.Wireless80211));
		Assert.Equal(SiloTransports.Ethernet, SiloTransports.Of(NetworkInterfaceType.GigabitEthernet));
		Assert.Equal(SiloTransports.Cellular, SiloTransports.Of(NetworkInterfaceType.Wwanpp2));
		Assert.Equal(SiloTransports.Other, SiloTransports.Of(NetworkInterfaceType.Ppp));

		static string With(params (NetworkInterfaceType, bool, bool)[] adapters) => SiloTransports.Current(() => adapters.Select(x => (Kind: x.Item1, Up: x.Item2, Gateway: x.Item3)));
		Assert.Equal(SiloTransports.Ethernet, With((NetworkInterfaceType.Loopback, true, false), (NetworkInterfaceType.Ethernet, true, true), (NetworkInterfaceType.Wireless80211, false, true)));
		Assert.Equal(SiloTransports.Wifi, With((NetworkInterfaceType.Ethernet, true, false), (NetworkInterfaceType.Wireless80211, true, true)));
		Assert.Equal(SiloTransports.Other, With((NetworkInterfaceType.Ethernet, true, true), (NetworkInterfaceType.Wireless80211, true, true))); // which one reaches the server isn't known
		Assert.Equal(SiloTransports.Other, With());
		Assert.Equal(SiloTransports.Other, SiloTransports.Current(() => throw new NetworkInformationException()));
		Assert.True(SiloTransports.IsOne(SiloTransports.Current())); // this PC's, whatever it is
	}

	// ---- Check speed's probe

	[Fact]
	public async Task CheckSpeed_ReadsSilosOwnTest_AndTellsSiloWhatItMeasured()
	{
		Answer(Capabilities, (_, _, _) => new(204));
		var probe = new SiloSpeedProbe(_client);
		long came = 0;
		_client.SpeedBytesForTests = async (size, _, piece, _, _) =>
		{
			await Task.Delay(20); // a read takes time: what is reported is the bytes over the reads' own time
			piece((int)size);
			return new SiloProbeRead(size, TimeSpan.FromMilliseconds(20), false);
		};

		await probe.PrepareForSpeedAsync(default);
		await probe.ReadForSpeedAsync(1_000_000, n => came += n, default);
		await probe.ReadForSpeedAsync(4_000_000, n => came += n, default);
		var told = await probe.ReportAsync(bitsPerSecond: 42_500_000, manual: true, transport: SiloTransports.Wifi);

		Assert.True(probe.Native);
		Assert.False(probe.CanReadLow); // no "a fast connection can be faster than this"
		Assert.Equal(5_000_000, came);
		Assert.True(told.Ok);
		using var body = JsonDocument.Parse(_silo.Sent[^1].Body!);
		Assert.Equal((5_000_000L, 42_500L, "wifi", true), (body.RootElement.GetProperty("bytes").GetInt64(), body.RootElement.GetProperty("kbps").GetInt64(),
			body.RootElement.GetProperty("transport").GetString(), body.RootElement.GetProperty("manual").GetBoolean()));
		Assert.InRange(body.RootElement.GetProperty("duration_ms").GetInt64(), 1, SiloSpeedReading.DurationMostMs);
	}

	[Fact]
	public async Task CheckSpeed_OnAServerWithoutTheTest_GoesThePicturesWay_AndTellsSiloNothing()
	{
		Answer(CapabilitiesBefore);
		var probe = new SiloSpeedProbe(_client);

		// the pictures' way needs Home's pictures; this client has none, which is its own refusal (1.21's), not the speed test's
		await Assert.ThrowsAsync<HttpRequestException>(() => probe.PrepareForSpeedAsync(default));

		Assert.False(probe.Native);
		Assert.True(probe.CanReadLow);
		Assert.Equal(SiloRouteOutcome.NotOnServer, (await probe.ReportAsync(1_000_000, manual: true)).Outcome);
		Assert.Empty(_probes);
		Assert.DoesNotContain(_silo.Sent, x => x.Method == "POST");
	}

	[Fact]
	public async Task CheckSpeed_WhoseTestStopsAnswering_EndsTheCheck()
	{
		Answer(Capabilities);
		var probe = new SiloSpeedProbe(_client);
		await probe.PrepareForSpeedAsync(default);
		_client.SpeedBytesForTests = (_, _, _, _, _) => throw new SiloException(SiloFailure.Busy, 429, TimeSpan.FromMinutes(5));

		await Assert.ThrowsAsync<HttpRequestException>(() => probe.ReadForSpeedAsync(1_000_000, _ => { }, default)); // ConnectionSpeedCheck ends with what it has
	}

	// ---- the log

	[Fact]
	public async Task TheLog_NamesTheCallAndItsOutcome_NeverAnAddress()
	{
		Answer(Capabilities.Replace("/api/v2/playback/bandwidth-probe", "https://proxy.example.test/probe?sig=probe-secret", StringComparison.Ordinal), (_, _, _) => SiloRouteKit.Refusal(500));

		await _client.ReadSpeedProbeAsync(1_000_000, _ => { });
		await _client.ReportSpeedAsync(SiloSpeedReading.Of(8_000_000, TimeSpan.FromMilliseconds(1600), SiloTransports.Ethernet, manual: true)!);

		Assert.Contains(_log.Entries, x => x.Message.Contains("the speed test's result: ServerFault (500", StringComparison.Ordinal));
		SiloRouteKit.AssertNothingOf(_log, "probe-secret", "proxy.example.test", "sig=");
		Assert.DoesNotContain("probe-secret", (await _client.SpeedCapabilitiesAsync()).ToString(), StringComparison.Ordinal);
		Assert.DoesNotContain("probe-secret", (await _client.SpeedCapabilitiesAsync()).Value!.ToString(), StringComparison.Ordinal);
	}

	// ---- the contract, when Silo's document is on this PC

	[Fact]
	public void Contract_TheCapabilitiesCarryTheSpeedTestsMembers()
	{
		if (SiloSpec.Find("GET", CapabilitiesPath) is not { } operation)
		{
			return; // the document isn't here (CI): nothing to check
		}

		SiloSpecOperation.AssertMatches<SiloSpeedCapabilities>(operation.Answer());
	}

	[Fact]
	public void Contract_TheBytes_AreAGetWithSizeAndMediaPath_ThatMayRedirectOrAskForAPause()
	{
		if (SiloSpec.Find("GET", "/api/v2/playback/bandwidth-probe") is not { } operation)
		{
			return;
		}

		Assert.Equal(["media_path", "size"], operation.Names("query").Order(StringComparer.Ordinal));
		Assert.Empty(operation.Names("query", requiredOnly: true));
		Assert.Empty(operation.Names("header", requiredOnly: true)); // no profile is asked of it
		Assert.Superset(new HashSet<string> { "200", "307", "401", "403", "429", "503" }, operation.Statuses.ToHashSet());
		Assert.StartsWith("/api/v2/playback/bandwidth-probe?size=1000000", SiloApi.ProbePath(1_000_000, false), StringComparison.Ordinal);
		Assert.EndsWith("&media_path=true", SiloApi.ProbePath(1, true), StringComparison.Ordinal);
	}

	[Fact]
	public void Contract_TheResult_IsAPostOfTheReading_SentOnce()
	{
		if (SiloSpec.Find("POST", ResultsPath) is not { } operation)
		{
			return;
		}

		var body = operation.Body;
		SiloSpecOperation.AssertMatches<SiloSpeedReading>(body, sent: true);
		Assert.Equal([SiloTransports.Cellular, SiloTransports.Ethernet, SiloTransports.Other, SiloTransports.Wifi], SiloSpecOperation.Enum(operation.Member(body, "transport")).Order(StringComparer.Ordinal));
		Assert.Equal("non_retryable", operation.RetrySafety);
		Assert.Contains("204", operation.Statuses);
		Assert.Equal(SiloSpeedReading.KbpsLeast, operation.Member(body, "kbps").GetProperty("minimum").GetInt64());
		Assert.Equal(SiloSpeedReading.KbpsMost, operation.Member(body, "kbps").GetProperty("maximum").GetInt64());
		Assert.Equal(SiloSpeedReading.DurationMostMs, operation.Member(body, "duration_ms").GetProperty("maximum").GetInt64());
		Assert.Equal(SiloApi.ProbeMost, operation.Member(body, "bytes").GetProperty("maximum").GetInt64());
	}

	[Fact]
	public void Contract_AStartAndAReplan_TakeTheEstimateAndItsSource()
	{
		foreach (var path in new[] { "/api/v2/playback/start", "/api/v2/playback/{session_id}/replan" })
		{
			if (SiloSpec.Find("POST", path) is not { } operation)
			{
				return;
			}

			var body = operation.Body;
			Assert.Contains("bandwidth_estimate_kbps", SiloSpecOperation.Properties(body));
			Assert.Contains(SiloSpeedEstimate.Source, SiloSpecOperation.Enum(operation.Member(body, "bandwidth_estimate_source")));
		}
	}
}

/// <summary>
/// Nixie 1.22 (silo routes): the speed test's bytes over HTTP (<see cref="SiloApi.ProbeAsync"/>, <see cref="SiloSessions.ProbeAsync"/>): the
/// token's reach, the one redirect, the refusals, and the refresh after a 401.
/// </summary>
public sealed class SiloSpeedBytesTests
{
	private const string Silo = "https://silo.example.test";

	private sealed class FakeSilo : HttpMessageHandler
	{
		public readonly List<(string Url, string? Bearer, string? Accept, bool Profile, bool Device)> Requests = [];
		public Func<HttpRequestMessage, int, HttpResponseMessage> Answer = (_, _) => Bytes(1000);

		public static HttpResponseMessage Bytes(int count) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[count]) { Headers = { ContentType = new("application/octet-stream") } } };

		public static HttpResponseMessage Redirect(string to, HttpStatusCode status = HttpStatusCode.TemporaryRedirect)
		{
			var response = new HttpResponseMessage(status);
			response.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
			return response;
		}

		public static HttpResponseMessage Problem(int status, string code, int? retryAfterSeconds = null)
		{
			var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(SiloRouteKit.Problem(code, status), Encoding.UTF8, "application/problem+json") };
			if (retryAfterSeconds is { } s)
			{
				response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(s));
			}

			return response;
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.Parameter, request.Headers.Accept.ToString(), request.Headers.Contains("X-Profile-Id"),
				request.Headers.Contains("X-Silo-Device-Id")));
			return Task.FromResult(Answer(request, Requests.Count));
		}
	}

	private readonly FakeSilo _silo = new();

	private SiloApi Api(SiloBudget? budget = null) => new(new HttpClient(_silo), Silo, budget);

	[Fact]
	public async Task TheBytes_AreOneGet_WithTheSessionsToken_NoProfile_AndCounted()
	{
		_silo.Answer = (_, _) => FakeSilo.Bytes(300_000);
		long came = 0;

		var read = await Api().ProbeAsync(300_000, mediaPath: false, "access-1", n => came += n);

		Assert.Equal((300_000L, false), (read.Bytes, read.Redirected));
		Assert.Equal(300_000, came);
		Assert.Equal((Silo + "/api/v2/playback/bandwidth-probe?size=300000", "access-1", "application/octet-stream", false, true), Assert.Single(_silo.Requests));
	}

	[Fact]
	public async Task AReadTheCallerHasEnoughOf_StopsEarly()
	{
		_silo.Answer = (_, _) => FakeSilo.Bytes(4_000_000);
		long came = 0;

		var read = await Api().ProbeAsync(4_000_000, false, "access-1", n => came += n, () => came > 0);

		Assert.InRange(read.Bytes, 1, 3_999_999);
	}

	[Fact]
	public async Task ARedirectToAMediaProxy_IsFollowedOnce_WithoutTheSessionsToken()
	{
		_silo.Answer = (_, n) => n == 1 ? FakeSilo.Redirect("https://proxy.example.test/probe/abc?sig=probe-secret") : FakeSilo.Bytes(5000);

		var read = await Api().ProbeAsync(5000, true, "access-1", _ => { });

		Assert.Equal((5000L, true), (read.Bytes, read.Redirected));
		Assert.Equal(2, _silo.Requests.Count);
		Assert.Equal(("https://proxy.example.test/probe/abc?sig=probe-secret", (string?)null, false), (_silo.Requests[1].Url, _silo.Requests[1].Bearer, _silo.Requests[1].Device));
	}

	[Fact]
	public async Task ARedirectOnSilosOwnAddress_KeepsTheToken_AndASecondOneIsNotFollowed()
	{
		_silo.Answer = (_, n) => n == 1 ? FakeSilo.Redirect("/api/v2/media/probe/abc") : FakeSilo.Bytes(10);
		await Api().ProbeAsync(10, false, "access-1", _ => { });
		Assert.Equal((Silo + "/api/v2/media/probe/abc", "access-1"), (_silo.Requests[1].Url, _silo.Requests[1].Bearer));

		_silo.Requests.Clear();
		_silo.Answer = (_, _) => FakeSilo.Redirect("/api/v2/media/probe/again");
		var looped = await Assert.ThrowsAsync<SiloException>(() => Api().ProbeAsync(10, false, "access-1", _ => { }));
		Assert.Equal((SiloFailure.Other, 307, 2), (looped.Failure, looped.Status, _silo.Requests.Count));
	}

	[Theory]
	[InlineData("http://proxy.example.test/probe")] // from https down to http
	[InlineData("ftp://proxy.example.test/probe")]
	[InlineData("https://user:pw@proxy.example.test/probe")]
	public async Task ARedirectNixieWontFollow_IsARefusal_WithNothingSentThere(string to)
	{
		_silo.Answer = (_, _) => FakeSilo.Redirect(to);

		var refused = await Assert.ThrowsAsync<SiloException>(() => Api().ProbeAsync(10, false, "access-1", _ => { }));

		Assert.Equal("foreign_probe_url", refused.Code);
		Assert.Single(_silo.Requests);
	}

	[Theory]
	[InlineData(401, null, SiloFailure.Refused)]
	[InlineData(403, null, SiloFailure.Other)]
	[InlineData(404, null, SiloFailure.Other)]
	[InlineData(422, null, SiloFailure.Other)]
	[InlineData(426, null, SiloFailure.UpgradeRequired)]
	[InlineData(429, 240, SiloFailure.Busy)]
	[InlineData(500, null, SiloFailure.Other)]
	[InlineData(503, 30, SiloFailure.Busy)]
	public async Task EveryRefusal_IsSilosOwn_AndAPauseHoldsNoBudget(int status, int? retryAfter, SiloFailure failure)
	{
		_silo.Answer = (_, _) => FakeSilo.Problem(status, "refused", retryAfter);
		var budget = SiloBudget.Fresh();

		var refused = await Assert.ThrowsAsync<SiloException>(() => Api(budget).ProbeAsync(10, false, "access-1", _ => { }));

		Assert.Equal((failure, status, "refused"), (refused.Failure, refused.Status, refused.Code));
		Assert.Equal(retryAfter is { } s ? TimeSpan.FromSeconds(s) : null, refused.RetryAfter);
		Assert.Equal(TimeSpan.Zero, budget.Left);
		Assert.Equal(0, budget.ThisHour); // Silo's quota leaves /playback out
		Assert.DoesNotContain("access-1", refused.ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task NoAnswer_IsUnreachable_AndACancellationIsACancellation()
	{
		_silo.Answer = (_, _) => throw new HttpRequestException("no route");
		Assert.Equal(SiloFailure.Unreachable, (await Assert.ThrowsAsync<SiloException>(() => Api().ProbeAsync(10, false, "access-1", _ => { }))).Failure);

		using var stopped = new CancellationTokenSource();
		stopped.Cancel();
		_silo.Answer = (_, _) => throw new TaskCanceledException();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Api().ProbeAsync(10, false, "access-1", _ => { }, ct: stopped.Token));
	}

	[Fact]
	public async Task ThroughTheSession_A401IsRefreshedAndAskedOnceMore_AndNoSessionAsksNothing()
	{
		var now = new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);
		var user = SiloIds.ProfileUser("acct-1", "p-main");
		_silo.Answer = (request, _) => request.RequestUri!.AbsolutePath switch
		{
			"/api/v2/auth/refresh" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"access-2","refresh_token":"refresh-2","expires_in":1000}""", Encoding.UTF8, "application/json") },
			_ => request.Headers.Authorization?.Parameter == "access-2" ? FakeSilo.Bytes(2000) : FakeSilo.Problem(401, "token_refresh_required"),
		};
		var sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Now = () => now,
		};
		sessions.UseNative(Silo, user, SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 1000) { AccountId = "acct-1" }, "p-main", null, null, now), "viewer", remembered: false);
		var key = HomeCache.FileKey(Silo, user);

		var read = await sessions.ProbeAsync(key, 2000, false, _ => { });

		Assert.Equal(2000, read.Bytes);
		Assert.Equal(["access-1", null, "access-2"], _silo.Requests.Select(x => x.Bearer)); // the probe, the refresh, the probe again
		var none = await Assert.ThrowsAsync<SiloException>(() => sessions.ProbeAsync(HomeCache.FileKey(Silo, Guid.NewGuid()), 10, false, _ => { }));
		Assert.Equal("no_session", none.Code);
		Assert.Equal(3, _silo.Requests.Count);
	}
}
