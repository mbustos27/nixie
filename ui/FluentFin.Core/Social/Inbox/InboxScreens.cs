using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FluentFin.Core.Social.Inbox;

/// <summary>Runs a change on the thread its screen was made on: the inbox's events come from a socket's (WinUI refuses those).</summary>
internal sealed class ScreenThread
{
	private readonly SynchronizationContext? _screen = SynchronizationContext.Current;

	public void Run(Action change)
	{
		if (_screen is null || SynchronizationContext.Current == _screen)
		{
			change();
		}
		else
		{
			_screen.Post(_ => change(), null);
		}
	}
}

/// <summary>Nixie 1.21: Settings &gt; Other devices &gt; Friend inbox: one switch, off, with what the relay sees, and one line on how it is going.</summary>
public sealed partial class FriendInboxSettingsViewModel(FriendInbox inbox) : ObservableObject
{
	private readonly ScreenThread _screen = new();

	public string PrivacyLineText => FriendInbox.PrivacyLine;

	public bool Enabled
	{
		get => inbox.Enabled;
		set
		{
			if (inbox.Enabled != value)
			{
				_ = inbox.SetEnabledAsync(value);
				Refresh();
			}
		}
	}

	public string Status => inbox.StatusText;

	/// <summary>1.21.1: the key's file is damaged: the button that starts over shows, with what it costs.</summary>
	public bool NeedsNewKey => inbox.NeedsNewKey;

	public const string NewKeyText = "A new key makes a new link. Friends must add you again, and you must add them. Your lists with friends and your choices of what each friend sees go too. The old file is kept in Nixie's data folder.";

	public string NewKeyNote => NewKeyText;

	[RelayCommand]
	private Task MakeNewKey() => inbox.MakeNewKeyAsync();

	/// <summary>The page is shown: the line follows the connection until <see cref="Detach"/>.</summary>
	public void Attach()
	{
		inbox.Changed -= OnChanged;
		inbox.Changed += OnChanged;
		Refresh();
	}

	public void Detach() => inbox.Changed -= OnChanged;

	private void OnChanged() => _screen.Run(Refresh);

	private void Refresh()
	{
		OnPropertyChanged(nameof(Enabled));
		OnPropertyChanged(nameof(Status));
		OnPropertyChanged(nameof(NeedsNewKey));
	}
}

/// <summary>
/// Nixie 1.21: "Add Sam?", for a link from a page, the clipboard, or somebody who opened this PC's own. Nothing is added before the yes; the key is shown
/// because anyone can type a name. With the inbox off, the yes turns it on, so what the relay sees is said here first.
/// </summary>
public sealed partial class AddFriendViewModel(FriendInbox inbox, FriendsSwitch? both = null) : ObservableObject
{
	/// <summary>Set by the app: shows the question and gives what came of it to say; null when it was turned down.</summary>
	public static Func<AddQuestion, Task<string?>>? ShowScreen { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Title), nameof(Detail), nameof(HasDetail), nameof(CanAdd), nameof(Fingerprint), nameof(HasFingerprint), nameof(FingerprintHelp), nameof(TurnsOn), nameof(AddText))]
	public partial AddQuestion Question { get; set; } = new(AddKind.NotALink, "");

	/// <summary>Why it didn't work; the question stays.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasProblem))]
	public partial string Problem { get; set; } = "";

	public string Title => Question.Text;

	public string Detail => Question.Detail ?? "";

	public bool HasDetail => Detail.Length > 0;

	public bool CanAdd => Question.Kind == AddKind.Ask;

	/// <summary>Only an inbox key: an older Nixie shows its owner no key to compare.</summary>
	public string Fingerprint => CanAdd && Question.Person is { Inbox: not null } person ? person.Fingerprint : "";

	public bool HasFingerprint => Fingerprint.Length > 0;

	public string FingerprintHelp => $"Anyone can write any name in a link. To be sure, ask {Question.Person?.Name ?? "them"} to read you the key in Add a friend, on their Friends page.";

	public bool TurnsOn => inbox.NeedsTurningOn(Question);

	/// <summary>Beside a yes that turns Friends on: what that does, for this person.</summary>
	public string TurnsOnDetails => both?.Details ?? FriendsSwitch.DetailsText;

	/// <summary>The yes button; empty (no button) when there is nothing to add.</summary>
	public string AddText => !CanAdd ? "" : TurnsOn ? "Turn on and add" : "Add";

	public bool HasProblem => Problem.Length > 0;

	/// <summary>What was said after a yes that worked; null until then.</summary>
	public string? Done { get; private set; }

	/// <summary>
	/// The yes. False keeps the question open, with <see cref="Problem"/>. Where it has to turn Friends on it is a yes to the one switch, as the window
	/// says: the inbox and friend status; and what was chosen for friends before then counts again, which is said with the rest.
	/// </summary>
	public async Task<bool> AddAsync()
	{
		Problem = "";
		var turnsOn = TurnsOn;
		var says = turnsOn ? both?.SaysWhenOn ?? "" : "";
		var (added, text) = await inbox.AcceptAsync(Question);
		if (turnsOn && both is not null)
		{
			if (added)
			{
				await both.TurnOnStatusAsync();
			}

			// on with status: also when the friend couldn't be added
			text = both is { IsOn: true, StatusIsOff: false } ? $"{text} {says}".Trim() : text;
		}

		if (added)
		{
			Done = text;
		}
		else
		{
			Problem = text;
		}

		return added;
	}
}

/// <summary>A friend to send to, by name; two of the same name are told apart by the start of their key.</summary>
public sealed record InboxRecipient(InboxAddress Address, string Label)
{
	public override string ToString() => Label;

	public static IReadOnlyList<InboxRecipient> All(FriendInbox? inbox)
	{
		var friends = inbox?.Recipients() ?? [];
		return [.. friends.Select(f => new InboxRecipient(f, friends.Count(o => string.Equals(o.Name, f.Name, StringComparison.CurrentCultureIgnoreCase)) > 1 ? $"{f.Name} ({f.Fingerprint[..4]})" : f.Name))];
	}
}

/// <summary>Nixie 1.21: "Suggest to a friend" with the inbox on: who, a note, Send; or copy it, as before.</summary>
public sealed partial class SuggestViewModel : ObservableObject
{
	private readonly FriendInbox _inbox;
	private PackTitle? _title;

	public SuggestViewModel(FriendInbox inbox)
	{
		_inbox = inbox;
		Friends = InboxRecipient.All(inbox);
		Selected = Friends.FirstOrDefault();
	}

	public IReadOnlyList<InboxRecipient> Friends { get; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanSend))]
	public partial InboxRecipient? Selected { get; set; }

	[ObservableProperty]
	public partial string Note { get; set; } = "";

	public string Title => $"Suggest {_title?.Name}";

	public bool CanSend => Selected is not null && _title is not null;

	/// <summary>The film or show to suggest; false when it has no id every server shares.</summary>
	public bool Take(Jellyfin.Sdk.Generated.Models.BaseItemDto? dto)
	{
		_title = FriendSuggest.TitleOf(dto);
		OnPropertyChanged(nameof(Title));
		OnPropertyChanged(nameof(CanSend));
		return _title is not null;
	}

	/// <summary>Sends it; what to tell the user.</summary>
	public string Send() => Selected is { } to && _title is { } title
		? _inbox.Suggest(to.Address, SuggestionPack.Create([title], Note, _inbox.Now()))
		: "Choose a friend first.";
}
