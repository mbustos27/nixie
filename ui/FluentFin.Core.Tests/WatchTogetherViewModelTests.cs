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
}
