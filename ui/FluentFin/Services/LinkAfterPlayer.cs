namespace FluentFin.Services;

/// <summary>
/// Nixie 1.21.1: a friend link that comes while the player is open waits until it closes: a page's link put its question over the film,
/// and in the mini player it doesn't fit. Said once; of several, the last one is asked about. On the window's thread.
/// </summary>
internal sealed class LinkAfterPlayer(PlayerChrome player, Action<string> say)
{
	public const string Waiting = "A friend link came in. Nixie asks about it when you close the player.";

	private Func<Task>? _ask;

	/// <summary>Asks now, or once the player has closed.</summary>
	public Task Ask(Func<Task> ask)
	{
		if (!player.IsPlayerOpen)
		{
			return ask();
		}

		if (_ask is null)
		{
			player.PropertyChanged += OnPlayer;
			say(Waiting);
		}

		_ask = ask;
		return Task.CompletedTask;
	}

	private void OnPlayer(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(PlayerChrome.IsPlayerOpen) || player.IsPlayerOpen)
		{
			return;
		}

		player.PropertyChanged -= OnPlayer;
		var ask = _ask;
		_ask = null;
		_ = ask?.Invoke();
	}
}
