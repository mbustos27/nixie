namespace FluentFin.Services;

/// <summary>
/// Nixie 1.12.3: the app's one close, asked by the window's close (its X, Alt+F4) and by an app's end alone (an installer's Restart
/// Manager: <see cref="SessionEndWatch"/>'s ENDSESSION_CLOSEAPP). The first ask runs it; a later one runs nothing, and the window's own
/// close that the close ends with goes through (<see cref="IsClosing"/>). Apart from App so its behaviour is tested (the review of
/// wip/1122-small, Minor 6: FluentFin.Tests' CloseWatchSafetyTests).
/// </summary>
internal sealed class AppCloseOnce
{
	private int _started;

	/// <summary>A close was started: the window's next close is that close's own.</summary>
	public bool IsClosing => Volatile.Read(ref _started) == 1;

	/// <summary>Runs <paramref name="close"/> when no close was started; null (nothing run) when one was.</summary>
	public Task? Start(Func<Task> close) => Interlocked.Exchange(ref _started, 1) == 0 ? close() : null;
}
