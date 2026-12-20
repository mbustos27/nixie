using System.Net;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Tests.Outside;

namespace FluentFin.Core.Tests.Punch;

// Nixie 1.20 (hole punching): the invite's addresses, the answer code, the list of STUN servers, and the Settings card
public sealed class PunchCodesTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
	private static readonly byte[] Secret = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();

	private static string InviteWith(object candidates, int port = 40000, string host = "203.0.113.10")
	{
		var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["h"] = host, ["p"] = port, ["s"] = Convert.ToBase64String(Secret), ["e"] = Now.AddMinutes(10).ToUnixTimeSeconds(), ["n"] = "Sam", ["c"] = candidates });
		return "NXW1-" + Base64Url.Encode(Encoding.UTF8.GetBytes(json));
	}

	[Fact]
	public void AnInvite_RoundTrips_WithItsAddresses_IPv4AndIPv6()
	{
		var invite = WatchInvite.CreatePunch(["203.0.113.10:41000", "[2001:db8::7]:41000", "192.168.1.10:50000"], "Sam", Now);
		var read = WatchInvite.TryParse(invite.ToCode());
		Assert.NotNull(read);
		Assert.Equal(invite.Candidates, read.Candidates);
		Assert.True(read.IsPunch);
		Assert.Equal("203.0.113.10", read.Host); // the first address is also the plain one, so an older Nixie can read the code
		Assert.Equal(WatchInvite.PunchPlainPort, read.Port); // a placeholder (an older Nixie refuses it at once), never dialed
		Assert.True(invite.ToCode().Length <= WatchInvite.MaxCode);
	}

	[Fact]
	public void EightAddressesOfEveryKind_StillFitOneCode()
	{
		var many = new[] { "[2001:db8:1111:2222:3333:4444:5555:6666]:65535" }.Concat(Enumerable.Range(1, 7).Select(i => $"[2001:db8:{i}:2222:3333:4444:5555:6666]:65535")).ToList();
		using var sam = SocialIdentity.Create("A name of the longest kind, near the limit of the cap!");
		var code = WatchInvite.CreatePunch(many, "A name of the longest kind", Now).Signed(sam).ToCode();
		Assert.True(code.Length <= WatchInvite.MaxCode, $"{code.Length} characters");
		Assert.Equal(8, WatchInvite.TryParse(code)!.Candidates!.Count);
	}

	[Theory]
	[InlineData("127.0.0.1:5000")]
	[InlineData("0.0.0.0:5000")]
	[InlineData("255.255.255.255:5000")]
	[InlineData("224.0.0.251:5000")]
	[InlineData("239.255.255.250:5000")]
	[InlineData("169.254.9.9:5000")]
	[InlineData("240.0.0.1:5000")]
	[InlineData("203.0.113.5:0")]
	[InlineData("203.0.113.5:65536")]
	[InlineData("[::1]:5000")]
	[InlineData("[::]:5000")]
	[InlineData("[fe80::1]:5000")]
	[InlineData("[ff02::1]:5000")]
	[InlineData("[::ffff:127.0.0.1]:5000")]
	[InlineData("not an address")]
	[InlineData("203.0.113.5")]
	[InlineData("http://203.0.113.5:80")]
	[InlineData("")]
	public void AnAddressThatCouldAimThePunchAtSomethingItShouldnt_IsDropped_AndAnInviteWithNothingElseIsNoInvite(string bad)
	{
		Assert.Null(WatchInvite.TryParse(InviteWith(new[] { bad })));
		var mixed = WatchInvite.TryParse(InviteWith(new[] { bad, "203.0.113.10:41000" }));
		Assert.Equal(["203.0.113.10:41000"], mixed!.Candidates);
	}

	[Fact]
	public void MoreThanEightAddresses_AreCutToEight_AndRepeatsAreCountedOnce()
	{
		var twenty = Enumerable.Range(1, 20).Select(i => $"203.0.113.{i}:41000").ToArray();
		Assert.Equal(8, WatchInvite.TryParse(InviteWith(twenty))!.Candidates!.Count);
		Assert.Single(WatchInvite.TryParse(InviteWith(Enumerable.Repeat("203.0.113.10:41000", 20).ToArray()))!.Candidates!);
	}

	[Theory]
	[InlineData("{\"h\":\"203.0.113.10\",\"p\":40000,\"s\":\"AQIDBAUGBwgJCgsMDQ4PEA==\",\"e\":4102444800,\"n\":\"Sam\",\"c\":5}")]
	[InlineData("{\"h\":\"203.0.113.10\",\"p\":40000,\"s\":\"AQIDBAUGBwgJCgsMDQ4PEA==\",\"e\":4102444800,\"n\":\"Sam\",\"c\":\"203.0.113.10:41000\"}")]
	[InlineData("{\"h\":\"203.0.113.10\",\"p\":40000,\"s\":\"AQIDBAUGBwgJCgsMDQ4PEA==\",\"e\":4102444800,\"n\":\"Sam\",\"c\":[5,6]}")]
	[InlineData("{\"h\":\"203.0.113.10\",\"p\":40000,\"s\":\"AQIDBAUGBwgJCgsMDQ4PEA==\",\"e\":4102444800,\"n\":\"Sam\",\"c\":[null]}")]
	[InlineData("{\"h\":\"203.0.113.10\",\"p\":40000,\"s\":\"AQIDBAUGBwgJCgsMDQ4PEA==\",\"e\":4102444800,\"n\":\"Sam\",\"c\":{}}")]
	[InlineData("{\"h\":\"203.0.113.10\",\"p\":40000,\"s\":\"AQIDBAUGBwgJCgsMDQ4PEA==\",\"e\":4102444800,\"n\":\"Sam\",\"c\":[]}")]
	public void ACandidateListOfTheWrongShape_IsNoInviteAndNeverThrows(string json)
	{
		Assert.Null(WatchInvite.TryParse("NXW1-" + Base64Url.Encode(Encoding.UTF8.GetBytes(json))));
	}

	[Fact]
	public void AnOldInvite_WithNoAddresses_StillReadsAsTheOldKind()
	{
		var old = WatchInvite.Create("100.64.0.7", 41234, "Sam", Now);
		var read = WatchInvite.TryParse(old.ToCode());
		Assert.NotNull(read);
		Assert.False(read.IsPunch);
		Assert.Null(read.Candidates);
	}

	// ---- the answer ----

	[Fact]
	public void AnAnswer_RoundTrips_AndNeedsTheInvitesSecret()
	{
		var answer = PunchAnswer.Create(["203.0.113.20:42000", "[2001:db8::9]:42000"], "Alex");
		var code = answer.ToCode(Secret);
		var read = PunchAnswer.TryParse(code, Secret);
		Assert.NotNull(read);
		Assert.Equal(answer.Nonce, read.Nonce);
		Assert.Equal(answer.Candidates, read.Candidates);
		Assert.Equal("Alex", read.Name);
		Assert.Null(PunchAnswer.TryParse(code, [.. Secret.Reverse()])); // another invite's secret
		Assert.True(code.Length <= PunchAnswer.MaxCode);
	}

	[Fact]
	public void TheAnswersAddresses_GetTheSameChecksAsTheInvites()
	{
		var answer = new PunchAnswer(new byte[16], ["127.0.0.1:5000", "0.0.0.0:1", "203.0.113.20:42000"], "Alex");
		var read = PunchAnswer.TryParse(answer.ToCode(Secret), Secret);
		Assert.Equal(["203.0.113.20:42000"], read!.Candidates); // the MAC held, and the loopback one was still dropped on reading
	}

	[Theory]
	[InlineData("")]
	[InlineData("NXA1-")]
	[InlineData("NXA1-!!!")]
	[InlineData("NXW1-abc")]
	public void NotAnAnswer_IsNull(string text)
	{
		Assert.Null(PunchAnswer.TryParse(text, Secret));
		Assert.Null(PunchAnswer.TryParse(null, Secret));
	}

	[Fact]
	public void AnOversizedAnswer_IsRefused_BeforeItIsRead()
	{
		Assert.Null(PunchAnswer.TryParse("NXA1-" + new string('A', 2000), Secret));
	}

	// ---- STUN servers ----

	[Fact]
	public void TheDefaultList_IsGoogleAndCloudflare()
	{
		var (good, skipped) = StunServers.Parse(StunServers.Default);
		Assert.Equal([("stun.l.google.com", 19302), ("stun.cloudflare.com", 3478)], good);
		Assert.Empty(skipped);
		Assert.Equal(StunServers.Default, new MemoryStore().ReadSetting(SettingKeys.StunServers));
	}

	[Theory]
	[InlineData("stun.example.org", "stun.example.org", 3478)]
	[InlineData("stun.example.org:3479", "stun.example.org", 3479)]
	[InlineData("stun:stun.example.org:3479", "stun.example.org", 3479)]
	[InlineData("198.51.100.4:3478", "198.51.100.4", 3478)]
	[InlineData("[2001:db8::4]:3478", "2001:db8::4", 3478)]
	[InlineData("[2001:db8::4]", "2001:db8::4", 3478)]
	[InlineData("  stun.example.org  ", "stun.example.org", 3478)]
	public void AServerLine_IsRead(string line, string host, int port)
	{
		Assert.Equal([(host, port)], StunServers.Parse(line).Good);
	}

	[Theory]
	[InlineData("localhost:3478")] // no dot: not a public name
	[InlineData("127.0.0.1:3478")]
	[InlineData("0.0.0.0")]
	[InlineData("stun.example.org:0")]
	[InlineData("stun.example.org:70000")]
	[InlineData("stun.example.org:abc")]
	[InlineData("http://stun.example.org")]
	[InlineData("stun.exa mple.org")]
	[InlineData("stun.example.org/path")]
	[InlineData("[2001:db8::4")]
	public void AServerLineThatIsntOne_IsLeftOut_AndSaidSo(string line)
	{
		var (good, skipped) = StunServers.Parse(line + "\nstun.cloudflare.com");
		Assert.Equal([("stun.cloudflare.com", 3478)], good);
		Assert.Single(skipped);
	}

	[Fact]
	public void AtMostFourServers_AndRepeatsAreOneServer()
	{
		var (good, skipped) = StunServers.Parse(string.Join('\n', Enumerable.Range(1, 9).Select(i => $"s{i}.example.org")));
		Assert.Equal(StunServers.Max, good.Count);
		Assert.Equal(5, skipped.Count);
		Assert.Single(StunServers.Parse("a.example.org\na.example.org:3478\nA.example.org").Good.Where(g => g.Host == "a.example.org"));
	}

	[Fact]
	public void AHugeList_OrNull_NeverThrows()
	{
		StunServers.Parse(new string('x', 40_000));
		StunServers.Parse(string.Join('\n', Enumerable.Range(0, 3_000).Select(i => "bad line " + i)));
		Assert.Empty(StunServers.Parse(null).Good);
	}

	// ---- the Settings card ----

	private static (DirectLinkSettingsViewModel Vm, MemoryStore Store, FakeInternet Net, WatchTogetherSession Session) Card(NatMode a = NatMode.PortRestricted)
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		net.Stun("198.51.100.2");
		var nat = net.Nat("203.0.113.10", a);
		var store = new MemoryStore();
		var service = PunchService.FromSettings(store);
		service.PortFactory = nat.Open;
		service.StunWithin = TimeSpan.FromSeconds(1);
		store.SaveSetting(SettingKeys.StunServers, "198.51.100.1:3478\n198.51.100.2:3478");
		var session = new WatchTogetherSession(timer: false) { Punch = service };
		return (new DirectLinkSettingsViewModel(store, service, session), store, net, session);
	}

	[Fact]
	public void ANewInstall_HasItOff_WithTheDefaultServers_AndNothingContacted()
	{
		var store = new MemoryStore();
		var vm = new DirectLinkSettingsViewModel(store, PunchService.FromSettings(store));
		Assert.False(vm.Enabled);
		Assert.Equal(StunServers.Default, vm.Servers);
		Assert.Equal("", vm.ServersNote);
		Assert.False(vm.TestCommand.CanExecute(null)); // nothing to press while it is off
		Assert.Contains("sees your IP", DirectLinkSettingsViewModel.PrivacyLine);
		Assert.Equal(DirectLinkSettingsViewModel.PrivacyLine, vm.PrivacyLineText);
	}

	[Fact]
	public async Task TestMyConnection_SaysInPlainWords_WhatItFound()
	{
		var (vm, _, net, _) = Card();
		vm.Enabled = true;
		Assert.True(vm.TestCommand.CanExecute(null));
		await vm.TestCommand.ExecuteAsync(null);
		Assert.Equal(NatCheck.EasyText, vm.Result);
		Assert.True(vm.HasResult);
		Assert.False(vm.Testing);
		Assert.True(vm.TestCommand.CanExecute(null));
		Assert.Equal(0, net.OpenPorts); // the test's socket is closed
	}

	[Fact]
	public async Task TheTest_CannotBeStartedTwice_AndTurningTheSwitchOffStopsItAndClearsTheResult()
	{
		var (vm, _, net, _) = Card();
		net.Server("198.51.100.1", 3478, (_, _) => null);
		net.Server("198.51.100.2", 3478, (_, _) => null);
		vm.Enabled = true;
		var run = vm.TestCommand.ExecuteAsync(null);
		await Task.Delay(100);
		Assert.True(vm.Testing);
		Assert.False(vm.TestCommand.CanExecute(null));
		Assert.Equal("Testing…", vm.Result);
		vm.Enabled = false;
		await run.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.False(vm.Testing);
		Assert.Equal("", vm.Result); // not a result of a test that was cancelled
		Assert.False(vm.TestCommand.CanExecute(null));
		Assert.Equal(0, net.OpenPorts);
	}

	[Fact]
	public async Task TurningItOff_EndsADirectInviteThatWasStillWaiting()
	{
		var (vm, _, _, session) = Card();
		vm.Enabled = true;
		Assert.Null(await session.HostPunchAsync("Sam"));
		Assert.True(session.IsActive);
		vm.Enabled = false;
		Assert.False(session.IsActive);
	}

	[Fact]
	public void TheServerList_IsKeptEdited_AnImpossibleOneSaysWhy_AndDefaultsBringItBack()
	{
		var store = new MemoryStore();
		var vm = new DirectLinkSettingsViewModel(store, PunchService.FromSettings(store));
		vm.Servers = "stun.example.org\r\nlocalhost\r\n";
		Assert.Equal("stun.example.org\nlocalhost", vm.Servers);
		Assert.Contains("Left out: localhost", vm.ServersNote);
		vm.Servers = "";
		Assert.Contains("No STUN server is set", vm.ServersNote);
		vm.RestoreDefaultsCommand.Execute(null);
		Assert.Equal(StunServers.Default, vm.Servers);
		Assert.Equal("", vm.ServersNote);
	}

	[Fact]
	public void ThePrivacyLine_AndTheTestResults_NeverSendAnAdminToTheServersDashboard()
	{
		var words = new[] { DirectLinkSettingsViewModel.PrivacyLine, NatCheck.EasyText, NatCheck.HardText, NatCheck.HardWithV6Text, NatCheck.SharedText, NatCheck.BlockedText, NatCheck.OneServerText,
			NatCheck.OfflineText, PunchText.Failed, PunchText.NoServers, PunchText.NeedsDirectLink, PunchText.NotYourAnswer, PunchText.MappingChanged, PunchText.SameNetworkOnly };
		foreach (var w in words)
		{
			Assert.DoesNotContain("dashboard", w, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("your server", w, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("administrator", w, StringComparison.OrdinalIgnoreCase);
		}
	}
}
