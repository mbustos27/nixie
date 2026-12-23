using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Social;

/// <summary>1.23: what a friend's card shows of where they are. <see cref="None"/>: they share nothing, or status is off.</summary>
public enum FriendStatusKind { None, Offline, Away, Online, Watching }

/// <summary>1.23: one choice of a friend's "Share with Sam" menu.</summary>
public sealed record FriendShare(string FriendId, ShareLevel Level)
{
	/// <summary>The menu's words for each level, least first.</summary>
	public static IReadOnlyList<(ShareLevel Level, string Text, string Detail)> Choices { get; } =
	[
		(ShareLevel.Nothing, "Nothing", "They see nothing of your status."),
		(ShareLevel.Online, "Online status", "They see Online or Away, never a title."),
		(ShareLevel.Watching, "What I'm watching", "They see Online or Away, and the title that plays here when it has a public id (TMDb, IMDb or TheTVDB)."),
	];

	/// <summary>
	/// Said in the menu, in the notice and on the card while the signed-in profile's titles are held back: "What I'm watching" then shares that something plays, and never what.
	/// It speaks of friend status only. A Watch together invite made from a title is the person's own act for one chosen friend, and carries that title's public ids from any profile.
	/// </summary>
	public const string NoTitlesText = "Friend status never sends a title from a profile with an age limit: they see Watching, without the title.";
}

/// <summary>A friend in the list: a card with their initial, their name, one status line and the row's actions.</summary>
public sealed partial class FriendRow(string id, string name, string note = "") : ObservableObject
{
	public string Id => id;

	public string Name => name;

	/// <summary>The letter in the card's circle.</summary>
	public string Initial { get; } = System.Globalization.StringInfo.GetNextTextElement(name.TrimStart()) is { Length: > 0 } first ? first.ToUpper(System.Globalization.CultureInfo.CurrentCulture) : "?";

	/// <summary>1.23: the friend's inbox address; null for a friend added by a 1.19 code, who has no inbox.</summary>
	public InboxAddress? Address { get; init; }

	/// <summary>Changes in the row that is shown ("Hasn't added you yet" until they do).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNote), nameof(Line), nameof(FullName))]
	public partial string Note { get; set; } = note;

	public bool HasNote => Note.Length > 0;

	/// <summary>1.23: "Online", "Away", "Watching Heat"; empty when they share nothing.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Line), nameof(FullName))]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsOnline), nameof(IsAway))]
	public partial FriendStatusKind Kind { get; set; }

	/// <summary>The dot on the circle; the line says the same in words.</summary>
	public bool IsOnline => Kind is FriendStatusKind.Online or FriendStatusKind.Watching;

	public bool IsAway => Kind == FriendStatusKind.Away;

	/// <summary>The title they watch, when this profile may read its name: the menu offers to find it.</summary>
	[ObservableProperty]
	public partial PackTitle? Watching { get; set; }

	/// <summary>The card's one status line: where they are when they share it, else how the friendship stands.</summary>
	public string Line => Status.Length > 0 ? Status : Note;

	/// <summary>What this PC shares with them; the menu's checked choice.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(HasSharing), nameof(FullName))]
	public partial ShareLevel Share { get; set; }

	/// <summary>Their Nixie took what is shared at the last try. Until then the card doesn't say they see it: they may be on an older Nixie, have friend status off, or have no place left.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(FullName))]
	public partial bool Reaches { get; set; }

	/// <summary>This PC's status isn't getting to the friend inbox's server now (<see cref="FriendPresence.NoLine"/>): the card says that, and doesn't put it on the friend.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(FullName))]
	public partial bool NoLine { get; set; }

	/// <summary>Said on a friend's card while this PC's status can't get out.</summary>
	public const string NoLineText = "Not shared right now: Nixie can't reach the friend inbox's server";

	/// <summary>Status can be shared with them: added on both sides, with status on.</summary>
	[ObservableProperty]
	public partial bool CanShare { get; set; }

	/// <summary>The signed-in profile's titles are held back (an age limit): "What I'm watching" shares that something plays, never what.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(FullName))]
	public partial bool NoTitles { get; set; }

	/// <summary>Said on the card whenever something is shared with them, so it is never shared unseen; that they see it, only once their Nixie took it.</summary>
	public string Sharing => Share switch
	{
		ShareLevel.Nothing => "",
		_ when NoLine => NoLineText,
		_ when !Reaches => $"Shared once {Name}'s Nixie allows it",
		ShareLevel.Online => "Sees when you're online",
		ShareLevel.Watching when NoTitles => "Sees when you're online and that you're watching, never the title",
		ShareLevel.Watching => "Sees when you're online and what you're watching",
		_ => "",
	};

	public bool HasSharing => Sharing.Length > 0;

	public string RemoveName => $"Remove {Name}";

	public string ShareName => $"Share with {Name}";

	/// <summary>The "..." button's name.</summary>
	public string MenuName => $"More for {Name}";

	/// <summary>The card's own name for Narrator: the whole reading.</summary>
	public string FullName => $"{Name}{(Line.Length > 0 ? ", " + Line : "")}{(HasSharing ? ". " + Sharing : "")}";

	public override string ToString() => Name;
}

/// <summary>1.21 (friend inbox): somebody who opened this PC's link and asks to be added.</summary>
public sealed record AskingRow(AddQuestion Question)
{
	public string Text => Question.Text;

	public string Detail => $"{Question.Detail} Their key: {Question.Person?.Fingerprint}";

	public string Name => Question.Person?.Name ?? "";

	/// <summary>1.23: the letter in the card's circle.</summary>
	public string Initial => new FriendRow("", Name).Initial;

	/// <summary>The key, to compare with what the friend's own Friends page shows: anyone can type a name.</summary>
	public string Fingerprint => Question.Person?.Fingerprint ?? "";

	/// <summary>1.23: the button says Add; it still asks "Add Sam?" first, with the key.</summary>
	public string AddName => $"Add {Question.Person?.Name}";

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
public sealed partial class FriendsViewModel(SocialStore store, INavigationServiceCore? navigation = null, TimeProvider? time = null, FriendInbox? inbox = null, SuggestionNames? names = null, FriendPresence? presence = null) : ObservableObject
{
	private readonly ScreenThread _screen = new();
	private readonly TimeProvider _time = time ?? TimeProvider.System;
	private Func<Task<string>>? _undo;
	private Action? _undoGone;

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
		? $"Your link is copied, but it calls you \"{DefaultName}\". Set your name under More options and copy it again, so your friend knows who it is."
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

	// ---- 1.23: one "Add a friend" panel, the inbox's switch on the page, and friends' status

	/// <summary>The "Add a friend" panel is open: this PC's link, and the box for a friend's.</summary>
	[ObservableProperty]
	public partial bool IsAdding { get; set; }

	[RelayCommand]
	private void ToggleAdd() => IsAdding = !IsAdding;

	/// <summary>The page has an inbox to switch (the app; a test host may have none).</summary>
	public bool HasInbox => inbox is not null;

	/// <summary>The friend inbox's switch, the same one as in Settings, beside the same line on what its server sees.</summary>
	public bool InboxOn
	{
		get => inbox is { Enabled: true };
		set
		{
			if (inbox is not null && inbox.Enabled != value)
			{
				_ = inbox.SetEnabledAsync(value); // Changed follows, and the page with it
				Reload();
			}
		}
	}

	public string InboxOffLine => "The friend inbox is off. Friends can't be added by link, and what they send doesn't arrive on its own.";

	public string InboxPrivacyLine => FriendInbox.PrivacyLine;

	/// <summary>The inbox's key can't be read: the way on is in Settings (Make a new key).</summary>
	public bool NeedsSettings => inbox?.NeedsNewKey == true;

	/// <summary>The link would call this person "Me".</summary>
	public bool NameIsDefault => string.Equals(MyName, DefaultName, StringComparison.Ordinal);

	public string NameHint => $"Your link calls you \"{DefaultName}\". Set your name under More options, so a friend knows who it is.";

	/// <summary>What sharing a status does and what the relay sees of it; said by the list wherever a choice can be made.</summary>
	public const string SharingText = "A friend sees your status only if you choose it in their menu; nobody does until then. It goes sealed through the friend inbox's server, which sees which keys share and when, so it can tell when your Nixie is open. It can't read the status, a name or a title. Choosing Nothing takes it back: your friend's Nixie is told you're offline, the server stops handing that out within a minute and deletes it within a day.";

	public string SharingLine => SharingText;

	/// <summary>Said by the list while friend status is off: where its switch is. Nothing of it is sent or asked until then.</summary>
	public const string StatusOffText = "Friend status is off, so nobody's status shows and nothing of yours is shared. Its switch is under More options.";

	/// <summary>The line above the friends' cards: what sharing does while friend status is on, and that it is off while it is.</summary>
	public string StatusHint => presence is { IsOn: true } ? SharingText : StatusOffText;

	/// <summary>There is a friend status could be shared with: the line on what that does shows, or the one that says it is off.</summary>
	public bool ShowsSharingLine => presence is not null && inbox is { Enabled: true, Book: { } book } && book.CanSuggestTo().Count > 0;

	/// <summary>There is friend status to switch (More options); it only does something while the inbox is on.</summary>
	public bool HasStatus => presence is not null;

	public bool StatusOn
	{
		get => presence is { Enabled: true };
		set
		{
			if (presence is not null && presence.Enabled != value)
			{
				_ = presence.SetEnabledAsync(value);
				Reload();
			}
		}
	}

	/// <summary>By the switch, which is off until the person turns it on: what turning it on sends, before anything is chosen for a friend.</summary>
	public const string StatusSwitchText = "Off until you turn it on. On, Nixie lets each friend's key (16 at most) leave a sealed status for you on the friend inbox's server, shows where friends are when they share it, and lets you share yours with the friends you pick. Off, Nixie asks that server for no status and takes back what it held: friends are told you're offline, and their keys are no longer let in.";

	public string StatusSwitchLine => StatusSwitchText;

	/// <summary>A choice in a friend's "Share with Sam" menu: kept first, then it counts.</summary>
	[RelayCommand]
	private async Task SetShare(FriendShare? choice)
	{
		if (choice is null || presence is null || Friends.FirstOrDefault(f => f.Id == choice.FriendId) is not { Address: { } to, CanShare: true } row)
		{
			return;
		}

		ClearUndo();
		var problem = await presence.ShareAsync(to, choice.Level);
		var said = choice.Level switch
		{
			// what was chosen, not that they see it: that is on the card once their Nixie took it (FriendRow.Sharing)
			ShareLevel.Online => $"{row.Name} is set to Online status.",
			ShareLevel.Watching when presence.TitlesLimited => $"{row.Name} is set to What I'm watching. {FriendShare.NoTitlesText}",
			ShareLevel.Watching => $"{row.Name} is set to What I'm watching.",
			_ => $"{row.Name} sees nothing of your status now.",
		};
		Notice = problem switch
		{
			null => said,
			FriendPresence.NotKeptText => $"{said} {problem}", // less than before counts although it couldn't be written down
			_ => problem,
		};
		Reload();
	}

	/// <summary>One line for a friend's "Share with" menu while this profile's titles are held back (an age limit); null otherwise.</summary>
	public string? ShareNote => presence is { TitlesLimited: true } ? FriendShare.NoTitlesText : null;

	/// <summary>Opens search on the title a friend is watching, as a suggestion's title does.</summary>
	[RelayCommand]
	private void FindWatching(FriendRow? row) => Find(row?.Watching);

	// a friend's title is named under the same rule as a suggestion's (SuggestionNames): asked once a visit for each title
	private readonly Dictionary<PackTitle, string?> _statusNames = [];
	private readonly HashSet<PackTitle> _statusAsked = [];
	private int _statusLimits; // goes up when the names are forgotten: an answer asked for before that was for other limits, or another profile

	/// <summary>The name to show for a title a friend watches; null while it isn't known that this profile may read it, and when it may not.</summary>
	private string? NameOf(PackTitle title)
	{
		if (names is null || names.IsOpen)
		{
			return title.Name;
		}

		if (_statusNames.TryGetValue(title, out var name))
		{
			return name;
		}

		if (_statusAsked.Add(title))
		{
			_ = AskAsync();
		}

		return null;

		async Task AskAsync()
		{
			var limits = _statusLimits;
			var check = await Task.Run(() => names.CheckAsync([title])).ConfigureAwait(false);
			_screen.Run(() =>
			{
				if (limits == _statusLimits && _statusAsked.Contains(title))
				{
					_statusNames[title] = check.Open ? title.Name : check.Names?.GetValueOrDefault(title);
					Reload();
				}
			});
		}
	}

	private void ForgetStatusNames()
	{
		_statusLimits++;
		_statusNames.Clear();
		_statusAsked.Clear();
	}

	private (string Text, FriendStatusKind Kind, PackTitle? Title) StatusOf(InboxAddress friend)
	{
		if (presence?.Of(friend) is not { } now)
		{
			return ("", FriendStatusKind.None, null);
		}

		switch (now.Presence.State)
		{
			case PresenceState.Online:
				return ("Online", FriendStatusKind.Online, null);
			case PresenceState.Away:
				return ("Away", FriendStatusKind.Away, null);
			case PresenceState.Playing or PresenceState.Paused when now.Presence.What is { } what:
				// playing or paused reads the same: which of the two is theirs to say, and changes too often to be news
				var name = NameOf(what.Title);
				var episode = what is { Season: { } season, Episode: { } number } ? $" (S{season} E{number})" : "";
				return (name is null ? "Watching" : $"Watching {name}{episode}", FriendStatusKind.Watching, name is null ? null : what.Title with { Name = name });
			case PresenceState.Playing or PresenceState.Paused:
				return ("Watching", FriendStatusKind.Watching, null); // their profile has an age limit: that they watch, never what
			default:
				return now.Known ? ("Offline", FriendStatusKind.Offline, null) : ("", FriendStatusKind.None, null);
		}
	}

	private void SetUndo(string name, Func<Task<string>> undo, Action? gone = null)
	{
		ClearUndo();
		(_undo, _undoGone, UndoName, HasUndo) = (undo, gone, name, true);
	}

	/// <summary>The Undo is gone, by another action or by leaving: what it kept for a way back is let go.</summary>
	private void ClearUndo()
	{
		var gone = _undoGone;
		(_undo, _undoGone) = (null, null);
		HasUndo = false;
		gone?.Invoke();
	}

	// ---- end 1.23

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
		ForgetStatusNames();
		(_check, _checked, _answered) = (null, [], []);
		Reload(); // no name stays while it is checked again
	});

	// the names shown are the last profile's; the new one's page asks for its own
	private void OnProfileChanged() => _screen.Run(() =>
	{
		_checking?.Cancel();
		_checking = null;
		ForgetStatusNames();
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

	/// <summary>1.23: what the Undo button undoes, for its name: a dismissed suggestion, or a removed friend.</summary>
	[ObservableProperty]
	public partial string UndoName { get; set; } = "Undo dismiss";

	public bool HasFriends => Friends.Count > 0;

	public bool HasSuggestions => Suggestions.Count > 0;

	public string FriendsEmpty => HasLink ? "No friends yet. Send a friend your link, or paste theirs." : "No friends yet. Add one with their link or code.";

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

		if (presence is not null)
		{
			presence.Changed -= OnInboxChanged;
			presence.Changed += OnInboxChanged;
			presence.CheckTitles(); // whether this profile's titles are held back, for what the menu says
		}

		ForgetStatusNames();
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
		var statusOn = presence is { IsOn: true };
		var rows = friends.Select(f => new FriendRow(f.Id, f.Name, "Added by code"))
			.Concat((inbox?.Book?.Friends() ?? []).Select(f =>
			{
				var isMutual = mutual.Contains(f.Id);
				var (status, kind, title) = isMutual && statusOn ? StatusOf(f) : ("", FriendStatusKind.None, null);
				return new FriendRow(f.Id, f.Name, isMutual ? "In your friend inbox" : "Hasn't added you yet")
				{
					Address = f,
					Status = status,
					Kind = kind,
					Watching = title,
					CanShare = isMutual && statusOn,
					Share = isMutual && statusOn ? presence!.ShareWith(f.Id) : ShareLevel.Nothing,
					Reaches = isMutual && statusOn && presence!.Reaches(f),
					NoTitles = statusOn && presence!.TitlesLimited,
					NoLine = isMutual && statusOn && presence!.NoLine,
				};
			}))
			.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
		RowsInPlace.Update(Friends, rows, r => (r.Id, r.Name), (old, now) =>
		{
			(old.Note, old.Status, old.Kind, old.Watching, old.CanShare, old.Share, old.Reaches, old.NoTitles, old.NoLine) = (now.Note, now.Status, now.Kind, now.Watching, now.CanShare, now.Share, now.Reaches, now.NoTitles, now.NoLine);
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
		OnPropertyChanged(nameof(FriendsEmpty));
		OnPropertyChanged(nameof(InboxOn));
		OnPropertyChanged(nameof(NeedsSettings));
		OnPropertyChanged(nameof(NameIsDefault));
		OnPropertyChanged(nameof(ShowsSharingLine));
		OnPropertyChanged(nameof(StatusHint));
		OnPropertyChanged(nameof(StatusOn));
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
		Notice = HasLink ? "Name saved. Your link has it from now on; friends you already have keep the name they added you by." : "Name saved. Send your friends your new code.";
	}

	/// <summary>One box takes all: a friend code adds the friend, a suggestion is read into the inbox, a friend link asks first (1.21).</summary>
	[RelayCommand]
	private async Task Paste(string? text)
	{
		ClearUndo();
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

		var book = inbox?.Book;
		var theirs = book?.Friends().FirstOrDefault(f => f.Id == friendId);
		InboxContact? was = null; // the friend whole, as kept until now: an Undo puts back the request that hadn't gone out yet too
		var name = Friends.FirstOrDefault(f => f.Id == friendId)?.Name ?? theirs?.Name; // before the list follows the removal
		if (theirs is not null && !await Task.Run(() => book!.Remove(theirs, out was))) // the disk and DPAPI
		{
			Notice = FriendRequests.NotSavedText;
			return;
		}

		var removed = store.RemoveFriend(friendId);
		presence?.FriendsChanged(); // what they were shown is taken back now, also while the relay was out a moment ago

		// 1.23: Remove sits in a menu now and has an Undo, until the next action or leaving the page. What this PC shared with them is
		// taken back from the relay at once; the choice itself is kept for the Undo, and forgotten with it.
		SetUndo("Undo remove", async () =>
		{
			if (was is { } whole && !await Task.Run(() => book!.PutBack(whole)))
			{
				return FriendRequests.NotSavedText;
			}

			store.PutBack(removed);
			presence?.FriendsChanged();
			return name is null ? "Friend back." : $"{name} is back.";
		}, () => presence?.Forget(friendId));
		Notice = name is null ? "Friend removed, with what they sent." : $"Removed {name}, with what they sent.";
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
		SetUndo("Undo dismiss", () =>
		{
			store.Undismiss(packId);
			return Task.FromResult("Suggestion back.");
		});
		Notice = "Suggestion dismissed.";
		Reload();
	}

	/// <summary>The one Undo button: the last dismissed suggestion, or (1.23) the last removed friend.</summary>
	[RelayCommand]
	private async Task UndoDismiss()
	{
		var undo = _undo;
		(_undo, _undoGone) = (null, null); // taken: nothing is let go
		HasUndo = false;
		if (undo is not null)
		{
			Notice = await undo();
			Reload();
		}
	}

	/// <summary>Leaving the page: the new ones count as seen, and Undo goes.</summary>
	public void Leave()
	{
		if (inbox is not null)
		{
			inbox.Changed -= OnInboxChanged;
		}

		if (presence is not null)
		{
			presence.Changed -= OnInboxChanged;
		}

		StopNames();
		store.MarkAllSeen();
		ClearUndo();
		IsAdding = false;
	}
}
