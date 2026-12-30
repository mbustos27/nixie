using FluentFin.Core.Mpv;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the mpv player's controls as the party's player. Only position, pause and speed pass.
/// 1.20.1: made on the player page's thread, and what it does to the controls is done there: the party's timer and the SyncPlay runner
/// call from pool threads, and the controls' changes are drawn as they happen (WinUI refuses that on any other thread: 0x8001010E).
/// </summary>
public sealed class MpvWatchPlayer : IWatchPlayer
{
	/// <summary>A playing video whose backend has reported no new position for this long has run out of stream.</summary>
	internal static readonly TimeSpan DryAfter = TimeSpan.FromSeconds(3);

	private readonly SynchronizationContext? _screen = SynchronizationContext.Current;
	private readonly MpvControlsViewModel _controls;
	private readonly WatchTitle? _title;
	private readonly Func<string?> _key;
	private readonly TimeProvider _time;
	private (long Position, long At)? _moving;
	private long? _dryAt; // it ran dry here, and has not moved since

	/// <summary>The controls as a player with a title key and nothing more (a SyncPlay group needs none).</summary>
	public MpvWatchPlayer(MpvControlsViewModel controls, Func<string?> titleKey, TimeProvider? time = null)
	{
		(_controls, _key, _time) = (controls, titleKey, time ?? TimeProvider.System);
		controls.UserPaused += paused => Moved?.Invoke(new WatchMove(paused));
		controls.UserSought += to => Moved?.Invoke(new WatchMove(Position: to));
	}

	/// <summary>After 1.23.11: with everything a party asks of the title. An episode is known by its show too, which is all a Silo server has for many.</summary>
	public MpvWatchPlayer(MpvControlsViewModel controls, WatchTitle title, TimeProvider? time = null) : this(controls, () => title.Key, time) => _title = title;

	public event Action<WatchMove>? Moved;

	public WatchTitleRef? Title => _title is null ? TitleKey is { Length: > 0 } key ? new(false, key) : null : _title.Ref;

	public string? Name => _title?.Name;

	public bool Loading => _controls.IsOpening || _title is { IsRead: false } || (IsDry() && !_controls.IsPaused);

	/// <summary>Out of stream, until its video moves: a pause in between brings no stream, so once it plays on it is dry at once, not after three more seconds.</summary>
	private bool IsDry()
	{
		var (position, now) = (_controls.BackendPositionTicks, _time.GetTimestamp());
		if (_dryAt == position && !_controls.IsOpening)
		{
			return true;
		}

		_dryAt = null;
		if (_controls.IsPaused || _moving is not { } last || last.Position != position || IsAtEnd(position))
		{
			_moving = (position, now);
			return false;
		}

		if (_time.GetElapsedTime(last.At, now) < DryAfter)
		{
			return false;
		}

		_dryAt = position;
		return true;
	}

	/// <summary>A video that stands on its last frame has ended; it waits for nothing.</summary>
	private bool IsAtEnd(long position) => _controls.DurationTicks > 0 && position >= _controls.DurationTicks - TimeSpan.FromSeconds(5).Ticks;

	/// <summary>Where the video is: a stream that has run dry stands still, though the seek bar's own reckoning runs on (it took a waiting friend along).</summary>
	public TimeSpan Position => TimeSpan.FromTicks(IsDry() ? _controls.BackendPositionTicks : _controls.PositionNowTicks);

	public bool Paused => _controls.IsPaused;

	public double Speed => _controls.Speed;

	public string? TitleKey => _key();

	public Task SeekAsync(TimeSpan position) => OnScreen(() => _controls.SeekForWatch(position.Ticks));

	public Task SetPausedAsync(bool paused) => OnScreen(() => _controls.SetPausedForWatch(paused));

	public Task SetSpeedAsync(double speed) => OnScreen(() => _controls.SetSpeedForWatch(speed));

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
