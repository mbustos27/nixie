namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.6: a test's wait for something that happens on another thread. A deadline, not a fixed nap before the look (a busy machine
/// stretches the work, and "100 ms later it is so" was read too early) and not a count of naps; over as soon as it holds, and a wait that
/// never holds fails here, saying what it waited for.
/// </summary>
internal static class TestWaits
{
	/// <summary>How long <see cref="Run"/> waits for a program.</summary>
	public const int DefaultSeconds = 180;

	public static async Task Until(Func<bool> done, string what, int seconds = 30)
	{
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(seconds);)
		{
			await Task.Delay(10);
		}

		Assert.True(done(), $"waited {seconds} s for {what}");
	}

	/// <summary>
	/// Nixie 1.23.12: runs a program to its end and gives what it wrote. Both outputs are read at once and within the limit: read to
	/// their end first, a program that hung was waited for without one (the limit was looked at only after), and one that filled the
	/// output not being read hung for good. Past the limit it is ended, and the test fails. The limit is for a program that hangs: a git or
	/// a PowerShell on a busy machine takes tens of seconds.
	/// </summary>
	public static (int ExitCode, string Output, string Error) Run(System.Diagnostics.ProcessStartInfo start, int seconds = DefaultSeconds)
	{
		using var process = System.Diagnostics.Process.Start(start)!;
		var output = process.StandardOutput.ReadToEndAsync();
		var error = process.StandardError.ReadToEndAsync();
		var limit = TimeSpan.FromSeconds(seconds);
		if (!Task.WaitAll([output, error], limit) || !process.WaitForExit(limit))
		{
			try
			{
				process.Kill();
			}
			catch (InvalidOperationException)
			{
				// it ended meanwhile
			}

			Assert.Fail($"{Path.GetFileName(start.FileName)} did not end in {seconds} s");
		}

		return (process.ExitCode, output.Result, error.Result);
	}
}

/// <summary>
/// Nixie 1.23.6: a window's thread for a test. A view model made on it takes the app's way with events from other threads: it posts
/// them here, one after another (<c>ScreenThread</c> runs them where they come when there is no such thread, and two reloads of one
/// list then ran at once). What a test does to the page, and what it reads of its lists, goes through <see cref="On{T}"/>.
/// </summary>
internal sealed class TestScreen : SynchronizationContext, IDisposable
{
	private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = [];
	private readonly Thread _thread;
	private Exception? _thrown;

	public TestScreen()
	{
		_thread = new Thread(() =>
		{
			SetSynchronizationContext(this);
			foreach (var work in _work.GetConsumingEnumerable())
			{
				work();
			}
		}) { IsBackground = true, Name = "a test's window thread" };
		_thread.Start();
	}

	/// <summary>What was posted here and threw, if anything did: the first.</summary>
	public Exception? Thrown => Volatile.Read(ref _thrown);

	public override void Post(SendOrPostCallback d, object? state)
	{
		try
		{
			_work.Add(() =>
			{
				try
				{
					d(state);
				}
				catch (Exception ex)
				{
					Interlocked.CompareExchange(ref _thrown, ex, null);
				}
			});
		}
		catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
		{
			// the test is over and its window gone: a late event has nowhere to go, as in the app
		}
	}

	public override void Send(SendOrPostCallback d, object? state) => On(() =>
	{
		d(state);
		return true;
	});

	/// <summary>Runs it on this thread and waits for it; what it throws is thrown here.</summary>
	public T On<T>(Func<T> work)
	{
		if (Thread.CurrentThread == _thread)
		{
			return work();
		}

		var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		_work.Add(() =>
		{
			try
			{
				done.SetResult(work());
			}
			catch (Exception ex)
			{
				done.SetException(ex);
			}
		});
		return done.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
	}

	/// <inheritdoc cref="On{T}"/>
	public void On(Action work) => On(() =>
	{
		work();
		return true;
	});

	public void Dispose()
	{
		_work.CompleteAdding();
		_thread.Join(TimeSpan.FromSeconds(5));
		_work.Dispose();
	}
}
