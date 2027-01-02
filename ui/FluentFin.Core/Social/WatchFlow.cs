using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Social;

/// <summary>A friend's invite that waits for an answer: what its card says.</summary>
/// <param name="Text">"Sam invites you to watch together."</param>
/// <param name="Detail">A second line (the title isn't on this server), or empty. Never a title's name.</param>
public sealed record PendingWatch(string From, string Text, string Detail)
{
	/// <summary>Which invite the card is for (<see cref="WatchNote.IdOf"/>: a hash, never the invite's secret). Its Join and Not now answer this invite and no other.</summary>
	public string Invite { get; init; } = "";

	public string JoinName => $"Join {From}'s watch party";

	public string NotNowName => $"Not now: turn down {From}'s invite";
}

/// <summary>
/// Nixie 1.23 (one-click invites): Watch together between two friends who have the friend inbox on, with nothing to copy, paste or type. The host picks
/// a friend and presses Invite: the invite goes through the inbox, sealed for that friend. The friend's Nixie shows a card with Join and Not now, and
/// joins nothing by itself. After Join the answer travels back the same way and is taken here without a press. How the two PCs connect is chosen here
/// too: a direct link first when Settings' Direct link is on, the relay's room when it fails or is off (<see cref="WatchTogetherSession"/>).
/// One of these per app; it works whether or not the invite screen is open. Events come on any thread, and none of the calls throws.
/// </summary>
public sealed class WatchFlow : IDisposable
{
	public const string InboxOffText = "Inviting a friend with one click needs Friends, which is off.";
	public const string NoFriendsText = "Nobody to invite yet. Give a friend your link on the Friends page. Once you have added each other, they are listed here.";
	public const string TitleMissingText = "The title they picked wasn't found on the server you use. You can still join.";
	public const string GoneText = "That invite isn't there any more. It ran out, or was taken back.";
	public const string NotSentText = "Nixie couldn't send the invite, so nothing was started. Try again.";
	/// <summary>A press while the one before it is still on its way (an address is being looked up): said, so no button is left looking dead.</summary>
	public const string BusyText = "Nixie is still working on the last press. Try again in a moment.";

	public const string AnswerNotSentText = "Nixie couldn't send your answer, so nothing was joined. Try again.";

	/// <summary>
	/// What the relay sees of a relayed party, from the code: the room's name is a hash of the invite's secret (<c>RelayRoom</c>), the request is signed with
	/// the inbox key (<c>RelaySocket</c>), and every frame is AES-256-GCM under keys only the two PCs have (<c>RelayCipher</c>).
	/// </summary>
	public const string RelaySees = "It sees that two keys share a room, when, how much is sent and your IP address. The position, pause state, speed, title id and both names are encrypted between the two PCs: the relay can't read or change them.";

	/// <summary>With Settings' Direct link on: the relay is the way when the direct one fails, or the friend has Direct link off.</summary>
	public const string RelayFacts = "If your two PCs can't connect directly, or your friend has Direct link off, the party goes through Nixie's relay, the small server Friends uses. " + RelaySees;

	/// <summary>With Direct link off (as installed): every party started here goes through the relay, and the paragraph says so.</summary>
	public const string RelayFactsDirectOff = "Direct link is off in Settings, so the party goes through Nixie's relay, the small server Friends uses. " + RelaySees;

	/// <summary>The paragraph for this PC's setting, now.</summary>
	public string RelayFactsNow => _session.Punch is { Enabled: true } ? RelayFacts : RelayFactsDirectOff;

	/// <summary>A friend's row's button, as Narrator says it.</summary>
	public static string WatchWithName(string name) => $"Watch together with {name}";

	public const string DirectLine = "Connected directly between your two PCs.";
	public const string RelayedLine = "Connected through Nixie's relay. It can't read or change what is sent.";

	private readonly WatchTogetherSession _session;
	private readonly SocialStore _store;
	private readonly FriendInbox _inbox;
	private readonly Lock _lock = new();
	private Sent? _out;
	private Shown? _shown;
	private Shown? _joined; // the friend's invite that was joined, until its party is on or over
	private Shown? _partyOf; // the friend's invite whose party this PC is in, until that party is over: its title is opened for that party only
	private string? _visible; // the invite whose card is up
	private string? _unseen; // who invited while nothing could be shown
	private string _waiting = ""; // the invites that could be joined, with or without a place for a card
	private Timer? _expiry;
	private int _busy;
	private bool _disposed;
	private readonly Dictionary<string, InboxAddress> _told = []; // who this flow queued a word for: closing waits for theirs, and for nobody else's

	public WatchFlow(WatchTogetherSession session, SocialStore store, FriendInbox inbox)
	{
		(_session, _store, _inbox) = (session, store, inbox);
		inbox.TakesWatch = Takes;
		inbox.Changed += Look;
		inbox.Noted += OnNote;
		inbox.LeavingWatch = OnInboxLeaving;
		session.Changed += OnSession;
	}

	/// <summary>The invite that is out, to one friend.</summary>
	private sealed class Sent(InboxAddress to, string code, WatchInvite invite)
	{
		public InboxAddress To => to;

		public string Code => code;

		public WatchInvite Invite => invite;

		public bool Joined { get; set; }
	}

	/// <summary>The friend's invite that waits here.</summary>
	private sealed class Shown(InboxAddress from, string code, WatchInvite invite)
	{
		public InboxAddress From => from;

		public string Code => code;

		public WatchInvite Invite => invite;

		public WatchTitleRef? Title { get; } = WatchTitleRef.TryParse(invite.Title);

		public FoundTitle? Found { get; set; }

		public bool Looked { get; set; }

		/// <summary>The server and user the title was looked up as (<see cref="WatchTogetherSession.Identity"/>): what one profile may see is not another's.</summary>
		public string? LookedAs { get; set; }

		/// <summary>The lookup under <see cref="LookedAs"/>, done or not.</summary>
		public Task<FoundTitle?>? Lookup { get; set; }

		/// <summary>Its card was up at some time.</summary>
		public bool Seen { get; set; }

		/// <summary>Its host took it back (after Join was pressed here).</summary>
		public bool Off { get; set; }
	}

	/// <summary>The app's word on whether a card has a place now: not over a film, not on the sign-in screen. The invite waits meanwhile, as a friend request does.</summary>
	public Func<bool> CanShow { get; set; } = () => true;

	/// <summary>Finds and opens an invite's title in this library; null where there is none (a test host).</summary>
	public IWatchTitles? Titles { get; set; }

	/// <summary>Something a card or the invite screen shows changed.</summary>
	public event Action? Changed;

	/// <summary>One line for the window's notice (an invite that ran out unseen, one that was taken back).</summary>
	public event Action<string>? Said;

	public bool InboxOn => _inbox.Enabled;

	/// <summary>1.26: Friends went on or off, or its friends changed.</summary>
	public event Action? InboxChanged
	{
		add => _inbox.Changed += value;
		remove => _inbox.Changed -= value;
	}

	/// <summary>Who can be invited: friends added on both sides, by name.</summary>
	public IReadOnlyList<InboxRecipient> Friends() => InboxRecipient.All(_inbox);

	/// <summary>An invite of this PC's is out or its party is on: answers are taken here, not by the screen.</summary>
	public bool HostsOneClick
	{
		get
		{
			lock (_lock)
			{
				return _out is not null;
			}
		}
	}

	/// <summary>The friend's invite to answer, when a card has a place for it; else null.</summary>
	public PendingWatch? Pending
	{
		get
		{
			Shown? shown;
			lock (_lock)
			{
				shown = _visible is null ? null : _shown;
			}

			return shown is null ? null
				: new PendingWatch(shown.From.Name, $"{shown.From.Name} invites you to watch together.", shown is { Title: not null, Looked: true, Found: null } && shown.LookedAs == Who() ? TitleMissingText : "") { Invite = WatchNote.IdOf(shown.Invite) };
		}
	}

	/// <summary>
	/// 1.26 (Watch together lock): the invite that waits from somebody, also while no card has a place (the player's page shows its own Join for it), and also
	/// behind another friend's. Joined with <see cref="JoinAsync"/>.
	/// </summary>
	public PendingWatch? InviteFrom(Func<InboxAddress, bool> who) =>
		_inbox.WaitingInvites.LastOrDefault(a => HasCard(a) && who(a.From)) is { } arrival && WatchInvite.TryParse(arrival.WatchCode) is { } invite
			? new PendingWatch(arrival.From.Name, $"{arrival.From.Name} invites you to watch together.", "") { Invite = WatchNote.IdOf(invite) }
			: null;

	/// <summary>1.26: see <see cref="Inbox.FriendRequests.HasNewerTwin"/>.</summary>
	internal bool HasNewerTwin(string friendId) => _inbox.Book?.HasNewerTwin(friendId) == true;

	/// <summary>1.26 (Watch together lock): the friend the party that is on is with, by their key; null while none is, and for a party made with a pasted code (its friend isn't known here).</summary>
	public InboxAddress? With
	{
		get
		{
			if (!_session.IsConnected)
			{
				return null;
			}

			lock (_lock)
			{
				return _out is { } sent ? (_session.InviteCode == sent.Code ? sent.To : null) : _session.Role == WatchRole.Guest ? (_partyOf ?? _joined)?.From : null;
			}
		}
	}

	/// <summary>How the party that is on travels, once the friend is there; empty before.</summary>
	public string Route => !_session.IsConnected ? "" : _session.IsRelayed ? RelayedLine : _session.IsDirect ? DirectLine : "";

	// ---- host

	/// <summary>
	/// Invites one friend. Null when the invite is on its way (the session's line says the rest), else why not. A direct link is tried first when Settings'
	/// Direct link is on; otherwise the invite is for the relay's room, and no address of this PC is looked up or sent.
	/// </summary>
	public async Task<string?> InviteAsync(InboxAddress to, WatchTitleRef? title = null)
	{
		if (!_inbox.Enabled)
		{
			return InboxOffText;
		}

		if (!_inbox.IsMutual(to))
		{
			return $"{to.Name} isn't on your friends list any more, or hasn't added you yet.";
		}

		if (Interlocked.Exchange(ref _busy, 1) == 1)
		{
			return BusyText; // a press while another (Invite or Join) is still on its way: one thing at a time, and said
		}

		try
		{
			string? error;
			using (var me = _store.Identity(FriendsViewModel.DefaultName))
			{
				error = _session.Punch is { Enabled: true }
					? await _session.HostPunchAsync(me.Name, me, to.Name, title?.ToText()).ConfigureAwait(false)
					: _session.HostRoom(me.Name, me, to.Name, title?.ToText());
			}

			if (error is not null)
			{
				return error;
			}

			if (_session.InviteCode is not { } code || WatchInvite.TryParse(code, allowLoopback: true) is not { } invite)
			{
				return null; // left while the address was looked up: the session said so
			}

			_inbox.DropAnswers(); // what waited was for an earlier invite
			lock (_lock)
			{
				_out = new Sent(to, code, invite);
			}

			if (Send(to, code) != true)
			{
				lock (_lock)
				{
					_out = null;
				}

				_session.Leave("");
				return NotSentText;
			}

			_ = SayQueuedAsync(to, code, _session.Status);
			Look(); // an answer can't be here yet; the screens hear that an invite is out
			return null;
		}
		catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
		{
			return "Nixie couldn't use this PC's friend key, so nothing was sent. Open Friends to check your code.";
		}
		finally
		{
			Volatile.Write(ref _busy, 0);
		}
	}

	/// <summary>How long an invite may be on its way to the relay before the line says it hasn't gone.</summary>
	internal TimeSpan QueuedAfter { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>Tests: whether the invite is still queued for the relay (the inbox tries again a minute after a failure, longer than a test waits).</summary>
	internal Func<bool>? StillQueued { get; set; }

	/// <summary>
	/// The invite is queued; when the relay can't be reached it stays queued, and the friend has nothing to join. The line says that instead of "Waiting for
	/// Bob to join", and goes back to it when the invite went.
	/// </summary>
	private async Task SayQueuedAsync(InboxAddress to, string code, string waiting)
	{
		try
		{
			await Task.Delay(QueuedAfter).ConfigureAwait(false);
			var queued = PartyText.Queued(to.Name);
			var said = false;
			while (!_disposed && (StillQueued?.Invoke() ?? _inbox.HasOutgoing(to)) && _session.InviteCode == code && _session.Status == (said ? queued : waiting))
			{
				_session.Reword(code, waiting, queued);
				said = true;
				await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
			}

			if (said)
			{
				_session.Reword(code, queued, waiting);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// a line, not the party
		}
	}

	/// <summary>Whether a card or a waiting invite of this PC's takes what came: then no notice asks the user to open a window for it.</summary>
	private bool Takes(InboxArrival arrival)
	{
		if (arrival.WatchCode is not { } code)
		{
			return false;
		}

		if (code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal))
		{
			return HasCard(arrival); // the card; else the notice and the box, as 1.22 had them
		}

		lock (_lock)
		{
			return _out is { Joined: false } sent && sent.To.Id == arrival.From.Id;
		}
	}

	/// <summary>
	/// Whose invite gets a card with Join: a friend added on both sides. Somebody this PC added who hasn't added it back can still send an invite (they have
	/// the address from the request); theirs is filled in under "Connect another way" and says who sent it, as 1.22 did, and nothing more is offered.
	/// </summary>
	/// <para>
	/// 1.23 (the security review's S1): and only an invite Nixie connects by itself, the relay's room or a direct link between the two PCs (a punched
	/// one). A plain invite names an address its maker typed: Join on a card dialed it, whatever it was (a device on this PC's network, this PC itself),
	/// unencrypted and with Direct link off, while the screen spoke of the relay. That kind is filled in under "Connect another way", as in 1.22, where
	/// the person sees the address and chooses.
	/// </para>
	public bool HasCard(InboxArrival arrival) => _inbox.IsMutual(arrival.From) && IsCardKind(WatchInvite.TryParse(arrival.WatchCode));

	/// <summary>
	/// The kinds of invite a card's Join may connect to: the room's, and a punched direct one. Not a plain one, whose host and port its maker typed
	/// and which is dialed as written. A punched invite names addresses too (up to <see cref="Punch.CandidateRules.Max"/> numeric candidates its
	/// maker's Nixie gathered, or whatever a changed client put there, home-network addresses included): Join sends each one that
	/// <see cref="Punch.CandidateRules"/> lets through the punch's small UDP packets, and the party runs only with a peer that holds the invite's secret.
	/// </summary>
	internal static bool IsCardKind(WatchInvite? invite) => invite is { IsRoom: true } or { IsPunch: true };

	/// <summary>Join's answer for an invite that names a typed address.</summary>
	public const string TypedAddressText = "This invite names an address to connect to. Open Watch together and use Connect another way to see it and join.";

	/// <summary>The friend's answer to the invite that is out is taken as it comes: nobody pastes or presses anything.</summary>
	private void TakeAnswers()
	{
		Sent? sent;
		lock (_lock)
		{
			sent = _out;
		}

		for (var i = 0; sent is not null && i < 20 && _session.AwaitingAnswer && _session.InviteCode == sent.Code && _inbox.WaitingAnswer is { WatchCode: { } answer } from; i++)
		{
			_inbox.WatchDone(answer);
			if (from.From.Id == sent.To.Id)
			{
				_session.TakeAnswer(answer); // one for an earlier invite is refused there, and the next is looked at
			}
		}
	}

	private void OnNote(InboxArrival arrival)
	{
		if (arrival.Note is not { } note)
		{
			return;
		}

		Sent? sent;
		Shown? shown;
		Shown? joined;
		lock (_lock)
		{
			(sent, shown, joined) = (_out, _shown, _joined);
		}

		// the invite that was joined here is off: its host left before this PC was in. Nothing else would say so until the invite runs out
		if (joined is not null && joined.From.Id == arrival.From.Id && note.What == WatchNote.Off && note.IsAbout(joined.Invite))
		{
			joined.Off = true; // a Join still on its way reads it
			EndJoined(joined);
		}

		if (sent is not null && sent.To.Id == arrival.From.Id && note.IsAbout(sent.Invite) && _session.InviteCode == sent.Code)
		{
			if (note.What == WatchNote.Room)
			{
				_session.GoThroughRelay();
			}
			else if (note.What == WatchNote.NotNow && !_session.IsConnected)
			{
				lock (_lock)
				{
					_out = null; // nothing to take back: they answered
				}

				_session.Leave(PartyText.NotNow(sent.To.Name));
			}
		}

		// an invite made by hand and sent through the inbox: its "not now" is said (the invite stays: it may be somebody else's too)
		if (sent is null && note.What == WatchNote.NotNow && _session is { Role: WatchRole.Host, IsConnected: false, InviteCode: { } mine } && _inbox.IsFriend(arrival.From)
			&& note.IsAbout(WatchInvite.TryParse(mine, allowLoopback: true)))
		{
			Said?.Invoke(PartyText.NotNow(arrival.From.Name));
		}

		// taken back: the invite goes, wherever it waits. One behind another friend's card has no card yet, and would get one later for a party that is off
		if (note.What == WatchNote.Off && _inbox.WaitingInvites.FirstOrDefault(a => a.From.Id == arrival.From.Id && note.IsAbout(WatchInvite.TryParse(a.WatchCode))) is { WatchCode: { } off })
		{
			_inbox.WatchDone(off);
			var wasUp = false;
			lock (_lock)
			{
				if (shown is not null && shown.Code == off)
				{
					wasUp = _visible == off;
					_unseen = null; // taken back: nothing was missed
				}
			}

			if (wasUp)
			{
				Said?.Invoke(PartyText.TookBack(arrival.From.Name));
			}

			Look();
		}
	}

	/// <summary>Ends the wait for a host who took the invite back. Not a party that is on: that one ends by its own word.</summary>
	private void EndJoined(Shown joined)
	{
		if (_session is { Role: WatchRole.Guest, IsConnected: false })
		{
			lock (_lock)
			{
				if (!ReferenceEquals(_joined, joined))
				{
					return;
				}

				_joined = null;
			}

			_session.Leave(PartyText.TookBack(joined.From.Name));
		}
	}

	private void OnSession()
	{
		Sent? over = null;
		lock (_lock)
		{
			if (_joined is not null && _busy == 0 && (!_session.IsActive || _session.IsConnected))
			{
				_joined = null; // in, or over: an "off" for it means nothing now
			}

			if (!_session.IsActive)
			{
				_partyOf = null; // over: a title still being looked up is not opened behind the user's back
			}

			if (_out is { } sent)
			{
				sent.Joined |= _session.IsConnected && _session.InviteCode == sent.Code;
				if (!_session.IsActive || _session.InviteCode != sent.Code)
				{
					(over, _out) = (sent, null);
				}
			}
		}

		if (over is { Joined: false })
		{
			Tell(over.To, WatchNote.About(over.Invite, WatchNote.Off)); // their card goes; nothing is sent when the inbox is off
		}

		Raise();
	}

	// ---- friend

	/// <summary>Looks again at what waits and whether it can be shown. Call it when <see cref="CanShow"/> may have turned; from any thread.</summary>
	public void Look()
	{
		if (_disposed)
		{
			return;
		}

		if (_session.Relay is { CanUse: false })
		{
			_session.RelayTurnedOff(); // the inbox's switch is the relay's too: a party in the room ends, one standing by there leaves
		}

		EndWithRemoved();
		TakeAnswers();
		var arrival = _inbox.WaitingInvites.FirstOrDefault(HasCard); // a friend's on both sides, of a kind Nixie connects by itself, not run out; the oldest
		var invite = arrival?.WatchCode is { } text ? WatchInvite.TryParse(text) : null;
		var canShow = CanShow();
		var waiting = string.Join('|', _inbox.WaitingInvites.Where(HasCard).Select(a => a.WatchCode));
		Shown? fresh = null;
		string? missed = null;
		bool changed;
		lock (_lock)
		{
			if (arrival is null || invite is null)
			{
				_shown = null;
			}
			else if (_shown?.Code != arrival.WatchCode)
			{
				_shown = fresh = new Shown(arrival.From, arrival.WatchCode!, invite);
				_unseen = null; // a newer invite: the one before it is not worth a line
			}

			var visible = canShow ? _shown?.Code : null;
			changed = visible != _visible || waiting != _waiting;
			(_visible, _waiting) = (visible, waiting);
			if (_shown is not null)
			{
				_shown.Seen |= visible is not null;
				_unseen = _shown.Seen ? null : _shown.From.Name; // waits behind a film, unseen so far
			}
			else if (_unseen is not null && canShow)
			{
				(missed, _unseen) = (_unseen, null); // it ran out behind the film: said once, now that a line has a place
			}

			// the timer is set again when it came and the same invite is still good: it waits no longer than an hour at a time (Due), so the card of
			// an invite that lasts longer stayed after its end, with a Join that could only say it was gone
			if (_shown is null || fresh is not null || _expiryCame)
			{
				_expiryCame = false;
				_expiry?.Dispose();
				ExpiryIn = _shown is null ? null : Due(_shown.Invite.ExpiresAt - _inbox.Now());
				ExpirySet += _shown is null ? 0 : 1;
				_expiry = ExpiryIn is not { } due ? null : new Timer(_ =>
				{
					try
					{
						ExpiryCame();
					}
					catch (Exception)
					{
						// nothing may escape a timer's thread
					}
				}, null, due, Timeout.InfiniteTimeSpan);
			}
		}

		Shown? waits;
		Sent? mine;
		lock (_lock)
		{
			(waits, mine) = (_shown, _out);
		}

		// both invited each other: one invite goes on, and both PCs pick the same one (the keys' order). The other host's Nixie takes its own back, and
		// keeps the card; nobody is joined to anything without a press. Only for an invite a Nixie 1.23 made by itself (the room's, or a one-click direct one):
		// one made by hand, or by Nixie 1.22, has a host who follows no such rule, so its card shows and this PC's invite stays out, as before
		// (1.26: also when theirs waits behind another friend's)
		if (mine is { Joined: false } && _inbox.WaitingInvites.FirstOrDefault(a => HasCard(a) && a.From.Id == mine.To.Id) is { WatchCode: { } theirs } crossed
			&& WatchInvite.TryParse(theirs) is { } other && (other.IsRoom || other.OneClick) && _inbox.Me?.Me.Id is { } me && !_session.IsConnected && _session.InviteCode == mine.Code)
		{
			if (string.CompareOrdinal(me, crossed.From.Id) < 0)
			{
				Answered(theirs);
				_inbox.WatchDone(theirs); // this PC's invite is the one: theirs is off in a moment, and its card would only be in the way
				Look();
				return;
			}

			_session.Leave(PartyText.Crossed(crossed.From.Name));
		}

		if (waits is not null)
		{
			Lookup(waits); // the first time, and again when the user or the server changed since: the answer was the other profile's
		}

		if (missed is not null)
		{
			Said?.Invoke($"{missed} invited you to watch together while Nixie was busy. That invite ran out.");
		}

		if (changed)
		{
			Raise();
		}
	}

	/// <summary>
	/// The friend of the invite that is out, or of the one-click party that is on, was removed on the Friends page: the invite is taken back (their card
	/// goes) and the party ends, on this PC's word. Removing somebody and going on watching with them is nobody's wish, and an invite to a stranger
	/// can't be answered. While the inbox is off or another window has it, who is a friend isn't known here, and nothing is ended on that.
	/// The friend's Nixie is told what it is told when anyone leaves: never that they were removed.
	/// </summary>
	private void EndWithRemoved()
	{
		if (_inbox.Book is null)
		{
			return;
		}

		InboxAddress? with;
		lock (_lock)
		{
			with = _out is { } sent ? sent.To
				: _session.Role == WatchRole.Guest ? (_partyOf ?? _joined)?.From
				: null;
		}

		if (with is not null && _session.IsActive && !_inbox.IsFriend(with))
		{
			_session.Leave(PartyText.Removed(with.Name)); // OnSession sends the "off" for an invite nobody joined: the word still reaches their box
		}
	}

	public const string SleepText = "The watch party ended because the PC went to sleep.";

	private Task _power = Task.CompletedTask;

	/// <summary>How long standby waits for the word to reach the relay: Windows gives a program about two seconds in all.</summary>
	internal TimeSpan SleepWithin { get; set; } = TimeSpan.FromSeconds(1);

	/// <summary>
	/// Windows says the PC goes to sleep, or is back. Going: the party ends first, so the word that an invite is off is queued and gets its moment to
	/// reach the relay (<see cref="SleepWithin"/> at most), and only then is the inbox's connection let go. The other way round the connection was
	/// already closing when the word was queued, and the friend's card stayed up for as long as this PC slept. Back: the inbox connects again. The
	/// calls run one after another in the order they came, so a wake during the wait never leaves the inbox held.
	/// Nixie 1.23.2: the place in that order is taken here, on the caller's thread, before this returns, and the work runs on other threads
	/// whatever the caller's is (nothing of it on a window's thread, which could be waiting for it).
	/// </summary>
	public Task PowerAsync(bool sleeps) => PowerAsync(sleeps, ofGuard: null);

	/// <param name="ofGuard">
	/// Nixie 1.23.4: the wake guard's own "it is back" carries the number of the sleep it watched, and does nothing when its turn comes after a
	/// newer word's. The guard looked at that number before it asked, and a word that the PC goes to sleep again could take its place between
	/// the look and the asking: the old guard then lifted the new sleep's hold and ended the new sleep's guard.
	/// </param>
	private Task PowerAsync(bool sleeps, int? ofGuard)
	{
		lock (_lock)
		{
			return _power = After(_power);
		}

		async Task After(Task before)
		{
			// Never under the flow's lock: without this, a call that finds nothing before it would run on, lock held, into the party's own lock
			// (Leave), while a direct invite that holds the party's lock asks for the flow's. (And never on the caller's thread: 1.23.2.)
			await before.ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);
			try
			{
				int guard;
				lock (_lock)
				{
					if (ofGuard is { } watched && watched != _sleepNo)
					{
						return; // a newer word came first: that sleep is not this guard's to end
					}

					guard = ++_sleepNo; // a guard that still watches an earlier sleep ends: this call is newer
				}

				// Nixie 1.23.4: from the moment the number is taken. That ended the guard of an earlier sleep, whose hold may still be on: a throw
				// in what follows (the party's end, the wait for the relay) on a second sleep would leave that hold with no guard at all.
				try
				{
					if (sleeps)
					{
						_session.Leave(SleepText);
						InboxAddress[] told;
						lock (_lock)
						{
							told = [.. _told.Values];
						}

						await _inbox.FlushAsync(SleepWithin, told).ConfigureAwait(false);
					}

					await _inbox.Hold(FriendInbox.Sleep, sleeps).ConfigureAwait(false);
				}
				finally
				{
					// Nixie 1.23.4: also when the hold threw. It is placed before anything of it can throw (a listener of the inbox's, say), and a
					// hold with no guard lasts until Nixie is restarted if nobody says the PC is back.
					if (sleeps)
					{
						Guarding = WakeGuard(guard);
					}
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				// sleep goes on
			}
		}
	}

	private int _sleepNo;

	/// <summary>The guard of the last sleep, done when it has ended (for tests).</summary>
	internal Task Guarding { get; private set; } = Task.CompletedTask;

	/// <summary>The wake guard looks this often.</summary>
	internal TimeSpan WakeLook { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>A look that comes this much later than it was due: the PC slept meanwhile (nothing runs then), and is back.</summary>
	internal TimeSpan WakeGap { get; set; } = TimeSpan.FromSeconds(5);

	/// <summary>
	/// This long after the word that the PC goes to sleep, it has slept and is back, or it never went (Windows gives a program about two
	/// seconds, and suspends within seconds of them): either way the connection is wanted again.
	/// </summary>
	internal TimeSpan WakeAtLatest { get; set; } = TimeSpan.FromSeconds(30);

	/// <summary>The clock on the wall (it goes on while the PC sleeps), and the wait between two looks (it does not): for tests.</summary>
	internal Func<DateTimeOffset> WallClock { get; set; } = () => DateTimeOffset.UtcNow;

	internal Func<TimeSpan, Task> WakeWait { get; set; } = Task.Delay;

	/// <summary>
	/// Nixie 1.23.2: the inbox's hold for sleep never outlives the sleep, also when nobody says the PC is back. Windows' word that it is
	/// back does not always come: the one the standby handler hears is sent only when someone is at the PC, so a PC woken over the network and
	/// used from afar kept the hold, and with it no connection and no retry (the inbox showed "Starting." until Nixie was restarted). From the
	/// hold on, this looks every <see cref="WakeLook"/>, which no program can do while the PC sleeps. A look that comes
	/// <see cref="WakeGap"/> late says it slept and is back; <see cref="WakeAtLatest"/> after the word says the same, or that it never slept
	/// (a sleep that was called off). Then it does what the word that the PC is back does, in the same order of calls: twice is as once. A
	/// newer word, either way, ends this guard (<paramref name="no"/>).
	/// </summary>
	private async Task WakeGuard(int no)
	{
		try
		{
			var began = WallClock();
			var last = began;
			while (true)
			{
				await WakeWait(WakeLook).ConfigureAwait(false);
				lock (_lock)
				{
					if (_disposed || _sleepNo != no)
					{
						return;
					}
				}

				var now = WallClock();
				if (now < last || now - last >= WakeLook + WakeGap || now - began >= WakeAtLatest)
				{
					break;
				}

				last = now;
			}

			await PowerAsync(sleeps: false, ofGuard: no).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// the word that the PC is back still lifts the hold
		}
	}

	/// <summary>
	/// Nixie 1.23.2: standby as the handler Windows calls runs it. Since 1.23.1 <see cref="PowerAsync"/> gives its caller back at once, before
	/// the party has ended, and the app's handler let it go: a PC that suspends the moment the handler returns had told nobody, and the friend
	/// kept an invite that could not be joined. Going to sleep the caller waits for the work, <see cref="SleepWithin"/> at most (it runs on
	/// other threads: no lock of the caller's and no lock of the flow's is held across it). False: the wait ran out first (the work goes on by
	/// itself). The call's place among the others is taken before this returns, so two words handled close together keep their order.
	/// </summary>
	public bool Power(bool sleeps)
	{
		var work = PowerAsync(sleeps);
		if (!sleeps)
		{
			return true; // waking: nothing has to be out before the handler returns
		}

		try
		{
			return work.Wait(SleepWithin);
		}
		catch (AggregateException)
		{
			return true; // sleep goes on
		}
	}

	/// <summary>How long the inbox's switch waits for the word that an invite is off to reach the relay, before it closes anyway.</summary>
	internal TimeSpan OffWithin { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>
	/// The friend inbox's switch was turned off (<see cref="FriendInbox.LeavingWatch"/>), and the inbox still runs for this moment: an invite of this PC's
	/// that is out is taken back, so the friend's card goes instead of staying until the invite runs out with a Join that can't work, and a one-click
	/// party that is on ends with a word to the friend. Then the inbox closes. A party made by hand ("Connect another way") needs no inbox and stays.
	/// Closing Nixie is <see cref="CloseAsync"/>'s, before this.
	/// </summary>
	private async Task OnInboxLeaving(bool switchedOff)
	{
		if (!switchedOff || _disposed)
		{
			return;
		}

		InboxAddress? with;
		lock (_lock)
		{
			with = _out is { } sent ? sent.To
				: _session.Role == WatchRole.Guest ? (_partyOf ?? _joined)?.From
				: null;
		}

		if (with is null || !_session.IsActive)
		{
			return;
		}

		_session.Leave(_session.IsConnected ? PartyText.InboxOffParty : PartyText.InboxOffInvite(with.Name)); // OnSession queues the "off" for an invite nobody joined
		await _inbox.FlushAsync(OffWithin, [with]).ConfigureAwait(false);
	}

	private bool _expiryCame;

	/// <summary>How long the card's timer was last set for, or null with no card to end; and how many times it was set.</summary>
	internal TimeSpan? ExpiryIn { get; private set; }

	internal int ExpirySet { get; private set; }

	/// <summary>The card's timer came: looks again, and sets the timer again when the invite is still good.</summary>
	internal void ExpiryCame()
	{
		lock (_lock)
		{
			_expiryCame = true;
		}

		Look();
	}

	/// <summary>When to look again for an invite that runs out in <paramref name="left"/>: just after, and never further off than an hour (the date in an invite is its maker's word, and a timer takes no more than 49 days).</summary>
	internal static TimeSpan Due(TimeSpan left) =>
		left < TimeSpan.Zero ? TimeSpan.FromMilliseconds(500) : left > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : left + TimeSpan.FromMilliseconds(500);

	private string? Who() => _session.Identity?.Invoke();

	/// <summary>The last Join's opening of its title: done when it is open, or won't be.</summary>
	internal Task Opening { get; private set; } = Task.CompletedTask;

	private async Task OpenTitleAsync(Shown shown)
	{
		if (Lookup(shown) is not { } lookup || Titles is not { } titles)
		{
			return;
		}

		try
		{
			// the lookup may still run (Join was quick), or be a new one (the user changed with the card up): waited for, not long
			var found = await lookup.Task.WaitAsync(TitleWait).ConfigureAwait(false);
			if (found is not null)
			{
				// not after Leave, for a party that ended while the server answered, or over the player when the host's title is being started here
				await titles.OpenAsync(found, () => Who() == lookup.As && IsIn(shown) && !(_session.Place is not null && _session.Follows)).ConfigureAwait(false);
			}
		}
		catch (TimeoutException)
		{
			// the server is slow: the party is on, and the title is opened by hand
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// the party is on; the title is opened by hand
		}
	}

	/// <summary>This PC is still in (or still joining) the party that came of this invite.</summary>
	private bool IsIn(Shown shown)
	{
		lock (_lock)
		{
			return ReferenceEquals(_partyOf, shown) && _session is { IsActive: true, Role: WatchRole.Guest };
		}
	}

	/// <summary>How long Join waits for a lookup that isn't done before it gives up on opening the title (the party is on either way).</summary>
	internal TimeSpan TitleWait { get; set; } = TimeSpan.FromSeconds(8);

	/// <summary>
	/// The lookup of an invite's title as the user who is signed in now, started when there is none for them: what an adult's profile found is never shown
	/// or opened under a child's, and one server's item never under another. Null when there is nothing to look up.
	/// </summary>
	private (Task<FoundTitle?> Task, string? As)? Lookup(Shown shown)
	{
		if (shown.Title is not { } title || Titles is not { } titles)
		{
			return null;
		}

		var who = Who();
		TaskCompletionSource<FoundTitle?> made;
		lock (_lock)
		{
			if (shown.Lookup is { } running && shown.LookedAs == who)
			{
				return (running, who);
			}

			made = new(TaskCreationOptions.RunContinuationsAsynchronously);
			(shown.Lookup, shown.LookedAs, shown.Found, shown.Looked) = (made.Task, who, null, false);
		}

		_ = FindAsync(shown, title, titles, made);
		return (made.Task, who);
	}

	private async Task FindAsync(Shown shown, WatchTitleRef title, IWatchTitles titles, TaskCompletionSource<FoundTitle?> made)
	{
		FoundTitle? found = null;
		try
		{
			found = await titles.FindAsync(title).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// not found
		}

		lock (_lock)
		{
			if (ReferenceEquals(shown.Lookup, made.Task))
			{
				(shown.Found, shown.Looked) = (found, true); // else the user changed meanwhile: this answer is nobody's
			}
		}

		made.TrySetResult(found);
		Raise();
	}

	/// <summary>
	/// Join on the card. Null when the party is being joined (the session's line says the rest), else why not. The answer goes back by itself; a title this
	/// library has is opened. An invite that ran out, was taken back, or whose sender was removed since is not joined.
	/// </summary>
	/// <param name="card">The card whose Join was pressed (<see cref="Pending"/>, as it was shown): only its own invite is joined. Null: the invite that is up now.</param>
	/// <param name="opens">False: nothing opens the invite's title (1.26: the player's page waits with it already).</param>
	public async Task<string?> JoinAsync(PendingWatch? card = null, bool opens = true)
	{
		Shown? shown;
		bool inIts;
		lock (_lock)
		{
			shown = _shown;
			inIts = card is not null && _partyOf is { } party && WatchNote.IdOf(party.Invite) == card.Invite;
		}

		if (Volatile.Read(ref _busy) == 1)
		{
			return BusyText; // a second click while the first Join is on its way: its card is gone already, and "isn't there any more" would be the wrong word
		}

		// a card answers the invite it showed and no other: after Join the next friend's card is up at once, and a second press that was meant for the
		// first must not leave that party for the next friend's
		if (card is not null && (shown is null || WatchNote.IdOf(shown.Invite) != card.Invite))
		{
			// 1.26: one that waits behind another friend's (InviteFrom)
			shown = _inbox.WaitingInvites.Where(HasCard).Select(a => WatchInvite.TryParse(a.WatchCode) is { } invite && WatchNote.IdOf(invite) == card.Invite ? new Shown(a.From, a.WatchCode!, invite) : null).FirstOrDefault(s => s is not null);
		}

		if (card is not null && shown is null)
		{
			Look();
			return inIts && _session is { IsActive: true, Role: WatchRole.Guest } ? null : GoneText; // joined already, by the first press; or gone
		}

		if (shown is null || !_inbox.WaitingInvites.Any(a => a.WatchCode == shown.Code && HasCard(a)))
		{
			Look();
			return GoneText;
		}

		if (!IsCardKind(shown.Invite))
		{
			return TypedAddressText; // S1: no card shows one, and nothing here dials an address somebody wrote
		}

		// a direct invite made by hand ("Connect another way", or a Nixie 1.22): its host waits for an answer code and knows nothing of the room, so with
		// Direct link off here there is no way in. Said as 1.22 said it, and the card stays: Join works once Direct link is on
		if (shown.Invite is { IsPunch: true, OneClick: false } && _session.Punch is not { Enabled: true })
		{
			return PunchText.NeedsDirectLink;
		}

		if (Interlocked.Exchange(ref _busy, 1) == 1)
		{
			return BusyText; // the card stays, and its buttons work again
		}

		try
		{
			var from = shown.From;
			lock (_lock)
			{
				_joined = shown; // before the card goes: its host's "off" has somebody to reach from here on
				_partyOf = null; // an earlier party's title has nothing to open now
			}

			Answered(shown.Code);
			_inbox.WatchDone(shown.Code);
			Look(); // the card goes: it is answered
			var viaRoom = shown.Invite is { IsPunch: true, OneClick: true } && _session.Punch is not { Enabled: true } && _session.Relay is { CanUse: true };
			string? error;
			using (var me = _store.Identity(FriendsViewModel.DefaultName))
			{
				error = await _session.JoinAsync(shown.Code, me.Name, myFriends: _store.Friends(), knownHost: from.Name, viaRoom: viaRoom).ConfigureAwait(false);
			}

			if (error is not null)
			{
				lock (_lock)
				{
					_joined = null;
				}

				return error;
			}

			if (shown.Off)
			{
				EndJoined(shown); // taken back while Join was on its way
				return null;
			}

			if (viaRoom)
			{
				Tell(from, WatchNote.About(shown.Invite, WatchNote.Room)); // no answer will come: the host's Nixie moves to the room now
			}
			else if (shown.Invite.IsPunch && (_session.AnswerCode is not { } answer || Send(from, answer) != true))
			{
				if (_session.IsActive && !_session.IsConnected)
				{
					_session.Leave("");
					return AnswerNotSentText;
				}
			}

			lock (_lock)
			{
				_partyOf = _session is { IsActive: true, Role: WatchRole.Guest } ? shown : null; // left already (a quick Leave): nothing opens
			}

			if (opens)
			{
				Opening = OpenTitleAsync(shown); // not waited for: the party is joined, and its screen closes now
			}

			return null;
		}
		catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
		{
			return "Nixie couldn't use this PC's friend key, so nothing was joined. Open Friends to check your code.";
		}
		finally
		{
			Volatile.Write(ref _busy, 0);
			Raise();
		}
	}

	/// <summary>Not now on the card: the invite is dropped here, and the friend is told so they don't wait.</summary>
	/// <param name="card">The card whose Not now was pressed: only its own invite is turned down. Null: the invite that is up now.</param>
	public void NotNow(PendingWatch? card = null)
	{
		Shown? shown;
		lock (_lock)
		{
			shown = _shown;
		}

		if (shown is null || (card is not null && WatchNote.IdOf(shown.Invite) != card.Invite))
		{
			return; // nothing waits, or what waits now is another friend's: a second press never turns down an invite nobody saw
		}

		_inbox.WatchDone(shown.Code);
		if (_inbox.IsFriend(shown.From))
		{
			Tell(shown.From, WatchNote.About(shown.Invite, WatchNote.NotNow));
		}

		Look();
	}

	/// <summary>1.26: an invite that had no place for a card was answered from a player's page, or crossed this PC's: nobody missed it.</summary>
	private void Answered(string code)
	{
		lock (_lock)
		{
			_unseen = _shown?.Code == code ? null : _unseen;
		}
	}

	/// <summary>A word about an invite, queued for a friend.</summary>
	private bool Tell(InboxAddress to, WatchNote note)
	{
		Told(to);
		return _inbox.SendNote(to, note);
	}

	/// <summary>An invite or its answer, queued for a friend.</summary>
	private bool? Send(InboxAddress to, string code)
	{
		Told(to);
		return _inbox.TrySendWatch(to, code);
	}

	private void Told(InboxAddress to)
	{
		lock (_lock)
		{
			_told[to.Id] = to;
		}
	}

	/// <summary>
	/// Closing Nixie: the party is left with a word, and an invite that is out is taken back, before the inbox goes: the friend's card goes with it and
	/// nobody waits for a window that is closed. Bounded: offline, the word stays unsent. It waits for what this flow queued, for the friends it was
	/// queued for: something that waits for another friend's full box holds no window open.
	/// </summary>
	public async Task CloseAsync(TimeSpan? within = null)
	{
		try
		{
			var inRoom = _session is { IsConnected: true, IsRelayed: true };
			_session.Leave(null);
			InboxAddress[] told;
			lock (_lock)
			{
				told = [.. _told.Values];
			}

			await _inbox.FlushAsync(within ?? TimeSpan.FromSeconds(2), told).ConfigureAwait(false);
			if (inRoom)
			{
				await Task.Delay(Relay.RelayPeer.ByeWait).ConfigureAwait(false); // the room's goodbye is sent behind Leave's back: it gets its moment before the process goes
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// closing goes on
		}
	}

	private void Raise()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception)
		{
			// a screen's fault, not the party's
		}
	}

	public void Dispose()
	{
		_disposed = true;
		_inbox.Changed -= Look;
		_inbox.Noted -= OnNote;
		_session.Changed -= OnSession;
		if (ReferenceEquals(_inbox.TakesWatch?.Target, this))
		{
			_inbox.TakesWatch = null;
		}

		if (ReferenceEquals(_inbox.LeavingWatch?.Target, this))
		{
			_inbox.LeavingWatch = null;
		}

		lock (_lock)
		{
			_expiry?.Dispose();
			_expiry = null;
		}
	}
}
