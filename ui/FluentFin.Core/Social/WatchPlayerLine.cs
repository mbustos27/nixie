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
	private readonly object _chipTurn = new(); // one chip at a time, read and shown as one step
	private readonly Action<string>? _chip;
	private string? _last;
	private string _lastChip = "";
	private bool _active;

	/// <param name="chip">1.23: the top bar's chip ("Waiting for Sam", "Watching with Sam"; empty: no party), now and at each change.</param>
	public WatchPlayerLine(WatchTogetherSession session, Action<string> show, Action<string>? chip = null)
	{
		(_session, _show, _chip, _active) = (session, show, chip, session.IsActive);
		session.Changed += OnChanged;
		SayChip();
	}

	private void SayChip()
	{
		if (_chip is null)
		{
			return;
		}

		// 1.23 (the review's Minor 9): read and shown under one lock. Two changes on two threads (a link's and the window's) could each read their text
		// and then show them the other way round: the chip said "Watching with Sam" after the party was over
		lock (_chipTurn)
		{
			var chip = _session.ChipText;
			if (chip == _lastChip)
			{
				return;
			}

			_lastChip = chip;
			_chip(chip);
		}
	}

	private void OnChanged()
	{
		SayChip();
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

	public void Dispose()
	{
		_session.Changed -= OnChanged;
		_chip?.Invoke(""); // the player is left: its chip goes with it (the party goes on)
	}
}
