using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social;

/// <summary>A friend in the list.</summary>
public sealed partial class FriendRow(string id, string name, string note = "") : ObservableObject
{
	public string Id => id;

	public string Name => name;

	/// <summary>Changes in the row that is shown ("Hasn't added you yet" until they do).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNote))]
	public partial string Note { get; set; } = note;

	public bool HasNote => Note.Length > 0;

	public string RemoveName => $"Remove {Name}";

	public override string ToString() => Name;
}

/// <summary>1.21 (friend inbox): somebody who opened this PC's link and asks to be added.</summary>
public sealed record AskingRow(AddQuestion Question)
{
	public string Text => Question.Text;

	public string Detail => $"{Question.Detail} Their key: {Question.Person?.Fingerprint}";

	public string AddName => $"Answer {Question.Person?.Name}";

	public string DeclineName => $"Don't add {Question.Person?.Name}";

	public override string ToString() => $"{Text} {Detail}";
}

/// <summary>One suggestion: who sent it, the note, and the titles (by name; the library match is added by the page).</summary>
/// <param name="named">The titles the profile may read (<see cref="SuggestionNames"/>); null: all. Under a limit the note is never shown: it can name any film.</param>
public sealed class SuggestionRow(InboxItem item, string fromName, IReadOnlyList<PackTitle>? named = null)
{
	public string PackId => item.PackId;

	public string From { get; } = fromName;

	public string Note => named is null ? item.Pack.Note ?? "" : "";

	public bool HasNote => Note.Length > 0;

	public bool HasHidden => Titles.Count < item.Pack.Titles.Count;

	/// <summary>Said in place of the titles when none of them may be named; the row is there to be dismissed.</summary>
	public string HiddenText => item.Pack.Titles.Count == 1 ? "1 title, hidden" : $"{item.Pack.Titles.Count} titles, hidden";

	public bool IsHidden => Titles.Count == 0;

	public bool IsNew => !item.Seen;

	public IReadOnlyList<PackTitle> Titles { get; } = named ?? item.Pack.Titles;

	public string TitlesText => string.Join(", ", Titles.Select(t => t.Year is { } y ? $"{t.Name} ({y})" : t.Name));

	public string Heading => $"From {From}";

	/// <summary>The card's own name for Narrator: the whole reading, not the class.</summary>
	public string FullName => ToString();

	public string DismissName => $"Dismiss the suggestion from {From}";

	/// <summary>What Narrator reads for the row.</summary>
	public override string ToString() => $"{Heading}{(HasNote ? ": " + Note : "")}. {(IsHidden ? HiddenText : TitlesText)}";
}

/// <summary>
/// Nixie 1.19 (social): the Friends page. Everything is kept on this PC; a code or a suggestion goes to a friend the way the user
/// sends it (a chat, an email). Text for the user is short and plain: what happened, and what to do.
/// </summary>
public sealed partial class FriendsViewModel(SocialStore store, INavigationServiceCore? navigation = null, TimeProvider? time = null, FriendInbox? inbox = null, SuggestionNames? names = null) : ObservableObject
{
	private readonly ScreenThread _screen = new();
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

	// ---- 1.21 (friend inbox): adding by link, and who asks

	public ObservableCollection<AskingRow> Asking { get; } = [];

	public bool HasAsking => Asking.Count > 0;

	/// <summary>1.21.1: a request came while <see cref="FriendRequests.MaxAsking"/> others waited, and is gone; said until Nixie closes.</summary>
	public bool AskMissed => inbox?.Book?.AskMissed == true;

	public string AskMissedText => $"Someone else asked to be added while {FriendRequests.MaxAsking} people were waiting, and that request is gone. If you expected a friend, open their link to add them.";

	public bool ShowsAsking => HasAsking || AskMissed;

	/// <summary>The inbox runs: this PC has a link to give.</summary>
	public bool HasLink => MyLink.Length > 0;

	/// <summary>There is an inbox to turn on (Settings).</summary>
	public bool InboxIsOff => inbox is { Enabled: false };

	public string InboxStatus => inbox?.StatusText ?? "";

	public bool ShowsInboxStatus => inbox is { Enabled: true };

	public string MyLink => inbox?.Book is { } book ? FriendLink.ToPageLink(FriendLink.Site, book.Me.Me) : "";

	public string MyKey => inbox?.Book is { } book ? $"Your key: {book.Me.Me.Fingerprint}" : "";

	public string Intro => inbox is { Enabled: true }
		? "Swap titles with friends. What you send through the friend inbox is sealed, so only that friend can read it."
		: "Swap titles with friends. Codes go through your own chat or email. Nothing is sent to a server.";

	/// <summary>What to say once the link is on the clipboard.</summary>
	public string LinkCopied => string.Equals(inbox?.Book?.Me.Me.Name, DefaultName, StringComparison.Ordinal)
		? $"Your link is copied, but it calls you \"{DefaultName}\". Save your name and copy it again, so your friend knows who it is."
		: "Your link is copied. Send it only to a friend: whoever has it can ask to be added.";

	private void OnInboxChanged() => _screen.Run(Reload);

	/// <summary>Asks "Add Sam?" in a window of its own; a no changes nothing.</summary>
	[RelayCommand]
	private async Task Answer(AddQuestion? question)
	{
		if (question is not null && AddFriendViewModel.ShowScreen is { } show && await show(question) is { } said)
		{
			Notice = said;
			Reload();
		}
	}

	[RelayCommand]
	private async Task Decline(AddQuestion? question)
	{
		if (question?.Person is { } person && inbox?.Book is { } book)
		{
			Notice = await Task.Run(() => book.Decline(question)) ? $"{person.Name} isn't added, and isn't told. They can't ask again; opening their link still adds them." : FriendRequests.NotSavedText;
			Reload();
		}
	}

	[RelayCommand]
	private void OpenSettings() => navigation?.NavigateTo<SettingsViewModel>();

	// ---- end 1.21

	// ---- a profile's age limit (SuggestionNames)

	private NameCheck? _check;
	private HashSet<PackTitle> _checked = [];
	private HashSet<PackTitle> _answered = [];
	private CancellationTokenSource? _checking;

	/// <summary>Titles are left out for the profile's age limit, or because it couldn't be told whether they must be.</summary>
	[ObservableProperty]
	public partial bool SomeHidden { get; set; }

	public string SomeHiddenText => "Some suggestions are hidden.";

	/// <summary>The answer isn't here yet: neither names nor that some are hidden.</summary>
	public bool IsCheckingNames { get; private set; }

	public bool ShowsSuggestionsEmpty => !HasSuggestions && !SomeHidden;

	private IReadOnlyList<SuggestionRow> SuggestionRows(IReadOnlyList<FriendRow> friends)
	{
		var items = store.Inbox();
		var open = names is null || names.IsOpen || _check is { Open: true };
		if (!open)
		{
			CheckNames([.. items.SelectMany(i => i.Pack.Titles)]);
		}

		var rows = items.Select(item => new SuggestionRow(item, friends.FirstOrDefault(f => f.Id == item.FromId)?.Name ?? item.FromName ?? "a friend",
			open ? null : [.. item.Pack.Titles.Where(t => _check?.Names?.ContainsKey(t) == true).Select(t => t with { Name = _check!.Names![t] })])).ToList();
		if (!open)
		{
			var waiting = items.Where(i => !i.Pack.Titles.All(_answered.Contains)).Select(i => i.PackId).ToHashSet();
			rows.RemoveAll(r => waiting.Contains(r.PackId));
		}

		IsCheckingNames = rows.Count == 0 && items.Count > 0;
		SomeHidden = rows.Any(r => r.HasHidden);
		return rows;
	}

	// once a visit, and again for titles that came since
	private void CheckNames(HashSet<PackTitle> titles)
	{
		if (titles.Count == 0 || titles.IsSubsetOf(_checked))
		{
			return;
		}

		_checked = titles;
		_checking?.Cancel();
		var checking = _checking = new CancellationTokenSource();
		_ = CheckAsync();

		async Task CheckAsync()
		{
			var check = await Task.Run(() => names!.CheckAsync(titles, checking.Token)).ConfigureAwait(false);
			_screen.Run(() =>
			{
				if (_checking == checking && !checking.IsCancellationRequested)
				{
					(_check, _answered) = (check, titles);
					Reload();
				}
			});
		}
	}

	private void OnTitlesRead() => _screen.Run(() =>
	{
		if (_check is { Open: false, Names: null })
		{
			_checked = [];
			Reload();
		}
	});

	private void OnLimitsChanged() => _screen.Run(() =>
	{
		_checking?.Cancel();
		(_check, _checked, _answered) = (null, [], []);
		Reload(); // no name stays while it is checked again
	});

	// the names shown are the last profile's; the new one's page asks for its own
	private void OnProfileChanged() => _screen.Run(() =>
	{
		_checking?.Cancel();
		_checking = null;
		(_check, _answered) = (null, []);
		_checked = [.. store.Inbox().SelectMany(i => i.Pack.Titles)];
		Suggestions.Clear();
		Reload();
	});

	private void StopNames()
	{
		_checking?.Cancel();
		_checking = null;
		if (names is not null)
		{
			names.ProfileChanged -= OnProfileChanged;
			names.TitlesRead -= OnTitlesRead;
			names.LimitsChanged -= OnLimitsChanged;
		}
	}

	[ObservableProperty]
	public partial bool HasUndo { get; set; }

	public bool HasFriends => Friends.Count > 0;

	public bool HasSuggestions => Suggestions.Count > 0;

	public string FriendsEmpty => "No friends yet. Paste a friend's code above to add them.";

	public string SuggestionsEmpty => IsCheckingNames ? "Loading suggestions." : HasLink ? "Nothing from friends yet. What they send shows here." : HasFriends ? "Nothing from friends yet. Paste what they send you." : "Add a friend first, then paste what they send you.";

	public void Load()
	{
		var me = store.Identity(DefaultName);
		MyName = me.Name;
		MyCode = me.Me.ToCode();
		if (inbox is not null)
		{
			inbox.Changed -= OnInboxChanged;
			inbox.Changed += OnInboxChanged;
		}

		if (names is not null)
		{
			StopNames();
			(_check, _checked, _answered) = (null, [], []);
			names.ProfileChanged += OnProfileChanged;
			names.TitlesRead += OnTitlesRead;
			names.LimitsChanged += OnLimitsChanged;
		}

		Reload();
		if (store.TakeIdentityNotice() is { } changed)
		{
			Notice = changed; // said once: the key couldn't be read back, so friends who hold the old code need the new one
		}
	}

	private void Reload()
	{
		var friends = store.Friends();
		var mutual = (inbox?.Book?.CanSuggestTo() ?? []).Select(f => f.Id).ToHashSet();
		var rows = friends.Select(f => new FriendRow(f.Id, f.Name))
			.Concat((inbox?.Book?.Friends() ?? []).Select(f => new FriendRow(f.Id, f.Name, mutual.Contains(f.Id) ? "In your friend inbox" : "Hasn't added you yet")))
			.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
		RowsInPlace.Update(Friends, rows, r => (r.Id, r.Name), (old, now) =>
		{
			old.Note = now.Note;
			return true;
		});
		RowsInPlace.Update(Asking, [.. (inbox?.Book?.Asking() ?? []).Select(q => new AskingRow(q))], r => r.Question.Person?.Fingerprint, (old, now) => old.ToString() == now.ToString());
		RowsInPlace.Update(Suggestions, SuggestionRows(rows),
			r => r.PackId, (old, now) => old.IsNew == now.IsNew && old.ToString() == now.ToString());

		OnPropertyChanged(nameof(HasFriends));
		OnPropertyChanged(nameof(HasSuggestions));
		OnPropertyChanged(nameof(ShowsSuggestionsEmpty));
		OnPropertyChanged(nameof(SuggestionsEmpty));
		OnPropertyChanged(nameof(HasAsking));
		OnPropertyChanged(nameof(AskMissed));
		OnPropertyChanged(nameof(ShowsAsking));
		OnPropertyChanged(nameof(HasLink));
		OnPropertyChanged(nameof(InboxIsOff));
		OnPropertyChanged(nameof(InboxStatus));
		OnPropertyChanged(nameof(ShowsInboxStatus));
		OnPropertyChanged(nameof(MyLink));
		OnPropertyChanged(nameof(MyKey));
		OnPropertyChanged(nameof(Intro));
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

		inbox?.Book?.Rename(name);
		Load();
		Notice = "Name saved. Send your friends your new code.";
	}

	/// <summary>One box takes all: a friend code adds the friend, a suggestion is read into the inbox, a friend link asks first (1.21).</summary>
	[RelayCommand]
	private async Task Paste(string? text)
	{
		HasUndo = false;
		var trimmed = PastedCode.Join(text);
		if (trimmed.Length == 0)
		{
			Notice = "Paste a friend's code or a suggestion first.";
			return;
		}

		if (inbox is not null && FriendLink.TryParse(trimmed) is { } person && (person.Inbox is not null || !trimmed.StartsWith(Friend.Prefix, StringComparison.Ordinal)))
		{
			Notice = "";
			await Answer(inbox.Ask(trimmed));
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
	private async Task RemoveFriend(string? friendId)
	{
		if (friendId is null)
		{
			return;
		}

		if (inbox?.Book is { } book && book.Friends().FirstOrDefault(f => f.Id == friendId) is { } theirs && !await Task.Run(() => book.Remove(theirs))) // the disk and DPAPI
		{
			Notice = FriendRequests.NotSavedText;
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
		if (inbox is not null)
		{
			inbox.Changed -= OnInboxChanged;
		}

		StopNames();
		store.MarkAllSeen();
		HasUndo = false;
		_undoPackId = null;
	}
}
