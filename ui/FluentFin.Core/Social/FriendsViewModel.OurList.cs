using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Social;

/// <summary>A title of a list kept with a friend, as a poster: who added it, and what can be done with it here.</summary>
public sealed partial class OurTitle(ListEntry entry, FriendTitle title, OurListRow list, string addedBy) : ObservableObject
{
	internal ListEntry Entry => entry;

	public FriendTitle Title => title;

	public OurListRow List => list;

	/// <summary>No watch party is on, so this one can start with it.</summary>
	[ObservableProperty]
	public partial bool CanWatch { get; set; } = true;

	/// <summary>"Added by Sam", "Added by you".</summary>
	public string AddedBy => addedBy;

	public string RemoveName => $"Remove {title.Name} from {list.Called}";

	public string WatchName => $"Watch {title.Name} together with {list.Name}";

	public override string ToString() => $"{title}{(addedBy.Length > 0 ? ". " + addedBy : "")}";
}

/// <summary>The list with one friend, as a part of the Friends page.</summary>
public sealed partial class OurListRow(InboxAddress friend) : ObservableObject
{
	/// <summary>How many posters show before "Show all": three rows of three beside the friend.</summary>
	public const int First = 9;

	internal InboxAddress Friend => friend;

	public string FriendId => friend.Id;

	public string Name => friend.Name;

	/// <summary>With one list on the page it is "Our list"; with more, each has its friend's name.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Heading), nameof(MenuName))]
	public partial bool IsOnly { get; set; } = true;

	public string Heading => IsOnly ? "Our list" : $"Our list with {Name}";

	/// <summary>In a sentence: "Remove Heat from our list with Sam".</summary>
	internal string Called => IsOnly ? "our list" : $"our list with {Name}";

	public string MenuName => $"More for {Called}";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsInvited), nameof(CanLeave), nameof(Line))]
	public partial OurListState State { get; set; }

	/// <summary>How many titles are on it, shown or not.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Line))]
	public partial int Count { get; set; }

	/// <summary>The friend asks; the page has a yes and a no.</summary>
	public bool IsInvited => State == OurListState.Invited;

	/// <summary>There is a list to leave.</summary>
	public bool CanLeave => State is OurListState.Waiting or OurListState.Shared or OurListState.TheyLeft;

	/// <summary>What leaving does, on the button that does it: a friend who hasn't said yes, or has left, keeps nothing of it.</summary>
	public string LeaveText => $"Leave. It goes from this PC{State switch
	{
		OurListState.Shared => $"; {Name} keeps their own copy",
		OurListState.Waiting => $", and {Name} isn't asked any more",
		_ => "",
	}}.";

	/// <summary>Said once it is left.</summary>
	internal string LeftText => State switch
	{
		OurListState.Shared => $"You left the list. {Name} keeps their own copy.",
		OurListState.Waiting => $"The list is gone, and {Name} isn't asked any more.",
		_ => $"The list is gone from this PC. {Name} had left it.",
	};

	/// <summary>", for Sam too": only while they are on the list.</summary>
	internal string ForThemToo => State == OurListState.Shared ? $", for {Name} too" : "";

	public string AcceptName => $"Keep a list with {Name}";

	public string DeclineName => $"Don't keep a list with {Name}";

	/// <summary>Where the list stands; while both are in, how many titles it has.</summary>
	public string Line => State switch
	{
		OurListState.None => $"Films and shows you both want to see. Add one from its menu; {Name} is asked once.",
		OurListState.Invited => $"{Name} wants to keep a list with you{(Count > 0 ? $", with {Titles(Count)} on it" : "")}. You would both see it and change it.",
		OurListState.Waiting => $"{Name} hasn't said yes yet. The question is on their Friends page, if their Nixie has lists.",
		OurListState.TheyLeft => $"{Name} left this list. What is on it stays here; adding a title asks them again.",
		_ when Count == 0 => "Nothing is on it now. Add a film or show from its menu.",
		_ when Count >= SharedList.MaxTitles => $"{Titles(Count)}, as many as it holds. When you and {Name} add more than that between you, the ones added first drop off.",
		_ => Titles(Count),
	};

	private static string Titles(int count) => count == 1 ? "1 title" : $"{count} titles";

	/// <summary>The posters on screen.</summary>
	public ObservableCollection<OurTitle> Shown { get; } = [];

	/// <summary>Every title that may be named.</summary>
	internal IReadOnlyList<OurTitle> All { get; set; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasMore))]
	public partial bool ShowsAll { get; set; }

	public bool HasMore => !ShowsAll && All.Count > First;

	public string MoreText => $"Show all {All.Count}";

	/// <summary>For Narrator: which list, as each friend has one.</summary>
	public string MoreName => $"{MoreText} on {Called}";

	/// <summary>Titles this profile may not read the names of (its age limit), or that it couldn't be told of: they aren't shown, and the page says so.</summary>
	[ObservableProperty]
	public partial bool SomeHidden { get; set; }

	public string SomeHiddenText => "Some titles on it are hidden.";

	internal void Show()
	{
		RowsInPlace.Update(Shown, [.. ShowsAll ? All : All.Take(First)], t => (t.Entry.Title, t.Entry.By), (old, now) => old.ToString() == now.ToString() && old.RemoveName == now.RemoveName);
		OnPropertyChanged(nameof(HasMore));
		OnPropertyChanged(nameof(MoreText));
		OnPropertyChanged(nameof(MoreName));
	}

	public override string ToString() => $"{Heading}. {Line}";
}

/// <summary>Nixie 1.24 (friends): "Our list" on the Friends page.</summary>
public sealed partial class FriendsViewModel
{
	/// <summary>The lists with friends that there are, or that are asked for; with one friend theirs is there from the start, to say what it is.</summary>
	public ObservableCollection<OurListRow> Lists { get; } = [];

	public bool HasLists => Lists.Count > 0;

	private void ReloadLists()
	{
		var friends = presence is { IsOn: true } ? (inbox?.Book?.CanSuggestTo() ?? []).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList() : [];
		var now = friends.Select(f => (Friend: f, List: presence!.ListWith(f)))
			.Where(l => l.List.State != OurListState.None || (friends.Count == 1 && presence!.CanList(l.Friend))).ToList();
		RowsInPlace.Update(Lists, [.. now.Select(l => new OurListRow(l.Friend))], r => (r.FriendId, r.Name), (_, _) => true);
		var readable = NamesOf([.. now.Where(l => l.List.State != OurListState.Invited).SelectMany(l => l.List.Titles).Select(t => t.Title)]);
		foreach (var (row, (_, list)) in Lists.Zip(now))
		{
			(row.IsOnly, row.State, row.Count) = (now.Count == 1, list.State, list.Titles.Count);
			var before = row.All.ToDictionary(t => t.Entry.Title);
			List<OurTitle> all = [];
			var hidden = false;
			foreach (var entry in list.State == OurListState.Invited ? [] : list.Titles)
			{
				if (readable(entry.Title) is not { } name)
				{
					hidden |= _statusNames.ContainsKey(entry.Title) || _statusNoAnswer.Contains(entry.Title); // it may not be named, or that couldn't be told. While it is asked nothing is said of it
					continue;
				}

				var title = entry.Title with { Name = name };
				all.Add(new OurTitle(entry, before.TryGetValue(entry.Title, out var old) && old.Title.Title == title ? old.Title : new FriendTitle(title), row,
					entry.By == inbox!.Book?.Me.Me.Id ? "Added by you" : entry.By == row.FriendId ? $"Added by {row.Name}" : "") { CanWatch = CanWatch });
			}

			(row.All, row.SomeHidden) = (all, hidden);
			row.Show();
		}

		OnPropertyChanged(nameof(HasLists));
	}

	[RelayCommand]
	private static void ShowAll(OurListRow? list)
	{
		if (list is not null)
		{
			list.ShowsAll = true;
			list.Show();
		}
	}

	/// <summary>"Add to our list" on a suggestion: the list with the friend who sent it.</summary>
	[RelayCommand]
	private async Task AddToList(SuggestedTitle? title)
	{
		if (title is null || presence is null || inbox?.Book?.CanSuggestTo().FirstOrDefault(f => f.Id == title.From.FromId) is not { } friend)
		{
			return;
		}

		ClearUndo();
		Notice = await OurListActions.AddAsync(presence, friend, title.Title.Title);
		Reload();
	}

	[RelayCommand]
	private async Task RemoveFromList(OurTitle? title)
	{
		if (title is null || presence is null)
		{
			return;
		}

		var (list, name, too) = (title.List, title.Title.Name, title.List.ForThemToo);
		var (was, problem) = await presence.RemoveFromListAsync(list.Friend, title.Entry.Title);
		if (was is null)
		{
			Notice = problem ?? $"{name} was off the list already.";
			Reload();
			return;
		}

		SetUndo("Undo remove", async () => await presence.RestoreToListAsync(list.Friend, was) ?? $"{name} is back on the list.");
		Notice = $"Removed {name} from {list.Called}{too}.{(problem is null ? "" : " " + problem)}";
		Reload();
	}

	[RelayCommand]
	private Task AcceptList(OurListRow? list) => Change(list, () => presence!.AcceptListAsync(list!.Friend), $"You and {list?.Name} keep this list together now.");

	[RelayCommand]
	private Task DeclineList(OurListRow? list) => Change(list, () => presence!.DeclineListAsync(list!.Friend), $"No list with {list?.Name}. They aren't told.");

	[RelayCommand]
	private Task LeaveList(OurListRow? list) => Change(list, () => presence!.LeaveListAsync(list!.Friend), list?.LeftText ?? "");

	private async Task Change(OurListRow? list, Func<Task<string?>> change, string done)
	{
		if (list is null || presence is null)
		{
			return;
		}

		ClearUndo();
		Notice = await change() switch
		{
			null => done,
			FriendPresence.ListNotKeptText => $"{done} {FriendPresence.ListNotKeptText}",
			var problem => problem,
		};
		Reload();
	}

	/// <summary>
	/// The names this profile may read of a list's titles, all asked in one question; null for one that isn't known yet or may not be named. The page
	/// is drawn again when the answer is in.
	/// </summary>
	private Func<PackTitle, string?> NamesOf(IReadOnlyCollection<PackTitle> titles)
	{
		if (names is null || names.IsOpen)
		{
			return t => t.Name;
		}

		AskNames([.. titles.Where(_statusAsked.Add)]);
		return t => _statusNames.GetValueOrDefault(t);
	}
}
