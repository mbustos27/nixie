using FluentFin.Core.Mpv;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the mpv player's controls as the party's player. Only position, pause and speed pass.
/// 1.20.1: made on the player page's thread, and what it does to the controls is done there: the party's timer and the SyncPlay runner
/// call from pool threads, and the controls' changes are drawn as they happen (WinUI refuses that on any other thread: 0x8001010E).
/// </summary>
public sealed class MpvWatchPlayer(MpvControlsViewModel controls, Func<string?> titleKey) : IWatchPlayer
{
	private readonly SynchronizationContext? _screen = SynchronizationContext.Current;

	public TimeSpan Position => TimeSpan.FromTicks(controls.PositionNowTicks);

	public bool Paused => controls.IsPaused;

	public double Speed => controls.Speed;

	public string? TitleKey => titleKey();

	public Task SeekAsync(TimeSpan position) => OnScreen(() => controls.SeekForWatch(position.Ticks));

	public Task SetPausedAsync(bool paused) => OnScreen(() => controls.SetPausedForWatch(paused));

	public Task SetSpeedAsync(double speed) => OnScreen(() => controls.SetSpeedForWatch(speed));

	private Task OnScreen(Func<Task> act)
	{
		if (_screen is null || ReferenceEquals(SynchronizationContext.Current, _screen))
		{
			return act();
		}

		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_screen.Post(async _ =>
		{
			try
			{
				await act();
				done.TrySetResult();
			}
			catch (Exception ex)
			{
				done.TrySetException(ex); // the caller's: the party ends itself, nothing escapes the page's thread
			}
		}, null);
		return done.Task;
	}
}
