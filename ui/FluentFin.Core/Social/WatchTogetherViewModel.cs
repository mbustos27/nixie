using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the invite screen. Make an invite and copy it, or paste a friend's to join; one line says who
/// is in and how far apart the players are; Leave ends it. Closing the screen leaves the party running (the player carries on with it);
/// Leave, a server switch, standby and closing Nixie end it.
/// </summary>
public sealed partial class WatchTogetherViewModel : ObservableObject, IDisposable
{
	private readonly WatchFlow? _flow;

	public const int DefaultPort = 47820;
	public const string Title = "Watch together (Beta)";
	public const string MenuDetail = "Watch in step with a friend, over a private link";

	/// <summary>Set by the app: opens the invite screen. Null in a test host or a plugin with no window.</summary>
	public static Func<Task>? ShowScreen { get; set; }

	private readonly WatchTogetherSession _session;
	private readonly SocialStore _store;
	private readonly FriendInbox? _inbox;
	private (string Code, InboxAddress From)? _friendsInvite;
	private string? _filledAnswer; // the answer the inbox put in the box: a newer one takes its place, one the user pasted stays

	/// <param name="flow">1.23: the one-click invites (the app's). Without it the screen is 1.22's: codes, and what the inbox brings is filled in.</param>
	/// <param name="both">The app's one switch for Friends. Without it (a test with no friend status) the switch has the inbox alone.</param>
	public WatchTogetherViewModel(WatchTogetherSession session, SocialStore store, FriendInbox? inbox = null, WatchFlow? flow = null, FriendsSwitch? both = null)
	{
		_both = both ?? (inbox is null ? null : new FriendsSwitch(inbox));
		_session = session;
		_store = store;
		_inbox = inbox;
		_flow = flow;
		AdvancedOpen = flow is null || (session.IsActive && !session.IsOneClick); // a party made with codes: they are in there
		Friends = InboxRecipient.All(inbox);
		SendTo = Friends.FirstOrDefault();
		Address = LocalAddress() ?? "";
		Port = DefaultPort.ToString();
		_session.Changed += OnChanged;
		if (_inbox is not null)
		{
			_inbox.Changed += OnInbox;
			TakeFromInbox();
		}

		if (_flow is not null)
		{
			_flow.Changed += OnFlow;
			_pending = _flow.Pending; // the card as the screen opens with it
			InviteTo = InviteFriends.FirstOrDefault(); // one friend: already picked
		}
	}

	// ---- 1.21 (friend inbox): the codes go to a friend and come from one without a chat between

	/// <summary>Who an invite or an answer can be sent to.</summary>
	public IReadOnlyList<InboxRecipient> Friends { get; }

	[ObservableProperty]
	public partial InboxRecipient? SendTo { get; set; }

	/// <summary>"Sam sent you an invite.", over the box it was put in.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasFromInbox))]
	public partial string FromInbox { get; set; } = "";

	public bool HasFromInbox => FromInbox.Length > 0;

	/// <summary>Something to send, and somebody to send it to.</summary>
	public bool CanSendToFriend => Friends.Count > 0 && (HasInvite || HasAnswer);

	private void OnInbox() => OnScreen(() =>
	{
		TakeFromInbox();
		RefreshOneClick(); // 1.23: who can be invited, and whether the inbox is on
	});

	/// <summary>A code that came is only filled in: Join and Connect stay the user's.</summary>
	private void TakeFromInbox()
	{
		if (_flow is { HostsOneClick: true })
		{
			return; // 1.23: the answer to a one-click invite is taken by itself (WatchFlow): nothing to fill in or press
		}

		if (_friendsInvite is { } sent && JoinText.Trim() == sent.Code && _inbox?.IsFriend(sent.From) != true)
		{
			FromInbox = ""; // removed since: the code in the box is a stranger's now, and Join asks
			OnPropertyChanged(nameof(JoinAddress)); // and the line no longer names them
		}

		if (AwaitingAnswer)
		{
			if ((string.IsNullOrWhiteSpace(AnswerText) || AnswerText == _filledAnswer) && _inbox?.WaitingAnswer is { WatchCode: { } answer } from && answer != AnswerText)
			{
				AnswerText = _filledAnswer = answer;
				FromInbox = $"{from.From.Name} sent this answer. Press Connect.";
			}
		}
		else if (CanStart && string.IsNullOrWhiteSpace(JoinText) && _inbox?.WaitingInvites.FirstOrDefault(a => _flow?.HasCard(a) != true) is { WatchCode: { } invite } sender) // 1.23: with one-click invites it has its card, with Join and Not now
		{
			_friendsInvite = (invite, sender.From); // sealed by an added friend's key, so Join asks nothing more; any other text in the box is asked about
			JoinText = invite; // after the line above: what the box says of its invite names who sent it (JoinAddress)
			FromInbox = $"{sender.From.Name} sent this invite. Press Join to watch with them.";
			SendTo = Friends.FirstOrDefault(f => f.Address.Id == sender.From.Id) ?? SendTo; // the answer goes back to them
		}
	}

	[RelayCommand]
	private void SendToFriend()
	{
		if (_inbox is not null && SendTo is { } to && CanSendToFriend)
		{
			Sent = _inbox.SendWatch(to.Address, HasAnswer ? AnswerCode : InviteCode);
		}
	}

	/// <summary>What came of the last send.</summary>
	[ObservableProperty]
	public partial string Sent { get; set; } = "";

	// ---- end 1.21

	/// <summary>Set by the screen: runs a change on its thread (the party's events come from a socket's).</summary>
	public Action<Action>? Post { get; set; }

	/// <summary>
	/// The thread this screen's model was made on (the screen's). The dialog service gives the screen a NEW model after the screen set <see cref="Post"/> on its own, so
	/// <see cref="Post"/> can be null here; a change raised from a socket's or the timer's thread must still be drawn on this one (WinUI refuses it on any other:
	/// 0x8001010E, an unhandled error; and in 1.19.0 the throw went back into the party's own task, which ended the party with "the link failed" the moment a friend joined with this screen open).
	/// </summary>
	private readonly SynchronizationContext? _screen = SynchronizationContext.Current;

	[ObservableProperty]
	public partial string Address { get; set; }

	[ObservableProperty]
	public partial string Port { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanJoin), nameof(JoinAddress), nameof(HasJoinAddress))]
	public partial string JoinText { get; set; } = "";

	/// <summary>
	/// 1.23 (the security review's S1): what an invite that names a typed address does, said before Join: where this PC connects and who sees its
	/// IP address. Null for anything else: the relay's room and a direct invite name no address a person typed, and Nixie connects those by itself.
	/// Every host gets the line, loopback and a home network's too: it is the person who judges the address, not Nixie.
	/// </summary>
	/// <param name="who">The friend the invite came from through the friend inbox; null for one that was pasted (the name inside it is anyone's to type).</param>
	public static string? AddressLine(string? code, string? who)
	{
		if (WatchInvite.TryParse(code, allowLoopback: true) is not { IsRoom: false, IsPunch: false } invite)
		{
			return null;
		}

		var host = invite.Host.Contains(':') ? $"[{invite.Host}]" : invite.Host; // an IPv6 address, as it is written with a port
		return $"This invite connects directly to {host}:{invite.Port}, not through the relay. {(string.IsNullOrWhiteSpace(who) ? WhoeverMadeIt : who)} will see your IP address.";
	}

	public const string WhoeverMadeIt = "Whoever made it";

	/// <summary><see cref="AddressLine"/> for the invite in the box, on screen above Join for as long as that invite is there. Empty: nothing to say.</summary>
	public string JoinAddress => AddressLine(JoinText, _friendsInvite is { } sent && JoinText.Trim() == sent.Code && _inbox?.IsFriend(sent.From) == true ? sent.From.Name : null) ?? "";

	public bool HasJoinAddress => JoinAddress.Length > 0;

	partial void OnJoinTextChanged(string value) => JoinQuestion = ""; // the question was about the invite that was there

	/// <summary>After 1.20.0: asked before joining somebody who isn't an added friend: joining connects this PC to an address of their choice. Empty: nothing is asked.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasJoinQuestion))]
	public partial string JoinQuestion { get; set; } = "";

	public bool HasJoinQuestion => JoinQuestion.Length > 0 && CanStart;

	/// <summary>A refusal in words (a bad address, a port in use, an invite that isn't one), shown under the buttons.</summary>
	[ObservableProperty]
	public partial string Notice { get; set; } = "";

	public string Status => _session.IsActive ? _session.Status : _session.Status.Length > 0 ? _session.Status : "Not watching with anyone.";

	public bool HasNotice => Notice.Length > 0;

	partial void OnNoticeChanged(string value) => OnPropertyChanged(nameof(HasNotice));

	public bool IsActive => _session.IsActive;

	public bool IsHost => _session.Role == WatchRole.Host;

	public bool CanStart => !_session.IsActive;

	public bool CanJoin => !_session.IsActive && !string.IsNullOrWhiteSpace(JoinText);

	public string InviteCode => _session.InviteCode ?? "";

	public bool HasInvite => _session.InviteCode is not null;

	/// <summary>1.20: Settings' Direct link is on: "Make a direct invite" is offered.</summary>
	public bool DirectOn => _session.Punch?.Enabled == true;

	public bool CanStartDirect => CanStart && DirectOn;

	/// <summary>The host's invite is waiting for the friend's answer.</summary>
	public bool AwaitingAnswer => _session.AwaitingAnswer;

	/// <summary>The friend's answer, to send back to the host.</summary>
	public string AnswerCode => _session.AnswerCode ?? "";

	public bool HasAnswer => _session.AnswerCode is not null;

	public bool HasWarning => !string.IsNullOrEmpty(_session.Warning);

	public string Warning => _session.Warning ?? "";

	public const string DirectInviteNote = "It works once, for 10 minutes, and your friend needs Nixie 1.20 or newer. Your friend sends you an answer: paste it below.";

	public string InviteNote => _session.IsDirect
		? DirectInviteNote
		: "It works once, for 30 minutes.";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanTakeAnswer))]
	public partial string AnswerText { get; set; } = "";

	public bool CanTakeAnswer => AwaitingAnswer && !string.IsNullOrWhiteSpace(AnswerText);

	private void OnChanged() => OnScreen(Refresh);

	private void OnScreen(Action change)
	{
		if (Post is { } post)
		{
			post(change);
		}
		else if (_screen is not null && SynchronizationContext.Current != _screen)
		{
			_screen.Post(_ => change(), null);
		}
		else
		{
			change();
		}
	}

	private void Refresh()
	{
		OnPropertyChanged(nameof(Status));
		OnPropertyChanged(nameof(IsActive));
		OnPropertyChanged(nameof(IsHost));
		OnPropertyChanged(nameof(CanStart));
		OnPropertyChanged(nameof(CanJoin));
		OnPropertyChanged(nameof(HasJoinQuestion));
		OnPropertyChanged(nameof(InviteCode));
		OnPropertyChanged(nameof(HasInvite));
		OnPropertyChanged(nameof(DirectOn));
		OnPropertyChanged(nameof(CanStartDirect));
		OnPropertyChanged(nameof(AwaitingAnswer));
		OnPropertyChanged(nameof(AnswerCode));
		OnPropertyChanged(nameof(HasAnswer));
		OnPropertyChanged(nameof(Warning));
		OnPropertyChanged(nameof(HasWarning));
		OnPropertyChanged(nameof(InviteNote));
		OnPropertyChanged(nameof(CanTakeAnswer));
		OnPropertyChanged(nameof(CanSendToFriend));
		RefreshOneClick();
	}

	/// <summary>1.20: an invite for a direct link: nothing to type, nothing to forward. The friend sends an answer back, which is pasted next.</summary>
	[RelayCommand]
	private async Task CreateDirectInvite()
	{
		Notice = "";
		DropAnswer(); // one that waited was for an earlier invite
		using var me = _store.Identity(FriendsViewModel.DefaultName);
		var error = await _session.HostPunchAsync(me.Name, me);
		Notice = error ?? "";
		Refresh();
	}

	/// <summary>1.20: the host pastes the friend's answer.</summary>
	[RelayCommand]
	private void TakeAnswer()
	{
		var error = _session.TakeAnswer(AnswerText);
		Notice = error ?? "";
		ClearAnswer(); // used, or no good: either way the box is free for the right one
		TakeFromInbox(); // which may be waiting
		Refresh();
	}

	/// <summary>The answers so far were for an earlier invite.</summary>
	private void DropAnswer()
	{
		_inbox?.DropAnswers();
		ClearAnswer();
	}

	private void ClearAnswer()
	{
		_inbox?.WatchDone(AnswerText);
		AnswerText = "";
		_filledAnswer = null;
		FromInbox = "";
	}

	[RelayCommand]
	private void CreateInvite()
	{
		Notice = "";
		var address = Address?.Trim();
		if (!WatchInvite.ValidHost(address))
		{
			Notice = "Type the address your friend should connect to: your IP address or name.";
			return;
		}

		if (!int.TryParse(Port?.Trim(), out var port) || port is < 1024 or > 65535)
		{
			Notice = "Use a port from 1024 to 65535.";
			return;
		}

		try
		{
			using var me = _store.Identity(FriendsViewModel.DefaultName);
			_session.Host(address!, port, me.Name, signer: me); // signed with the friend key: a friend who added this person sees who made the invite
		}
		catch (SocketException)
		{
			Notice = $"Port {port} is in use. Try another one.";
		}

		Refresh();
		if (_session.IsActive)
		{
			_ = OpenRouterPortAsync(port);
		}
	}

	/// <summary>Settings' optional router port: asked only when it is on; the answer is said, a refusal with what to do instead.</summary>
	internal async Task OpenRouterPortAsync(int port)
	{
		if (PortOpening.Current is not { } opening)
		{
			return;
		}

		var result = await opening.OpenAsync(port).ConfigureAwait(false);
		var text = result switch
		{
			true => $"Port {port} is open on the router.",
			false => "The router didn't open the port. Open it on the router yourself, or use a VPN with your friend.",
			null => "",
		};
		if (!_session.IsActive || _session.FriendIsIn)
		{
			opening.CloseInBackground(); // the party ended, or the one friend came in, while the router was being asked: do not leave the port open
			return;
		}

		if (result == true && opening.OutsideOf(port) is var outside && outside != port)
		{
			using var me = _store.Identity(FriendsViewModel.DefaultName);
			text = _session.NamePort(outside, me)
				? $"The router opened port {outside} instead of {port}. The invite now names it: copy it again if you already sent it."
				: $"The router opened port {outside} instead of {port}. The invite stays as it is, because it names this PC's own address.";
		}

		if (text.Length > 0)
		{
			OnScreen(() => Notice = text); // 1.20.1: the router's answer comes on a pool thread
		}
	}

	[RelayCommand]
	private async Task Join()
	{
		Notice = "";
		JoinQuestion = UnknownHost(JoinText) ?? "";
		if (!HasJoinQuestion)
		{
			await JoinNow();
		}
	}

	/// <summary>The answer to <see cref="JoinQuestion"/>. A command of its own, so a second press of Join doesn't answer it.</summary>
	[RelayCommand]
	private async Task JoinAnyway()
	{
		if (HasJoinQuestion)
		{
			JoinQuestion = "";
			await JoinNow();
		}
	}

	[RelayCommand]
	private void CancelJoin()
	{
		_inbox?.WatchDone(JoinText);
		JoinQuestion = "";
	}

	/// <summary>What to ask before joining this invite; null when an added friend's key signed it, or when it is no invite or has run out (joining says so without connecting).</summary>
	private string? UnknownHost(string code)
	{
		if ((_friendsInvite is { } sent && code.Trim() == sent.Code && _inbox?.IsFriend(sent.From) == true) || WatchInvite.TryParse(code) is not { } invite || invite.IsExpired(DateTimeOffset.UtcNow) || invite.TrustedBy(_store.Friends()) is not null)
		{
			return null;
		}

		// the name typed in the invite isn't shown: anyone can type one (docs/WATCH-TOGETHER.md)
		return "This invite isn't from a friend you added. Joining connects this PC to the address in it. Join only if you know who sent it.";
	}

	private async Task JoinNow()
	{
		_inbox?.WatchDone(JoinText);
		FromInbox = "";
		using var me = _store.Identity(FriendsViewModel.DefaultName);
		var error = await _session.JoinAsync(JoinText.Trim(), me.Name, myFriends: _store.Friends());
		Notice = error ?? "";
		Refresh();
	}

	[RelayCommand]
	private void Leave()
	{
		_session.Leave(null);
		Notice = "";
		JoinQuestion = "";
		DropAnswer();
		Sent = "";
		Refresh();
	}

	/// <summary>This PC's first usable local address (the one a friend on the same network or VPN would reach), or null.</summary>
	public static string? LocalAddress()
	{
		try
		{
			return NetworkInterface.GetAllNetworkInterfaces()
				.Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
				.SelectMany(n => n.GetIPProperties().UnicastAddresses)
				.Select(a => a.Address)
				.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254", StringComparison.Ordinal))
				?.ToString();
		}
		catch (NetworkInformationException)
		{
			return null;
		}
	}

	public void Dispose()
	{
		_session.Changed -= OnChanged;
		if (_flow is not null)
		{
			_flow.Changed -= OnFlow;
		}

		if (_inbox is not null)
		{
			_inbox.Changed -= OnInbox;
		}
	}
}
