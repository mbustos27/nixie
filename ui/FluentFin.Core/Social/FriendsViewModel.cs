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

/// <summary>1.23: one choice of what a friend sees, on their card.</summary>
public sealed record FriendShare(string FriendId, ShareLevel Level)
{
	/// <summary>The words for each level, least first.</summary>
	public static IReadOnlyList<(ShareLevel Level, string Text, string Detail)> Choices { get; } =
	[
		(ShareLevel.Nothing, "Nothing", NothingDetail),
		(ShareLevel.Online, "Online status", OnlineDetail),
		(ShareLevel.Watching, "What I'm watching", "They see Online or Away, and the title that plays here."),
	];

	public const string NothingDetail = "They see nothing of your status.";
	public const string OnlineDetail = "They see Online or Away, never a title.";

	/// <summary>
	/// Said by the choice, in the notice and on the card while the signed-in profile's titles are held back: "What I'm watching" then shares that something plays, and never what.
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
	[NotifyPropertyChangedFor(nameof(HasNote), nameof(Line), nameof(State), nameof(FullName))]
	public partial string Note { get; set; } = note;

	public bool HasNote => Note.Length > 0;

	/// <summary>1.23: "Online", "Away", "Watching Heat"; empty when they share nothing.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Line), nameof(State), nameof(FullName))]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsOnline), nameof(IsAway), nameof(State))]
	public partial FriendStatusKind Kind { get; set; }

	/// <summary>The dot on the circle; the line says the same in words.</summary>
	public bool IsOnline => Kind is FriendStatusKind.Online or FriendStatusKind.Watching;

	public bool IsAway => Kind == FriendStatusKind.Away;

	/// <summary>The title they watch, when this profile may read its name.</summary>
	[ObservableProperty]
	public partial PackTitle? Watching { get; set; }

	/// <summary>One or two friends: the card is the page's hero, with a large picture and name.</summary>
	[ObservableProperty]
	public partial bool IsHero { get; set; }

	/// <summary>The friend most there (watching, then online): their "Watch together" is the page's one accent button.</summary>
	[ObservableProperty]
	public partial bool IsLead { get; set; }

	/// <summary>The same title as the card draws it: its picture and its page here, once the library was looked in. Null with <see cref="Watching"/>.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowsTitle))]
	public partial FriendTitle? Now { get; set; }

	public bool ShowsTitle => Now is not null;

	/// <summary>The item with the wide picture for the card; null: the card's calm version.</summary>
	[ObservableProperty]
	public partial Jellyfin.Sdk.Generated.Models.BaseItemDto? Wide { get; set; }

	/// <summary>"Season 2, episode 1"; empty for a film.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasEpisode))]
	public partial string Episode { get; set; } = "";

	public bool HasEpisode => Episode.Length > 0;

	/// <summary>The one word of where they are ("Online", "Away", "Watching"); how the friendship stands when they share nothing. The title has its own place on the card.</summary>
	public string State => Kind switch
	{
		FriendStatusKind.Watching => "Watching",
		FriendStatusKind.None => Note,
		_ => Status,
	};

	/// <summary>The whole of it as one line, for Narrator: where they are when they share it, else how the friendship stands.</summary>
	public string Line => Status.Length > 0 ? Status : Note;

	/// <summary>Added on both sides: a title can be sent to them.</summary>
	[ObservableProperty]
	public partial bool CanSuggest { get; set; }

	// ---- what they see: asked once on the card, and changed there

	/// <summary>The person hasn't answered for this friend yet. Nothing is shared meanwhile, and no answer is marked.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PicksNothing), nameof(NothingName), nameof(SharingLine), nameof(FullName))]
	public partial bool Asks { get; set; }

	public string ChoiceTitle => $"What does {Name} see?";

	public bool PicksNothing => !Asks && Share == ShareLevel.Nothing;

	public bool PicksOnline => Share == ShareLevel.Online;

	public bool PicksWatching => Share == ShareLevel.Watching;

	public string NothingName => ChoiceName(ShareLevel.Nothing, PicksNothing);

	public string OnlineName => ChoiceName(ShareLevel.Online, PicksOnline);

	public string WatchingName => ChoiceName(ShareLevel.Watching, PicksWatching);

	/// <summary>A choice's name for Narrator: "Sam sees: Online status, chosen. They see Online or Away, never a title."</summary>
	private string ChoiceName(ShareLevel level, bool picked)
	{
		var (_, text, detail) = FriendShare.Choices.First(c => c.Level == level);
		return $"{Name} sees: {text}{(picked ? ", chosen" : "")}. {(level == ShareLevel.Watching && NoTitles ? FriendShare.NoTitlesText : detail)}";
	}

	/// <summary>The one sentence under the three choices, also when it is nothing: what is shared is never left to be guessed.</summary>
	public string SharingLine => HasSharing ? Sharing : Asks ? "Nothing is shared until you choose." : $"{Name} can't see your status.";

	// ---- a watch party (IWatchParty)

	/// <summary>What the party with this friend is doing ("Waiting for Sam to start something."); empty when there is none with them.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(InParty), nameof(FullName))]
	public partial string Party { get; set; } = "";

	public bool InParty => Party.Length > 0;

	/// <summary>No party is on: one at a time, so no second invite is offered, to them or to anyone else.</summary>
	[ObservableProperty]
	public partial bool CanWatch { get; set; } = true;

	/// <summary>What this PC shares with them; the marked choice.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(SharingLine), nameof(HasSharing), nameof(FullName), nameof(PicksNothing), nameof(PicksOnline), nameof(PicksWatching), nameof(NothingName), nameof(OnlineName), nameof(WatchingName))]
	public partial ShareLevel Share { get; set; }

	/// <summary>Their Nixie took what is shared at the last try. Until then the card doesn't say they see it: they may be on an older Nixie, have friend status off, or have no place left.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(SharingLine), nameof(FullName))]
	public partial bool Reaches { get; set; }

	/// <summary>This PC's status isn't getting to the friend inbox's server now (<see cref="FriendPresence.NoLine"/>): the card says that, and doesn't put it on the friend.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(SharingLine), nameof(FullName))]
	public partial bool NoLine { get; set; }

	/// <summary>Said on a friend's card while this PC's status can't get out.</summary>
	public const string NoLineText = "Not shared right now: Nixie can't reach its server for friends.";

	/// <summary>Status can be shared with them: added on both sides, with status on.</summary>
	[ObservableProperty]
	public partial bool CanShare { get; set; }

	/// <summary>The signed-in profile's titles are held back (an age limit): "What I'm watching" shares that something plays, never what.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Sharing), nameof(SharingLine), nameof(WatchingName), nameof(FullName))]
	public partial bool NoTitles { get; set; }

	/// <summary>Said on the card whenever something is shared with them, so it is never shared unseen; that they see it, only once their Nixie took it.</summary>
	public string Sharing => Share switch
	{
		ShareLevel.Nothing => "",
		_ when NoLine => NoLineText,
		_ when !Reaches => $"Shared once {Name}'s Nixie allows it.",
		_ => Allowed(Name, Share, NoTitles),
	};

	/// <summary>A choice as a sentence: "Sam can see when you're online."</summary>
	internal static string Allowed(string name, ShareLevel level, bool noTitles) => level switch
	{
		ShareLevel.Online => $"{name} can see when you're online.",
		ShareLevel.Watching when noTitles => $"{name} can see when you're online and that you're watching, never the title.",
		ShareLevel.Watching => $"{name} can see when you're online and what you're watching.",
		_ => $"{name} can't see your status.",
	};

	public bool HasSharing => Sharing.Length > 0;

	public string RemoveName => $"Remove {Name}";


	public string SuggestName => $"Suggest a title to {Name}";

	/// <summary>The "..." button's name.</summary>
	public string MenuName => $"More for {Name}";

	/// <summary>The card's own name for Narrator: the whole reading.</summary>
	public string FullName => $"{Name}{(Line.Length > 0 ? ", " + Line : "")}{(InParty ? ". " + Party.TrimEnd('.') : "")}{(HasSharing ? ". " + Sharing.TrimEnd('.') : "")}";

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

	/// <summary>Who sent it.</summary>
	public string FromId => item.FromId;

	/// <summary>A list can be kept with them: "Add to our list" is offered.</summary>
	public bool CanList { get; init; }

	public string From { get; } = fromName;

	public string Note => named is null ? item.Pack.Note ?? "" : "";

	public bool HasNote => Note.Length > 0;

	public bool HasHidden => Titles.Count < item.Pack.Titles.Count;

	/// <summary>Said in place of the titles when none of them may be named; the row is there to be dismissed.</summary>
	public string HiddenText => item.Pack.Titles.Count == 1 ? "1 title, hidden" : $"{item.Pack.Titles.Count} titles, hidden";

	public bool IsHidden => Titles.Count == 0;

	public bool IsNew => !item.Seen;

	public IReadOnlyList<PackTitle> Titles { get; } = named ?? item.Pack.Titles;

	/// <summary>A card for each title: its picture, and what can be done with it here.</summary>
	public IReadOnlyList<SuggestedTitle> Cards => field ??= [.. Titles.Select(t => new SuggestedTitle(new FriendTitle(t), this))];

	public string TitlesText => string.Join(", ", Titles.Select(t => t.Year is { } y ? $"{t.Name} ({y})" : t.Name));

	public string Heading => $"From {From}";

	/// <summary>The card's own name for Narrator: the whole reading, not the class.</summary>
	public string FullName => ToString();

	public string DismissName => $"Dismiss the suggestion from {From}";

	/// <summary>How many posters wide it stands (a hidden one takes one place).</summary>
	public int Span => Math.Max(1, Titles.Count);

	/// <summary>What Narrator reads for the row.</summary>
	public override string ToString() => $"{Heading}{(HasNote ? ": " + Note : "")}. {(IsHidden ? HiddenText : TitlesText)}";
}

/// <summary>One title of a suggestion, as a card.</summary>
public sealed record SuggestedTitle(FriendTitle Title, SuggestionRow From)
{
	public string AddName => $"Add {Title.Name} to our list";

	public override string ToString() => $"{Title}. {From.Heading}";
}

/// <summary>
/// Nixie 1.19 (social): the Friends page. Everything is kept on this PC; a code or a suggestion goes to a friend the way the user
/// sends it (a chat, an email). Text for the user is short and plain: what happened, and what to do.
/// </summary>
public sealed partial class FriendsViewModel(SocialStore store, INavigationServiceCore? navigation = null, TimeProvider? time = null, FriendInbox? inbox = null, SuggestionNames? names = null, FriendPresence? presence = null, FriendsSwitch? both = null,
	FriendsAsked? asked = null, FriendTitles? titles = null, IWatchParty? party = null, GlobalCommands? commands = null, Contracts.Services.IJellyfinClient? client = null, FriendsWaiting? waiting = null) : ObservableObject
{
	private readonly FriendsAsked _asked = asked ?? new FriendsAsked();
	private readonly FriendsSwitch? _both = both ?? (inbox is null ? null : new FriendsSwitch(inbox, presence));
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
	[NotifyPropertyChangedFor(nameof(HasNotice))]
	public partial string Notice { get; set; } = "";

	public bool HasNotice => Notice.Length > 0;

	private ITimer? _noticeEnds;
	private bool _noticeHeld;

	/// <summary>How long a line stays: a few seconds, more for a long one, and longer with an Undo beside it.</summary>
	internal static TimeSpan NoticeStays(string text, bool undo) => undo ? TimeSpan.FromSeconds(20) : TimeSpan.FromSeconds(Math.Clamp(3 + (text.Length / 15.0), 5, 15));

	partial void OnNoticeChanged(string value) => TimeNotice();

	/// <summary>The keyboard or the pointer is on the line's Undo: it stays, and its time begins again once they leave it.</summary>
	public void HoldNotice(bool held)
	{
		_noticeHeld = held;
		TimeNotice();
	}

	private void TimeNotice()
	{
		_noticeEnds?.Dispose();
		_noticeEnds = null;
		if (HasNotice && !_noticeHeld)
		{
			var said = Notice;
			_noticeEnds = _time.CreateTimer(_ => _screen.Run(() =>
			{
				if (!_noticeHeld && Notice == said)
				{
					ClearUndo(); // the Undo goes with the line that says what it undoes
					Notice = "";
				}
			}), null, NoticeStays(said, HasUndo), Timeout.InfiniteTimeSpan);
		}
	}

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

	/// <summary>How the connection is, unless the file with what is shared can't be read, or was lost: that is said first.</summary>
	public string InboxStatus => FileNotice is { Length: > 0 } notice ? notice : inbox?.StatusText ?? "";

	private string FileNotice => presence is { IsOn: true } ? presence.FileNotice : "";

	/// <summary>Only while something is to be said: connected is how it should be, and the page is about people.</summary>
	public bool ShowsInboxStatus => inbox is { Enabled: true } && (inbox.State != InboxLiveState.Live || FileNotice.Length > 0);

	public string MyLink => inbox?.Book is { } book ? FriendLink.ToPageLink(FriendLink.Site, book.Me.Me) : "";

	/// <summary>Under Details: what a friend compares with what "Add Sam?" shows them. Nixie 1.23 calls it a key there.</summary>
	public string MyKey => inbox?.Book is { } book ? $"Your key: {book.Me.Me.Fingerprint}" : "";

	/// <summary>What to say once the link is on the clipboard.</summary>
	public string LinkCopied => string.Equals(inbox?.Book?.Me.Me.Name, DefaultName, StringComparison.Ordinal)
		? $"Your link is copied, but it calls you \"{DefaultName}\". Set your name and copy it again, so your friend knows who it is."
		: "Your link is copied. Send it only to a friend: whoever has it can ask to be added.";

	private void OnInboxChanged() => _screen.Run(Reload);

	/// <summary>One or two friends: each is a hero, one under the other.</summary>
	public bool IsFew => Friends.Count <= 2;

	/// <summary>"Add a friend" is the page's accent button only while there is nobody to watch with, and Friends isn't waiting to be turned on.</summary>
	public bool AddIsAccent => !HasFriends && !InboxIsOff;

	/// <summary>"No friends yet": not while Friends is off (its panel says it), nor beside the add panel or somebody who asks.</summary>
	public bool ShowsNobody => !HasFriends && !InboxIsOff && !IsAdding && Asking.Count == 0;

	/// <summary>
	/// "Watch together" at the top: while no friend's card has it, and during a party, whoever it is with: the way back to its screen, which says how
	/// the party travels.
	/// </summary>
	public bool ShowsWatchTogether => !HasFriends || !CanWatch;

	/// <summary>The words of that button: during a party it opens the party.</summary>
	public string WatchTogetherWords => CanWatch ? "Watch together (Beta)" : "Watch party";

	/// <summary>There is something for the second column: what friends sent. Without it the first has the whole width.</summary>
	public bool HasSide => HasFriends || !ShowsSuggestionsEmpty;

	/// <summary>The page's own picture, where a theme draws one behind its top: what the lead friend watches, when this library has it.</summary>
	public Jellyfin.Sdk.Generated.Models.BaseItemDto? StageItem => Friends.FirstOrDefault(f => f is { IsLead: true, IsHero: true })?.Wide;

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
	[NotifyPropertyChangedFor(nameof(ShowsNobody))]
	public partial bool IsAdding { get; set; }

	[RelayCommand]
	private void ToggleAdd() => IsAdding = !IsAdding;

	/// <summary>The page has an inbox to switch (the app; a test host may have none).</summary>
	public bool HasInbox => inbox is not null;

	/// <summary>The one switch (<see cref="FriendsSwitch"/>), the same as in Settings: the inbox and friend status together.</summary>
	public bool FriendsOn
	{
		get => _both is { IsOn: true };
		set
		{
			if (_both is not null && _both.IsOn != value)
			{
				var says = value ? _both.SaysWhenOn : "";
				_ = _both.SetAsync(value); // Changed follows, and the page with it
				Notice = says;
				Reload();
			}
		}
	}

	public const string SharedAgainText = FriendsSwitch.SharedAgainText;

	public string SwitchLine => FriendsSwitch.ShortText;

	public string SwitchDetails => _both?.Details ?? FriendsSwitch.DetailsText;

	/// <summary>Friends is on and status isn't: what someone had chosen before there was one switch. The page offers it and never turns it on by itself.</summary>
	public bool StatusIsOff => _both is { StatusIsOff: true };

	public string StatusOffLine => StatusOffText;

	[RelayCommand]
	private async Task TurnOnStatus()
	{
		if (_both is { StatusIsOff: true } both)
		{
			Notice = both.SaysWhenOn;
			await both.TurnOnStatusAsync();
			Reload();
		}
	}

	/// <summary>The inbox's key can't be read: the way on is in Settings (Make a new key).</summary>
	public bool NeedsSettings => inbox?.NeedsNewKey == true;

	/// <summary>The link would call this person "Me".</summary>
	public bool NameIsDefault => string.Equals(MyName, DefaultName, StringComparison.Ordinal);

	/// <summary>There is a link to send and it would call this person "Me": the name comes first.</summary>
	public bool ShowsNameHint => HasLink && NameIsDefault;

	public string NameHint => $"Your link calls you \"{DefaultName}\". Set your name, so a friend knows who it is.";

	/// <summary>What sharing a status does and what the relay sees of it; under the page's Details.</summary>
	public const string SharingText = "A friend sees your status only if you choose it on their card; nobody does until then. It goes encrypted through Nixie's small server, which sees which PCs share and when, so it can tell when your Nixie is open. It can't read the status, a name or a title. Choosing Nothing takes it back: your friend's Nixie is told you're offline, the server stops handing that out within a minute and deletes it within a day.";

	public string SharingLine => SharingText;

	/// <summary>Under Details: which titles can go out at all, and how two people find the same one.</summary>
	public const string TitleIdsText = "A title you watch or suggest is sent by name, year and its public id (TMDb, IMDb or TheTVDB), so your friend's Nixie can find it. A title with none of these ids is never sent as what you're watching.";

	/// <summary>Said above the friends while <see cref="StatusIsOff"/>, by the button that turns it on: what that sends. Nothing of it is sent or asked until then.</summary>
	public const string StatusOffText = "Friend status is off, so you can't see who is online. Turned on, each friend (16 at most) may leave their status for you on Nixie's small server. Yours goes to nobody until you choose it on a friend's card.";

	/// <summary>A choice on a friend's card: kept first, then it counts.</summary>
	[RelayCommand]
	private async Task SetShare(FriendShare? choice)
	{
		if (choice is null || presence is null || Friends.FirstOrDefault(f => f.Id == choice.FriendId) is not { Address: { } to, CanShare: true } row)
		{
			return;
		}

		ClearUndo();
		var problem = await presence.ShareAsync(to, choice.Level);
		_shareSaid++;
		if (problem is null && choice.Level != ShareLevel.Nothing)
		{
			_ = SayShared(row, choice.Level, _shareSaid);
		}
		else
		{
			var said = FriendRow.Allowed(row.Name, choice.Level, presence.TitlesLimited);
			Notice = problem switch
			{
				null => said,
				FriendPresence.NotKeptText => $"{said} {problem}", // less than before counts although it couldn't be written down
				_ => problem,
			};
		}

		if (problem is null or FriendPresence.NotKeptText)
		{
			_asked.Add(row.Id); // answered, also with Nothing: the card doesn't ask again
		}

		Reload();
	}

	private int _shareSaid;

	/// <summary>
	/// What came of a choice: that they can see it, once their Nixie took it, which is a moment; else what the line under the choices says of why
	/// they can't yet. Nobody is told that a friend sees something while they don't.
	/// </summary>
	private async Task SayShared(FriendRow row, ShareLevel level, int choice)
	{
		var before = Notice;
		for (var i = 0; i < 20 && !(row.Share == level && row.Reaches); i++)
		{
			await Task.Delay(100);
		}

		_screen.Run(() =>
		{
			if (choice == _shareSaid && row.Share == level && Notice == before) // nothing else was done and said meanwhile
			{
				Notice = level == ShareLevel.Watching && presence is { TitlesLimited: true } ? $"{row.SharingLine} {FriendShare.NoTitlesText}" : row.SharingLine;
			}
		});
	}

	// ---- titles: what the library in use has for them

	private readonly HashSet<FriendTitle> _lookedUp = [];
	private SiloRowPictures? _pictures;

	private IEnumerable<FriendTitle> ShownTitles => Friends.Select(f => f.Now).OfType<FriendTitle>().Concat(Suggestions.SelectMany(s => s.Cards).Select(c => c.Title)).Concat(Lists.SelectMany(l => l.Shown).Select(t => t.Title));

	/// <summary>Looks up the titles that came since, each once a visit (again when the library has been read).</summary>
	private void LookUp()
	{
		if (titles is null || ShownTitles.Where(t => !t.IsKnown && !_lookedUp.Contains(t)).ToList() is not { Count: > 0 } news)
		{
			return;
		}

		_lookedUp.UnionWith(news);
		_ = LookUpAsync();

		async Task LookUpAsync()
		{
			var found = await Task.Run(() => titles.FindAsync([.. news.Select(t => t.Title)])).ConfigureAwait(false);
			_screen.Run(() =>
			{
				if (found is { } answer)
				{
					for (var i = 0; i < news.Count; i++)
					{
						news[i].Found(answer.Items[i], answer.Whole);
					}

					_pictures?.Start();
					Widen();
				}
			});
		}
	}

	private void ShowWide()
	{
		foreach (var friend in Friends)
		{
			friend.Wide = friend.Now?.Wide;
		}

		OnPropertyChanged(nameof(StageItem));
	}

	/// <summary>The wide picture of what each friend watches: the index has no address for it, so that one item is read, once.</summary>
	private void Widen()
	{
		if (client is null)
		{
			return;
		}

		foreach (var title in Friends.Select(f => f.Now).OfType<FriendTitle>().Where(t => !t.WideAsked && t.Item?.Id is not null).ToList())
		{
			title.WideAsked = true;
			_ = ReadAsync(title, title.Item!.Id!.Value);
		}

		async Task ReadAsync(FriendTitle title, Guid id)
		{
			try
			{
				var item = await Task.Run(() => client.GetItem(id)).ConfigureAwait(false);
				_screen.Run(() =>
				{
					title.Wide = item is { BackdropImageTags.Count: > 0 } ? item : null;
					ShowWide();
				});
			}
			catch (Exception)
			{
				// no picture: the card's calm version stays
			}
		}
	}

	/// <summary>Plays a film a friend named, from where this profile left it, as its own page does; a show opens its page.</summary>
	[RelayCommand]
	private async Task Play(FriendTitle? title)
	{
		if (title is { CanPlay: true, Item: { } film } && commands is not null)
		{
			await commands.PlayDto(film);
		}
		else
		{
			Open(title);
		}
	}

	/// <summary>The title's own page; a search for its name while it isn't found here.</summary>
	[RelayCommand]
	private void Open(FriendTitle? title)
	{
		if (title?.Item is { } item && commands is not null)
		{
			commands.DisplayDto(item);
		}
		else
		{
			Find(title?.Title);
		}
	}

	/// <summary>Sends a title to a friend; what came of it is the page's notice.</summary>
	public void SuggestTo(FriendRow friend, PackTitle title, string? note)
	{
		ClearUndo();
		Notice = friend.Address is { } to && inbox is not null
			? inbox.Suggest(to, SuggestionPack.Create([title], note, _time.GetUtcNow()))
			: "Nixie couldn't send that. Turn on Friends, then try again.";
	}

	public Task<IReadOnlyList<PackTitle>> SearchTitlesAsync(string? text, CancellationToken cancellationToken) => titles?.SearchAsync(text, names, cancellationToken) ?? Task.FromResult<IReadOnlyList<PackTitle>>([]);

	// ---- the watch party, when one is on

	private void OnPartyChanged() => _screen.Run(ShowParty);

	/// <summary>No watch party is on: "Watch together" can start one.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowsWatchTogether), nameof(WatchTogetherWords))]
	public partial bool CanWatch { get; set; } = true;

	/// <summary>
	/// The friend the party is with says so on their card, and no card offers a second one meanwhile. The party names its friend by name alone: with
	/// two of that name neither card claims it.
	/// </summary>
	private void ShowParty()
	{
		var now = party?.Now ?? PartyView.None;
		var isOn = now.Stage is not (PartyStage.None or PartyStage.Ended);
		CanWatch = !isOn;
		var with = isOn && Friends.Where(f => string.Equals(f.Name, now.With, StringComparison.Ordinal)).ToList() is [var one] ? one : null;
		foreach (var friend in Friends)
		{
			(friend.CanWatch, friend.Party) = (!isOn, ReferenceEquals(friend, with) ? now.Line : "");
		}

		foreach (var title in Lists.SelectMany(l => l.All.Concat(l.Shown)))
		{
			title.CanWatch = !isOn;
		}
	}

	/// <summary>Opens search on the title a friend is watching, as a suggestion's title does.</summary>
	[RelayCommand]
	private void FindWatching(FriendRow? row) => Find(row?.Watching);

	// a friend's title is named under the same rule as a suggestion's (SuggestionNames): asked once a visit for each title
	private readonly Dictionary<PackTitle, string?> _statusNames = [];
	private readonly HashSet<PackTitle> _statusAsked = [];
	private readonly HashSet<PackTitle> _statusNoAnswer = []; // asked, and it couldn't be told: not named, and asked again once the library is read
	private int _reads; // goes up when the library is read: an answer asked for before that may be one now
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
			AskNames([title]);
		}

		return null;
	}

	/// <summary>
	/// 1.25.1: how long after a check of the names that told nothing it is made again, while the page is open: twice as long each time,
	/// <see cref="LongestNamesRetry"/> at most. It waited for the library to be read again, and with the library read already the titles stayed
	/// hidden until the page was left and opened again.
	/// </summary>
	internal TimeSpan NamesRetry { get; init; } = TimeSpan.FromSeconds(30);

	private static readonly TimeSpan LongestNamesRetry = TimeSpan.FromMinutes(10);

	private CancellationTokenSource? _namesAgain; // the wait before they are asked again; null: none is on
	private int _namesTries; // how often in a row nothing was told
	private bool _namesHere; // the page is open

	private void AskNamesLater(NameCheck check)
	{
		if (!_namesHere || check.NeedsSilo || _namesAgain is not null)
		{
			return; // with no session to ask, only another sign-in changes the answer, and that asks by itself
		}

		var wait = NamesRetry * Math.Pow(2, Math.Min(_namesTries++, 10));
		var again = _namesAgain = new CancellationTokenSource();
		_ = LaterAsync();

		async Task LaterAsync()
		{
			try
			{
				await Task.Delay(wait < LongestNamesRetry ? wait : LongestNamesRetry, _time, again.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			_screen.Run(() =>
			{
				if (_namesAgain == again)
				{
					_namesAgain = null;
					AskNamesAgain();
				}
			});
		}
	}

	/// <summary>What couldn't be told is asked once more; what is hidden stays hidden until the answer.</summary>
	private void AskNamesAgain()
	{
		var suggestions = _check is { Open: false, Names: null };
		if (suggestions)
		{
			_checked = [];
		}

		if (suggestions || _statusNoAnswer.Count > 0)
		{
			AskUnansweredAgain();
			Reload();
		}
	}

	private void ForgetNamesRetry()
	{
		_namesAgain?.Cancel();
		(_namesAgain, _namesTries) = (null, 0);
	}

	private void AskUnansweredAgain()
	{
		_statusAsked.ExceptWith(_statusNoAnswer); // they count as hidden until the answer is in
	}

	/// <summary>One question for all of <paramref name="asked"/>; the page follows the answer.</summary>
	private void AskNames(IReadOnlyCollection<PackTitle> asked)
	{
		if (asked.Count > 0)
		{
			_ = AskAsync();
		}

		async Task AskAsync()
		{
			var (limits, reads) = (_statusLimits, _reads);
			var check = await Task.Run(() => names!.CheckAsync(asked)).ConfigureAwait(false);
			_screen.Run(() =>
			{
				if (limits == _statusLimits)
				{
					if (check.NoAnswer)
					{
						_statusNoAnswer.UnionWith(asked);
						if (reads != _reads)
						{
							AskUnansweredAgain(); // the library came in meanwhile
						}
						else
						{
							AskNamesLater(check);
						}
					}
					else
					{
						_namesTries = 0;
						_statusNoAnswer.ExceptWith(asked);
						foreach (var title in asked)
						{
							_statusNames[title] = check.Open ? title.Name : check.Names?.GetValueOrDefault(title);
						}
					}

					Reload();
				}
			});
		}
	}

	private void ForgetStatusNames()
	{
		ForgetNamesRetry();
		_statusLimits++;
		_statusNames.Clear();
		_statusAsked.Clear();
		_statusNoAnswer.Clear();
	}

	/// <summary>Said of a friend on both sides who shares nothing, or whose status isn't known now.</summary>
	public const string MutualText = "You're friends";

	private (string Text, FriendStatusKind Kind, PackTitle? Title, string Episode) StatusOf(InboxAddress friend)
	{
		if (presence?.Of(friend) is not { } now)
		{
			return ("", FriendStatusKind.None, null, "");
		}

		switch (now.Presence.State)
		{
			case PresenceState.Online:
				return ("Online", FriendStatusKind.Online, null, "");
			case PresenceState.Away:
				return ("Away", FriendStatusKind.Away, null, "");
			case PresenceState.Playing or PresenceState.Paused when now.Presence.What is { } what:
				// playing or paused reads the same: which of the two is theirs to say, and changes too often to be news
				var name = NameOf(what.Title);
				var episode = what is { Season: { } season, Episode: { } number } ? $" (S{season} E{number})" : "";
				return (name is null ? "Watching" : $"Watching {name}{episode}", FriendStatusKind.Watching, name is null ? null : what.Title with { Name = name },
					name is not null && what is { Season: { } s, Episode: { } e } ? $"Season {s}, episode {e}" : "");
			case PresenceState.Playing or PresenceState.Paused:
				return ("Watching", FriendStatusKind.Watching, null, ""); // their profile has an age limit: that they watch, never what
			default:
				return now.Known ? ("Offline", FriendStatusKind.Offline, null, "") : ("", FriendStatusKind.None, null, "");
		}
	}

	private void SetUndo(string name, Func<Task<string>> undo, Action? gone = null)
	{
		ClearUndo();
		(_undo, _undoGone, UndoName, HasUndo) = (undo, gone, name, true);
		TimeNotice(); // the same words again (a second Dismiss) don't change the line, and it has a new Undo beside it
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

		var listed = OurListActions.Friends(presence, inbox).Select(f => f.Id).ToHashSet();
		var rows = items.Select(item => new SuggestionRow(item, friends.FirstOrDefault(f => f.Id == item.FromId)?.Name ?? item.FromName ?? "a friend",
			open ? null : [.. item.Pack.Titles.Where(t => _check?.Names?.ContainsKey(t) == true).Select(t => t with { Name = _check!.Names![t] })]) { CanList = listed.Contains(item.FromId) }).ToList();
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
					if (check.NoAnswer)
					{
						AskNamesLater(check);
					}
					else
					{
						_namesTries = 0;
					}

					Reload();
				}
			});
		}
	}

	private void OnTitlesRead() => _screen.Run(() =>
	{
		_lookedUp.Clear(); // the library is in: what wasn't known can be now
		LookUp();
		_reads++;
		AskNamesAgain();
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
		foreach (var friend in Friends)
		{
			(friend.Watching, friend.Now, friend.Wide) = (null, null, null); // found in the last profile's library
		}

		foreach (var list in Lists)
		{
			list.All = [];
			list.Show();
		}

		_lookedUp.Clear();
		Reload();
	});

	private void StopNames()
	{
		_namesHere = false;
		ForgetNamesRetry();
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

	/// <summary>The part for what friends sent: while there is something, and while no list says where titles go; an empty one above a full list is only in the way.</summary>
	public bool ShowsSuggestionsPart => HasSide && (!HasLists || !ShowsSuggestionsEmpty);

	/// <summary>Off, who the friends are isn't read, so the page can't say there are none: they are kept, and back once it is on.</summary>
	public string FriendsEmpty => InboxIsOff ? "The friends you add show here while Friends is on." : HasLink ? "No friends yet. Send a friend your link, or paste theirs." : "No friends yet. Add one with their link or code.";

	public string SuggestionsEmpty => IsCheckingNames ? "Loading suggestions." : HasLink ? "Nothing from friends yet. What they send shows here." : HasFriends ? "Nothing from friends yet. Paste what they send you." : InboxIsOff ? "What friends send shows here while Friends is on." : "Add a friend first, then paste what they send you.";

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
			presence.FriendsChanged(); // friends' status is asked for now, not at the next turn of a pace that can be minutes; a server that asked for time still gets it
		}

		if (Locks is { } locks)
		{
			locks.Changed -= OnInboxChanged;
			locks.Changed += OnInboxChanged;
		}

		if (party is not null)
		{
			party.Changed -= OnPartyChanged;
			party.Changed += OnPartyChanged;
		}

		if (client is not null)
		{
			_pictures ??= new SiloRowPictures(() => client, () => ShownTitles.Select(t => t.Item), came =>
			{
				foreach (var title in ShownTitles.Where(t => t.Item?.Id is { } id && came.Contains(id)).ToList())
				{
					title.DrawAgain();
				}
			});
			_pictures.Again();
		}

		_lookedUp.Clear();

		ForgetStatusNames();
		if (names is not null)
		{
			StopNames();
			(_check, _checked, _answered) = (null, [], []);
			names.ProfileChanged += OnProfileChanged;
			names.TitlesRead += OnTitlesRead;
			_namesHere = true;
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
				var (status, kind, title, episode) = isMutual && statusOn ? StatusOf(f) : ("", FriendStatusKind.None, null, "");
				var share = isMutual && statusOn ? presence!.ShareWith(f.Id) : ShareLevel.Nothing;
				return new FriendRow(f.Id, f.Name, isMutual ? MutualText : "Hasn't added you yet")
				{
					Address = f,
					Status = status,
					Kind = kind,
					Watching = title,
					Episode = episode,
					CanSuggest = isMutual,
					CanShare = isMutual && statusOn,
					Share = share,
					Asks = isMutual && statusOn && share == ShareLevel.Nothing && !_asked.Has(f.Id),
					Reaches = isMutual && statusOn && presence!.Reaches(f),
					NoTitles = statusOn && presence!.TitlesLimited,
					NoLine = isMutual && statusOn && presence!.NoLine,
				};
			}))
			.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
		RowsInPlace.Update(Friends, rows, r => (r.Id, r.Name), (old, now) =>
		{
			(old.Note, old.Status, old.Kind, old.Watching, old.Episode, old.CanSuggest) = (now.Note, now.Status, now.Kind, now.Watching, now.Episode, now.CanSuggest);
			(old.CanShare, old.Share, old.Asks, old.Reaches, old.NoTitles, old.NoLine) = (now.CanShare, now.Share, now.Asks, now.Reaches, now.NoTitles, now.NoLine);
			return true;
		});
		foreach (var friend in Friends)
		{
			if (friend.Now?.Title != friend.Watching)
			{
				friend.Now = friend.Watching is { } what ? new FriendTitle(what) : null; // the same title keeps its picture through every change around it
			}
		}

		var lead = Friends.MaxBy(f => f.Kind); // the first of the most there: the names' order settles a tie
		foreach (var friend in Friends)
		{
			(friend.IsHero, friend.IsLead) = (IsFew, ReferenceEquals(friend, lead));
		}

		ShowParty();
		RowsInPlace.Update(Asking, [.. (inbox?.Book?.Asking() ?? []).Select(q => new AskingRow(q))], r => r.Question.Person?.Fingerprint, (old, now) => old.ToString() == now.ToString());
		RowsInPlace.Update(Suggestions, SuggestionRows(rows),
			r => r.PackId, (old, now) => old.IsNew == now.IsNew && old.CanList == now.CanList && old.ToString() == now.ToString());
		ReloadLists();
		ReloadLocks(); // 1.26
		LookUp();

		OnPropertyChanged(nameof(HasFriends));
		OnPropertyChanged(nameof(IsFew));
		OnPropertyChanged(nameof(AddIsAccent));
		OnPropertyChanged(nameof(ShowsNobody));
		OnPropertyChanged(nameof(ShowsWatchTogether));
		OnPropertyChanged(nameof(HasSide));
		ShowWide();
		OnPropertyChanged(nameof(HasSuggestions));
		OnPropertyChanged(nameof(ShowsSuggestionsPart));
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
		OnPropertyChanged(nameof(FriendsEmpty));
		OnPropertyChanged(nameof(FriendsOn));
		OnPropertyChanged(nameof(SwitchDetails));
		OnPropertyChanged(nameof(NeedsSettings));
		OnPropertyChanged(nameof(NameIsDefault));
		OnPropertyChanged(nameof(ShowsNameHint));
		OnPropertyChanged(nameof(StatusIsOff));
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
		}, () =>
		{
			presence?.Forget(friendId);
			_asked.Forget(friendId);
			Locks?.Forget(friendId); // 1.26: with a friend who is gone nothing is locked
		});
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
		waiting?.Refresh();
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

		if (Locks is { } locks)
		{
			locks.Changed -= OnInboxChanged;
		}

		if (party is not null)
		{
			party.Changed -= OnPartyChanged;
		}

		_pictures?.Leave();
		StopNames();
		store.MarkAllSeen();
		waiting?.Refresh();
		ClearUndo();
		_noticeHeld = false;
		_shareSaid++;
		Notice = "";
		IsAdding = false;
	}
}
