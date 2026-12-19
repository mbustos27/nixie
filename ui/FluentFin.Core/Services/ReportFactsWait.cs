namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.15.2 (the 1.15 review's Minor): Report a problem asks the server for its version, and a slow or silent server must not
/// hold the browser back. The form opens within <see cref="Limit"/> with whatever is known; a second click while one runs does nothing.
/// </summary>
public static class ReportFactsWait
{
	/// <summary>The most the form waits for the server's public answer.</summary>
	public static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(1500);

	/// <summary>
	/// The work's answer, or <c>default</c> when it fails or takes longer than <paramref name="limit"/> (also when the work ignores
	/// its cancellation).
	/// </summary>
	public static async Task<T?> WithinAsync<T>(Func<CancellationToken, Task<T?>> work, TimeSpan limit)
	{
		using var cts = new CancellationTokenSource();
		Task<T?> task;
		try
		{
			task = work(cts.Token);
		}
		catch (Exception)
		{
			return default;
		}

		var finished = await Task.WhenAny(task, Task.Delay(limit)).ConfigureAwait(false);
		if (finished != task)
		{
			cts.Cancel();
			_ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // its late failure is nobody's
			return default;
		}

		try
		{
			return await task.ConfigureAwait(false);
		}
		catch (Exception)
		{
			return default;
		}
	}
}
