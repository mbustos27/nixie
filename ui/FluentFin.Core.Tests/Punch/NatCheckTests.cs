using System.Net;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

// Nixie 1.20 (hole punching): "Test my connection" names the kind of network in plain words
public sealed class NatCheckTests
{
	private static PunchService Service(FakeInternet net, FakeNat nat, string servers = "198.51.100.1:3478\n198.51.100.2:3478") =>
		new(() => true, () => servers) { PortFactory = nat.Open, StunWithin = TimeSpan.FromMilliseconds(600) };

	private static FakeInternet Net(params string[] stuns)
	{
		var net = new FakeInternet();
		foreach (var s in stuns)
		{
			net.Stun(s);
		}

		return net;
	}

	[Fact]
	public async Task TheSameAddressAndPort_FromBothServers_IsEasy()
	{
		var net = Net("198.51.100.1", "198.51.100.2");
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted)), CancellationToken.None);
		Assert.Equal(NatKind.Easy, r.Kind);
		Assert.Equal(NatCheck.EasyText, r.Text);
		Assert.Equal(IPAddress.Parse("203.0.113.10"), r.Public!.Address);
		Assert.Equal(0, net.OpenPorts);
	}

	[Fact]
	public async Task ADifferentPortForEachServer_IsHard_AndSaysToUseTheServersWatchTogether()
	{
		var net = Net("198.51.100.1", "198.51.100.2");
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.Symmetric)), CancellationToken.None);
		Assert.Equal(NatKind.Hard, r.Kind);
		Assert.Equal(NatCheck.HardText, r.Text);
		Assert.Contains("Watch together", r.Text);
	}

	[Fact]
	public async Task AHardNat_WithIPv6_SaysAFriendWithIPv6CanStillConnect()
	{
		var net = Net("198.51.100.1", "198.51.100.2", "2001:db8:ff::1");
		var nat = net.Nat("203.0.113.10", NatMode.Symmetric, "2001:db8:a::10");
		var r = await NatCheck.RunAsync(Service(net, nat, "198.51.100.1:3478\n198.51.100.2:3478\n[2001:db8:ff::1]:3478"), CancellationToken.None);
		Assert.Equal(NatKind.Hard, r.Kind);
		Assert.True(r.IPv6);
		Assert.Equal(NatCheck.HardWithV6Text, r.Text);
	}

	[Fact]
	public async Task NoAnswerAtAll_IsBlocked()
	{
		var net = new FakeInternet();
		net.Server("198.51.100.1", 3478, (_, _) => null);
		net.Server("198.51.100.2", 3478, (_, _) => null);
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted)), CancellationToken.None);
		Assert.Equal(NatKind.Blocked, r.Kind);
		Assert.Equal(NatCheck.BlockedText, r.Text);
	}

	[Fact]
	public async Task ServersThatSendGarbage_CountAsNoAnswer_NotAsAResult()
	{
		var net = new FakeInternet();
		net.Server("198.51.100.1", 3478, (_, _) => new byte[40]);
		net.Server("198.51.100.2", 3478, (_, data) => StunKit.Success(data[8..20], IPEndPoint.Parse("127.0.0.1:9")));
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted)), CancellationToken.None);
		Assert.Equal(NatKind.Blocked, r.Kind);
	}

	[Fact]
	public async Task OnlyOneServerAnswering_IsSaidSo_NotGuessed()
	{
		var net = Net("198.51.100.1");
		net.Server("198.51.100.2", 3478, (_, _) => null);
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted)), CancellationToken.None);
		Assert.Equal(NatKind.OneServer, r.Kind);
		Assert.Equal(NatCheck.OneServerText, r.Text);
	}

	[Fact]
	public async Task APrivateOrSharedAddress_AsThePublicOne_IsACarrierOrVpn()
	{
		var net = Net("198.51.100.1", "198.51.100.2");
		var r = await NatCheck.RunAsync(Service(net, net.Nat("100.72.5.5", NatMode.PortRestricted)), CancellationToken.None);
		Assert.Equal(NatKind.Shared, r.Kind);
		Assert.Contains("VPN", r.Text);
	}

	[Fact]
	public async Task NoServerSet_SaysToAddOne_AndOpensNoSocket()
	{
		var net = new FakeInternet();
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted), ""), CancellationToken.None);
		Assert.Equal(NatKind.NoServers, r.Kind);
		Assert.Equal(PunchText.NoServers, r.Text);
		Assert.Empty(net.Snapshot());
	}

	[Fact]
	public async Task ANameThatCannotBeLookedUp_SaysThisPcMayBeOffline_NotThatTheNetworkBlocksIt()
	{
		var net = new FakeInternet();
		var r = await NatCheck.RunAsync(Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted), "no-such-stun-server.invalid:3478"), CancellationToken.None);
		Assert.Equal(NatKind.Offline, r.Kind);
		Assert.Equal(NatCheck.OfflineText, r.Text);
	}

	[Fact]
	public async Task ACancelledTest_ReturnsAtOnce_AndReleasesTheSocket()
	{
		var net = new FakeInternet();
		net.Server("198.51.100.1", 3478, (_, _) => null);
		net.Server("198.51.100.2", 3478, (_, _) => null);
		var service = Service(net, net.Nat("203.0.113.10", NatMode.PortRestricted));
		service.StunWithin = TimeSpan.FromSeconds(30);
		using var cts = new CancellationTokenSource();
		var run = NatCheck.RunAsync(service, cts.Token);
		await Task.Delay(150);
		cts.Cancel();
		await run.WaitAsync(TimeSpan.FromSeconds(3));
		Assert.Equal(0, net.OpenPorts);
	}

	[Fact]
	public async Task EveryResultLine_IsOneSentenceOrTwo_WithAWayForward()
	{
		await Task.CompletedTask;
		foreach (var line in new[] { NatCheck.HardText, NatCheck.HardWithV6Text, NatCheck.SharedText, NatCheck.BlockedText, NatCheck.OfflineText, PunchText.Failed, PunchText.NoServers, PunchText.NeedsDirectLink, PunchText.NotYourAnswer, PunchText.MappingChanged })
		{
			Assert.True(line.Length < 260, line);
			Assert.True(line.Contains("Watch together") || line.Contains("Settings") || line.Contains("test again") || line.Contains("Ask your friend") || line.Contains("Make a new invite"), line);
		}
	}
}
