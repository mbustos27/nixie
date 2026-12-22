using FluentFin.Mpv;

namespace FluentFin.Tests.Mpv;

/// <summary>Nixie 1.15 review (Major 3): the main core is not destroyed under the frame reader's read of it.</summary>
[Collection(AloneCollection.Name)] // its close has to start within 150 ms
public sealed class CoreUseGuardTests
{
	[Fact]
	public async Task Closing_WaitsForARunningRead_AndRefusesNewOnes()
	{
		var guard = new CoreUseGuard();
		var inside = new ManualResetEventSlim();
		var letGo = new ManualResetEventSlim();
		var destroyedWhileReading = false;
		var closed = false;
		var read = Task.Run(() => guard.TryUse(() =>
		{
			inside.Set();
			letGo.Wait();
			destroyedWhileReading = closed;
			return "path";
		}, "gone"));
		Assert.True(inside.Wait(5000));
		var close = Task.Run(() =>
		{
			var ok = guard.CloseAndWait(TimeSpan.FromSeconds(10));
			closed = true; // the owner would destroy the handle here
			return ok;
		});
		await Task.Delay(150);
		Assert.False(close.IsCompleted); // the destroy waits for the read
		Assert.Equal("gone", guard.TryUse(() => "late", "gone")); // and a new read is refused at once
		letGo.Set();
		Assert.Equal("path", await read);
		Assert.True(await close);
		Assert.False(destroyedWhileReading);
	}

	[Fact]
	public void AReadThatNeverEnds_DoesNotHangTheClose()
	{
		var guard = new CoreUseGuard();
		var stuck = new ManualResetEventSlim();
		var inside = new ManualResetEventSlim();
		_ = Task.Run(() => guard.TryUse(() => { inside.Set(); stuck.Wait(); return 1; }, 0));
		Assert.True(inside.Wait(5000));
		Assert.False(guard.CloseAndWait(TimeSpan.FromMilliseconds(100)));
		stuck.Set();
	}
}
