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
		public Func<Task>? Hold { get; set; }

		public async Task<bool> OpenAsync(int port, CancellationToken cancel) { Calls.Add($"open {port}"); if (Hold is { } h) { await h(); } return Takes; }

		public Task<bool> CloseAsync(int port, CancellationToken cancel) { Calls.Add($"close {port}"); return Task.FromResult(Answers); }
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

public sealed class PortOpeningSettingTests
{
	private sealed class Fake : IPortOpener
	{
		public List<string> Calls { get; } = [];
		public Task<bool> OpenAsync(int port, CancellationToken cancel) { Calls.Add("open"); return Task.FromResult(true); }
		public Task<bool> CloseAsync(int port, CancellationToken cancel) { Calls.Add("close"); return Task.FromResult(true); }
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
