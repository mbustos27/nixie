using System.Net;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Major 2): Silo stops taking a PIN profile's proof while a video plays, or as one starts
/// (its API description declares <c>X-Profile-Token</c> on start, progress, replan and stop). The backend's call came back
/// <c>auth_failed</c> and the viewer read "The server refused this playback's report", or "Nothing to play." Here the bridge's calls run
/// through the real <see cref="SiloSessions"/> against S5's playback fake behind a proof check, so what is checked is the chain: the
/// refusal is noted with the profile's name, the words say the PIN is needed, and the PIN's new proof goes on with the same session.
/// </summary>
[Collection(SignInStateCollection.Name)] // the owed place reads the app's one sign-in state
public sealed class SiloPinAgainPlaybackTests
{
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", SiloPlaybackFake.Profile);
	private static readonly string Key = HomeCache.FileKey(SiloPlaybackFake.Base, Kid);
	private static long s_ids;

	/// <summary>Silo's rule in front of the playback fake: a request as a profile without the proof it takes is 403 profile_verification_required.</summary>
	private sealed class ProofCheck(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		public string? Wanted;

		public readonly List<string?> Shown = [];
		private readonly Lock _gate = new();

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var shown = request.Headers.TryGetValues("X-Profile-Token", out var values) ? values.Single() : null;
			lock (_gate)
			{
				Shown.Add(shown);
			}

			if (Wanted is { } wanted && request.Headers.Contains("X-Profile-Id") && shown != wanted)
			{
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
				{
					Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/profile_verification_required","title":"x","status":403}""", Encoding.UTF8, "application/problem+json"),
				});
			}

			return base.SendAsync(request, cancellationToken);
		}
	}

	private sealed record Rig(SiloSessions Sessions, ProofCheck Silo, SiloPlaybackFake Fake, SiloPlays Plays, BridgeServerDispatcher Dispatcher);

	private static Rig Make()
	{
		var fake = new SiloPlaybackFake();
		var silo = new ProofCheck(fake) { Wanted = "proof-1" };
		var sessions = new SiloSessions(null, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(silo, disposeHandler: false), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		var kept = SiloKept.From(SiloPlaybackFake.Base, new SiloSession("access-1", "refresh-1", 100_000) { AccountId = "acct-1" }, SiloPlaybackFake.Profile, "proof-1", "Kid", DateTimeOffset.UtcNow);
		sessions.UseNative(SiloPlaybackFake.Base, Kid, kept, "qa", remembered: false);
		var plays = new SiloPlays(new SiloPlayback(new SiloSessionTransport(sessions, () => Key)) { Delay = (_, _) => Task.CompletedTask }, "1.22.0");
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(SiloPlaybackFake.Base);
		var dispatcher = new BridgeServerDispatcher(new Mock<IMpvBackend>().Object, client.Object, () => plays, NullLogger<BridgeServerDispatcher>.Instance, () => true, () => null);
		return new Rig(sessions, silo, fake, plays, dispatcher);
	}

	private static BridgeServerCall Call(string op, JsonObject args) => new(Interlocked.Increment(ref s_ids), op, args, 35_000);

	private static JsonObject PlayInfo() => new()
	{
		["itemId"] = SiloPlaybackFake.Item.ToString("N"),
		["body"] = new JsonObject { ["IsPlayback"] = true, ["AutoOpenLiveStream"] = true },
	};

	private static JsonObject Report(string session, long ticks) => new()
	{
		["body"] = new JsonObject { ["PlaySessionId"] = session, ["ItemId"] = SiloPlaybackFake.Item.ToString("N"), ["PositionTicks"] = ticks, ["IsPaused"] = false },
	};

	private static string? Code(JsonObject answer) => answer["ok"]!.GetValue<bool>() ? null : answer["error"]!["code"]!.GetValue<string>();

	[Fact]
	public async Task TheProofRefusedWhileAVideoPlays_IsSaidAsThePin_ThePlaceIsNotLost_AndTheNewProofGoesOn()
	{
		var rig = Make();
		var noted = new List<SiloProofRefusal>();
		var renewed = new List<string>();
		rig.Sessions.ProofRefusalNoted += (_, refusal) => noted.Add(refusal);
		rig.Sessions.ProofRenewed += (_, key) => renewed.Add(key);

		var started = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfo()));
		Assert.Null(Code(started));
		var session = started["result"]!["PlaySessionId"]!.GetValue<string>();
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(session, 600_000_000)))));
		Assert.Null(rig.Sessions.ProofRefusalOf(Key));
		Assert.Null(rig.Sessions.ProofRefusalOf(null));

		// Silo stops taking the proof mid-film: the report is refused, which the backend hears as auth_failed
		rig.Silo.Wanted = "proof-2";
		var refused = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(session, 1_200_000_000)));
		Assert.Equal("auth_failed", Code(refused));
		Assert.Equal(403, refused["error"]!["status"]!.GetValue<int>());
		Assert.Equal("auth_failed", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(session, 1_250_000_000)))));

		// noted once, with the profile's name and nothing secret; the player's words say the PIN, not "the server refused"
		var refusal = Assert.Single(noted);
		Assert.Equal((Key, SiloPlaybackFake.Profile, "Kid"), (refusal.Key, refusal.ProfileId, refusal.ProfileName));
		Assert.Equal(refusal, rig.Sessions.ProofRefusalOf(Key));
		Assert.DoesNotContain("proof-", refusal.ToString(), StringComparison.Ordinal); // neither proof's value
		Assert.DoesNotContain("access-1", refusal.ToString(), StringComparison.Ordinal);
		Assert.Equal("Kid needs its PIN again. Your place is saved once you enter it.", SiloPinWords.WhilePlaying(refusal.ProfileName));

		// the place isn't lost here: the last spot stays with the play, whose stop is refused too and kept for another try
		Assert.Equal("auth_failed", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionStop, Report(session, 1_300_000_000)))));
		Assert.Equal(130d, Assert.Single(rig.Plays.Open).LastPosition); // the stop's own spot
		Assert.Empty(rig.Fake.To("DELETE", "/playback/" + session));

		// the PIN entered again: the same session and profile, the new proof; the client sends the kept stop again by itself
		var client = new SiloClient(rig.Sessions, null, (string?)null);
		client.UsePlayback(rig.Plays);
		Assert.False(await rig.Sessions.RenewProofAsync(Key, "another-profile", "proof-2")); // never another profile's
		Assert.NotNull(rig.Sessions.ProofRefusalOf(Key));
		Assert.True(await rig.Sessions.RenewProofAsync(Key, SiloPlaybackFake.Profile, "proof-2"));
		Assert.Equal([Key], renewed);
		Assert.Null(rig.Sessions.ProofRefusalOf(Key));
		Assert.False(rig.Sessions.ProofRefused(Key));
		Assert.Equal("access-1", rig.Sessions.Peek()!.AccessToken);
		for (var tries = 0; tries < 100 && (rig.Plays.Open.Count > 0 || !rig.Fake.To("DELETE", "/playback/" + session).Any()); tries++)
		{
			await Task.Delay(50);
		}

		var stop = Assert.Single(rig.Fake.To("DELETE", "/playback/" + session)); // it passed Silo's proof check: the new proof went with it
		Assert.Equal(130d, stop.Body!["position"]!.GetValue<double>());
		Assert.Empty(rig.Plays.Open);
		Assert.Single(noted); // and nothing was noted again on the way
	}

	[Fact]
	public async Task AStartRefusedForTheProof_IsSaidAsThePin_NotAsNothingToPlay()
	{
		var rig = Make();
		rig.Silo.Wanted = "proof-2";

		var refused = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfo()));

		Assert.Equal("auth_failed", Code(refused));
		Assert.Equal("Kid", rig.Sessions.ProofRefusalOf(Key)?.ProfileName);
		Assert.Empty(rig.Plays.Open);
		Assert.Equal("Kid needs its PIN before this can play.", SiloPinWords.BeforePlaying(rig.Sessions.ProofRefusalOf(Key)!.ProfileName));
		Assert.Equal("This profile needs its PIN again", SiloPinWords.NeedsPinAgain(" "));
		// the words round: every line, with a name and with none kept; one sentence each but the two that say what to do next
		Assert.Equal(("Enter Kid's PIN", "Enter this profile's PIN"), (SiloPinWords.PromptTitle("Kid"), SiloPinWords.PromptTitle(null)));
		Assert.Equal(("Kid needs its PIN.", "This profile needs its PIN."), (SiloPinWords.Page(" Kid "), SiloPinWords.Page("")));
		Assert.Equal("Kid needs its PIN. Choose Enter PIN in the Account menu.", SiloPinWords.PageNoButton("Kid"));
		Assert.Equal("This profile needs its PIN again. Your place is saved once you enter it.", SiloPinWords.WhilePlaying(null));
		Assert.Equal("Enter " + new string('k', SiloPinWords.NameMost) + "…'s PIN", SiloPinWords.PromptTitle(new string('k', 90)));
		Assert.Equal("That PIN isn't right.", SiloPinWords.WrongPin);
		Assert.Equal(("PIN", "Enter PIN"), (SiloPinWords.PinBox, SiloPinWords.EnterPinButton));
		foreach (var line in new[] { SiloPinWords.Busy, SiloPinWords.Unreachable, SiloPinWords.CouldNotCheck, SiloPinWords.NotInUse, SiloPinWords.EnterPin })
		{
			Assert.Equal(line.Length - 1, line.IndexOf('.', StringComparison.Ordinal)); // one sentence
			Assert.DoesNotContain("your server", line, StringComparison.OrdinalIgnoreCase);
		}
		Assert.Equal(SiloPinWords.NameMost + 1, SiloPinWords.Who(new string('k', 90)).Length); // a long name is cut, with an ellipsis

		// with the new proof the same start goes through
		Assert.True(await rig.Sessions.RenewProofAsync(Key, SiloPlaybackFake.Profile, "proof-2"));
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfo()))));
	}

	/// <summary>
	/// The place a refused proof left owed (the stop refused too) was sent only after a new sign-in, which a PIN is not: it waited up
	/// to 12 hours for one and was lost with the app. It is sent when the PIN's new proof is in place.
	/// </summary>
	/// <remarks>
	/// The review of the PIN prompt: unless the play's own stop, sent again with the new proof, is what Silo took: one sender owns a held
	/// place (the two went to Silo together, and a title finished could be written to its history twice).
	/// </remarks>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ThePlaceARefusedProofLeftOwed_IsSentWhenThePinIsEnteredAgain(bool silosOwnStopTaken)
	{
		SignInState.SignedIn(); // signed in, and nothing signs in again below: only the PIN
		var rig = Make();
		var events = new Subject<BridgeEvent>();
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(SiloPlaybackFake.Base);
		client.SetupGet(x => x.UserId).Returns(Kid);
		var runtime = TimeSpan.FromMinutes(45).Ticks;
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).ReturnsAsync((Guid id) => new Jellyfin.Sdk.Generated.Models.BaseItemDto
		{
			Id = id, RunTimeTicks = runtime, UserData = new Jellyfin.Sdk.Generated.Models.UserItemDataDto { Played = false, PlaybackPositionTicks = 0 },
		});
		var placed = new List<(Guid Id, bool Played, long Position)>();
		client.Setup(x => x.SetPlace(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<long>(), It.IsAny<DateTimeOffset>()))
			.ReturnsAsync((Guid id, bool played, long position, DateTimeOffset at) =>
			{
				lock (placed)
				{
					placed.Add((id, played, position));
				}

				return new Jellyfin.Sdk.Generated.Models.UserItemDataDto { Played = played, PlaybackPositionTicks = position, LastPlayedDate = at };
			});
		using var plays = new RecentPlays(events, client.Object, TimeProvider.System, ui: null, logger: null, silo: rig.Sessions);
		var item = SiloPlaybackFake.Item;
		var twenty = TimeSpan.FromMinutes(20).Ticks;

		events.OnNext(Journal.Events.State("playing", item, "ps-1", runtime));
		events.OnNext(Journal.Events.Position(TimeSpan.FromMinutes(5).Ticks, runtime));
		events.OnNext(Journal.Events.Of(Bridge.Events.Error, new { code = "auth_failed", message = "refused", fatal = false }));
		events.OnNext(Journal.Events.Position(twenty, runtime));
		events.OnNext(Journal.Events.Ended(item, "stopped"));
		events.OnNext(Journal.Events.Reported(item, "ps-1", "failed"));
		await plays.SendingOwed;
		Assert.Empty(placed); // owed, and nothing to send it with yet

		rig.Silo.Wanted = "proof-2";
		await Assert.ThrowsAsync<SiloException>(() => rig.Sessions.GetAsync(Key, "/api/v2/playback/capabilities"));
		if (silosOwnStopTaken)
		{
			rig.Sessions.ResendHeldStops = async () =>
			{
				await Task.Delay(100); // still on its way when the owed place is looked at
				return ["ps-1"];
			};
		}

		Assert.True(await rig.Sessions.RenewProofAsync(Key, SiloPlaybackFake.Profile, "proof-2"));
		await plays.SendingOwed;

		if (silosOwnStopTaken)
		{
			Assert.Empty(placed); // the stop was the one sender
		}
		else
		{
			Assert.Equal((item, false, twenty), Assert.Single(placed));
		}
	}
}
