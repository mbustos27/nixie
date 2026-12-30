using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social;

/// <summary>
/// Suggest on a friend's card: a title of the library, found by typing, with a note, for that friend. A title's own menu goes the other way
/// (the title first, then who). Nothing is sent before Send.
/// </summary>
public sealed partial class SuggestTitleViewModel(string friend, Func<string, CancellationToken, Task<IReadOnlyList<PackTitle>>> search) : ObservableObject
{
	/// <summary>Set by the app: shows the window; true when Send was pressed.</summary>
	public static Func<SuggestTitleViewModel, Task<bool>>? ShowScreen { get; set; }

	private readonly ScreenThread _screen = new();
	private CancellationTokenSource? _searching;

	public string Heading => $"Suggest a title to {friend}";

	/// <summary>How long typing rests before it is looked for.</summary>
	internal TimeSpan Rest { get; init; } = TimeSpan.FromMilliseconds(200);

	[ObservableProperty]
	public partial string Text { get; set; } = "";

	public ObservableCollection<FoundRow> Found { get; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanSend))]
	public partial FoundRow? Picked { get; set; }

	[ObservableProperty]
	public partial string Note { get; set; } = "";

	/// <summary>Under the box: that nothing was found. Empty before anything was typed, and while it is looked for.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasStatus))]
	public partial string Status { get; set; } = "";

	public bool HasStatus => Status.Length > 0;

	public bool CanSend => Picked is not null;

	/// <summary>Tests: the last search.</summary>
	internal Task Searching { get; private set; } = Task.CompletedTask;

	partial void OnTextChanged(string value)
	{
		_searching?.Cancel();
		var searching = _searching = new CancellationTokenSource();
		Searching = SearchAsync(value, searching.Token);
	}

	private async Task SearchAsync(string text, CancellationToken cancellationToken)
	{
		IReadOnlyList<PackTitle> found = [];
		if (!string.IsNullOrWhiteSpace(text))
		{
			try
			{
				await Task.Delay(Rest, cancellationToken).ConfigureAwait(false);
				found = await search(text, cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}
		}

		_screen.Run(() =>
		{
			if (cancellationToken.IsCancellationRequested)
			{
				return; // more was typed
			}

			var picked = Picked?.Title;
			Found.Clear();
			foreach (var title in found)
			{
				Found.Add(new FoundRow(title));
			}

			Picked = Found.FirstOrDefault(f => f.Title == picked); // what isn't on the list any more can't be sent unseen
			Status = found.Count == 0 && !string.IsNullOrWhiteSpace(text) ? "No film or show found with that name in this library." : "";
		});
	}

	/// <summary>The window closed: a search still running changes nothing.</summary>
	public void Close() => _searching?.Cancel();
}

/// <summary>A title the search found.</summary>
public sealed record FoundRow(PackTitle Title)
{
	public string Text => $"{Title.Name}{(Title.Year is { } year ? $" ({year})" : "")}";

	public string Kind => Title.Kind == PackTitle.Movie ? "Film" : "Show";

	/// <summary>What Narrator reads for the row.</summary>
	public override string ToString() => $"{Text}, {Kind}";
}
