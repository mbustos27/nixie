using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, Watch together): a SyncPlay group's commands as steps for the player, with a fake clock
public sealed class SyncPlayDriverTests
{
	private static readonly DateTimeOffset Server = new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero);
	private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
	private static long Ticks(double s) => TimeSpan.FromSeconds(s).Ticks;

	private static SyncPlayDriver Driver(double serverAheadBySeconds = 0)
	{
		var clock = new ClockOffset();
		clock.Add(new PingSample(S(0), S(0.02), S(0.01 + serverAheadBySeconds)));
		return new SyncPlayDriver(clock);
	}

	private static SyncPlayCommand Cmd(SyncPlayKind kind, double whenFromNow, double position = 100) =>
		new(kind, Server.AddSeconds(whenFromNow), Ticks(position), Server);

	[Fact]
	public void Unpause_InTheFuture_WaitsThenPlaysFromTheGroupsPosition()
	{
		var plan = Driver().Plan(Cmd(SyncPlayKind.Unpause, 2.5), Server)!;
		// 1.20.1: held first: whoever pressed Play is already playing
		Assert.Equal([PlayerStepKind.Pause, PlayerStepKind.SeekTo, PlayerStepKind.Play], plan.Steps.Select(s => s.Kind));
		Assert.Equal(S(100), plan.Steps[1].Position);
		Assert.Equal(S(2.5), plan.Steps[2].Delay);
		Assert.Equal(new SyncPlayReady(true, S(100)), plan.Ready);
	}

	[Fact]
	public void Unpause_ThatArrivesLate_StartsFurtherOn_NotNever()
	{
		var plan = Driver().Plan(Cmd(SyncPlayKind.Unpause, -0.4), Server)!;
		Assert.Equal(S(100.4), plan.Steps[0].Position);
		Assert.Equal(TimeSpan.Zero, plan.Steps[1].Delay);
		Assert.Equal(S(100.4), plan.Ready!.Position);
	}

	[Fact]
	public void Pause_StopsAtTheStampedTime_ThenRestsOnTheGroupsPosition_AndSaysReadyPaused()
	{
		var plan = Driver().Plan(Cmd(SyncPlayKind.Pause, 1, 250), Server)!;
		Assert.Equal([(PlayerStepKind.Pause, S(1)), (PlayerStepKind.SeekTo, TimeSpan.Zero)], plan.Steps.Select(s => (s.Kind, s.Delay)));
		Assert.Equal(new SyncPlayReady(false, S(250)), plan.Ready);
	}

	[Fact]
	public void Seek_PausesAtOnce_MovesThere_AndWaitsForTheGroupsUnpause()
	{
		var plan = Driver().Plan(Cmd(SyncPlayKind.Seek, 0, 600), Server)!;
		Assert.Equal([PlayerStepKind.Pause, PlayerStepKind.SeekTo], plan.Steps.Select(s => s.Kind));
		Assert.Equal(S(600), plan.Steps[1].Position);
		Assert.False(plan.Ready!.IsPlaying);
	}

	[Fact]
	public void Stop_Stops_WithNothingToSay()
	{
		var plan = Driver().Plan(Cmd(SyncPlayKind.Stop, 0), Server)!;
		Assert.Equal(PlayerStepKind.Stop, Assert.Single(plan.Steps).Kind);
		Assert.Null(plan.Ready);
	}

	[Fact]
	public void TheSameCommandTwice_AndAStaleOne_AreDropped()
	{
		var driver = Driver();
		var command = Cmd(SyncPlayKind.Pause, 1);
		Assert.NotNull(driver.Plan(command, Server));
		Assert.Null(driver.Plan(command, Server));
		Assert.Null(driver.Plan(Cmd(SyncPlayKind.Unpause, -31), Server));
		driver.Reset();
		Assert.NotNull(driver.Plan(command, Server));
	}

	[Fact]
	public void TheServersClock_IsAllowedFor()
	{
		var driver = Driver(serverAheadBySeconds: 3600);
		var localNow = Server.AddHours(-1);
		Assert.Equal(Server, driver.ServerNow(localNow));
		var plan = driver.Plan(Cmd(SyncPlayKind.Pause, 2), driver.ServerNow(localNow))!;
		Assert.Equal(S(2), plan.Steps[0].Delay);
	}
}
