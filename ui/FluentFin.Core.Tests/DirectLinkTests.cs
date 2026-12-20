using System.Net;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, Watch together): the invite code, the line protocol and a real host and guest over loopback
[Collection("DirectLinkStatics")] // the link's time limits are shortened by the hostile tests: not while these run
public sealed class DirectLinkTests
{
	private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow; // was a fixed 2026-12-20 20:00 UTC: the tests that join with the real clock failed once real time passed the invite's 30 minutes (12:30 PM PST that day)

	[Fact]
	public void Invite_RoundTrips_AndCarriesOnlyAddressSecretExpiryAndName()
	{
		var invite = WatchInvite.Create("100.64.0.7", 41234, "Sam", Now);
		var back = WatchInvite.TryParse("  " + invite.ToCode()[..12] + "\n" + invite.ToCode()[12..])!;
		Assert.Equal(("100.64.0.7", 41234, "Sam"), (back.Host, back.Port, back.HostName));
		Assert.Equal(invite.Secret, back.Secret);
		Assert.False(back.IsExpired(Now.AddMinutes(29)));
		Assert.True(back.IsExpired(Now.AddMinutes(30)));
		Assert.True(invite.ToCode().Length < 200);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("NXW1-")]
	[InlineData("NXW1-e30")]
	[InlineData("NXF1-abc")]
	public void Invite_Garbage_IsRefused(string? code) => Assert.Null(WatchInvite.TryParse(code));

	[Theory]
	[InlineData("http://evil.test/x", 41234)]
	[InlineData("host with space", 41234)]
	[InlineData("100.64.0.7", 80)]
	[InlineData("100.64.0.7", 70000)]
	public void Invite_WithAnUnusableAddress_IsRefused(string host, int port)
	{
		var wire = System.Text.Json.JsonSerializer.Serialize(new { h = host, p = port, s = Convert.ToBase64String(new byte[16]), e = Now.ToUnixTimeSeconds(), n = "x" });
		Assert.Null(WatchInvite.TryParse(WatchInvite.Prefix + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(wire)).TrimEnd('=').Replace('+', '-').Replace('/', '_')));
		Assert.False(WatchInvite.ValidHost(host) && port is >= 1024 and <= 65535);
	}

	[Fact]
	public void Wire_ReadsOnlyShortWellFormedLines_AndOnlyPositionPauseSpeedAndTitle()
	{
		Assert.Null(LinkWire.Read(null));
		Assert.Null(LinkWire.Read("not json"));
		Assert.Null(LinkWire.Read("{}"));
		Assert.Null(LinkWire.Read("{\"t\":\"state\",\"pad\":\"" + new string('x', 5000) + "\"}"));
		var state = new LinkState(36_000_000_000, true, 1.0, "tmdb:603", 5);
		var read = LinkWire.Read(LinkWire.State(state))!.Value;
		Assert.Equal("state", read.Type);
		Assert.Equal(state, LinkWire.ReadState(read.Body));
		Assert.Equal(["at", "paused", "pos", "speed", "t", "title"], System.Text.Json.JsonDocument.Parse(LinkWire.State(state)).RootElement.EnumerateObject().Select(p => p.Name).Order());
		Assert.Null(LinkWire.ReadState(LinkWire.Read("{\"t\":\"state\",\"pos\":-1,\"paused\":false,\"speed\":1,\"at\":1}")!.Value.Body));
		Assert.Null(LinkWire.ReadState(LinkWire.Read("{\"t\":\"state\",\"pos\":1,\"paused\":false,\"speed\":99,\"at\":1}")!.Value.Body));
	}

	private static (DirectLinkHost Host, WatchInvite Invite) StartHost(TimeProvider? time = null)
	{
		var invite = WatchInvite.Create("127.0.0.1", 40000, "Sam", Now) with { Port = 0 };
		var host = new DirectLinkHost(invite, "Sam", IPAddress.Loopback, time);
		host.Start();
		return (host, invite with { Port = host.Port });
	}

	[Fact]
	public async Task GuestWithTheSecret_JoinsOnce_StateFlowsBothWays_AndPingsMeasureTheClock()
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var accepted = host.AcceptAsync(cancel.Token);
		using var guest = new DirectLinkGuest();
		var fromHost = new TaskCompletionSource<LinkState>();
		var fromGuest = new TaskCompletionSource<LinkState>();
		var ping = new TaskCompletionSource<PingSample>();
		guest.HostState += s => fromHost.TrySetResult(s);
		guest.Pinged += p => ping.TrySetResult(p);
		host.GuestState += s => fromGuest.TrySetResult(s);

		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
		Assert.Equal(("Sam", "Alex"), (guest.HostName, host.GuestName));

		var hostState = new LinkState(100, false, 1.0, "tmdb:603", 1);
		await host.SendStateAsync(hostState);
		Assert.Equal(hostState, await fromHost.Task.WaitAsync(cancel.Token));
		var guestState = new LinkState(200, true, 1.0, "tmdb:603", 2);
		await guest.SendStateAsync(guestState);
		Assert.Equal(guestState, await fromGuest.Task.WaitAsync(cancel.Token));
		await guest.PingAsync();
		var sample = await ping.Task.WaitAsync(cancel.Token);
		Assert.True(sample.RoundTrip >= TimeSpan.Zero && sample.RoundTrip < TimeSpan.FromSeconds(2));
		Assert.True(sample.Offset.Duration() < TimeSpan.FromSeconds(1)); // one machine: one clock
	}

	[Fact]
	public async Task AWrongSecret_ASecondGuest_AndAnExpiredInvite_AreRefused_WithWordsForTheUser()
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var accepted = host.AcceptAsync(cancel.Token);

		using var wrong = new DirectLinkGuest();
		var refused = await wrong.JoinAsync(invite with { Secret = new byte[16] }, "Eve", null, cancel.Token);
		Assert.Equal("The host didn't let you in. Ask for a new invite.", refused);
		Assert.False(accepted.IsCompleted);

		using var good = new DirectLinkGuest();
		Assert.Null(await good.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);

		using var second = new DirectLinkGuest(); // the secret is spent; no accept loop is waiting any more, so it can't even finish the hello
		var late = await second.JoinAsync(invite, "Mal", null, new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token);
		Assert.NotNull(late);

		using var expired = new DirectLinkGuest();
		Assert.Equal("That invite has expired. Ask for a new one.", await expired.JoinAsync(invite with { ExpiresAt = Now.AddYears(-1) }, "Alex", null, cancel.Token));
	}

	[Fact]
	public async Task NothingListening_SaysSo_InPlainWords()
	{
		var invite = WatchInvite.Create("127.0.0.1", 1, "Sam", DateTimeOffset.UtcNow) with { Port = 1 };
		using var guest = new DirectLinkGuest();
		Assert.Equal("Nixie couldn't reach the host. Check the address, and that your VPN is on.", await guest.JoinAsync(invite, "Alex", null, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
	}
}
