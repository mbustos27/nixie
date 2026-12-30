using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.23 (one-click invites): the invite screen's first part. Pick a friend, press Invite; or answer a friend's invite with Join or Not now. Nothing
/// to copy, paste or type, and no address or port in sight. What the screen had before (an address and a port, a direct invite, pasted codes) is under
/// "Connect another way", closed, and works as it did, for a friend without the friend inbox.
/// </summary>
public sealed partial class WatchTogetherViewModel
{
	public const string AdvancedHeader = "Connect another way";
	public const string AdvancedDetail = "For a friend who doesn't have Friends turned on: an address and a port, or codes you send each other.";
	public const string PickHeader = "Watch with";

	/// <summary>Set by the app: opens the invite screen for a friend (their id; null: whoever is picked) and from a title (null: none), 1.23.</summary>
	public static Func<string?, Jellyfin.Sdk.Generated.Models.BaseItemDto?, Task>? ShowFor { get; set; }

	/// <summary>Set by the player page while it plays: the id of the item that plays; null with no player.</summary>
	public static Func<string?>? Playing { get; set; }

	private Task<WatchTitleRef?>? _title;
	private IReadOnlyList<InboxRecipient> _inviteFriends = [];
	private readonly FriendsSwitch? _both;
	private string? _wanted; // the friend the screen was opened for, while they can't be invited yet
	private bool _pickedNobody; // opened for a friend who can't be invited: the picker stays empty until the user picks

	/// <summary>Set by the screen: closes it (a joined party's title opens behind it).</summary>
	public Action? Close { get; set; }

	/// <summary>One-click invites are there (the app's screen). False: 1.22's screen, as the tests of it make it.</summary>
	public bool HasOneClick => _flow is not null;

	/// <summary>Who can be invited now. The same list object while nobody came or went, so the picker keeps its place.</summary>
	public IReadOnlyList<InboxRecipient> InviteFriends
	{
		get
		{
			var now = _flow?.Friends() ?? [];
			if (!now.Select(f => (f.Address.Id, f.Label)).SequenceEqual(_inviteFriends.Select(f => (f.Address.Id, f.Label))))
			{
				_inviteFriends = now;
			}

			return _inviteFriends;
		}
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanInvite), nameof(InviteName))]
	public partial InboxRecipient? InviteTo { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanInvite))]
	public partial bool IsInviting { get; set; }

	/// <summary>"Connect another way" is open.</summary>
	[ObservableProperty]
	public partial bool AdvancedOpen { get; set; }

	/// <summary>"Connect another way" has something in it: not during a party that was started with a friend's name (its codes are nobody's to handle).</summary>
	public bool ShowAdvanced => _flow is null || !_session.IsActive || !_session.IsOneClick;

	public bool ShowInvite => _flow is { InboxOn: true } && CanStart && InviteFriends.Count > 0;

	public bool ShowInboxOff => _flow is { InboxOn: false } && CanStart;

	public bool ShowNoFriends => _flow is { InboxOn: true } && CanStart && InviteFriends.Count == 0;

	/// <summary>The facts about the relay belong where an invite can be made or answered.</summary>
	public bool ShowRelayFacts => ShowInvite || HasPending;

	public bool CanInvite => ShowInvite && InviteTo is not null && !IsInviting;

	public string InviteName => InviteTo is { } to ? $"Invite {to.Label} to watch together" : "Invite a friend to watch together";

	public string InboxOffText => WatchFlow.InboxOffText;

	/// <summary>What the Friends page says by its switch, before anything is turned on; <see cref="FriendsDetails"/> is the rest, under Details as there.</summary>
	public string WhatInboxDoes => FriendsSwitch.ShortText;

	public string FriendsDetails => _both?.Details ?? FriendsSwitch.DetailsText;

	/// <summary>Why nobody is listed: nobody was added on both sides; or the inbox can't run here (it is another Nixie window's, or its key's file is damaged), which is not "nobody to invite".</summary>
	public string NoFriendsText => _inbox?.Problem is { Length: > 0 } problem ? problem : WatchFlow.NoFriendsText;

	public string RelayFacts => _flow?.RelayFactsNow ?? WatchFlow.RelayFactsDirectOff;

	public string AdvancedDetailText => AdvancedDetail;

	// ---- a friend's invite

	/// <summary>The friend's invite as the screen shows it now (read when the screen is refreshed): Join and Not now answer this one, not one that took its place since.</summary>
	private PendingWatch? _pending;

	public bool HasPending => _pending is not null;

	public string PendingText => _pending?.Text ?? "";

	public string PendingDetail => _pending?.Detail ?? "";

	public bool HasPendingDetail => PendingDetail.Length > 0;

	public string JoinInviteName => _pending?.JoinName ?? "Join";

	public string NotNowName => _pending?.NotNowName ?? "Not now";

	/// <summary>How the party travels, once the friend is there: directly, or through the relay.</summary>
	public string Route => _flow?.Route ?? "";

	public bool HasRoute => Route.Length > 0;

	/// <summary>The screen was opened for a friend (their row's button) or from a title: that friend is picked, and the invite names that title.</summary>
	public void Prepare(string? friendId, Task<WatchTitleRef?>? title)
	{
		_title = title;
		if (friendId is not null && InviteFriends.FirstOrDefault(f => f.Address.Id == friendId) is { } friend)
		{
			InviteTo = friend;
		}
		else if (friendId is not null && _flow is not null && !_session.IsActive)
		{
			_pickedNobody = true;
			_wanted = friendId; // picked once they can be: Friends turned on here, or they added this PC
			InviteTo = null; // never the first friend in their place: one press of Invite would reach the wrong person
			Notice = _flow.InboxOn ? NotAddedYetText : "";
		}
	}

	private const string NotAddedYetText = "That friend hasn't added you yet, so an invite wouldn't reach them. Once they add you, they are listed here.";

	private void OnFlow() => OnScreen(RefreshOneClick);

	private void RefreshOneClick()
	{
		_pending = _flow?.Pending;
		var friends = InviteFriends;
		var same = InviteTo is { } picked ? friends.FirstOrDefault(f => f.Address.Id == picked.Address.Id) : null;
		OnPropertyChanged(nameof(InviteFriends)); // the picker needs the list before what is picked in it
		InviteTo = same ?? (InviteTo is null && _pickedNobody ? friends.FirstOrDefault(f => f.Address.Id == _wanted) : friends.FirstOrDefault()); // removed meanwhile: never an invite to somebody who isn't listed
		if (InviteTo is not null && Notice.StartsWith(NotAddedYetText, StringComparison.Ordinal))
		{
			Notice = Notice[NotAddedYetText.Length..].TrimStart(); // not so any more; what else was said stays
		}

		OnPropertyChanged(nameof(ShowInvite));
		OnPropertyChanged(nameof(ShowAdvanced));
		OnPropertyChanged(nameof(ShowInboxOff));
		OnPropertyChanged(nameof(ShowNoFriends));
		OnPropertyChanged(nameof(NoFriendsText));
		OnPropertyChanged(nameof(ShowRelayFacts));
		OnPropertyChanged(nameof(RelayFacts));
		OnPropertyChanged(nameof(CanInvite));
		OnPropertyChanged(nameof(HasPending));
		OnPropertyChanged(nameof(PendingText));
		OnPropertyChanged(nameof(PendingDetail));
		OnPropertyChanged(nameof(HasPendingDetail));
		OnPropertyChanged(nameof(JoinInviteName));
		OnPropertyChanged(nameof(NotNowName));
		OnPropertyChanged(nameof(Route));
		OnPropertyChanged(nameof(HasRoute));
	}

	[RelayCommand]
	private async Task Invite()
	{
		if (_flow is null || InviteTo is not { } to || IsInviting)
		{
			return;
		}

		Notice = "";
		IsInviting = true;
		try
		{
			WatchTitleRef? title = null;
			if (_title is { } reading)
			{
				try
				{
					title = await reading.WaitAsync(TimeSpan.FromSeconds(3)); // the title's ids; without them the invite still goes, and names no title
				}
				catch (Exception ex) when (ex is not OutOfMemoryException)
				{
					title = null;
				}
			}

			Notice = await _flow.InviteAsync(to.Address, title) ?? "";
		}
		finally
		{
			IsInviting = false;
			Refresh();
		}
	}

	/// <summary>
	/// "Turn on Friends": the switch of the Friends page (<see cref="FriendsSwitch"/>), with the same words by it. It shares nothing: each friend stays on
	/// what was chosen for them, Nothing until then. The invite being made stays: the title, and the friend the screen was opened for.
	/// </summary>
	[RelayCommand]
	private async Task TurnOnInbox()
	{
		if (_both is not null && _inbox is not null)
		{
			var says = _both.SaysWhenOn;
			await _both.SetAsync(true);
			Refresh();
			var first = _inbox.Problem is { Length: > 0 } problem ? problem : _wanted is not null && InviteTo is null ? NotAddedYetText : "";
			Notice = $"{first} {(_inbox.NeedsNewKey ? "" : says)}".Trim(); // sharing never starts again unsaid; a new key would share nothing
		}
	}

	[RelayCommand]
	private async Task JoinInvite()
	{
		if (_flow is null || _pending is not { } card)
		{
			return;
		}

		Notice = "";
		var error = await _flow.JoinAsync(card);
		Notice = error ?? "";
		Refresh();
		if (error is null)
		{
			Close?.Invoke();
		}
	}

	[RelayCommand]
	private void NotNow()
	{
		if (_pending is { } card)
		{
			_flow?.NotNow(card);
		}

		Refresh();
	}
}
