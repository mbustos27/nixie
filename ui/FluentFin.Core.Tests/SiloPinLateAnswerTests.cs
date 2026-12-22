using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the review of the PIN prompt): answers that come at the wrong moment. A request sent before the PIN was entered whose
/// <c>401</c> arrives just after it: its refresh kept the proof from before the PIN, so the new one was lost and the PIN was asked for
/// again.
/// </summary>
public sealed class SiloPinLateAnswerTests
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private static readonly string Key = HomeCache.FileKey(Silo, Kid);

	private readonly FakeNativeSilo _silo = new() { ProofWanted = "pin-proof" };
	private readonly Front _front;
	private readonly SiloSessions _sessions;

	public SiloPinLateAnswerTests()
	{
		_front = new Front(_silo);
		_sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_front, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		_sessions.UseNative(Silo, Kid, SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, "p-kid", "old-proof", "Kid", DateTimeOffset.UtcNow), "qa", remembered: false);
	}

	/// <summary>In front of the fake: one request held until the test lets it go on.</summary>
	private sealed class Front(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		public string? HoldPath;
		public readonly TaskCompletionSource Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public readonly TaskCompletionSource LetGo = new(TaskCreationOptions.RunContinuationsAsynchronously);

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (path == SiloEventsSocket.CapabilitiesPath)
			{
				// Silo's own: it asks for no proof here, whatever the profile
				return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"enabled":true}""", System.Text.Encoding.UTF8, "application/json") };
			}

			if (path == HoldPath)
			{
				HoldPath = null; // the first one only
				Held.TrySetResult();
				await LetGo.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
			}

			return await base.SendAsync(request, cancellationToken);
		}
	}

	[Fact]
	public async Task AnOldRequests401_ArrivingJustAfterThePin_KeepsTheNewProof()
	{
		_silo.Live.Clear(); // the access token ran out on Silo's side: the read below is answered 401
		_front.HoldPath = "/api/v2/catalog";
		var read = _sessions.GetAsync(Key, "/api/v2/catalog?limit=1"); // sent with the proof from before the PIN
		await _front.Held.Task.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.True(await _sessions.RenewProofAsync(Key, "p-kid", "pin-proof")); // the PIN is entered while it is on its way
		_front.LetGo.SetResult();

		using var answer = await read.WaitAsync(TimeSpan.FromSeconds(10)); // 401, a refresh, and sent again: with the new proof
		Assert.Equal(1, _silo.Refreshes);
		Assert.Equal("pin-proof", _silo.Requests[^1].ProfileToken);
		Assert.Null(_sessions.ProofRefusalOf(Key)); // nothing asks for the PIN again

		using var next = await _sessions.GetAsync(Key, "/api/v2/catalog?limit=1"); // and the session kept it
		Assert.Equal(("access-2", "pin-proof"), (_silo.Requests[^1].Bearer, _silo.Requests[^1].ProfileToken));
	}

	// the live updates' capabilities take no proof: their 200 lifted the refusal (as "Silo takes the proof again"), so nothing asked for
	// the PIN while every page stayed refused
	[Fact]
	public async Task AnAnswerThatChecksNoProof_DoesNotLiftTheRefusal()
	{
		await Assert.ThrowsAsync<SiloException>(() => _sessions.GetAsync(Key, "/api/v2/catalog?limit=1")); // 403: the proof is refused
		var refused = _sessions.ProofRefusalOf(Key);
		Assert.NotNull(refused);

		using var capabilities = await _sessions.GetAsync(Key, SiloEventsSocket.CapabilitiesPath);

		Assert.Equal(refused, _sessions.ProofRefusalOf(Key)); // still asked for
		Assert.True(_sessions.ProofRefused(Key));
		Assert.False(SiloSessions.ChecksProof(SiloEventsSocket.CapabilitiesPath + "?x=1"));
		Assert.True(SiloSessions.ChecksProof("/api/v2/catalog?limit=1"));
	}
}
