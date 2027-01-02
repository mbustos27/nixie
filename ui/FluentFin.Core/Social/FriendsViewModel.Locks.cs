using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Locks;

namespace FluentFin.Core.Social;

/// <summary>A title two friends watch only together, or are asked to.</summary>
public sealed partial class LockRow(LockEntry entry) : ObservableObject
{
	internal LockEntry Entry { get; set; } = entry;

	internal string Key => $"{entry.Id}|{entry.FriendId}";

	/// <summary>Its name, for who may read it.</summary>
	[ObservableProperty]
	public partial string Name { get; set; } = "";

	[ObservableProperty]
	public partial string Line { get; set; } = "";

	/// <summary>The friend waits for an answer here.</summary>
	[ObservableProperty]
	public partial bool IsQuestion { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasFirst), nameof(FirstText), nameof(FirstName), nameof(HasSecond), nameof(SecondText), nameof(SecondName))]
	internal partial IReadOnlyList<LockOffer> Offers { get; set; } = [];

	public bool HasFirst => Offers.Count > 0;

	public string FirstText => HasFirst ? Offers[0].Text : "";

	/// <summary>For Narrator: about which title.</summary>
	public string FirstName => $"{FirstText}: {Name}";

	public bool HasSecond => Offers.Count > 1;

	public string SecondText => HasSecond ? Offers[1].Text : "";

	public string SecondName => $"{SecondText}: {Name}";

	partial void OnNameChanged(string value)
	{
		OnPropertyChanged(nameof(FirstName));
		OnPropertyChanged(nameof(SecondName));
	}

	public override string ToString() => $"{Name}. {Line}";
}

/// <summary>The titles of one friend, as a part of the Friends page.</summary>
public sealed class LocksWithFriend(string friendId, string name)
{
	internal string FriendId => friendId;

	internal string Name => name;

	public string Heading => $"Only together with {name}";

	public ObservableCollection<LockRow> Rows { get; } = [];

	public override string ToString() => Heading;
}

/// <summary>Nixie 1.26 (Watch together lock): what is watched only together, on the Friends page. It is there also while Friends is off.</summary>
public sealed partial class FriendsViewModel
{
	private WatchLocks? _locks;

	/// <summary>The app's; a test gives its own.</summary>
	internal WatchLocks? Locks
	{
		get => _locks ?? WatchLocks.App;
		set => _locks = value;
	}

	/// <summary>One for each friend something is locked with, or asked.</summary>
	public ObservableCollection<LocksWithFriend> TogetherOnly { get; } = [];

	public bool HasTogetherOnly => TogetherOnly.Count > 0;

	private void ReloadLocks()
	{
		var all = Locks is { } locks ? locks.Live.Where(locks.Concerns).ToList() : [];
		var now = _time.GetUtcNow();
		var readable = NamesOf([.. all.Select(e => e.Title)]);
		var friends = all.GroupBy(e => e.FriendId).Select(g => (Id: g.Key, Name: g.First().FriendName, Entries: g.ToList())).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
		RowsInPlace.Update(TogetherOnly, [.. friends.Select(f => new LocksWithFriend(f.Id, f.Name))], f => (f.FriendId, f.Name), (_, _) => true);
		foreach (var (shown, friend) in TogetherOnly.Zip(friends))
		{
			var entries = friend.Entries.OrderBy(e => e.State is LockState.Question or LockState.EndQuestion ? 0 : 1).ThenBy(e => e.Title.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
			RowsInPlace.Update(shown.Rows, [.. entries.Select(e => new LockRow(e))], r => r.Key, (_, _) => true);
			foreach (var (row, entry) in shown.Rows.Zip(entries))
			{
				row.Entry = entry;
				row.Name = readable(entry.Title) ?? (entry.Title.Kind == PackTitle.Movie ? "A film" : "A show");
				(row.Line, row.IsQuestion, row.Offers) = (Locks!.LineOf(entry, now), entry.State is LockState.Question or LockState.EndQuestion, WatchLockText.Offers(entry, now));
			}
		}

		OnPropertyChanged(nameof(HasTogetherOnly));
	}

	[RelayCommand]
	private void LockFirst(LockRow? row) => Act(row, 0);

	[RelayCommand]
	private void LockSecond(LockRow? row) => Act(row, 1);

	private void Act(LockRow? row, int which)
	{
		if (row is null || Locks is not { } locks || row.Offers.Count <= which)
		{
			return;
		}

		ClearUndo();
		Notice = WatchLockActions.Do(locks, row.Entry, row.Offers[which].Verb);
		Reload();
	}
}
