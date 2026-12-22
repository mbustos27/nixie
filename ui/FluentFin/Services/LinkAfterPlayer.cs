namespace FluentFin.Services;

/// <summary>
/// Nixie 1.21.1: a friend link that comes while the player is open waits until it closes: a page's link put its question over the film,
/// and in the mini player it doesn't fit. It waits for the sign-in too, and is dropped when another user or profile signs in than it came
/// to. Said once; of several, the last one is asked about. On the window's thread.
/// </summary>
/// <param name="who">The user whose pages are shown; null on the sign-in screen and while signing out.</param>
internal sealed class LinkAfterPlayer(PlayerChrome player, Func<string?> who, Action<string> say)
{
	public const string Waiting = "A friend link came in. Nixie asks about it when you close the player.";
	public const string WaitingForSignIn = "A friend link came in. Nixie asks about it once you sign in.";
	public const string Dropped = "A friend link came in before you switched. Open it again to add that friend.";

	private Func<Task>? _ask;
	private string? _cameTo;

	/// <summary>Whether the user can be asked or told something now.</summary>
	public bool IsClear => !player.IsPlayerOpen && who() is not null;

	/// <summary>Asks now, or once the player has closed and someone is signed in.</summary>
	public Task Ask(Func<Task> ask)
	{
		if (IsClear)
		{
			return ask();
		}

		if (_ask is null)
		{
			say(player.IsPlayerOpen ? Waiting : WaitingForSignIn);
		}

		_ask = ask;
		_cameTo = who();
		return Task.CompletedTask;
	}

	/// <summary>The player, the page or the sign-in changed: asks what waited, if it can be asked now.</summary>
	public Task Look()
	{
		if (_ask is not { } ask || !IsClear)
		{
			return Task.CompletedTask;
		}

		_ask = null;
		if (_cameTo is { } cameTo && cameTo != who())
		{
			say(Dropped);
			return Task.CompletedTask;
		}

		return ask();
	}
}
