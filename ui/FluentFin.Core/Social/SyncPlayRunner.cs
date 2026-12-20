namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): runs a Jellyfin SyncPlay group's commands on the mpv player. <see cref="SyncPlayDriver"/> plans
/// the steps; this does them, in order, each after its wait, and a newer command cancels what the older one had not done yet. The Ready the
/// server waits for goes out once the steps are done. Nothing here knows the bridge: the player is <see cref="IWatchPlayer"/>.
/// </summary>
public sealed class SyncPlayRunner(IWatchPlayer player, Func<Task<DateTimeOffset>> serverNow, Func<SyncPlayReady, Task> ready, Func<TimeSpan, CancellationToken, Task>? delay = null) : IDisposable
{
	private readonly SyncPlayDriver _driver = new(new ClockOffset());
	private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
	private CancellationTokenSource _cts = new();

	/// <summary>The group stopped playback: the page leaves.</summary>
	public event Action? Stopped;

	public async Task HandleAsync(SyncPlayCommand command)
	{
		var plan = _driver.Plan(command, await serverNow().ConfigureAwait(false));
		if (plan is null)
		{
			return;
		}

		var old = Interlocked.Exchange(ref _cts, new CancellationTokenSource());
		old.Cancel();
		old.Dispose();
		var cancel = _cts.Token;
		try
		{
			foreach (var step in plan.Steps)
			{
				if (step.Delay > TimeSpan.Zero)
				{
					await _delay(step.Delay, cancel).ConfigureAwait(false);
				}

				switch (step.Kind)
				{
					case PlayerStepKind.Pause: await player.SetPausedAsync(true).ConfigureAwait(false); break;
					case PlayerStepKind.Play: await player.SetPausedAsync(false).ConfigureAwait(false); break;
					case PlayerStepKind.SeekTo: await player.SeekAsync(step.Position ?? TimeSpan.Zero).ConfigureAwait(false); break;
					case PlayerStepKind.Stop: Stopped?.Invoke(); return;
				}
			}

			if (plan.Ready is { } r)
			{
				await ready(r).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException)
		{
			// a newer command took over
		}
	}

	/// <summary>Forget the last command (a new item).</summary>
	public void Reset() => _driver.Reset();

	public void Dispose()
	{
		_cts.Cancel();
		_cts.Dispose();
	}
}
