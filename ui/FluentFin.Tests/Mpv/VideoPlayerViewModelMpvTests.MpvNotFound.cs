using FluentFin.Core.Mpv;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// fluentfin-mpv (release 1.0): with mpv's controls and no mpv.exe, the backend's <c>connect</c> answers <c>mpv_not_found</c>
/// (docs/BRIDGE.md section 2) and the page says plainly what to do, instead of "Connecting failed: ... FileNotFoundError".
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	[Fact]
	public async Task NoMpvForMpvsControls_SaysToSwitchControlsOrInstallMpv()
	{
		var movie = new FakeLibrary(_client).AddMovie();
		_backend.ConnectFailure = new BridgeCommandException("connect", "mpv_not_found", "mpv.exe was not found (not set in mpv_ext_path, not on PATH, not installed with WinGet)");
		var vm = CreateViewModelWithControls(use: false);
		vm.LibmpvUnavailable = () => null; // Nixie's controls could be had here: switching to them helps

		await vm.OnNavigatedTo(movie);

		Assert.Equal(MpvNotFoundMessage.Text, vm.MpvMessage);
		Assert.True(vm.MpvMessageIsError);
		Assert.Contains("Switch to Nixie's controls", vm.MpvMessage);
		Assert.DoesNotContain("FluentFin", vm.MpvMessage);
		Assert.Contains("winget install mpv-player.mpv-CI.MSVC", vm.MpvMessage);
		Assert.DoesNotContain("play", _backend.Commands);
	}

	/// <summary>
	/// 1.2.0 (docs/KNOWN-ISSUES.md): Nixie's controls were chosen but cannot be had on this PC, so mpv's were tried,
	/// and there is no mpv either: "switch to Nixie's controls" would be no help (it is the setting already).
	/// </summary>
	[Fact]
	public async Task NoMpvAfterTheFallback_SaysOnlyToInstallMpv()
	{
		var movie = new FakeLibrary(_client).AddMovie();
		_backend.ConnectFailure = new BridgeCommandException("connect", "mpv_not_found", "mpv.exe was not found");
		var vm = CreateViewModelWithControls(use: false, whyNot: "libmpv-2.dll was not found in the app's libmpv folder");

		await vm.OnNavigatedTo(movie);

		Assert.Equal(MpvNotFoundMessage.FellBackText, vm.MpvMessage);
		Assert.DoesNotContain("Switch to", vm.MpvMessage);
		Assert.Contains("winget install mpv-player.mpv-CI.MSVC", vm.MpvMessage);
		Assert.True(vm.MpvMessageIsError);
	}

	/// <summary>
	/// 1.12.3 (the feature review): mpv's controls were chosen (no fallback), there is no mpv, and libmpv can't be loaded on
	/// this PC either: switching to Nixie's controls would be no help, so the page says only to install mpv, as after a
	/// fallback. KNOWN-ISSUES (1.0.0) had it still saying "Switch to".
	/// </summary>
	[Fact]
	public async Task NoMpvForMpvsControls_WhereNixiesCantBeHadEither_SaysOnlyToInstallMpv()
	{
		var movie = new FakeLibrary(_client).AddMovie();
		_backend.ConnectFailure = new BridgeCommandException("connect", "mpv_not_found", "mpv.exe was not found");
		var vm = CreateViewModelWithControls(use: false);
		vm.LibmpvUnavailable = () => "libmpv-2.dll was not found in the app's libmpv folder";

		await vm.OnNavigatedTo(movie);

		Assert.Equal(MpvNotFoundMessage.FellBackText, vm.MpvMessage);
		Assert.DoesNotContain("Switch to", vm.MpvMessage);
		Assert.Contains("winget install mpv-player.mpv-CI.MSVC", vm.MpvMessage);
		Assert.True(vm.MpvMessageIsError);
	}

	/// <summary>1.12.3: libmpv is probed only for the mpv-not-found refusal; another failure keeps its own words, probe or not.</summary>
	[Fact]
	public async Task AnotherFailure_WithLibmpvMissing_KeepsItsOwnWords_AndNeverProbes()
	{
		var movie = new FakeLibrary(_client).AddMovie();
		_backend.ConnectFailure = new BridgeCommandException("connect", "mpv_failed", "mpv could not be started: boom");
		var vm = CreateViewModelWithControls(use: false);
		var probes = 0;
		vm.LibmpvUnavailable = () => { probes++; return "libmpv-2.dll was not found"; };

		await vm.OnNavigatedTo(movie);

		Assert.Equal("Connecting failed: The backend refused 'connect': mpv_failed (mpv could not be started: boom)", vm.MpvMessage);
		Assert.Equal(0, probes);
	}

	[Theory]
	[InlineData("connect", "mpv_failed", "Connecting failed: The backend refused 'connect': mpv_failed (mpv could not be started: boom)")]
	public async Task OtherMpvFailures_KeepTheirOwnText(string command, string code, string expected)
	{
		var movie = new FakeLibrary(_client).AddMovie();
		_backend.ConnectFailure = new BridgeCommandException(command, code, "mpv could not be started: boom");
		var vm = CreateViewModel();

		await vm.OnNavigatedTo(movie);

		Assert.Equal(expected, vm.MpvMessage);
	}

	[Fact]
	public void TheCodeOnlyCountsForConnect()
	{
		Assert.Equal(MpvNotFoundMessage.Text, MpvNotFoundMessage.For(new BridgeCommandException("connect", "mpv_not_found", null)));
		Assert.Equal(MpvNotFoundMessage.FellBackText, MpvNotFoundMessage.For(new BridgeCommandException("connect", "mpv_not_found", null), fellBack: true));
		Assert.Null(MpvNotFoundMessage.For(new BridgeCommandException("connect", "mpv_failed", null), fellBack: true));
		Assert.Null(MpvNotFoundMessage.For(new BridgeCommandException("play", "mpv_not_found", null)));
		Assert.Null(MpvNotFoundMessage.For(new BridgeCommandException("connect", "mpv_failed", null)));
		Assert.Null(MpvNotFoundMessage.For(new InvalidOperationException("mpv_not_found")));
	}
}
