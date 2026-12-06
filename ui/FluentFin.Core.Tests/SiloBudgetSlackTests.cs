using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (the art stream's review): a pause a 429 or 503 asked for was timed on Windows' tick count (about 15.6 ms a step) and
/// waited on a timer that fires on the same tick, with nothing more: the gate's silo111-burst saw a read sent 5 ms before Silo's
/// <c>Retry-After</c> was over. A pause is held one tick and a little more (<see cref="SiloBudget.Slack"/>).
/// </summary>
public sealed class SiloBudgetSlackTests
{
	[Fact]
	public void APause_IsHeldForWhatTheServerAsked_AndOneTickMore()
	{
		var budget = SiloBudget.Fresh("slack");
		var clock = 1_000_000L;
		budget.Ticks = () => clock;

		budget.HoldFor(TimeSpan.FromSeconds(3));

		Assert.Equal(TimeSpan.FromSeconds(3) + SiloBudget.Slack, budget.Left);
		Assert.True(SiloBudget.Slack > TimeSpan.FromMilliseconds(15.625), "more than one step of Windows' tick count");
		clock += 3000; // the 3 s are over by the tick count, which may be a step behind the server's clock: still held
		Assert.True(budget.Left > TimeSpan.Zero);
		clock += (long)SiloBudget.Slack.TotalMilliseconds;
		Assert.Equal(TimeSpan.Zero, budget.Left);
	}

	[Fact]
	public async Task ARealWait_NeverEndsBeforeThePauseAsked_HeldLateInATick_WaitedInTheNext()
	{
		// the real tick count and timer, as the burst was: the pause held late in a tick (the count is then most of a step behind) and
		// waited out from the next one; 12 times, never over before 50 ms by a precise clock (a busy PC only makes a wait longer)
		var early = new List<string>();
		for (var i = 0; i < 12; i++)
		{
			var budget = SiloBudget.Fresh("slack-real-" + i);
			var tick = NextTick();
			while (Environment.TickCount64 == tick && System.Diagnostics.Stopwatch.GetElapsedTime(s_tickAt).TotalMilliseconds < 12)
			{
				Thread.SpinWait(50);
			}

			var watch = System.Diagnostics.Stopwatch.StartNew();
			budget.HoldFor(TimeSpan.FromMilliseconds(50));
			NextTick();
			await budget.WaitAsync();
			if (watch.Elapsed < TimeSpan.FromMilliseconds(50))
			{
				early.Add($"try {i}: over after {watch.Elapsed.TotalMilliseconds:0.0} ms");
			}
		}

		Assert.Empty(early);
	}

	[ThreadStatic]
	private static long s_tickAt;

	// spins to the tick count's next step; its value, and when it came (Stopwatch)
	private static long NextTick()
	{
		var was = Environment.TickCount64;
		while (Environment.TickCount64 == was)
		{
			Thread.SpinWait(50);
		}

		s_tickAt = System.Diagnostics.Stopwatch.GetTimestamp();
		return Environment.TickCount64;
	}
}
