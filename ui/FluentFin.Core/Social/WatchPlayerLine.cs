namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.21.1 (Watch together): what the player shows of the party it is in: each new status line, and why it ended (it used to fall silent there: the
/// film went on, and nobody knew alone). Lines come on a socket's or a timer's thread: the show action goes to the screen's.
/// </summary>
public sealed class WatchPlayerLine : IDisposable
{
	private readonly WatchTogetherSession _session;
	private readonly Action<string> _show;
	private readonly object _lock = new();
	private string? _last;
	private bool _active;

	public WatchPlayerLine(WatchTogetherSession session, Action<string> show)
	{
		(_session, _show, _active) = (session, show, session.IsActive);
		session.Changed += OnChanged;
	}

	private void OnChanged()
	{
		string line;
		lock (_lock)
		{
			var (was, now) = (_active, _session.IsActive);
			_active = now;
			line = _session.Status;
			if ((!was && !now) || line.Length == 0 || line == _last)
			{
				return; // no party, or one that never began: its screen says why
			}

			_last = line;
		}

		_show(line);
	}

	public void Dispose() => _session.Changed -= OnChanged;
}
