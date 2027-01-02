using System.Diagnostics;
using FluentFin.Core.Settings;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// play start (124, review m1): Play pressed in Home's first second, while libmpv is still being probed on the thread pool. The
/// player page asks whether Nixie's controls can be had, the same answer, and asked on the UI thread it blocked there until the
/// probe was done. The page waits for the probe first, without blocking, and chooses after.
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	[Fact]
	public async Task APlayWhileHomeStillProbesLibmpv_WaitsForTheProbeWithoutBlocking_ThenChoosesAndPlays()
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		_settings.SetupGet(x => x.MpvPlayerControls).Returns(MpvPlayerControls.FluentFin);
		var vm = CreateViewModel();
		var probe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var asked = 0;
		var askedTooEarly = false;
		vm.LibmpvProbe = () => probe.Task; // a cold disk: about a second
		vm.LibmpvUnavailable = () =>
		{
			asked++;
			askedTooEarly |= !probe.Task.IsCompleted; // the real one blocks its caller until the probe is in
			return "libmpv-2.dll was not found";
		};

		var clock = Stopwatch.StartNew();
		var opened = vm.OnNavigatedTo(movie); // the UI thread's call
		var back = clock.ElapsedMilliseconds;
		await Task.Delay(200);

		Assert.True(back < 500, $"opening the page kept its caller for {back} ms");
		Assert.False(opened.IsCompleted);
		Assert.Equal(0, asked);
		Assert.DoesNotContain("play", _backend.Commands);

		probe.SetResult();
		await opened.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.False(askedTooEarly);
		Assert.True(asked >= 1);
		Assert.False(vm.UsesFluentFinControls);
		Assert.Contains("mpv's controls are used", vm.MpvNotice);
		Assert.Contains("play", _backend.Commands);
	}

	// 1.26.1: a run's first page and first controls kept the window from answering for 250 to 325 ms after Play, in one go
	[Theory]
	[InlineData(false)]
	[InlineData(true)] // Back in between: nothing more is made or sent
	public async Task TheFirstControls_AreMadeOnATurnOfTheirOwn_AfterThePageIsUp(bool left)
	{
		var movie = Movie();
		_client.Setup(x => x.GetItem(movie.Id!.Value)).ReturnsAsync(movie);
		var vm = CreateViewModel();
		var turn = new TaskCompletionSource();
		vm.FluentFinControlsChoice = () => (true, null);
		vm.ControlsTurn = () => turn.Task;

		var opened = vm.OnNavigatedTo(movie);
		Assert.False(opened.IsCompleted);
		Assert.True(vm.IsMpvStartScreenVisible); // the page says it is starting
		Assert.Null(vm.MpvControls);
		if (left)
		{
			await vm.OnNavigatedFrom();
		}

		turn.SetResult();
		await opened.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(left, vm.MpvControls is null);
		Assert.Equal(!left, _backend.Commands.Contains("play"));
	}
}
