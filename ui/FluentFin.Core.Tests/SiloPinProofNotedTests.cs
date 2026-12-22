using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Minor 1): a 403 for the profile's proof was noted only on a request's first try. Sent again
/// after a <c>401</c>'s refresh (inside the catch block) its 403 went unnoted: the page said "couldn't load", nothing asked for the
/// PIN. The events ticket had no filter at all. Every way to Silo as a profile is tried here: the read, the two writes, the general
/// send and the ticket, each first try and each replay.
/// </summary>
public sealed class SiloPinProofNotedTests
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private static readonly string Key = HomeCache.FileKey(Silo, Kid);

	private readonly FakeNativeSilo _silo = new() { ProofWanted = "pin-proof" };
	private readonly SiloSessions _sessions;
	private readonly List<SiloProofRefusal> _noted = [];

	public SiloPinProofNotedTests()
	{
		_sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		_sessions.UseNative(Silo, Kid, SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, "p-kid", "old-proof", "Kid", DateTimeOffset.UtcNow), "qa", remembered: false);
		_sessions.ProofRefusalNoted += (_, refusal) => _noted.Add(refusal);
	}

	public static TheoryData<string> Ways => ["read", "write", "put", "send", "ticket"];

	private Task Ask(string way) => way switch
	{
		"read" => _sessions.GetAsync(Key, "/api/v2/catalog?limit=1"),
		"write" => _sessions.WriteAsync(Key, HttpMethod.Put, "/api/v2/favorites/movie-1"),
		"put" => _sessions.PutAsync(Key, "/api/v2/markers/movie-1", new { kind = "intro" }),
		"send" => _sessions.SendAsync(Key, HttpMethod.Get, "/api/v2/user/libraries"),
		_ => _sessions.EventsTicketAsync(Key),
	};

	[Theory]
	[MemberData(nameof(Ways))]
	public async Task A403ForTheProof_IsNoted_OnTheFirstTry(string way)
	{
		AnswerTrace.Begin();

		var refused = await Assert.ThrowsAsync<SiloException>(() => Ask(way));

		Assert.True(SiloSessions.IsProofRefusal(refused));
		Assert.Equal(AnswerWithheld.ProfileLocked, AnswerTrace.Current?.Withheld);
		Assert.Single(_noted);
		Assert.NotNull(_sessions.ProofRefusalOf(Key));
		Assert.Equal(0, _silo.Refreshes);
	}

	[Theory]
	[MemberData(nameof(Ways))]
	public async Task A401_ARefresh_ThenA403ForTheProof_IsNotedToo(string way)
	{
		_silo.Live.Clear(); // the access token ran out on Silo's side: 401, a refresh, and the request is sent again
		AnswerTrace.Begin();

		var refused = await Assert.ThrowsAsync<SiloException>(() => Ask(way));

		Assert.Equal(1, _silo.Refreshes);
		Assert.True(SiloSessions.IsProofRefusal(refused));
		Assert.Equal(AnswerWithheld.ProfileLocked, AnswerTrace.Current?.Withheld); // the page's words
		Assert.Single(_noted);                                                     // and the one prompt
		Assert.Equal("Kid", _sessions.ProofRefusalOf(Key)?.ProfileName);
		Assert.True(_sessions.IsNative(Key)); // nothing signed out for it
	}
}
