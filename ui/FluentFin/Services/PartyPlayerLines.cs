using FluentFin.Core.Social;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.23.12 (Watch together): what the player says of the party, over the video: that both watch, who paused, played or moved, who waits for whom,
/// a lost connection, why it ended. The bar isn't over the player; its question is (<see cref="Controls.PartyBar"/>), so that one is not said twice.
/// Changes come from a socket's or a timer's thread: <paramref name="show"/> goes to the window's.
/// </summary>
internal sealed class PartyPlayerLines : IDisposable
{
	private readonly IWatchParty _party;
	private readonly Action<string> _show;
	private readonly object _lock = new();
	private PartyView _last;

	public PartyPlayerLines(IWatchParty party, Action<string> show)
	{
		(_party, _show, _last) = (party, show, party.Now);
		party.Changed += OnChanged;
	}

	/// <summary>The line to say as the party goes from <paramref name="last"/> to <paramref name="now"/>; null for none.</summary>
	internal static string? Of(PartyView last, PartyView now) => now.Line.Length == 0 || now.Line == last.Line || now.Action.Length > 0 || now.Stage switch
	{
		PartyStage.None or PartyStage.Starting or PartyStage.WaitingForTitle => true, // the player's own loading screen, and what plays, say these
		PartyStage.Watching => IsOwn(now.Line) || (last.Stage == PartyStage.Watching && now.Line.StartsWith("Watching with ", StringComparison.Ordinal)), // "Sam paused." has had its time
		PartyStage.Holding => IsOwn(now.Line),
		_ => false,
	} ? null : now.Line;

	/// <summary>What the person here did, or their own video does: they see it.</summary>
	private static bool IsOwn(string line) => line.StartsWith("You ", StringComparison.Ordinal) || line is "Paused." or "Loading.";

	private void OnChanged()
	{
		string? line;
		lock (_lock)
		{
			var now = _party.Now;
			line = Of(_last, now);
			_last = now;
		}

		if (line is not null)
		{
			_show(line);
		}
	}

	public void Dispose() => _party.Changed -= OnChanged;
}
