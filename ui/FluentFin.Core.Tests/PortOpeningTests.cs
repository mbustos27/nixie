using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, Watch together, Beta): the optional router port: off by default, closed on every way out, cleaned up on the next start
public sealed class PortOpeningTests : IDisposable
{
	private readonly string _file = Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");

	private sealed class FakeOpener : IPortOpener
	{
		public List<string> Calls { get; } = [];
		public bool Takes { get; set; } = true;
		public bool Answers { get; set; } = true;
		public int? Gives { get; set; }
		public Func<Task>? Hold { get; set; }

		public async Task<int?> OpenAsync(int port, int outside, CancellationToken cancel) { Calls.Add(Name("open", port, outside)); if (Hold is { } h) { await h(); } return Takes ? Gives ?? outside : null; }

		public Task<bool> CloseAsync(int port, int outside, CancellationToken cancel) { Calls.Add(Name("close", port, outside)); return Task.FromResult(Answers); }

		private static string Name(string what, int port, int outside) => port == outside ? $"{what} {port}" : $"{what} {port} as {outside}";
	}

	public void Dispose() => File.Delete(_file);

	[Fact]
	public async Task WithTheSettingOff_TheRouterIsNeverAsked()
	{
		var fake = new FakeOpener();
		var opening = new PortOpening(fake, _file, () => false);
		Assert.Null(await opening.OpenAsync(47820));
		Assert.Empty(fake.Calls);
		Assert.False(File.Exists(_file));
	}

	[Fact]
	public async Task OnOpens_LeavesANote_AndCloseRemovesBoth_AndCloseTwiceIsSafe()
	{
		var fake = new FakeOpener();
		var opening = new PortOpening(fake, _file, () => true);
		Assert.True(await opening.OpenAsync(47820));
		Assert.True(File.Exists(_file));
		Assert.Equal(47820, opening.OpenPort);
		opening.Close();
		opening.Close();
		Assert.Equal(["open 47820", "close 47820"], fake.Calls);
		Assert.False(File.Exists(_file));
		Assert.Null(opening.OpenPort);
	}

	/// <summary>1.21.1: NAT-PMP may give another port than the one asked for (RFC 6886, 3.3).</summary>
	[Fact]
	public async Task ARouterThatGivesAnotherPort_IsRemembered_AskedAgainForIt_AndClosedByIt_AlsoAfterACrash()
	{
		var fake = new FakeOpener { Gives = 50123 };
		var opening = new PortOpening(fake, _file, () => true, TimeSpan.FromMilliseconds(100));
		Assert.True(await opening.OpenAsync(47820));
		Assert.Equal((50123, 47999), (opening.OutsideOf(47820), opening.OutsideOf(47999)));
		var next = new FakeOpener();
		var note = _file + ".crash";
		File.Copy(_file, note);
		await new PortOpening(next, note, () => false).CleanUpAsync();
		Assert.Equal(["close 47820 as 50123"], next.Calls);
		for (var i = 0; i < 100 && fake.Calls.Count < 2; i++) { await Task.Delay(20); }
		opening.Close();
		Assert.Equal(["open 47820", "open 47820 as 50123"], fake.Calls.Take(2));
		Assert.Equal("close 47820 as 50123", fake.Calls[^1]);
		Assert.Equal(47820, opening.OutsideOf(47820));
		Assert.False(File.Exists(_file));
	}

	[Fact]
	public async Task ARouterThatSaysNo_IsFalse_AndLeavesNoNote()
	{
		var opening = new PortOpening(new FakeOpener { Takes = false }, _file, () => true);
		Assert.False(await opening.OpenAsync(47820));
		Assert.False(File.Exists(_file));
	}

	[Fact]
	public async Task ACrash_LeavesTheNote_AndTheNextStartRemovesTheMapping_EvenWithTheSettingOff()
	{
		File.WriteAllText(_file, "{\"Port\":47820}");
		var fake = new FakeOpener();
		await new PortOpening(fake, _file, () => false).CleanUpAsync();
		Assert.Equal(["close 47820"], fake.Calls);
		Assert.False(File.Exists(_file));
	}

	[Fact]
	public async Task AnUnansweredRouterAtStart_KeepsTheNoteForTheNextStart_AndAJunkNoteIsDropped()
	{
		File.WriteAllText(_file, "{\"Port\":47820}");
		await new PortOpening(new FakeOpener { Answers = false }, _file, () => false).CleanUpAsync();
		Assert.True(File.Exists(_file));
		File.WriteAllText(_file, "not json");
		await new PortOpening(new FakeOpener(), _file, () => false).CleanUpAsync();
		Assert.True(File.Exists(_file)); // a note nobody can read never throws, and is kept
	}

	[Fact]
	public async Task TheSwitchTurnedOffWhileTheRouterIsAsked_ClosesTheMappingAfterwards()
	{
		var on = true;
		var fake = new FakeOpener { Hold = () => { on = false; return Task.CompletedTask; } };
		var opening = new PortOpening(fake, _file, () => on);
		Assert.Null(await opening.OpenAsync(47820));
		Assert.Equal(["open 47820", "close 47820"], fake.Calls);
		Assert.Null(opening.OpenPort);
		Assert.False(File.Exists(_file));
	}
}

[Collection("PortOpeningStatic")] // PortOpening.Current is one static: these two never run side by side
public sealed class PortOpeningSettingTests
{
	private sealed class Fake : IPortOpener
	{
		private readonly System.Collections.Concurrent.ConcurrentQueue<string> _calls = new();
		public IReadOnlyList<string> Calls => [.. _calls];
		public Task<int?> OpenAsync(int port, int outside, CancellationToken cancel) { _calls.Enqueue("open"); return Task.FromResult<int?>(outside); }
		public Task<bool> CloseAsync(int port, int outside, CancellationToken cancel) { _calls.Enqueue("close"); return Task.FromResult(true); }
	}

	[Fact]
	public async Task TheSettingIsOffByDefault_AndTurningItOffClosesAnOpenPort()
	{
		Assert.False(FluentFin.Core.Settings.SettingKeys.OpenRouterPort.Default.Value);
		var file = Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");
		var fake = new Fake();
		var on = true;
		var opening = new PortOpening(fake, file, () => on);
		PortOpening.Current = opening;
		try
		{
			await opening.OpenAsync(47820);
			var settings = new Moq.Mock<FluentFin.Core.Settings.ISettings>();
			settings.SetupProperty(x => x.OpenRouterPort, true);
			var vm = new FluentFin.Core.ViewModels.SettingsViewModel(settings.Object, Moq.Mock.Of<FluentFin.Core.Mpv.IMpvBackend>(), Moq.Mock.Of<FluentFin.Core.Contracts.Services.IJellyfinClient>(), null!);
			vm.OpenRouterPort = false;
			// closed off the switch's thread; and its note of the open port is gone, the last thing the close does (1.23.2: the row
			// deleted the file itself while the close still was, and one of the two was refused)
			for (var i = 0; i < 500 && (fake.Calls.Count < 2 || File.Exists(file)); i++) { await Task.Delay(20); }
			Assert.False(File.Exists(file));
			Assert.Equal(["open", "close"], fake.Calls);
			Assert.False(settings.Object.OpenRouterPort);
		}
		finally
		{
			PortOpening.Current = null;
			File.Delete(file);
		}
	}
}

[Collection("PortOpeningStatic")]
public sealed class PortOpeningPartyTests
{
	private sealed class Another : IPortOpener
	{
		public Task<int?> OpenAsync(int port, int outside, CancellationToken cancel) => Task.FromResult<int?>(50123);
		public Task<bool> CloseAsync(int port, int outside, CancellationToken cancel) => Task.FromResult(true);
	}

	[Theory]
	[InlineData("203.0.113.9", true)]
	[InlineData("127.0.0.1", false)] // this PC's own, as a LAN, VPN or Tailscale one is: nothing listens on the router's port there
	public async Task ARouterThatGivesAnotherPort_IsNamedInTheInvite_UnlessTheAddressIsThisPcs(string address, bool named)
	{
		var file = Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");
		var social = Path.Combine(Path.GetTempPath(), $"wt-{Guid.NewGuid():N}.json");
		PortOpening.Current = new PortOpening(new Another(), file, () => true);
		try
		{
			using var session = new WatchTogetherSession(timer: false);
			var store = new SocialStore(social, b => b, b => b);
			using var vm = new WatchTogetherViewModel(session, store);
			session.Host(address, 0, "Sam", System.Net.IPAddress.Loopback);
			vm.Address = named ? "127.0.0.1" : "203.0.113.9"; // changed in the box since: the invite's own counts
			var before = WatchInvite.TryParse(vm.InviteCode)!;
			await vm.OpenRouterPortAsync(before.Port);
			var now = WatchInvite.TryParse(vm.InviteCode)!;
			Assert.Equal(named ? 50123 : before.Port, now.Port);
			Assert.Equal(before.Secret, now.Secret); // the invite already sent still works at home
			Assert.StartsWith($"The router opened port 50123 instead of {before.Port}. The invite {(named ? "now names it" : "stays as it is")}", vm.Notice);
			if (named)
			{
				Assert.Equal(store.Identity("Sam").Me.Id, now.Signer()!.Id);
			}

			using var guest = new WatchTogetherSession(timer: false);
			Assert.Null(await guest.JoinAsync((now with { Port = before.Port }).ToCode(), "Alex", hostOverride: "127.0.0.1"));
		}
		finally
		{
			PortOpening.Current.Close();
			PortOpening.Current = null;
			File.Delete(file);
			File.Delete(social);
		}
	}

	private sealed class Slow : IPortOpener
	{
		private readonly System.Collections.Concurrent.ConcurrentQueue<string> _calls = new();
		public IReadOnlyList<string> Calls => [.. _calls];
		public TaskCompletionSource Gate { get; } = new();
		public async Task<int?> OpenAsync(int port, int outside, CancellationToken cancel) { _calls.Enqueue("open"); await Gate.Task; return outside; }
		public Task<bool> CloseAsync(int port, int outside, CancellationToken cancel) { _calls.Enqueue("close"); return Task.FromResult(true); }
	}

	[Fact]
	public async Task APartyThatEndsWhileTheRouterIsBeingAsked_DoesNotLeaveThePortOpen()
	{
		var file = Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");
		var slow = new Slow();
		PortOpening.Current = new PortOpening(slow, file, () => true);
		try
		{
			using var session = new WatchTogetherSession(timer: false);
			using var vm = new WatchTogetherViewModel(session, new SocialStore(Path.Combine(Path.GetTempPath(), $"wt-{Guid.NewGuid():N}.json"), b => b, b => b));
			session.Host("127.0.0.1", 0, "Sam", System.Net.IPAddress.Loopback);
			var asking = vm.OpenRouterPortAsync(47820);
			session.Leave(null);          // the party is over before the router answered
			slow.Gate.SetResult();
			await asking;
			for (var i = 0; i < 100 && !slow.Calls.Contains("close"); i++) { await Task.Delay(20); }
			Assert.Equal(["open", "close"], slow.Calls);
			Assert.Null(PortOpening.Current.OpenPort);
		}
		finally
		{
			PortOpening.Current = null;
			File.Delete(file);
		}
	}
}
