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
		WatchingNote = _watchingAnswered && !IsContinueLoading && !IsNextUpLoading && !HasContinueItems && !HasNextUpItems ? NothingWatchingText : "";
}
