using FluentFin.Core.Mpv;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.20.1 (Watch together, Beta): tells a Jellyfin SyncPlay group about this user's own pause, play and moves on the mpv player
/// (docs/BRIDGE.md section 6: group signals are the UI's). The server answers with a command for everyone, this player included, which
/// <see cref="SyncPlayRunner"/> runs; what the group asked for never comes back here. One request at a time, in the order pressed; a held
/// seek key sends its last place, not every step.
/// </summary>
public sealed class SyncPlaySender : IDisposable
{
	private readonly MpvControlsViewModel _controls;
	private readonly Func<bool, Task> _pause;
	private readonly Func<TimeSpan, Task> _seek;
	private readonly Action<Exception>? _failed;
	private readonly object _gate = new();
	private readonly List<(bool? Pause, TimeSpan Seek)> _waiting = [];
	private bool _sending;
	private bool _over;

	/// <param name="pause">Asks the group to pause (true) or play (false).</param>
	public SyncPlaySender(MpvControlsViewModel controls, Func<bool, Task> pause, Func<TimeSpan, Task> seek, Action<Exception>? failed = null)
	{
		_controls = controls;
		_pause = pause;
		_seek = seek;
		_failed = failed;
		controls.UserPaused += OnPaused;
		controls.UserSought += OnSought;
	}

	private void OnPaused(bool paused) => Add((paused, default));

	private void OnSought(TimeSpan position) => Add((null, position));

	private void Add((bool? Pause, TimeSpan Seek) signal)
	{
		lock (_gate)
		{
			if (_over)
			{
				return;
			}

			if (_waiting.Count > 0 && _waiting[^1].Pause is null == signal.Pause is null)
			{
				_waiting.RemoveAt(_waiting.Count - 1); // the newer of two of a kind says it all
			}

			_waiting.Add(signal);
			if (_sending)
			{
				return;
			}

			_sending = true;
		}

		_ = SendAsync();
	}

	private async Task SendAsync()
	{
		while (true)
		{
			(bool? Pause, TimeSpan Seek) next;
			lock (_gate)
			{
				if (_over || _waiting.Count == 0)
				{
					_sending = false;
					return;
				}

				next = _waiting[0];
				_waiting.RemoveAt(0);
			}

			try
			{
				await (next.Pause is { } paused ? _pause(paused) : _seek(next.Seek)).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				_failed?.Invoke(ex); // the next one still goes
			}
		}
	}

	public void Dispose()
	{
		_controls.UserPaused -= OnPaused;
		_controls.UserSought -= OnSought;
		lock (_gate)
		{
			_over = true;
			_waiting.Clear();
		}
	}
}
