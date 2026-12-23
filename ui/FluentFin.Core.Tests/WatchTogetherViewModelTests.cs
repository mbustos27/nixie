using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

[Collection("PortOpeningStatic")] // a created invite asks PortOpening.Current: not while another test has its own
public sealed class WatchTogetherViewModelTests
{
	private static SocialStore Store() => new(Path.Combine(Path.GetTempPath(), $"wt-{Guid.NewGuid():N}.json"), b => b, b => b);

	[Fact]
	public void Start_AsksForARealAddressAndPort_InWords_AndStartsNothing()
	{
		using var session = new WatchTogetherSession(timer: false);
		using var vm = new WatchTogetherViewModel(session, Store()) { Address = "not an address!", Port = "47820" };
		vm.CreateInviteCommand.Execute(null);
		Assert.Contains("address", vm.Notice);
		Assert.False(vm.IsActive);
		vm.Address = "127.0.0.1";
		vm.Port = "80";
		vm.CreateInviteCommand.Execute(null);
		Assert.Equal("Use a port from 1024 to 65535.", vm.Notice);
		Assert.False(vm.IsActive);
	}

	[Fact]
	public void AnInviteIsMade_Shown_AndLeaveClearsItAndTheButtonsComeBack()
	{
		using var session = new WatchTogetherSession(timer: false);
		using var vm = new WatchTogetherViewModel(session, Store()) { Address = "127.0.0.1", Port = "0" };
		vm.Port = "47911";
		vm.CreateInviteCommand.Execute(null);
		Assert.True(vm.IsActive && vm.IsHost && vm.HasInvite && !vm.CanStart);
		Assert.StartsWith("NXW1-", vm.InviteCode);
		Assert.Equal("Waiting for a friend to join…", vm.Status);
		vm.LeaveCommand.Execute(null);
		Assert.True(!vm.IsActive && !vm.HasInvite && vm.CanStart);
		Assert.Equal("You left the watch party.", vm.Status);
	}

	[Fact]
	public async Task APortInUse_IsSaid_AndNothingIsLeftRunning()
	{
		using var blocker = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
		blocker.Start();
		var port = ((System.Net.IPEndPoint)blocker.LocalEndpoint).Port;
		using var session = new WatchTogetherSession(timer: false);
		using var vm = new WatchTogetherViewModel(session, Store()) { Address = "127.0.0.1", Port = port.ToString() };
		vm.CreateInviteCommand.Execute(null);
		Assert.Equal($"Port {port} is in use. Try another one.", vm.Notice);
		Assert.False(vm.IsActive);
		await Task.CompletedTask;
	}

	[Fact]
	public async Task JoiningNonsense_IsRefusedInWords_AndJoinIsOffUntilSomethingIsPasted()
	{
		using var session = new WatchTogetherSession(timer: false);
		using var vm = new WatchTogetherViewModel(session, Store());
		Assert.False(vm.CanJoin);
		vm.JoinText = "hello";
		Assert.True(vm.CanJoin);
		await vm.JoinCommand.ExecuteAsync(null);
		Assert.Contains("isn't a watch invite", vm.Notice);
		Assert.False(vm.IsActive);
	}

	// ---- the 2026-12-21 security review: joining connects to an address of the invite's maker, so an unknown maker is asked about first
	private static async Task<(int Port, Func<bool> Reached)> Listening()
	{
		var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
		listener.Start();
		var reached = false;
		_ = Task.Run(async () =>
		{
			using var client = await listener.AcceptTcpClientAsync();
			reached = true;
			listener.Stop();
		});
		await Task.Yield();
		return (((System.Net.IPEndPoint)listener.LocalEndpoint).Port, () => reached);
	}

	[Fact]
	public async Task AnUnknownHostsInvite_IsAskedAbout_BeforeAnythingConnects()
	{
		var (port, reached) = await Listening();
		using var session = new WatchTogetherSession(timer: false);
		using var stranger = SocialIdentity.Create("Sam");
		using var vm = new WatchTogetherViewModel(session, Store()) { JoinText = WatchInvite.Create("127.0.0.1", port, "Sam", DateTimeOffset.UtcNow).Signed(stranger).ToCode() };
		await vm.JoinCommand.ExecuteAsync(null);
		await vm.JoinCommand.ExecuteAsync(null); // a double click on Join is not the answer
		Assert.True(vm.HasJoinQuestion);
		Assert.Contains("isn't from a friend you added", vm.JoinQuestion);
		Assert.DoesNotContain("Sam", vm.JoinQuestion); // anyone can type a name

		vm.CancelJoinCommand.Execute(null);
		Assert.False(vm.HasJoinQuestion);
		await vm.JoinAnywayCommand.ExecuteAsync(null); // nothing is asked, so there is nothing to answer
		await Task.Delay(100);
		Assert.False(reached());

		await vm.JoinCommand.ExecuteAsync(null);
		vm.JoinText += " "; // another invite: the question goes with the old one
		Assert.False(vm.HasJoinQuestion);
		await vm.JoinCommand.ExecuteAsync(null);
		await vm.JoinAnywayCommand.ExecuteAsync(null);
		Assert.False(vm.HasJoinQuestion);
		Assert.True(reached());
	}

	/// <summary>
	/// 1.23 (the security review's S1, the rest of it): an invite that names a typed address says where this PC connects and who sees its IP address
	/// while it is in the box, so before Join. Every host gets the line, loopback and a home network's too. The relay's room and a direct invite name
	/// no typed address and get none.
	/// </summary>
	[Theory]
	[InlineData("127.0.0.1", "127.0.0.1:47820")]
	[InlineData("192.168.1.20", "192.168.1.20:47820")]
	[InlineData("10.0.0.5", "10.0.0.5:47820")]
	[InlineData("203.0.113.7", "203.0.113.7:47820")]
	[InlineData("host.example", "host.example:47820")]
	[InlineData("::1", "[::1]:47820")]
	public async Task AnInviteThatNamesATypedAddress_SaysWhereItConnects_BeforeJoin(string host, string shown)
	{
		using var session = new WatchTogetherSession(timer: false);
		using var stranger = SocialIdentity.Create("Sam");
		using var vm = new WatchTogetherViewModel(session, Store());
		Assert.False(vm.HasJoinAddress);
		var changed = new List<string?>();
		vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

		vm.JoinText = "  " + WatchInvite.Create(host, 47820, "Sam", DateTimeOffset.UtcNow).Signed(stranger).ToCode() + "\n";
		Assert.True(vm.HasJoinAddress);
		Assert.Contains(nameof(vm.JoinAddress), changed);
		Assert.Contains(nameof(vm.HasJoinAddress), changed);
		// a pasted invite: the name inside it is anyone's to type, so it is not said
		Assert.Equal($"This invite connects directly to {shown}, not through the relay. Whoever made it will see your IP address.", vm.JoinAddress);

		// Join's question about an unknown host does not take the line away, and nothing is dialed with it gone
		await vm.JoinCommand.ExecuteAsync(null);
		Assert.True(vm.HasJoinQuestion);
		Assert.True(vm.HasJoinAddress);
		Assert.False(session.IsActive);
		vm.CancelJoinCommand.Execute(null);
		Assert.True(vm.HasJoinAddress);

		// the kinds Nixie connects by itself name no typed address: no line
		vm.JoinText = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow).ToCode();
		Assert.Equal((false, ""), (vm.HasJoinAddress, vm.JoinAddress));
		vm.JoinText = WatchInvite.CreatePunch(["203.0.113.7:4000"], "Sam", DateTimeOffset.UtcNow).ToCode();
		Assert.Equal((false, ""), (vm.HasJoinAddress, vm.JoinAddress));
		foreach (var text in new[] { "", "   ", "hello", WatchInvite.Prefix + "AAAA" })
		{
			vm.JoinText = text;
			Assert.False(vm.HasJoinAddress, text);
		}

		// an invite that ran out still says what it names: the line is about the address, not about whether Join will work
		vm.JoinText = WatchInvite.Create(host, 47820, "Sam", DateTimeOffset.UtcNow.AddHours(-2)).ToCode();
		Assert.Contains(shown, vm.JoinAddress);
		Assert.Equal(vm.JoinAddress, WatchTogetherViewModel.AddressLine(vm.JoinText, " "));
		Assert.EndsWith("Casey will see your IP address.", WatchTogetherViewModel.AddressLine(vm.JoinText, "Casey"));
	}

	[Fact]
	public async Task AnAddedFriendsSignedInvite_JoinsWithoutAQuestion_AndAnExpiredOneIsJustRefused()
	{
		var (port, reached) = await Listening();
		using var session = new WatchTogetherSession(timer: false);
		using var sam = SocialIdentity.Create("Sam");
		var store = Store();
		Assert.True(store.AddFriend(sam.Me.ToCode()));
		using var vm = new WatchTogetherViewModel(session, store) { JoinText = WatchInvite.Create("127.0.0.1", port, "Sam", DateTimeOffset.UtcNow).Signed(sam).ToCode() };
		await vm.JoinCommand.ExecuteAsync(null);
		Assert.False(vm.HasJoinQuestion);
		Assert.True(reached());

		vm.JoinText = WatchInvite.Create("127.0.0.1", port, "Sam", DateTimeOffset.UtcNow.AddHours(-1)).ToCode();
		await vm.JoinCommand.ExecuteAsync(null);
		Assert.False(vm.HasJoinQuestion);
		Assert.Contains("expired", vm.Notice);
	}
}
