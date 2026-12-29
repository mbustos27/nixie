using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (clear; pass 2, "empty rows that say why"): Home leaves out Continue watching and Up next while they are empty. With
/// something else on Home, one line in their place says why they aren't there and what brings them (facts, no coaching). Never while
/// they load, never when either failed to load (Home's message says that), and never on an empty Home ("Nothing to watch yet" says
/// it all). Every theme shows <see cref="WatchingNote"/> where its rows would be.
/// </summary>
public partial class HomeViewModel
{
	/// <summary>The line in place of the two rows.</summary>
	public const string NothingWatchingText =
		"Nothing to continue or up next. A film or an episode you stop part-way through, and the next episode of a show you're watching, appear here.";

	/// <summary>
	/// Nixie 1.23.11 (the Home rows hunt, m5): the line when Continue watching is empty because this PC's setting hides what wasn't
	/// played for <paramref name="days"/> days ("Nothing to continue" said there was nothing stopped part-way, over titles that were).
	/// </summary>
	public static string NothingRecentText(int days) =>
		$"Nothing to continue from the last {days} days, and nothing up next. Continue watching hides titles not played for {days} days; the limit is in Settings.";

	/// <summary>The line, or "" when the rows show (or can't be said to be empty).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasWatchingNote))]
	public partial string WatchingNote { get; set; } = "";

	public bool HasWatchingNote => WatchingNote.Length > 0;

	// the last load answered for both rows, and Home had something to show: only then is "empty" what the server said
	private bool _watchingAnswered;

	partial void OnHasContinueItemsChanged(bool value) => UpdateWatchingNote();

	partial void OnHasNextUpItemsChanged(bool value) => UpdateWatchingNote();

	partial void OnIsContinueLoadingChanged(bool value) => UpdateWatchingNote();

	partial void OnIsNextUpLoadingChanged(bool value) => UpdateWatchingNote();

	/// <summary>What the last load found: both rows answered (<paramref name="answered"/>) on a Home with something on it.</summary>
	private void WatchingAnswered(bool answered)
	{
		_watchingAnswered = answered;
		UpdateWatchingNote();
	}

	private void UpdateWatchingNote() =>
		WatchingNote = !_watchingAnswered || IsContinueLoading || IsNextUpLoading || HasContinueItems || HasNextUpItems ? ""
			: HiddenByAge() is > 0 and var days ? NothingRecentText(days) : NothingWatchingText;

	// 1.23.11 (m5): the days of "hide after" when it hides a title of the server's answer that would show without it; else 0
	private int HiddenByAge()
	{
		var days = HideContinueWatchingAfterDays;
		var now = _time.GetUtcNow();
		return days > 0 && _continueAnswer.Any(x => ContinueWatchingRules.IsStale(x, now, days) && !ContinueWatchingRules.IsWatchedNotInProgress(x)) ? days : 0;
	}
}
