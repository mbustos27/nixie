using System.Net;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social;

/// <summary>What the watch party needs from the player: where it is, whether it is paused, which title, and three things to do.</summary>
public interface IWatchPlayer
{
	TimeSpan Position { get; }

	bool Paused { get; }

	/// <summary>The speed the player plays at when the party touches nothing (the user's own choice): put back when the party ends.</summary>
	double Speed { get; }

	/// <summary>The title by the ids every server shares ("tmdb:603,imdb:tt0133093"), null when nothing is playing or it has none.</summary>
	string? TitleKey { get; }

	Task SeekAsync(TimeSpan position);

	Task SetPausedAsync(bool paused);

	Task SetSpeedAsync(double speed);

	// after 1.23.11 ("Both sides"), each with what a player that says nothing of it means

	/// <summary>The title as both libraries can know it: <see cref="TitleKey"/>, and for an episode its show's ids with the season and episode.</summary>
	WatchTitleRef? Title => TitleKey is { Length: > 0 } key ? new(false, key) : null;

	/// <summary>The title's name in this library, for this PC's own screens; never sent.</summary>
	string? Name => null;

	/// <summary>Nothing can be seen yet: the title opens, its ids are being read, or its stream has run dry.</summary>
	bool Loading => false;

	/// <summary>The person at this PC paused, played or moved the video; never raised for what the party did. From any thread.</summary>
	event Action<WatchMove>? Moved { add { } remove { } }
}

/// <summary>What the person did: paused or played (true: paused), or went to a position.</summary>
public readonly record struct WatchMove(bool? Paused = null, TimeSpan? Position = null);

public enum WatchRole { None, Host, Guest }

/// <summary>How a connected party ended: on this PC, by the friend's own leaving, or because the line was lost.</summary>
public enum PartyEnd { None, Here, FriendLeft, Lost }

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): one watch party at a time, over the direct link. The host's player leads: its position, pause
/// state and title go to the friend about once a second (at once on a pause or a jump); the friend's player follows through
/// <see cref="WatchSync"/>. Only position, pause state, speed and a title id ever leave this PC, and only to the friend who was invited.
/// Every way out ends it (<see cref="Leave"/>), and the status line says what is happening in plain words.
/// </summary>
public sealed partial class WatchTogetherSession : IDisposable
{
	public static readonly TimeSpan SendEvery = TimeSpan.FromSeconds(1);

	private readonly TimeProvider _time;
	private readonly bool _timer;
	private readonly object _lock = new();

	/// <summary>For tests: the lock that makes "this try is still the current one" and "store the link" one step (<see cref="HostPunchAsync"/>, <see cref="JoinPunchAsync"/>).</summary>
	internal void WhileHoldingStoreLock(Action body)
	{
		lock (_lock)
		{
			body();
		}
	}
	private ClockOffset _clock = new();
	private WatchSync _sync = new();
	private IHostLink? _host;
	private IGuestLink? _guest;
	private CancellationTokenSource? _gather;

	private Timer? _ticker;
	private IWatchPlayer? _player;
	private LinkState? _lastHost;
	private LinkState? _lastSent;
	private DateTimeOffset _lastSentAt;
	private DateTimeOffset _lastPing;
	private int _pings;
	private int _applying;
	private DateTimeOffset _inviteExpires;
	private WatchInvite? _invite; // the TCP invite that is out
	private bool _nudged;
	private double _speedBefore = 1.0;
	private string? _hostLabel;
	private string? _with; // 1.23: the friend this party was started with by name (a one-click invite); null for a pasted one
	private string? _myName;
	private WatchInvite? _punchInvite; // 1.23: the direct invite that is out (host), for the room it can move to

	/// <param name="log">After 1.23.11: what a party does, at Information: never a name, a title, an id or an address.</param>
	public WatchTogetherSession(TimeProvider? time = null, bool timer = true, ILogger<WatchTogetherSession>? log = null)
	{
		_log = log;
		_time = time ?? TimeProvider.System;
		_timer = timer;
	}

	public WatchRole Role { get; private set; }

	/// <summary>The one line the UI shows: who is in, and how far apart the players are.</summary>
	public string Status { get; private set; } = "";

	/// <summary>The invite the host gave out (while hosting).</summary>
	public string? InviteCode { get; private set; }

	/// <summary>Nixie 1.20 (hole punching): the direct link's settings and steps. Set by the app; null in a plugin or a test host with none.</summary>
	public PunchService? Punch { get; set; }

	/// <summary>1.20: the friend's answer to a direct-link invite, to send back to the host (guest, while connecting).</summary>
	public string? AnswerCode { get; private set; }

	/// <summary>1.20: something to tell the person that is not a failure (for example, that only a friend on the same network can connect).</summary>
	public string? Warning { get; private set; }

	/// <summary>1.20: this party is (or is being made as) a direct link.</summary>
	public bool IsDirect => _gather is not null || _host is PunchedHostLink || _guest is PunchedGuestLink || IsRelayed;

	/// <summary>1.20: a direct-link invite is waiting for the friend's answer (host).</summary>
	public bool AwaitingAnswer => Role == WatchRole.Host && _host is PunchedHostLink { IsAnswered: false };

	public event Action? Changed;

	/// <summary>The one friend is in: the invite is spent and the port is shut. The app closes the router mapping now (a second friend needs a new invite).</summary>
	public event Action? InviteSpent;

	/// <summary>Who and where Nixie is signed in as (server and user), set by the app. A party ends when it changes: a server or user switch, a sign-out.</summary>
	public Func<string?>? Identity { get; set; }

	private string? _startedAs;

	public bool IsActive => Role != WatchRole.None;

	/// <summary>1.26 (Watch together lock): how the last party that was connected ended; None before, and while one is on.</summary>
	public PartyEnd LastEnd { get; private set; }

	/// <summary>1.26: since when the friend's side is silent, also of a party that ended for it; null while they are there.</summary>
	public DateTimeOffset? AwaySince => _awaySince ?? (LastEnd == PartyEnd.Lost ? _lostAt : null);

	private DateTimeOffset _lostAt;

	/// <summary>1.20.1: the one friend is in (host): the invite is spent, and no port needs to be open for it.</summary>
	public bool FriendIsIn => _host is { GuestName: not null };

	/// <summary>1.23: the friend is there: joined (host), or the link to the host is up (guest).</summary>
	public bool IsConnected => Role == WatchRole.Host ? FriendIsIn : Role == WatchRole.Guest && _guest is { IsConnected: true };

	/// <summary>1.23: who the party is with, when that is known: the friend picked or whose invite it was, else the name the friend's Nixie gave (host).</summary>
	public string? With => Role switch
	{
		WatchRole.Host => _with ?? (_host?.GuestName is { Length: > 0 } guest ? guest : null),
		WatchRole.Guest => _hostLabel is { Length: > 0 } host ? host : null,
		_ => null,
	};

	/// <summary>1.23: this party was started with a friend picked by name (a one-click invite, or its card's Join): no code is the user's to handle.</summary>
	public bool IsOneClick => _with is not null;

	/// <summary>1.23: the player's chip: "Watching with Sam", or who is waited for. Empty when there is no party.</summary>
	/// <remarks>
	/// Nixie 1.23.11: read with no lock, while the party may be ending on another thread (the link's, as the timer's tick says its line).
	/// <see cref="Leave"/> writes that the party is over before it takes it apart, and the chip is none when it is over by the time it
	/// was read. A read part way through the end said "Connecting to Sam" (the link gone, the party not yet over) for a moment before the
	/// chip went: seen as a test that failed once under load.
	/// </remarks>
	public string ChipText
	{
		get
		{
			var chip = !IsActive ? "" : IsConnected ? $"Watching with {With ?? "a friend"}" : Role == WatchRole.Host ? $"Waiting for {With ?? "a friend"}" : $"Connecting to {With ?? "the host"}";
			return IsActive ? chip : "";
		}
	}

	/// <summary>For tests: the host's clock is known (guest).</summary>
	internal bool HasClock => _clock.HasOffset;

	/// <summary>For tests: what the host said last (guest).</summary>
	internal LinkState? LastHost => _lastHost;

	/// <summary>The player that is playing now; the page that has it sets it, and clears it when it closes. A party goes on across players.</summary>
	public IWatchPlayer? Player
	{
		get => _player;
		set
		{
			var closed = false;
			if (!ReferenceEquals(_player, value))
			{
				RestoreSpeed(_player); // the page that had it goes: its speed goes back to what the user chose
				if (_player is { } old)
				{
					old.Moved -= OnMoved;
				}

				if (value is not null)
				{
					value.Moved += OnMoved;
				}

				lock (_talk)
				{
					(_held, _pending, _heldHere) = (false, null, false);
					closed = value is null && ReferenceEquals(_player, _startPlayer) && _lead == Lead.Them && !InStep;
					_startPlayer = PartyStarts ? value : null;
					if (PartyStarts && _lead != Lead.Them)
					{
						_spent = value; // the leader stopped while the party was starting their title here: that is nobody's new start
						PartyStarts &= value is null; // that was the party's; the next one is the person's own
					}
				}
			}

			_player = value;
			if (closed)
			{
				StartClosed?.Invoke();
			}

			_lastSent = null;
			_sync = new WatchSync();
			if (IsActive)
			{
				Say(value is null ? (Role == WatchRole.Host ? "Waiting for you to play something." : "Waiting for a player.") : Status);
			}
		}
	}

	/// <summary>
	/// Starts hosting. Returns the invite to copy (signed with <paramref name="signer"/>'s friend key when given). <paramref name="bind"/> is loopback in
	/// tests; the app listens on the address the host typed when it is one of this PC's own (a LAN, VPN or Tailscale address), and on every address only
	/// when it is not (a forwarded port's public address, a name).
	/// </summary>
	public string Host(string address, int port, string myName, IPAddress? bind = null, SocialIdentity? signer = null)
	{
		Leave(null);
		Began();
		var invite = WatchInvite.Create(address, port, myName, _time.GetUtcNow());
		var host = new DirectLinkHost(invite, myName, bind ?? BindFor(address), _time);
		host.Start();
		invite = invite with { Port = host.Port };
		if (signer is not null)
		{
			invite = invite.Signed(signer);
		}

		_host = host;
		_inviteExpires = invite.ExpiresAt;
		Listen(host);
		host.Closed += () =>
		{
			if (ReferenceEquals(_host, host))
			{
				Leave("The watch party ended: your friend's connection closed.");
			}
		};
		Role = WatchRole.Host;
		_startedAs = Identity?.Invoke();
		_invite = invite;
		InviteCode = invite.ToCode();
		Say("Waiting for a friend to join…");
		_ = Task.Run(async () =>
		{
			try
			{
				if (await host.AcceptAsync(CancellationToken.None).ConfigureAwait(false) && ReferenceEquals(_host, host))
				{
					Say($"{(string.IsNullOrEmpty(host.GuestName) ? "A friend" : host.GuestName)} is watching with you.");
					RaiseInviteSpent();
				}
			}
			catch (Exception)
			{
				if (ReferenceEquals(_host, host))
				{
					Leave("The watch party ended: the link failed.");
				}
			}
		});
		StartTimer();
		return InviteCode;
	}

	/// <summary>1.21.1: the router opened another port than the invite names: the invite names that one from now on. False when the invite's address is this PC's own.</summary>
	public bool NamePort(int outside, SocialIdentity signer)
	{
		lock (_lock)
		{
			if (_invite is not { } invite || _host is not DirectLinkHost { GuestName: null } || BindFor(invite.Host) is not null)
			{
				return false; // the last: a friend on this network or VPN comes straight here, past the router, where only the first port listens
			}

			_invite = (invite with { Port = outside }).Signed(signer);
			InviteCode = _invite.ToCode();
		}

		RaiseChanged();
		return true;
	}

	/// <summary>The address to listen on: the one typed when it is this PC's own, else every address (null).</summary>
	internal static IPAddress? BindFor(string address)
	{
		if (!IPAddress.TryParse(address, out var ip))
		{
			return null;
		}

		if (IPAddress.IsLoopback(ip))
		{
			return ip;
		}

		try
		{
			return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
				.SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(ip)) ? ip : null;
		}
		catch (System.Net.NetworkInformation.NetworkInformationException)
		{
			return null;
		}
	}

	/// <summary>Joins a party from a pasted invite. Null when joined, else why not.</summary>
	/// <param name="knownHost">1.23: the invite came sealed from this added friend (the inbox opened it with their key): their name is the host's, and the lines say it.</param>
	/// <param name="viaRoom">1.23: a direct invite is joined through the relay's room, with no answer: this PC's Direct link is off (the host is told by a note).</param>
	public async Task<string?> JoinAsync(string? inviteCode, string myName, CancellationToken cancel = default, string? hostOverride = null, IEnumerable<Friend>? myFriends = null, string? knownHost = null, bool viaRoom = false)
	{
		var invite = WatchInvite.TryParse(inviteCode);
		if (invite is null)
		{
			return "That isn't a watch invite. Ask your friend to copy it again.";
		}

		if (invite.IsRoom || (viaRoom && invite.IsPunch))
		{
			return JoinRoom(invite, myName, knownHost ?? invite.TrustedBy(myFriends ?? [])?.Name, knownHost);
		}

		if (invite.IsPunch)
		{
			return await JoinPunchAsync(invite, myName, myFriends, cancel, knownHost).ConfigureAwait(false);
		}

		Leave(null);
		Began();
		var guest = new DirectLinkGuest();
		var error = await guest.JoinAsync(invite, myName, _time, cancel, hostOverride).ConfigureAwait(false);
		if (error is not null)
		{
			guest.Dispose();
			return error;
		}

		_guest = guest;
		// who made the invite: a friend I added whose key signed it, else nobody I know (the name inside an invite is only what its maker typed)
		_hostLabel = knownHost ?? (invite.TrustedBy(myFriends ?? []) is { } known ? known.Name : null);
		_with = knownHost;
		_spent = _player;
		Listen(guest);
		guest.Closed += () =>
		{
			if (ReferenceEquals(_guest, guest))
			{
				Leave("The watch party ended: the host's connection closed.");
			}
		};
		guest.Pinged += _clock.Add;
		Role = WatchRole.Guest;
		_startedAs = Identity?.Invoke();
		Say(JoinedLine());
		await guest.PingAsync(_time).ConfigureAwait(false);
		_lastPing = _time.GetUtcNow();
		StartTimer();
		return null;
	}

	/// <summary>
	/// Nixie 1.20 (hole punching): starts hosting over a direct link. No address or port to type, nothing forwarded: Nixie asks the STUN servers what
	/// this PC's public address is and makes an invite that names it. The friend's answer (<see cref="TakeAnswer"/>) starts the connection. Null when the
	/// invite is ready (<see cref="InviteCode"/>), else why not.
	/// </summary>
	/// <param name="with">1.23: the friend the invite goes to by itself (a one-click invite): the lines name them, and never ask for anything to be copied or pasted.</param>
	/// <param name="title">1.23: the title picked (<see cref="WatchTitleRef"/>), for the friend's Nixie to open.</param>
	public async Task<string?> HostPunchAsync(string myName, SocialIdentity? signer = null, string? with = null, string? title = null)
	{
		if (Punch is not { Enabled: true } punch)
		{
			return "Turn on Direct link in Settings > Other devices first.";
		}

		Leave(null);
		var gather = BeginPunch(WatchRole.Host, with);
		var (link, invite, notice, error) = await punch.StartHostAsync(myName, signer, gather.Token).ConfigureAwait(false);
		// the check that this try is still the current one and the link's being stored are one step: a Leave (or the switch turned off) between the two
		// would find no link to end, and the link would go on asking STUN every 15 s with nothing able to stop it
		bool stale;
		lock (_lock)
		{
			stale = !ReferenceEquals(_gather, gather);
			if (!stale && error is null && link is not null && invite is not null)
			{
				_host = link;
			}
		}

		if (stale)
		{
			link?.Dispose();
			return null; // Leave ended it while Nixie was asking, and said so
		}

		if (error is not null || link is null || invite is null)
		{
			Leave("");
			return error ?? "Nixie couldn't set up a direct link on this PC. Try again, or use the same server's Watch together.";
		}

		_inviteExpires = invite.ExpiresAt;
		invite = invite with { Title = title, OneClick = with is not null }; // not in the signed bytes: an older Nixie still checks the signature (DirectLink.cs)
		(_punchInvite, _myName) = (invite, myName);
		Listen(link);
		link.Closed += () =>
		{
			if (ReferenceEquals(_host, link) && !HostThroughRelay(link, invite, myName)) // 1.23: a one-click invite whose address moved waits in the room instead
			{
				Leave(link.EndReason ?? "The watch party ended: your friend's connection closed.");
			}
		};
		InviteCode = invite.ToCode();
		Warning = notice;
		Say(with is null ? "Send the invite to your friend. Paste their answer here." : PartyText.Waiting(with));
		_ = Task.Run(async () =>
		{
			try
			{
				if (await link.AcceptAsync(CancellationToken.None).ConfigureAwait(false))
				{
					if (ReferenceEquals(_host, link))
					{
						Say(_with is { } who ? PartyText.Watching(who) : $"{(string.IsNullOrEmpty(link.GuestName) ? "A friend" : link.GuestName)} is watching with you.");
						NoteConnected();
						RaiseInviteSpent();
					}
				}
				else if (ReferenceEquals(_host, link) && !HostThroughRelay(link, invite, myName))
				{
					Leave(link.EndReason ?? PunchText.Failed);
				}
			}
			catch (Exception)
			{
				if (ReferenceEquals(_host, link))
				{
					Leave("The watch party ended: the link failed.");
				}
			}
		});
		StartTimer();
		return null;
	}

	/// <summary>1.20: the host pastes the friend's answer. Null when the connection has started, else why not.</summary>
	public string? TakeAnswer(string? code)
	{
		if (_host is not PunchedHostLink link)
		{
			return "There is no direct invite waiting for an answer.";
		}

		var error = link.TakeAnswer(code);
		if (error is null)
		{
			Say(_with is { } who ? PartyText.Connecting(who) : PunchText.Connecting);
		}

		return error;
	}

	private CancellationTokenSource BeginPunch(WatchRole role, string? with = null)
	{
		var gather = new CancellationTokenSource();
		Began();
		_spent = role == WatchRole.Guest ? _player : null;
		lock (_lock)
		{
			_gather = gather;
			Role = role;
			_startedAs = Identity?.Invoke();
			_with = with;
		}

		Say(with is null ? "Looking up this PC's address…" : role == WatchRole.Host ? PartyText.Inviting(with) : PartyText.Connecting(with));
		return gather;
	}

	private async Task<string?> JoinPunchAsync(WatchInvite invite, string myName, IEnumerable<Friend>? myFriends, CancellationToken cancel, string? knownHost = null)
	{
		if (Punch is not { Enabled: true } punch)
		{
			return PunchText.NeedsDirectLink;
		}

		if (invite.IsExpired(_time.GetUtcNow()))
		{
			return "That invite has expired. Ask for a new one.";
		}

		Leave(null);
		var gather = BeginPunch(WatchRole.Guest, knownHost);
		using var cancelled = cancel.Register(() => gather.Cancel());
		var (link, answer, notice, error) = await punch.StartGuestAsync(invite, myName, gather.Token).ConfigureAwait(false);
		bool stale;
		lock (_lock)
		{
			stale = !ReferenceEquals(_gather, gather);
			if (!stale && error is null && link is not null && answer is not null)
			{
				_guest = link; // checked and stored in one step (see HostPunchAsync)
			}
		}

		if (stale)
		{
			link?.Dispose();
			return null;
		}

		if (error is not null || link is null || answer is null)
		{
			Leave("");
			return error ?? "Nixie couldn't set up a direct link on this PC. Try again, or use the same server's Watch together.";
		}

		_hostLabel = knownHost ?? (invite.TrustedBy(myFriends ?? []) is { } known ? known.Name : null);
		link.Closed += () =>
		{
			if (ReferenceEquals(_guest, link) && !WaitForRelay(link))
			{
				Leave(link.EndReason ?? "The watch party ended: the host's connection closed.");
			}
		};
		link.Pinged += _clock.Add;
		Listen(link);
		link.Connected += () =>
		{
			if (!ReferenceEquals(_guest, link))
			{
				return;
			}

			DropSpare();
			AnswerCode = null;
			NoteConnected();
			_lastPing = _time.GetUtcNow();
			Say(JoinedLine());
			_ = link.PingAsync(_time);
		};
		AnswerCode = answer;
		Warning = notice;
		Say(knownHost is null ? "Send your answer to your friend. Connecting directly…" : PartyText.Connecting(knownHost));
		StandByOnRelay(link, invite, myName);
		StartTimer();
		return null;
	}


	/// <summary>1.20: Settings' Direct link switch was turned off: a direct link that is still being made (the address lookup, the wait for an answer, the punch) stops. One already connected is left alone.</summary>
	public void DirectLinkTurnedOff()
	{
		var pending = _gather is not null && ((_host is PunchedHostLink { GuestName: null }) || (_guest is { IsConnected: false }) || (_host is null && _guest is null));
		if (pending)
		{
			Leave("The watch party ended: Direct link was turned off.");
		}
	}

	/// <summary>
	/// 1.20.1: a direct link's datagrams can arrive out of order: a "playing" the host sent before its pause does not undo the pause. A time much
	/// further back is the host's clock being set, not an old state.
	/// </summary>
	internal void TakeHostState(LinkState state)
	{
		if (_lastHost is { } last && state.AtTicks < last.AtTicks && last.AtTicks - state.AtTicks < TimeSpan.FromSeconds(10).Ticks)
		{
			return;
		}

		_lastHost = state;
	}

	private string JoinedLine() => _hostLabel is { Length: > 0 } who
		? $"Joined {who}'s watch party. Waiting for them to play."
		: "Joined a watch party from an unknown host. Waiting for them to play.";

	/// <summary>Whether the party's timer runs.</summary>
	internal bool HasTimer
	{
		get
		{
			lock (_lock)
			{
				return _ticker is not null;
			}
		}
	}

	internal void StartTimer()
	{
		if (!_timer)
		{
			return;
		}

		lock (_lock)
		{
			if (_host is null && _guest is null)
			{
				// 1.23: the party ended between its start and this call (Leave took the timer first): one started now belonged to nothing, and
				// ticked twice a second until Nixie closed
				return;
			}

			_ticker?.Dispose(); // one timer, whoever starts it: a second start left the first one running with nothing to end it
			// nothing may escape a timer's thread: an unhandled exception there ends the whole app
			_ticker = new Timer(_ =>
			{
				try
				{
					Tick();
				}
				catch (Exception)
				{
					// Tick ends the party itself; this is the last net
				}
			}, null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
		}
	}

	/// <summary>For tests: called part way through <see cref="Leave"/>, once the links are gone (what another thread reading the party then sees).</summary>
	internal Action? TakenApart { get; set; }

	/// <summary>Ends the party, whatever the reason (a button, Esc, leaving the page, a server switch, standby). Safe to call any time, any number of times.</summary>
	public void Leave(string? why)
	{
		IWatchPlayer? toRestore = null;
		IWatchPlayer? waits = null;
		lock (_lock)
		{
			// 1.23.11: over first, with its line, then taken apart. What reads the party with no lock (the player's chip, on the tick's
			// thread) saw it part way: its link gone and the party still on ("Connecting to Sam", just as it ended)
			var was = Role;
			if (was != WatchRole.None)
			{
				_log?.LogInformation("[watch party] over ({Role}, {Connected}): {Why}", was, _connectedAt is null ? "never connected" : "was connected", Nameless(why is "" ? "it could not begin" : why ?? "left here"));
				waits = _held || _heldHere ? _player : null;
				(LastEnd, _lostAt) = (EndOf(why), _awaySince ?? _time.GetUtcNow());
				Role = WatchRole.None;
				Status = PartyText.Ended(why ?? "You left the watch party.", _with);
				_party++;
			}

			toRestore = _player;
			_gather?.Cancel();
			_gather = null;
			AnswerCode = null;
			Warning = null;
			_ticker?.Dispose();
			_ticker = null;
			_host?.Dispose();
			_guest?.Dispose();
			_spare?.Dispose();
			_host = null;
			_guest = null;
			_spare = null;
			TakenApart?.Invoke();
			_lastHost = null;
			_lastSent = null;
			ForgetTalk();
			_clock = new ClockOffset(); // 1.20.1: the next host has its own clock, and its own first pings
			_pings = 0;
			_invite = null;
			InviteCode = null;
			(_with, _myName, _punchInvite) = (null, null, null);
			if (was == WatchRole.None)
			{
				return; // already over: the first reason stands
			}
		}

		RestoreSpeed(toRestore);
		PlayOn(waits);

		RaiseChanged();
	}

	/// <summary>1.26: what an end was, for a lock: a friend who left isn't one whose line dropped. Called under the lock, before the party is taken apart.</summary>
	private PartyEnd EndOf(string? why) => _connectedAt is null ? PartyEnd.None : why switch
	{
		RelayText.Left => PartyEnd.FriendLeft,
		"The watch party ended: your friend's connection closed." or "The watch party ended: the host's connection closed." => _awaySince is null ? PartyEnd.FriendLeft : PartyEnd.Lost, // a direct link says the same for a goodbye and for silence
		RelayText.Lost or "The watch party ended: the connection dropped." or "The watch party ended: the link failed." or "The watch party ended: something went wrong." => PartyEnd.Lost,
		_ => PartyEnd.Here,
	};

	/// <summary>The friend's speed nudges are the party's, not the user's: when it is over (or the player goes) the speed is what the user had.</summary>
	private void RestoreSpeed(IWatchPlayer? player)
	{
		if (!_nudged || player is null)
		{
			return;
		}

		_nudged = false;
		var speed = _speedBefore;
		_ = Task.Run(async () =>
		{
			try
			{
				await player.SetSpeedAsync(speed).ConfigureAwait(false);
			}
			catch (Exception)
			{
				// the player is already gone
			}
		});
	}

	/// <summary>The party had paused this video for a side that loads: with the party over it plays on.</summary>
	private static void PlayOn(IWatchPlayer? player)
	{
		if (player is not null)
		{
			_ = Task.Run(async () =>
			{
				try
				{
					await player.SetPausedAsync(false).ConfigureAwait(false);
				}
				catch (Exception)
				{
					// the player is already gone
				}
			});
		}
	}

	/// <summary>A screen's or the app's handler that throws is theirs: the party goes on (a handler that touched the screen from a socket's thread ended a direct invite half made).</summary>
	private void RaiseChanged()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception)
		{
			// the listener's fault, not the party's
		}
	}

	private void RaiseInviteSpent()
	{
		try
		{
			InviteSpent?.Invoke();
		}
		catch (Exception)
		{
			// the listener's fault, not the party's
		}
	}

	/// <summary>1.23, host: swaps the line of the invite that waits (queued, then sent). Nothing when that invite is not the one out, or its line moved on.</summary>
	public void Reword(string inviteCode, string from, string to)
	{
		if (Role == WatchRole.Host && InviteCode == inviteCode && Status == from)
		{
			Say(to);
		}
	}

	private void Say(string text)
	{
		Status = text;
		RaiseChanged();
	}

	// 1.23.11: each party that ends (Leave, under the lock)
	private int _party;

	/// <summary>
	/// Nixie 1.23.11: a tick's line is its party's. The tick reads the party, works (the player, the link), then says its line: a party
	/// that ended meanwhile on the link's thread had "The watch party ended: Sam left." written over with "Playing with Sam. In sync.",
	/// for good. Nothing is said once the party the tick began in is over.
	/// </summary>
	private void SayInParty(int party, string text)
	{
		text = PartyText.Sentence(text);
		lock (_lock)
		{
			if (party != _party || Role == WatchRole.None)
			{
				return;
			}

			Status = text;
		}

		RaiseChanged();
	}

	/// <summary>One step: the host sends where it is; the friend's player is brought into step. Called by the timer; public so tests drive it.</summary>
	public void Tick()
	{
		if (Interlocked.Exchange(ref _applying, 1) == 1)
		{
			return;
		}

		try
		{
			TickAsync().GetAwaiter().GetResult();
		}
		catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or ObjectDisposedException or OperationCanceledException)
		{
			Leave("The watch party ended: the connection dropped.");
		}
		catch (Exception)
		{
			// whatever the other side sent or the player did: this party ends, the app goes on (nothing may escape a timer's thread)
			Leave("The watch party ended: something went wrong.");
		}
		finally
		{
			Interlocked.Exchange(ref _applying, 0);
		}
	}

	private async Task TickAsync()
	{
		if (Identity is { } who && Role != WatchRole.None && who() != _startedAs)
		{
			Leave("The watch party ended because you switched server or user.");
			return;
		}

		var party = Volatile.Read(ref _party); // 1.23.11: what this tick says is said only while this party is on
		var player = _player;
		var now = _time.GetUtcNow();
		// 1.20.1: an answer taken in time keeps its tries (they end by themselves): only an invite nobody answered runs out
		if (Role == WatchRole.Host && _host is { GuestName: null } and not PunchedHostLink { IsAnswered: true } && now >= _inviteExpires)
		{
			Leave(_host is RelayHostLink && _punchInvite is null && _with is not null ? PartyText.RoomInviteRanOut : PartyText.InviteRanOut); // 1.23: the room's own invite
			return;
		}

		if (IsConnected)
		{
			await StepAsync(party, player, now).ConfigureAwait(false);
		}
	}

	/// <summary>"Sam is paused. In sync." / "Playing with Sam. 0.6 s behind."</summary>
	public static string DriftText(string who, bool paused, TimeSpan drift)
	{
		var seconds = Math.Abs(drift.TotalSeconds);
		var sync = seconds < 0.3 ? "In sync." : $"{seconds:0.0} s {(drift < TimeSpan.Zero ? "behind" : "ahead")}.";
		return $"{(paused ? $"{who} paused." : $"Playing with {who}.")} {sync}";
	}

	/// <summary>Two title keys are the same title when they share an id ("tmdb:603" in both).</summary>
	public static bool SameTitle(string? a, string? b)
	{
		if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
		{
			return false;
		}

		var left = a.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return b.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(x => left.Contains(x, StringComparer.OrdinalIgnoreCase));
	}

	public static string? KeyOf(Jellyfin.Sdk.Generated.Models.BaseItemDto? dto)
	{
		if (dto is null)
		{
			return null;
		}

		var ids = new[] { ("tmdb", SmartCollections.IndexEntry.ProviderId(dto, "Tmdb")), ("imdb", SmartCollections.IndexEntry.ProviderId(dto, "Imdb")), ("tvdb", SmartCollections.IndexEntry.ProviderId(dto, "Tvdb")) }
			.Where(x => x.Item2 is { Length: > 0 and <= 20 } id && id.All(char.IsAsciiLetterOrDigit)).Select(x => $"{x.Item1}:{x.Item2}").ToList();
		return ids.Count == 0 ? null : string.Join(',', ids);
	}

	public void Dispose() => Leave(null);
}
