namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.6: a test's wait for something that happens on another thread. A deadline, not a fixed nap before the look (a busy machine
/// stretches the work, and "100 ms later it is so" was read too early) and not a count of naps; over as soon as it holds, and a wait that
/// never holds fails here, saying what it waited for.
/// </summary>
internal static class TestWaits
{
	public static async Task Until(Func<bool> done, string what, int seconds = 30)
	{
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(seconds);)
		{
			await Task.Delay(10);
		}

		Assert.True(done(), $"waited {seconds} s for {what}");
	}
}
