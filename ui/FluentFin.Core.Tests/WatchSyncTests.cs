using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, Watch together): the sync engine, with every time passed in (a fake clock)
public sealed class WatchSyncTests
{
	private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

	private static ClockOffset Clock(double offsetSeconds)
	{
		var clock = new ClockOffset();
		clock.Add(new PingSample(S(0), S(0.04), S(0.02 + offsetSeconds)));
		return clock;
	}

	[Fact]
	public void Offset_UsesTheLowestRoundTrip()
	{
		var clock = new ClockOffset();
		clock.Add(new PingSample(S(0), S(1.0), S(5.9))); // slow and lopsided: offset 5.4
		clock.Add(new PingSample(S(10), S(10.02), S(15.01))); // fast: offset 5.0
		clock.Add(new PingSample(S(20), S(20.5), S(25.4)));
		Assert.Equal(5.0, clock.Offset.TotalSeconds, 3);
		clock.Add(new PingSample(S(30), S(29), S(0))); // a negative round trip is nonsense: dropped
		Assert.Equal(5.0, clock.Offset.TotalSeconds, 3);
		Assert.Equal(S(100), clock.ToLocal(clock.ToRemote(S(100))));
	}

	[Fact]
	public void Offset_KeepsOnlyTheLastFew()
	{
		var clock = new ClockOffset();
		clock.Add(new PingSample(S(0), S(0.001), S(100)));
		for (var i = 1; i <= ClockOffset.Keep; i++)
		{
			clock.Add(new PingSample(S(i * 10), S(i * 10 + 0.2), S(i * 10 + 0.1 + 1)));
		}

		Assert.Equal(1.0, clock.Offset.TotalSeconds, 3); // the first, best sample has aged out
	}

	[Fact]
	public void InSync_DoesNothing_AndASmallDriftIsNudgedBothWays()
	{
		var sync = new WatchSync();
		var clock = Clock(0);
		var host = new HostState(S(100), S(0), false);
		Assert.Equal(SyncKind.None, sync.Next(host, clock, S(110.05), false, S(10)).Kind); // 50 ms ahead: inside the dead zone
		var ahead = sync.Next(host, clock, S(110.4), false, S(10.0));
		Assert.Equal(SyncKind.Nudge, ahead.Kind);
		Assert.InRange(ahead.Speed, 0.95, 0.99);
		var behind = sync.Next(host, clock, S(109.6), false, S(10.0));
		Assert.InRange(behind.Speed, 1.01, 1.05);
		Assert.Equal(SyncKind.Nudge, sync.Next(host, clock, S(110.0), false, S(10.0)).Kind); // back in step: speed returns to 1
		Assert.Equal(SyncKind.None, sync.Next(host, clock, S(110.0), false, S(10.0)).Kind); // and says nothing twice
	}

	[Fact]
	public void ABigDrift_JumpsOnce_ThenHoldsOffThreeSeconds()
	{
		var sync = new WatchSync();
		var clock = Clock(0);
		var host = new HostState(S(100), S(0), false);
		var jump = sync.Next(host, clock, S(105), false, S(10));
		Assert.Equal(SyncKind.Seek, jump.Kind);
		Assert.Equal(110.0, jump.Position!.Value.TotalSeconds, 3);
		Assert.Equal(SyncKind.None, sync.Next(host, clock, S(105), false, S(11)).Kind); // still settling: no second jump
		Assert.Equal(SyncKind.None, sync.Next(host, clock, S(105), false, S(12.9)).Kind);
		Assert.Equal(SyncKind.Seek, sync.Next(host, clock, S(105), false, S(13.1)).Kind);
	}

	[Fact]
	public void TheHostsClockOffset_IsAllowedFor()
	{
		var sync = new WatchSync();
		var clock = Clock(500); // their clock reads 500 s ahead of ours
		var host = new HostState(S(100), S(500), false); // at their 500 s: position 100
		Assert.Equal(SyncKind.None, sync.Next(host, clock, S(110.0), false, S(10)).Kind); // our 10 s is their 510 s: 110 s
	}

	[Fact]
	public void Pause_And_Resume_FollowTheHost_WithTheRightPosition()
	{
		var sync = new WatchSync();
		var clock = Clock(0);
		var paused = sync.Next(new HostState(S(300), S(50), true), clock, S(299), false, S(60));
		Assert.Equal((SyncKind.Pause, 300.0), (paused.Kind, paused.Position!.Value.TotalSeconds));
		var resumed = sync.Next(new HostState(S(300), S(70), false), clock, S(300), true, S(75));
		Assert.Equal(SyncKind.Resume, resumed.Kind);
		Assert.Equal(305.0, resumed.Position!.Value.TotalSeconds, 3);
		// paused together at different spots: one jump to the host's spot
		var fresh = new WatchSync();
		Assert.Equal(SyncKind.Seek, fresh.Next(new HostState(S(300), S(0), true), clock, S(250), true, S(1)).Kind);
		Assert.Equal(SyncKind.None, fresh.Next(new HostState(S(300), S(0), true), clock, S(250), true, S(2)).Kind);
	}

	[Fact]
	public void PlayAtT_WaitsOnOurClock_NeverNegative()
	{
		var clock = Clock(500);
		Assert.Equal(S(5), WatchSync.WaitUntilStart(S(515), clock, S(10)));
		Assert.Equal(TimeSpan.Zero, WatchSync.WaitUntilStart(S(505), clock, S(10)));
	}

	[Fact]
	public void HostSpeed_IsFollowed()
	{
		var host = new HostState(S(100), S(0), false, 1.5);
		Assert.Equal(115.0, WatchSync.HostPositionAt(host, S(10)).TotalSeconds, 3);
		Assert.Equal(100.0, WatchSync.HostPositionAt(host with { Paused = true }, S(10)).TotalSeconds, 3);
	}
}
