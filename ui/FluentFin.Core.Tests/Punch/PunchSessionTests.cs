using System.Net;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

// Nixie 1.20 (hole punching): the whole flow (invite, answer, connect, play in step) through made-up NATs, and every way out
[Collection("DirectLinkStatics")]
public sealed class PunchSessionTests
{
	private sealed class FakePlayer(string? title = "tmdb:603") : IWatchPlayer
	{
		private DateTimeOffset _at = DateTimeOffset.UtcNow;
		private TimeSpan _pos;
		public bool Paused { get; set; } = true;
		public double Speed { get; set; } = 1;
		public string? TitleKey { get; } = title;
		public List<string> Log { get; } = [];

		public TimeSpan Position
		{
			get => Paused ? _pos : _pos + (DateTimeOffset.UtcNow - _at) * Speed;
			set { _pos = value; _at = DateTimeOffset.UtcNow; }
		}

		public Task SeekAsync(TimeSpan position) { Log.Add("seek"); Position = position; return Task.CompletedTask; }

		public Task SetPausedAsync(bool paused) { Log.Add(paused ? "pause" : "play"); _pos = Position; _at = DateTimeOffset.UtcNow; Paused = paused; return Task.CompletedTask; }

		public Task SetSpeedAsync(double speed) { Log.Add("speed"); _pos = Position; _at = DateTimeOffset.UtcNow; Speed = speed; return Task.CompletedTask; }
	}

	private sealed class World
	{
		public FakeInternet Net { get; } = new();
		public bool HostOn = true;
		public bool GuestOn = true;
		public string Servers = "198.51.100.1:3478\n198.51.100.2:3478\n[2001:db8:ff::1]:3478";
		public WatchTogetherSession Host { get; }
		public WatchTogetherSession Guest { get; }
		public PunchService HostPunch { get; }
		public PunchService GuestPunch { get; }

		public World(NatMode host = NatMode.PortRestricted, NatMode guest = NatMode.PortRestricted, PunchTiming? timing = null, string? hostV6 = null, string? guestV6 = null)
		{
			Net.Stun("198.51.100.1");
			Net.Stun("198.51.100.2");
			Net.Stun("2001:db8:ff::1");
			var hn = Net.Nat("203.0.113.10", host, hostV6);
			var gn = Net.Nat("203.0.113.20", guest, guestV6);
			timing ??= new PunchTiming
			{
				ProbeEvery = TimeSpan.FromMilliseconds(20),
				Window = TimeSpan.FromMilliseconds(500),
				Attempts = 2,
				Pause = TimeSpan.FromMilliseconds(30),
				KeepAlive = TimeSpan.FromMilliseconds(100),
				Idle = TimeSpan.FromMilliseconds(800),
			};
			HostPunch = new PunchService(() => HostOn, () => Servers)
			{
				PortFactory = hn.Open,
				LocalOverride = port => [new IPEndPoint(IPAddress.Parse("192.168.1.10"), port)],
				HostTiming = timing,
				StunWithin = TimeSpan.FromSeconds(2),
			};
			GuestPunch = new PunchService(() => GuestOn, () => Servers)
			{
				PortFactory = gn.Open,
				LocalOverride = port => [new IPEndPoint(IPAddress.Parse("192.168.1.20"), port)],
				GuestTiming = timing with { Window = TimeSpan.FromSeconds(3), Attempts = 1 },
				StunWithin = TimeSpan.FromSeconds(2),
			};
			Host = new WatchTogetherSession(timer: false) { Punch = HostPunch };
			Guest = new WatchTogetherSession(timer: false) { Punch = GuestPunch };
		}

		public async Task<(string Invite, string Answer)> ExchangeAsync()
		{
			Assert.Null(await Host.HostPunchAsync("Sam"));
			var invite = Host.InviteCode!;
			Assert.Null(await Guest.JoinAsync(invite, "Alex"));
			var answer = Guest.AnswerCode!;
			Assert.Null(Host.TakeAnswer(answer));
			return (invite, answer);
		}
	}

	private static SocialStore Store() => new(Path.Combine(Path.GetTempPath(), $"punch-{Guid.NewGuid():N}.json"), b => b, b => b);

	private static async Task Until(Func<bool> done, params WatchTogetherSession[] sessions)
	{
		for (var i = 0; i < 150 && !done(); i++)
		{
			foreach (var s in sessions)
			{
				s.Tick();
			}

			await Task.Delay(40);
		}
	}

	[Fact]
	public async Task TheFullFlow_InviteAnswerConnect_ThenTheFriendFollowsTheHost()
	{
		var w = new World();
		var hp = new FakePlayer { Paused = false };
		var gp = new FakePlayer { Paused = true };
		w.Host.Player = hp;
		w.Guest.Player = gp;
		var (invite, answer) = await w.ExchangeAsync();
		Assert.StartsWith("NXW1-", invite);
		Assert.StartsWith("NXA1-", answer);
		await Until(() => w.Host.Status.Contains("is watching with you") && !w.Guest.Status.Contains("Connecting"), w.Host, w.Guest);
		Assert.Equal("Alex is watching with you.", w.Host.Status);
		Assert.Contains("Joined", w.Guest.Status);
		Assert.Null(w.Guest.AnswerCode); // the answer is spent once the link is up
		await Until(() => !gp.Paused, w.Host, w.Guest);
		Assert.False(gp.Paused); // the host plays: the friend's player was told to
		w.Host.Leave(null);
		Assert.Equal(WatchRole.None, w.Host.Role);
		await Until(() => !w.Guest.IsActive, w.Guest);
		Assert.False(w.Guest.IsActive);
		Assert.Equal(0, w.Net.OpenPorts); // every port is released
	}

	[Fact]
	public async Task WhenBothHaveIPv6_TheLinkGoesDirect_EvenBehindTwoHardIPv4Nats()
	{
		var w = new World(NatMode.Symmetric, NatMode.Symmetric, hostV6: "2001:db8:a::10", guestV6: "2001:db8:b::20");
		Assert.Null(await w.Host.HostPunchAsync("Sam"));
		var invite = WatchInvite.TryParse(w.Host.InviteCode)!;
		Assert.Contains(invite.Candidates!, c => c.StartsWith("[2001:db8:a::10]:"));
		Assert.Null(await w.Guest.JoinAsync(w.Host.InviteCode, "Alex"));
		Assert.Contains(PunchAnswer.TryParse(w.Guest.AnswerCode, invite.Secret)!.Candidates, c => c.StartsWith("[2001:db8:b::20]:"));
		Assert.Null(w.Host.TakeAnswer(w.Guest.AnswerCode));
		await Until(() => w.Host.Status.Contains("is watching") && w.Guest.Status.Contains("Joined"), w.Host, w.Guest);
		Assert.Contains("is watching", w.Host.Status);
		Assert.Contains("Joined", w.Guest.Status);
		w.Host.Leave(null);
		w.Guest.Leave(null);
	}

	[Fact]
	public async Task OneSideWithoutIPv6_FallsBackToIPv4_AndTheIPv6OnlyAddressesAreHarmless()
	{
		var w = new World(NatMode.PortRestricted, NatMode.PortRestricted, hostV6: "2001:db8:a::10");
		await w.ExchangeAsync();
		await Until(() => w.Host.Status.Contains("is watching") && w.Guest.Status.Contains("Joined"), w.Host, w.Guest);
		Assert.Contains("Joined", w.Guest.Status);
		w.Host.Leave(null);
		w.Guest.Leave(null);
	}

	[Fact]
	public async Task TheInvite_HasNoAddressToType_AndCarriesTheCandidates_AndIsSignedWithThem()
	{
		var w = new World();
		using var sam = SocialIdentity.Create("Sam");
		Assert.Null(await w.Host.HostPunchAsync("Sam", sam));
		var invite = WatchInvite.TryParse(w.Host.InviteCode);
		Assert.NotNull(invite);
		Assert.True(invite.IsPunch);
		Assert.Contains(invite.Candidates!, c => c.StartsWith("203.0.113.10:"));
		Assert.Contains(invite.Candidates!, c => c.StartsWith("192.168.1.10:"));
		Assert.Equal(sam.Me.Id, invite.Signer()?.Id);
		// the signature covers the addresses: changing one makes the invite unsigned
		var swapped = invite with { Candidates = [.. invite.Candidates!.Skip(1), "6.6.6.6:666"] };
		Assert.Null(swapped.Signer());
		Assert.InRange(invite.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10.1));
	}

	[Fact]
	public async Task TurnedOff_NothingIsAsked_AndTheMessageSaysWhatToDo()
	{
		var w = new World { HostOn = false, GuestOn = false };
		var error = await w.Host.HostPunchAsync("Sam");
		Assert.Contains("Turn on Direct link", error);
		Assert.False(w.Host.IsActive);
		// a direct invite from a friend, pasted while the switch is off
		var on = new World();
		await on.Host.HostPunchAsync("Sam");
		Assert.Equal(PunchText.NeedsDirectLink, await w.Guest.JoinAsync(on.Host.InviteCode, "Alex"));
		Assert.False(w.Guest.IsActive);
		Assert.Empty(w.Net.Snapshot()); // not one datagram left this PC
	}

	[Fact]
	public async Task NoStunServer_SaysSoInWords_AndLeavesNothingRunning()
	{
		var w = new World { Servers = "" };
		var error = await w.Host.HostPunchAsync("Sam");
		Assert.Equal(PunchText.NoServers, error);
		Assert.False(w.Host.IsActive);
		Assert.Equal(0, w.Net.OpenPorts);
	}

	[Fact]
	public async Task WhenNoStunServerAnswers_TheInviteWorksOnTheSameNetworkOnly_AndSaysSo()
	{
		var w = new World();
		w.Net.Server("198.51.100.1", 3478, (_, _) => null);
		w.Net.Server("198.51.100.2", 3478, (_, _) => null);
		w.HostPunch.StunWithin = TimeSpan.FromMilliseconds(400);
		Assert.Null(await w.Host.HostPunchAsync("Sam"));
		Assert.Equal(PunchText.SameNetworkOnly, w.Host.Warning);
		Assert.All(WatchInvite.TryParse(w.Host.InviteCode)!.Candidates!, c => Assert.StartsWith("192.168.1.10:", c));
	}

	[Fact]
	public async Task AWrongAnswer_IsRefusedInWords_AndTheInviteStaysOpenForTheRightOne()
	{
		var w = new World();
		Assert.Null(await w.Host.HostPunchAsync("Sam"));
		var other = new World();
		await other.Host.HostPunchAsync("Eve");
		await other.Guest.JoinAsync(other.Host.InviteCode, "Alex");
		Assert.Equal(PunchText.NotYourAnswer, w.Host.TakeAnswer(other.Guest.AnswerCode)); // another invite's answer
		Assert.Equal(PunchText.NotYourAnswer, w.Host.TakeAnswer("NXA1-" + new string('A', 40)));
		Assert.Equal(PunchText.NotYourAnswer, w.Host.TakeAnswer(""));
		Assert.Equal(PunchText.NotYourAnswer, w.Host.TakeAnswer(null));
		Assert.True(w.Host.AwaitingAnswer);
		Assert.Null(await w.Guest.JoinAsync(w.Host.InviteCode, "Alex"));
		Assert.Null(w.Host.TakeAnswer(w.Guest.AnswerCode));
	}

	[Fact]
	public async Task OnlyOneAnswerIsTaken_ASecondIsRefused()
	{
		var w = new World();
		Assert.Null(await w.Host.HostPunchAsync("Sam"));
		var second = new WatchTogetherSession(timer: false) { Punch = w.GuestPunch };
		Assert.Null(await w.Guest.JoinAsync(w.Host.InviteCode, "Alex"));
		Assert.Null(await second.JoinAsync(w.Host.InviteCode, "Eve"));
		Assert.Null(w.Host.TakeAnswer(w.Guest.AnswerCode));
		Assert.Contains("already used", w.Host.TakeAnswer(second.AnswerCode));
		second.Leave(null);
	}

	[Fact]
	public async Task AnAnswer_WithAnyFieldChanged_IsRefused()
	{
		var w = new World();
		Assert.Null(await w.Host.HostPunchAsync("Sam"));
		Assert.Null(await w.Guest.JoinAsync(w.Host.InviteCode, "Alex"));
		var answer = w.Guest.AnswerCode!;
		var json = JsonDocument.Parse(Base64Url.TryDecode(answer["NXA1-".Length..])!).RootElement;
		foreach (var change in new[] { "n", "c", "u" })
		{
			var fields = json.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
			fields[change] = change == "c" ? JsonSerializer.SerializeToElement(new[] { "6.6.6.6:666" }) : JsonSerializer.SerializeToElement("changed");
			var text = "NXA1-" + Base64Url.Encode(JsonSerializer.SerializeToUtf8Bytes(fields));
			Assert.Equal(PunchText.NotYourAnswer, w.Host.TakeAnswer(text));
		}

		Assert.Null(w.Host.TakeAnswer(answer));
	}

	[Fact]
	public async Task AnExpiredInvite_IsRefusedByBothSides()
	{
		var w = new World();
		var clock = new FakeClock(DateTimeOffset.UtcNow);
		w.HostPunch.Time = clock;
		var host = new WatchTogetherSession(clock, timer: false) { Punch = w.HostPunch };
		Assert.Null(await host.HostPunchAsync("Sam"));
		clock.Advance(TimeSpan.FromMinutes(11));
		var guest = new WatchTogetherSession(clock, timer: false) { Punch = w.GuestPunch };
		Assert.Contains("expired", await guest.JoinAsync(host.InviteCode, "Alex"));
		Assert.Contains("expired", host.TakeAnswer("NXA1-x"));
		host.Tick();
		Assert.False(host.IsActive); // "The invite ran out"
	}

	[Fact]
	public async Task AnAnswerTakenJustBeforeTheInviteRunsOut_KeepsItsTries()
	{
		// 1.20.1: at 10:00 the party ended with "The invite ran out", with the punch for a good answer running
		var w = new World(NatMode.Symmetric, NatMode.Symmetric);
		var clock = new FakeClock(DateTimeOffset.UtcNow);
		w.HostPunch.Time = clock;
		var host = new WatchTogetherSession(clock, timer: false) { Punch = w.HostPunch };
		Assert.Null(await host.HostPunchAsync("Sam"));
		Assert.Null(await w.Guest.JoinAsync(host.InviteCode!, "Alex"));
		clock.Advance(TimeSpan.FromMinutes(9.9));
		Assert.Null(host.TakeAnswer(w.Guest.AnswerCode));

		clock.Advance(TimeSpan.FromSeconds(10));
		host.Tick();

		Assert.True(host.IsActive);
		host.Leave(null);
		w.Guest.Leave(null);
	}

	[Fact]
	public async Task TwoSymmetricNats_EndWithTheFailureLine_OnBothSides_AndEveryPortIsReleased()
	{
		var w = new World(NatMode.Symmetric, NatMode.Symmetric, new PunchTiming
		{
			ProbeEvery = TimeSpan.FromMilliseconds(20),
			Window = TimeSpan.FromMilliseconds(200),
			Attempts = 3,
			Pause = TimeSpan.FromMilliseconds(20),
		});
		w.GuestPunch.GuestTiming = w.GuestPunch.GuestTiming! with { Window = TimeSpan.FromMilliseconds(900) };
		await w.ExchangeAsync();
		await Until(() => !w.Host.IsActive && !w.Guest.IsActive, w.Host, w.Guest);
		Assert.Equal(PunchText.Failed, w.Host.Status);
		Assert.Equal(PunchText.GuestTimedOut, w.Guest.Status); // the friend can't tell "not pasted in time" from "blocked": the line says both, and what to do
		Assert.Contains("paste the invite again", PunchText.GuestTimedOut, StringComparison.OrdinalIgnoreCase);
		Assert.EndsWith("a VPN.", PunchText.Failed); // says what to do next
		Assert.Equal(0, w.Net.OpenPorts);
	}

	[Fact]
	public async Task TheLinkIsStored_InTheSameStepAsTheCheckThatTheTryIsStillCurrent()
	{
		// review m2: a Leave between the check and the store would find no link, and the link would then go on asking STUN every 15 s with nothing able to stop it.
		// With the store lock held, a finished lookup must wait at the check, not store the link around it.
		var w = new World();
		Task<string?>? start = null;
		w.Host.WhileHoldingStoreLock(() =>
		{
			start = w.Host.HostPunchAsync("Sam");
			start.Wait(600); // the lookup is done well within this, and is waiting for the lock
			Assert.False(start.IsCompleted, "the check and the store must be inside the lock");
		});

		Assert.Null(await start!.WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.NotNull(w.Host.InviteCode);
		w.Host.Leave(null);
		Assert.Equal(0, w.Net.OpenPorts);
	}

	[Fact]
	public async Task LeavingWhileLookingUp_StopsTheWork_AndLeavesNothingOpen()
	{
		var w = new World();
		w.Net.Server("198.51.100.1", 3478, (_, _) => null);
		w.Net.Server("198.51.100.2", 3478, (_, _) => null);
		w.HostPunch.StunWithin = TimeSpan.FromSeconds(20);
		var start = w.Host.HostPunchAsync("Sam");
		await Task.Delay(100);
		Assert.True(w.Host.IsActive);
		Assert.Contains("Looking up", w.Host.Status);
		w.Host.Leave("You left the watch party.");
		Assert.Null(await start.WaitAsync(TimeSpan.FromSeconds(3))); // quietly: Leave already said why
		Assert.False(w.Host.IsActive);
		Assert.Null(w.Host.InviteCode);
		await Task.Delay(100);
		Assert.Equal(0, w.Net.OpenPorts);
	}

	[Fact]
	public async Task TurningTheSwitchOff_StopsAnInviteWaitingForAnAnswer_AndAGuestStillPunching_ButNotAPartyThatIsUp()
	{
		var w = new World();
		Assert.Null(await w.Host.HostPunchAsync("Sam"));
		w.Host.DirectLinkTurnedOff();
		Assert.False(w.Host.IsActive);
		Assert.Contains("turned off", w.Host.Status);
		Assert.Equal(0, w.Net.OpenPorts);

		var v = new World();
		await v.Host.HostPunchAsync("Sam");
		Assert.Null(await v.Guest.JoinAsync(v.Host.InviteCode, "Alex")); // the host never gets the answer: the guest keeps trying
		v.Guest.DirectLinkTurnedOff();
		Assert.False(v.Guest.IsActive);
		v.Host.Leave(null);

		var up = new World();
		await up.ExchangeAsync();
		await Until(() => up.Host.Status.Contains("is watching") && up.Guest.Status.Contains("Joined"), up.Host, up.Guest);
		up.Host.DirectLinkTurnedOff();
		up.Guest.DirectLinkTurnedOff();
		Assert.True(up.Host.IsActive && up.Guest.IsActive, $"host: {up.Host.Status} / guest: {up.Guest.Status}"); // a link that is up is left alone
		up.Host.Leave(null);
		up.Guest.Leave(null);
	}

	[Fact]
	public async Task ASwitchOff_WhileTheAddressLookupRuns_StopsIt()
	{
		var w = new World();
		w.Net.Server("198.51.100.1", 3478, (_, _) => null);
		w.Net.Server("198.51.100.2", 3478, (_, _) => null);
		w.HostPunch.StunWithin = TimeSpan.FromSeconds(20);
		var start = w.Host.HostPunchAsync("Sam");
		await Task.Delay(100);
		w.Host.DirectLinkTurnedOff();
		Assert.False(w.Host.IsActive);
		Assert.Null(await start.WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.Equal(0, w.Net.OpenPorts);
	}

	[Fact]
	public async Task TheHostsAddressMoving_WhileTheInviteWaits_EndsItWithAWordAndANextStep()
	{
		var old = PunchedHostLink.MappingEvery;
		PunchedHostLink.MappingEvery = TimeSpan.FromMilliseconds(100);
		try
		{
			var w = new World();
			Assert.Null(await w.Host.HostPunchAsync("Sam"));
			// the NAT's mapping moves: the STUN server now sees another port
			w.Net.Server("198.51.100.1", 3478, (from, data) => StunKit.Success(data[8..20], new IPEndPoint(from.Address, from.Port + 7)));
			await Until(() => !w.Host.IsActive, w.Host);
			Assert.Equal(PunchText.MappingChanged, w.Host.Status);
			Assert.EndsWith("Make a new invite.", w.Host.Status);
		}
		finally
		{
			PunchedHostLink.MappingEvery = old;
		}
	}

	[Fact]
	public async Task AFriendWhoGoesQuiet_EndsTheParty_OnTheOtherSide()
	{
		var w = new World();
		await w.ExchangeAsync();
		await Until(() => w.Host.Status.Contains("is watching") && w.Guest.Status.Contains("Joined"), w.Host, w.Guest);
		w.Net.Cut = true;
		await Until(() => !w.Host.IsActive && !w.Guest.IsActive, w.Host, w.Guest);
		Assert.False(w.Host.IsActive);
		Assert.True(w.Host.Status.Contains("ended"), $"host: {w.Host.Status} / guest: {w.Guest.Status}");
		Assert.True(w.Guest.Status.Contains("ended"), $"host: {w.Host.Status} / guest: {w.Guest.Status}");
	}

	[Fact]
	public async Task OnlyPositionAndPauseCrossTheWire_AndNothingReadable()
	{
		var w = new World();
		var hp = new FakePlayer { Paused = false };
		w.Host.Player = hp;
		w.Guest.Player = new FakePlayer();
		await w.ExchangeAsync();
		await Until(() => w.Host.Status.Contains("is watching"), w.Host, w.Guest);
		for (var i = 0; i < 8; i++)
		{
			w.Host.Tick();
			w.Guest.Tick();
			await Task.Delay(30);
		}

		var everything = string.Concat(w.Net.Snapshot().Where(x => !StunCodec.LooksLikeStun(x.Data)).Select(x => Encoding.Latin1.GetString(x.Data)));
		Assert.DoesNotContain("tmdb", everything);
		Assert.DoesNotContain("state", everything);
		Assert.DoesNotContain("Alex", everything);
		Assert.DoesNotContain("Sam", everything);
	}

	[Fact]
	public async Task AtTheInviteScreen_TheDirectButtons_FollowTheSwitch_AndTheWayOutWorks()
	{
		var w = new World();
		var store = Store();
		var vm = new WatchTogetherViewModel(w.Host, store);
		Assert.True(vm.DirectOn && vm.CanStartDirect);
		await vm.CreateDirectInviteCommand.ExecuteAsync(null);
		Assert.True(vm.HasInvite && vm.AwaitingAnswer && vm.IsActive);
		Assert.False(vm.CanStartDirect); // a party is on: no second one
		Assert.Contains("10 minutes", vm.InviteNote);
		vm.AnswerText = "";
		Assert.False(vm.CanTakeAnswer);
		vm.AnswerText = "garbage";
		Assert.True(vm.CanTakeAnswer);
		vm.TakeAnswerCommand.Execute(null);
		Assert.Equal(PunchText.NotYourAnswer, vm.Notice);
		vm.LeaveCommand.Execute(null);
		Assert.False(vm.IsActive || vm.HasInvite || vm.AwaitingAnswer);
		Assert.Equal("", vm.AnswerText);
		w.HostOn = false;
		Assert.False(vm.CanStartDirect || vm.DirectOn);
		vm.Dispose();
	}

	[Fact]
	public async Task TheFriendsScreen_ShowsTheAnswer_ThenHidesItOnceConnected()
	{
		var w = new World();
		await w.Host.HostPunchAsync("Sam");
		var store = Store();
		var vm = new WatchTogetherViewModel(w.Guest, store) { JoinText = w.Host.InviteCode! };
		await vm.JoinCommand.ExecuteAsync(null);
		await vm.JoinAnywayCommand.ExecuteAsync(null); // the invite isn't signed
		Assert.True(vm.HasAnswer);
		Assert.StartsWith("NXA1-", vm.AnswerCode);
		Assert.True(vm.IsActive);
		Assert.Contains("Connecting", w.Guest.Status);
		Assert.Null(w.Host.TakeAnswer(vm.AnswerCode));
		await Until(() => w.Host.Status.Contains("is watching"), w.Host, w.Guest);
		await Until(() => !vm.HasAnswer, w.Guest);
		Assert.False(vm.HasAnswer);
		vm.LeaveCommand.Execute(null);
		w.Host.Leave(null);
		vm.Dispose();
	}

	private sealed class FakeClock(DateTimeOffset now) : TimeProvider
	{
		private DateTimeOffset _now = now;

		public override DateTimeOffset GetUtcNow() => _now;

		public void Advance(TimeSpan by) => _now += by;
	}
}
