using System.Diagnostics;

namespace FluentFin.Core.Tests;

/// <summary>
/// 124 (the all-themes hunt; a log of a real evening): Nixie's memory tidy-up held the window (0.9 to 1.1 s for one full collection
/// at 200 MB of heap; 502, 548 and 329 ms three times in a row with the limit Low, moving between Home and Movies). The full kind
/// waits until nobody is using the app, input in Nixie counts (a gamepad never moves Windows' own last-input time), the memory
/// limit's tidy-up is the light kind while the app is in use, and none runs on the thread that asks for it.
/// </summary>
public sealed class TrimRulesTests
{
	private static readonly TimeSpan Idle = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan Long = TimeSpan.FromMinutes(30);

	[Theory]
	[InlineData(5)] // a gamepad button five seconds ago: Windows says the PC has been idle for half an hour
	[InlineData(59)]
	public void TheIdleTidyUp_IsSkipped_WithinAMinuteOfInputInNixie_WhateverWindowsSays(int secondsSinceAppInput) =>
		Assert.Null(TrimRules.Choose(TrimReason.Idle, playerOpen: false, away: false, TimeSpan.FromSeconds(secondsSinceAppInput), sincePcInput: Long, Idle));

	[Fact]
	public void TheIdleTidyUp_IsSkipped_WhileThePcIsInUse_AndRunsFull_OnceNobodyIsThere()
	{
		Assert.Null(TrimRules.Choose(TrimReason.Idle, false, false, sinceAppInput: Long, sincePcInput: TimeSpan.FromSeconds(10), Idle));
		Assert.Equal(TrimKind.Full, TrimRules.Choose(TrimReason.Idle, false, false, sinceAppInput: TimeSpan.FromSeconds(61), sincePcInput: Long, Idle));
		Assert.Equal(TrimKind.Full, TrimRules.Choose(TrimReason.Idle, false, false, sinceAppInput: null, sincePcInput: Long, Idle)); // no input in Nixie yet
	}

	[Fact]
	public void OverTheMemoryLimit_InUse_IsTheLightKind_AndTheFullKind_OnceNobodyIsThere()
	{
		// the promise holds: memory still comes down when idle
		Assert.Equal(TrimKind.Light, TrimRules.Choose(TrimReason.Budget, false, false, TimeSpan.FromSeconds(3), Long, Idle));
		Assert.Equal(TrimKind.Light, TrimRules.Choose(TrimReason.Budget, false, false, Long, TimeSpan.FromSeconds(3), Idle, emptyToo: true));
		Assert.Equal(TrimKind.Full, TrimRules.Choose(TrimReason.Budget, false, false, Long, Long, Idle));
		Assert.Equal(TrimKind.FullAndEmpty, TrimRules.Choose(TrimReason.Budget, false, false, Long, Long, Idle, emptyToo: true));
		// minimised a moment after a key: nobody sees the window
		Assert.Equal(TrimKind.Full, TrimRules.Choose(TrimReason.Budget, false, away: true, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), Idle));
	}

	[Fact]
	public void TheWindowAway_IsTheFullKindWithTheWorkingSet_AndNothing_OnceItIsBack()
	{
		Assert.Equal(TrimKind.FullAndEmpty, TrimRules.Choose(TrimReason.Background, false, away: true, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4), Idle));
		Assert.Null(TrimRules.Choose(TrimReason.Background, false, away: false, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4), Idle));
	}

	[Theory]
	[InlineData(TrimReason.Background)]
	[InlineData(TrimReason.Idle)]
	[InlineData(TrimReason.Budget)]
	public void NoTidyUp_WhileAPlayerPageIsOpen(TrimReason reason) =>
		Assert.Null(TrimRules.Choose(reason, playerOpen: true, away: true, Long, Long, Idle, emptyToo: true));

	[Fact]
	public void TheHarnesssZeroIdleTime_StillWaitsForInputInNixieToGoQuiet()
	{
		// NIXIE_TRIM_IDLE_SECONDS=0: the PC's own input is not asked about (a private desktop has none); keys posted to Nixie count
		Assert.Equal(TrimKind.Full, TrimRules.Choose(TrimReason.Idle, false, false, null, TimeSpan.Zero, TimeSpan.Zero));
		Assert.Null(TrimRules.Choose(TrimReason.Idle, false, false, TimeSpan.FromSeconds(2), TimeSpan.Zero, TimeSpan.Zero));
	}

	[Fact]
	public async Task ATidyUp_NeverRunsOnTheThreadThatAsks_OneAtATime_AndSaysWhatItDidWhenDone()
	{
		var caller = Environment.CurrentManagedThreadId;
		var ran = new List<(TrimKind Kind, int Thread)>();
		var said = new List<(string Why, TrimKind Kind, int Ms)>();
		using var hold = new ManualResetEventSlim();
		var runner = new TrimRunner(
			kind =>
			{
				lock (ran)
				{
					ran.Add((kind, Environment.CurrentManagedThreadId));
				}

				Assert.True(hold.Wait(TimeSpan.FromSeconds(10))); // a full collection at 200 MB: about a second
				return new TrimResult(200 << 20, 60 << 20, 400 << 20, 300 << 20, 1000);
			},
			(why, kind, result) =>
			{
				lock (said)
				{
					said.Add((why, kind, result.Milliseconds));
				}
			});

		var clock = Stopwatch.StartNew();
		Assert.True(runner.Start("idle", TrimKind.Full)); // the window's timer: back at once
		Assert.True(clock.ElapsedMilliseconds < 200, $"Start kept its caller for {clock.ElapsedMilliseconds} ms");
		Assert.True(runner.Busy);
		Assert.False(runner.Start("budget", TrimKind.Light)); // one at a time
		hold.Set();
		await runner.Current.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.False(runner.Busy);
		var one = Assert.Single(ran);
		Assert.Equal(TrimKind.Full, one.Kind);
		Assert.NotEqual(caller, one.Thread);
		Assert.Equal([("idle", TrimKind.Full, 1000)], said);
		Assert.True(runner.Start("budget", TrimKind.Light)); // free again
		await runner.Current.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(2, ran.Count);
	}

	[Fact]
	public async Task ATidyUpThatFails_LeavesTheRunnerFree()
	{
		var runner = new TrimRunner(_ => throw new InvalidOperationException("no"), (_, _, _) => { });
		Assert.True(runner.Start("idle", TrimKind.Full));
		await runner.Current.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.False(runner.Busy);
	}

	[Fact]
	public void TheLightKind_ComesBackAtOnce()
	{
		// a background collection asked for, not waited on (measured here only as "not a blocking one": well under the 250 ms a
		// person notices, on a test process's small heap)
		var result = MemoryTrim.Run(TrimKind.Light);
		Assert.InRange(result.Milliseconds, 0, 250);
	}
}
