using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FluentFin.Core.Social;

/// <summary>A friend in the list.</summary>
public sealed record FriendRow(string Id, string Name)
{
	public string RemoveName => $"Remove {Name}";

	public override string ToString() => Name;
}

/// <summary>One suggestion: who sent it, the note, and the titles (by name; the library match is added by the page).</summary>
public sealed class SuggestionRow(InboxItem item, string fromName)
{
	public string PackId => item.PackId;

	public string From { get; } = fromName;

	public string Note => item.Pack.Note ?? "";

	public bool HasNote => !string.IsNullOrEmpty(item.Pack.Note);

	public bool IsNew => !item.Seen;

	public IReadOnlyList<PackTitle> Titles => item.Pack.Titles;

	public string TitlesText => string.Join(", ", item.Pack.Titles.Select(t => t.Year is { } y ? $"{t.Name} ({y})" : t.Name));

	public string Heading => $"From {From}";

	/// <summary>The card's own name for Narrator: the whole reading, not the class.</summary>
	public string FullName => ToString();

	public string DismissName => $"Dismiss the suggestion from {From}";

	/// <summary>What Narrator reads for the row.</summary>
	public override string ToString() => $"{Heading}{(HasNote ? ": " + Note : "")}. {TitlesText}";
}

/// <summary>
/// Nixie 1.19 (social): the Friends page. Everything is kept on this PC; a code or a suggestion goes to a friend the way the user
/// sends it (a chat, an email). Text for the user is short and plain: what happened, and what to do.
/// </summary>
public sealed partial class FriendsViewModel(SocialStore store, INavigationServiceCore? navigation = null, TimeProvider? time = null) : ObservableObject
{
	private readonly TimeProvider _time = time ?? TimeProvider.System;
	private string? _undoPackId;

	public const string DefaultName = "Me";

	public ObservableCollection<FriendRow> Friends { get; } = [];

	public ObservableCollection<SuggestionRow> Suggestions { get; } = [];

	[ObservableProperty]
	public partial string MyName { get; set; } = DefaultName;

	[ObservableProperty]
	public partial string MyCode { get; set; } = "";

	/// <summary>The one line the page says after the last thing the user did ("Added Sam.", "That code isn't a Nixie friend code.").</summary>
	[ObservableProperty]
	public partial string Notice { get; set; } = "";

	[ObservableProperty]
	public partial bool HasUndo { get; set; }

	public bool HasFriends => Friends.Count > 0;

	public bool HasSuggestions => Suggestions.Count > 0;

	public string FriendsEmpty => "No friends yet. Paste a friend's code above to add them.";

	public string SuggestionsEmpty => HasFriends ? "Nothing from friends yet. Paste what they send you." : "Add a friend first, then paste what they send you.";

	public void Load()
	{
		var me = store.Identity(DefaultName);
		MyName = me.Name;
		MyCode = me.Me.ToCode();
		Reload();
		if (store.TakeIdentityNotice() is { } changed)
		{
			Notice = changed; // said once: the key couldn't be read back, so friends who hold the old code need the new one
		}
	}

	private void Reload()
	{
		var friends = store.Friends();
		Friends.Clear();
		foreach (var friend in friends.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
		{
			Friends.Add(new FriendRow(friend.Id, friend.Name));
		}

		Suggestions.Clear();
		foreach (var item in store.Inbox())
		{
			Suggestions.Add(new SuggestionRow(item, friends.FirstOrDefault(f => f.Id == item.FromId)?.Name ?? "a friend"));
		}

		OnPropertyChanged(nameof(HasFriends));
		OnPropertyChanged(nameof(HasSuggestions));
		OnPropertyChanged(nameof(SuggestionsEmpty));
	}

	/// <summary>Saves the name in the friend code. The code changes with it, so say so.</summary>
	[RelayCommand]
	private void SaveName(string? name)
	{
		if (!store.SetMyName(name))
		{
			Notice = "Type a name your friends know you by.";
			return;
		}

		Load();
		Notice = "Name saved. Send your friends your new code.";
	}

	/// <summary>One box takes both: a friend code adds the friend, a suggestion is read into the inbox.</summary>
	[RelayCommand]
	private void Paste(string? text)
	{
		HasUndo = false;
		var trimmed = (text ?? "").Trim();
		if (trimmed.Length == 0)
		{
			Notice = "Paste a friend's code or a suggestion first.";
			return;
		}

		if (trimmed.StartsWith(Friend.Prefix, StringComparison.Ordinal))
		{
			var friend = Friend.TryParse(trimmed);
			var me = store.Identity(DefaultName).Me;
			if (friend is null)
			{
				Notice = "That friend code is cut off or damaged. Ask for it again.";
			}
			else if (friend.Id == me.Id)
			{
				Notice = "That's your own code. Send it to a friend instead.";
			}
			else if (!store.AddFriend(trimmed, me))
			{
				Notice = $"You can't add more than {SocialStore.MaxFriends} friends.";
			}
			else
			{
				Notice = store.SaveFailed ? $"Added {friend.Name}, but Nixie couldn't save it on this PC. It will be gone when Nixie closes." : $"Added {friend.Name}.";
			}

			Reload();
			return;
		}

		var result = store.Receive(trimmed, _time.GetUtcNow());
		Notice = !result.IsOk ? result.Error ?? "That isn't a Nixie code."
			: result.Duplicate ? $"Already had these from {result.From!.Name}."
			: store.SaveFailed ? $"Got {result.Pack!.Titles.Count} from {result.From!.Name}, but Nixie couldn't save it on this PC."
			: $"Got {result.Pack!.Titles.Count} {(result.Pack.Titles.Count == 1 ? "title" : "titles")} from {result.From!.Name}.";
		Reload();
	}

	/// <summary>Opens search on the title's name: the title is found in this PC's own server by its name, whatever server the friend uses.</summary>
	[RelayCommand]
	private void Find(PackTitle? title)
	{
		if (title is not null && navigation is not null)
		{
			navigation.NavigateTo<SearchResultsViewModel>(title.Name);
		}
	}

	[RelayCommand]
	private void RemoveFriend(string? friendId)
	{
		if (friendId is null)
		{
			return;
		}

		store.RemoveFriend(friendId);
		HasUndo = false;
		Notice = "Friend removed, with what they sent.";
		Reload();
	}

	[RelayCommand]
	private void Dismiss(string? packId)
	{
		if (packId is null)
		{
			return;
		}

		store.Dismiss(packId);
		_undoPackId = packId;
		HasUndo = true;
		Notice = "Suggestion dismissed.";
		Reload();
	}

	[RelayCommand]
	private void UndoDismiss()
	{
		if (_undoPackId is { } id)
		{
			store.Undismiss(id);
		}

		_undoPackId = null;
		HasUndo = false;
		Notice = "Suggestion back.";
		Reload();
	}

	/// <summary>Leaving the page: the new ones count as seen, and Undo goes.</summary>
	public void Leave()
	{
		store.MarkAllSeen();
		HasUndo = false;
		_undoPackId = null;
	}
}
