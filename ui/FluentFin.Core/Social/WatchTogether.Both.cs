using System.Diagnostics;
using System.Text.Json;
using FluentFin.Core.Social.Punch;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social;

public enum PartyActKind { Paused, Played, Jumped }

/// <summary>The last thing somebody did to the video.</summary>
/// <param name="Mine">The person at this PC did it.</param>
public sealed record PartyAct(bool Mine, PartyActKind Kind, TimeSpan? To, DateTimeOffset At);

/// <summary>What the leader plays, for the side that follows.</summary>
/// <param name="Key">One title of one lead: the same title started again is another.</param>
/// <param name="Ref">What to look for; null when it came with nothing this library could be asked for.</param>
/// <param name="IsOpening">The leader's player is between titles: which one it is comes in a moment.</param>
internal sealed record PartyWant(string Key, WatchTitleRef? Ref, bool IsOpening);

/// <summary>
/// After 1.23.11 (docs/WATCH-TOGETHER.md, "Both sides"): a connected party. One side leads, and its player is the clock: its state goes out about once a
/// second and the other side follows it. Whoever starts something first while nothing plays leads (the host, when both do at once), whoever sent the
/// invite. The side that follows can pause, play and seek too: it asks the leader (<see cref="LinkDo"/>), whose player does it and whose next state says
/// so. So there is one place the party is at, and nothing done by the party is ever taken for something a person did.
/// </summary>
public sealed partial class WatchTogetherSession
{
	private enum Lead { None, Me, Them }

	/// <summary>"This is me" goes out this often, also when nothing changed.</summary>
	internal static readonly TimeSpan MeEvery = TimeSpan.FromSeconds(5);

	/// <summary>A friend who has said nothing of a version after this long has an older Nixie.</summary>
	internal TimeSpan OlderAfter { get; set; } = TimeSpan.FromSeconds(6);

	/// <summary>A friend's Nixie that speaks every few seconds and has been silent for this long has lost the connection for now.</summary>
	internal TimeSpan SilentAfter { get; set; } = TimeSpan.FromSeconds(12);

	/// <summary>The longest one side's video waits for the other's to load.</summary>
	internal TimeSpan HoldMost { get; set; } = TimeSpan.FromSeconds(15);

	/// <summary>And the shortest, once it waits: a stream that ran dry gets a moment to fill.</summary>
	internal TimeSpan HoldLeast { get; set; } = TimeSpan.FromSeconds(1);

	/// <summary>Between two waits: a poor connection doesn't stop the film every few seconds.</summary>
	internal TimeSpan HoldGap { get; set; } = TimeSpan.FromSeconds(10);

	/// <summary>How long this side's own pause or seek is asked for before the leader's word stands.</summary>
	internal TimeSpan AskFor { get; set; } = TimeSpan.FromSeconds(8);

	private static readonly TimeSpan AskAgain = TimeSpan.FromSeconds(1);
	private static readonly ClockOffset OwnClock = new(); // the host's own clock is the party's

	private readonly object _talk = new(); // what a link's thread, the tick and the window's thread share; nothing is called out of it but the log
	private readonly ILogger? _log;
	private Lead _lead;
	private long _epoch;
	private long _overEpoch; // the lead that is over: a state of it that comes late starts nothing again
	private bool _stopped; // this side led and has left the player: said until somebody starts something
	private IWatchPlayer? _spent; // a player whose title is no news: open before the join, or left over from a lead that ended
	private int _peerVersion;
	private LinkMe? _peerMe;
	private LinkMe? _meSent;
	private DateTimeOffset _meSentAt;
	private DateTimeOffset? _connectedAt;
	private DateTimeOffset _heardAt;
	private DateTimeOffset? _awaySince;
	private LinkDo? _pending; // follows: asked, and not yet done by the leader
	private DateTimeOffset _pendingAt;
	private DateTimeOffset _pendingSentAt;
	private long _asks;
	private LinkDo? _asked; // leads: to do at the next step
	private long _ack;
	private bool _held;
	private bool _holdSpent;
	private DateTimeOffset _heldAt;
	private DateTimeOffset _heldEnd;
	private bool _heldHere; // follows: the party paused this video for a side that loads, and nobody pressed pause
	private DateTimeOffset _heldHereAt;
	private DateTimeOffset? _theirLoadAt; // follows: the leader's player loads since then
	private bool _theirLoadSpent; // and has been waited for: this video goes on until it is done
	private TimeSpan _drift;
	private bool _nudges;
	private Stopwatch? _begun;
	private long _kicked;

	/// <summary>The party itself is starting a title here (<see cref="WatchParty"/>): the page's next player is not something the person started.</summary>
	/// <remarks>For one player, and not for ever: a page that never came must not take the person's next film for the party's.</remarks>
	internal bool PartyStarts
	{
		get => _time.GetUtcNow() < _partyStartsUntil;
		set
		{
			_partyStartsUntil = value ? _time.GetUtcNow() + TimeSpan.FromSeconds(30) : default;
			_startPlayer = null;
		}
	}

	private IWatchPlayer? _startPlayer; // the player the party's start brought

	/// <summary>The player a start of the party's brought was closed before it was in step: the person backed out (<see cref="WatchParty"/>).</summary>
	internal Action? StartClosed { get; set; }

	private DateTimeOffset _partyStartsUntil;

	/// <summary>Where this side is while its player isn't at the leader's title (<see cref="WatchParty"/> knows).</summary>
	internal Func<PartyPlace>? Place { get; set; }

	/// <summary>Called at the end of each step of a connected party.</summary>
	internal Action? Stepped { get; set; }

	/// <summary>This side's player leads the party.</summary>
	public bool Leads => _lead == Lead.Me;

	/// <summary>The other side leads, and something plays or is about to.</summary>
	public bool Follows => _lead == Lead.Them;

	/// <summary>Follows, with the leader's title in this side's player.</summary>
	/// <remarks>Found out once a tick. The leader's next title can come while a tick still works on the last one: that tick says nothing of the next.</remarks>
	public bool InStep
	{
		get => _inStep && _lastHost is { } state && _player is { } player && IsTheirs(state, player);
		private set => _inStep = value;
	}

	private volatile bool _inStep;

	/// <summary>The friend's Nixie is older than this party's messages: only the host leads and controls, as in 1.23.</summary>
	public bool FriendIsOlder => _peerVersion == 1;

	/// <summary>The link is down for now, and coming back or running out.</summary>
	public bool IsReconnecting => IsActive && _awaySince is not null;

	/// <summary>This side's video waits for the friend's to load.</summary>
	public bool IsHolding => _held;

	/// <summary>Follows: the leader still loads, and this side has waited long enough or its person pressed play.</summary>
	internal bool IsPastWaiting => _theirLoadSpent;

	/// <summary>Who did what last.</summary>
	public PartyAct? LastAct { get; private set; }

	/// <summary>How far this side's video is from the leader's; behind is negative.</summary>
	public TimeSpan Drift => _drift;

	/// <summary>The friend's word on their side of the lead that is on; null when they said nothing of it.</summary>
	internal LinkMe? Friend
	{
		get
		{
			lock (_talk)
			{
				return _peerMe is { } me && me.Epoch == _epoch ? me : null;
			}
		}
	}

	/// <summary>What the leader said last, while this side follows.</summary>
	internal LinkState? Leader
	{
		get
		{
			lock (_talk)
			{
				return _lead == Lead.Them ? _lastHost : null;
			}
		}
	}

	/// <summary>The title to follow; null while this side leads or nothing plays.</summary>
	internal PartyWant? Want
	{
		get
		{
			lock (_talk)
			{
				if (_lead != Lead.Them || _lastHost is not { IsStop: false } state)
				{
					return null;
				}

				if (state.Version == 0)
				{
					// an older Nixie sends ids with no word on film or episode, and only an IMDb id can't be both: nothing else is worth a guess
					var imdb = state.TitleId?.Split(',').FirstOrDefault(id => id.StartsWith("imdb:", StringComparison.Ordinal));
					return new($"{_party}|{state.TitleId}", imdb is null ? null : new WatchTitleRef(false, imdb), false);
				}

				return new($"{_party}|{_epoch}|{state.Title}", WatchTitleRef.TryParse(state.Title), state.Title is null && !state.Unnamed);
			}
		}
	}

	/// <summary>Where the leader's video is now.</summary>
	internal TimeSpan LeaderPosition()
	{
		var now = TimeSpan.FromTicks(_time.GetUtcNow().UtcTicks);
		return Leader is { } state ? WatchSync.HostPositionAt(SyncOf(state), LeaderClock.ToRemote(now)) : TimeSpan.Zero;
	}

	/// <summary>The server and user are still those the party began under.</summary>
	internal bool IsSamePerson => Identity is not { } who || who() == _startedAs;

	/// <summary>Who the friend is, inside a line; a line that begins with it goes through <see cref="PartyText.Sentence"/>.</summary>
	internal string Who => With ?? (Role == WatchRole.Guest ? "the host" : "your friend");

	private ClockOffset LeaderClock => Role == WatchRole.Guest ? _clock : OwnClock;

	private static HostState SyncOf(LinkState state) => new(TimeSpan.FromTicks(state.PositionTicks), TimeSpan.FromTicks(state.AtTicks), state.Paused, state.Speed);

	/// <summary>Now, in the host's clock: every time in a message is, whoever leads (only the guest measures the other's clock).</summary>
	private long PartyTicks(DateTimeOffset now) => Math.Clamp(LeaderClock.ToRemote(TimeSpan.FromTicks(now.UtcTicks)).Ticks, 0, LinkWire.MaxClockTicks);

	private void Began() => _begun = Stopwatch.StartNew();

	/// <summary>Under the party's lock, as it ends.</summary>
	private void ForgetTalk()
	{
		lock (_talk)
		{
			(_lead, _epoch, _overEpoch, _stopped, _spent) = (Lead.None, 0, 0, false, null);
			(_peerVersion, _peerMe, _meSent, _meSentAt, _connectedAt, _awaySince) = (0, null, null, default, null, null);
			(_pending, _asks, _asked, _ack) = (null, 0, null, 0);
			(_held, _holdSpent, _heldAt, _heldEnd) = (false, false, default, default);
			(_heldHere, _theirLoadAt, _theirLoadSpent) = (false, null, false);
			(_drift, InStep, LastAct) = (TimeSpan.Zero, false, null);
		}
	}

	/// <summary>Why a party ended, for the log: with nobody's name.</summary>
	private string Nameless(string text)
	{
		foreach (var name in new[] { _with, _hostLabel, _host?.GuestName, _myName })
		{
			text = name is { Length: > 0 } ? text.Replace(name, "the friend", StringComparison.OrdinalIgnoreCase) : text;
		}

		return text;
	}

	// ---- what comes in, on the link's thread

	private void Listen(IPartyLink link) => link.Heard += (type, body) =>
	{
		if (!ReferenceEquals(_host, link) && !ReferenceEquals(_guest, link))
		{
			return;
		}

		_heardAt = _time.GetUtcNow();
		switch (type)
		{
			case "state" when LinkWire.ReadState(body) is { } state:
				TakeState(state);
				break;
			case "me" when LinkWords.ReadMe(body) is { } me:
				lock (_talk)
				{
					FriendSpeaks(me.Version);
					_peerMe = me;
				}

				break;
			case "do" when LinkWords.ReadDo(body) is { } ask:
				lock (_talk)
				{
					if (_lead != Lead.Me || ask.Epoch != _epoch || ask.Number <= Math.Max(_ack, _asked?.Number ?? 0))
					{
						return;
					}

					_asked = ask;
				}

				Kick();
				break;
		}
	};

	private void FriendSpeaks(int version)
	{
		if (_peerVersion < 2 && version >= 2)
		{
			_log?.LogInformation("[watch party] the friend's Nixie speaks version {Version} of the party", version);
			_peerVersion = version;
		}
	}

	private void TakeState(LinkState state)
	{
		lock (_talk)
		{
			if (state.Version == 0)
			{
				if (Role != WatchRole.Guest)
				{
					return; // an older friend's Nixie never leads
				}

				if (_peerVersion == 0)
				{
					_peerVersion = 1;
					_log?.LogInformation("[watch party] the friend's Nixie is older: the host leads and controls");
				}

				_lead = Lead.Them;
				TakeHostState(state);
				return;
			}

			FriendSpeaks(state.Version);
			if (_lead == Lead.Me && state.IsStop && state.Epoch >= _epoch)
			{
				// both started something and they backed out of theirs: this one stands, under a number they haven't put behind them
				(_epoch, _lastSent, _asked) = (Math.Min(state.Epoch + 1, LinkWords.MaxCount), null, null);
				return;
			}

			if (state.Epoch < _epoch || state.Epoch <= _overEpoch || (_lead == Lead.Me && state.Epoch == _epoch && Role == WatchRole.Host))
			{
				return; // of a lead that is over; or both started something at once, and the host's stands
			}

			if (state.IsStop)
			{
				_log?.LogInformation("[watch party] the friend left the player: nothing plays");
				(_epoch, _overEpoch, _spent, _pending, InStep) = (state.Epoch, state.Epoch, _player, null, false);
				_lead = Lead.None;
				_lastHost = state;
				return;
			}

			if (_lead != Lead.Them || state.Epoch > _epoch)
			{
				_log?.LogInformation("[watch party] the friend started something and leads");
				(_epoch, _lead, _stopped, _pending, _asked, _held, InStep) = (state.Epoch, Lead.Them, false, null, null, false, false);
				(_lastHost, _sync, LastAct) = (null, new WatchSync(), null);
			}

			var last = _lastHost;
			TakeHostState(state);
			if (ReferenceEquals(_lastHost, state))
			{
				_heldHere &= state is not { Paused: true, Hold: LinkHold.None }; // now somebody did pause it
				if (last is not null)
				{
					NoteAct(last, state);
				}
			}
		}
	}

	/// <summary>What the friend did, read from two states of theirs. A change this side asked for, or one a wait made, is nobody's news.</summary>
	private void NoteAct(LinkState last, LinkState state)
	{
		if (last.Title != state.Title)
		{
			(_pending, LastAct) = (null, null);
			return;
		}

		if (last.Hold != LinkHold.None || state.Hold != LinkHold.None || last.Ack != state.Ack)
		{
			return;
		}

		var moved = last.Paused ? 0 : (state.AtTicks - last.AtTicks) * last.Speed;
		if (last.Paused != state.Paused)
		{
			Acted(false, state.Paused ? PartyActKind.Paused : PartyActKind.Played, null);
		}
		else if (Math.Abs(state.PositionTicks - last.PositionTicks - moved) > TimeSpan.FromSeconds(3).Ticks)
		{
			Acted(false, PartyActKind.Jumped, TimeSpan.FromTicks(state.PositionTicks));
		}
	}

	private void Acted(bool mine, PartyActKind kind, TimeSpan? to)
	{
		var last = LastAct;
		LastAct = new PartyAct(mine, kind, to, _time.GetUtcNow());
		if (kind == PartyActKind.Jumped && last is { Kind: PartyActKind.Jumped } && last.Mine == mine && LastAct.At - last.At < TimeSpan.FromSeconds(1))
		{
			return; // a seek key held down is one line, not thirty a second
		}

		_log?.LogInformation("[watch party] {Kind} by {Who}", kind.ToString().ToLowerInvariant(), mine ? "this side" : "the friend");
	}

	// ---- the person at this PC, on the window's thread

	private void OnMoved(WatchMove move)
	{
		lock (_talk)
		{
			_heldHere &= move.Paused is null; // from their own play or pause on, how it stands is their doing
			if (!IsConnected || (_lead == Lead.Them && (!InStep || _peerVersion < 2)) || _lead == Lead.None)
			{
				return;
			}

			if (_lead == Lead.Me)
			{
				if (move.Paused is not null && _held)
				{
					(_held, _holdSpent) = (false, true); // their own play or pause stands: the wait is over
				}
			}
			else
			{
				_theirLoadSpent |= move.Paused == false && _lastHost?.Hold == LinkHold.Loading; // play, and no more waiting for this load
				var now = _time.GetUtcNow();
				_pending = new LinkDo(++_asks, _epoch, move.Paused ?? _pending?.Paused, move.Position?.Ticks ?? _pending?.PositionTicks,
					move.Position is null && _pending is { } before ? before.AtTicks : PartyTicks(now));
				(_pendingAt, _pendingSentAt) = (now, default);
			}

			Acted(true, move.Paused is { } paused ? paused ? PartyActKind.Paused : PartyActKind.Played : PartyActKind.Jumped, move.Position);
		}

		Kick();
	}

	/// <summary>A step now, and not at the timer's next: a pause is felt at once. Five a second at most (a seek key held down).</summary>
	private void Kick()
	{
		var now = Environment.TickCount64;
		if (_timer && now - Interlocked.Read(ref _kicked) >= 200)
		{
			Interlocked.Exchange(ref _kicked, now);
			_ = Task.Run(() =>
			{
				try
				{
					Tick();
				}
				catch (Exception)
				{
					// Tick ends the party itself
				}
			});
		}
	}

	// ---- one step of a connected party

	/// <summary>The link is up: once a party, with how it was made and how long that took. Never an address or a name.</summary>
	private void NoteConnected()
	{
		lock (_talk)
		{
			if (_connectedAt is not null)
			{
				return;
			}

			_heardAt = _time.GetUtcNow();
			_connectedAt = _heardAt;
		}

		_log?.LogInformation("[watch party] connected {Way} as the {Role}, {Ms} ms after the {Began}", IsRelayed ? "through the relay" : IsDirect ? "directly" : "to a typed address",
			Role == WatchRole.Host ? "host" : "guest", _begun?.ElapsedMilliseconds ?? 0, Role == WatchRole.Host ? "invite" : "join");
	}

	private bool IsAway(IPartyLink link, DateTimeOffset now, int party)
	{
		var away = link.IsAway || (_peerVersion >= 2 && now - _heardAt > SilentAfter);
		if (away && _awaySince is null)
		{
			_awaySince = now;
			_log?.LogInformation("[watch party] the link dropped: reconnecting");
			SayInParty(party, $"Reconnecting to {Who}…");
		}
		else if (!away && _awaySince is { } since)
		{
			_awaySince = null;
			_lastSent = null; // the friend hears where things are at once
			_meSent = null;
			_log?.LogInformation("[watch party] reconnected after {Ms} ms", (long)(now - since).TotalMilliseconds);
			SayInParty(party, PartyText.Watching(Who));
		}

		return away;
	}

	private async Task StepAsync(int party, IWatchPlayer? player, DateTimeOffset now)
	{
		if (((IPartyLink?)_host ?? _guest) is not { } link)
		{
			return;
		}

		NoteConnected();
		if (_guest is { } guest && now - _lastPing >= (_pings < 5 ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(10)))
		{
			_pings++;
			_lastPing = now;
			await guest.PingAsync(_time).ConfigureAwait(false);
		}

		var away = IsAway(link, now, party);
		if (_peerVersion == 0 && now - _connectedAt > OlderAfter)
		{
			_peerVersion = 1;
			_log?.LogInformation("[watch party] the friend's Nixie is older: the host leads and controls");
		}

		TakeLead(player, party);
		if (player is not null && (_lead != Lead.Them || away))
		{
			await LetGoAsync(player, now, away).ConfigureAwait(false);
		}

		if (_lead == Lead.Me)
		{
			await LeadAsync(player, now, away).ConfigureAwait(false);
		}
		else if (_stopped)
		{
			await SendStateAsync(new LinkState(0, true, 1.0, null, PartyTicks(now)) { Version = LinkWords.Version, Epoch = _epoch, Ack = _ack }, now).ConfigureAwait(false);
		}
		else if (_lead == Lead.Them && !away && _lastHost is { } state)
		{
			await FollowAsync(state, player, now, party, link).ConfigureAwait(false);
		}
		else if (_lead == Lead.None && !away && Role == WatchRole.Guest)
		{
			SayInParty(party, _lastHost is null ? JoinedLine() : $"{Who} isn't playing anything yet.");
		}

		if (party != Volatile.Read(ref _party))
		{
			return; // it ended meanwhile
		}

		Stepped?.Invoke();
		await SayMeAsync(link, player, now).ConfigureAwait(false);
	}

	/// <summary>Nobody is followed now, or not for the moment: what the party did to this video for the leader's sake is undone.</summary>
	private async Task LetGoAsync(IWatchPlayer player, DateTimeOffset now, bool away)
	{
		if (away)
		{
			if (!_heldHere || now - _heldHereAt < HoldMost)
			{
				return; // a short drop changes nothing
			}

			_theirLoadSpent = true; // back, and still loading: not waited for again
		}

		await PlayOnHereAsync(player).ConfigureAwait(false);
		RestoreSpeed(player);
		_sync = new WatchSync();
	}

	/// <summary>Plays the video on that only the party had paused, for a side that loads.</summary>
	private async Task PlayOnHereAsync(IWatchPlayer player)
	{
		lock (_talk)
		{
			if (!_heldHere)
			{
				return;
			}

			_heldHere = false;
		}

		if (player.Paused)
		{
			_log?.LogInformation("[watch party] this side's video had waited for the friend's: it plays on");
			await player.SetPausedAsync(false).ConfigureAwait(false);
		}
	}

	/// <summary>The party started a title here paused, because a side was loading. With the leader gone meanwhile it plays on, else it is as any wait.</summary>
	internal void StartedHeld(string key)
	{
		lock (_talk)
		{
			if (Want?.Key == key)
			{
				if (_lastHost is not { Paused: true, Hold: LinkHold.None })
				{
					(_heldHere, _heldHereAt) = (true, _time.GetUtcNow());
				}

				return;
			}
		}

		PlayOn(_player);
	}

	/// <summary>Something plays here while nobody leads: this side does from now on. And a leader who left the player has stopped.</summary>
	private void TakeLead(IWatchPlayer? player, int party)
	{
		lock (_talk)
		{
			if (_lead == Lead.Me && player is null)
			{
				(_lead, _stopped, _held, _asked, LastAct) = (Lead.None, true, false, null, null);
				_overEpoch = _epoch;
				_log?.LogInformation("[watch party] this side left the player: nothing plays");
				return;
			}

			// a guest waits to hear that the host's Nixie knows a guest can lead, and what the host's clock says
			if (_lead != Lead.None || player is null || ReferenceEquals(player, _spent) || (Role == WatchRole.Guest && (_peerVersion < 2 || !_clock.HasOffset)))
			{
				return;
			}

			_epoch = Math.Min(_epoch + 1, LinkWords.MaxCount);
			(_lead, _stopped, _lastHost, _lastSent, LastAct, InStep) = (Lead.Me, false, null, null, null, false);
			_log?.LogInformation("[watch party] this side started something and leads");
		}

		if (Role == WatchRole.Guest)
		{
			SayInParty(party, PartyText.Watching(Who));
		}
	}

	private async Task LeadAsync(IWatchPlayer? player, DateTimeOffset now, bool away)
	{
		if (player is null)
		{
			return;
		}

		LinkDo? ask;
		lock (_talk)
		{
			(ask, _asked) = (_asked, null);
		}

		if (ask is not null)
		{
			await DoAsync(ask, player, now).ConfigureAwait(false);
		}

		var loading = player.Loading;
		await HoldAsync(player, loading, away, now).ConfigureAwait(false);
		var title = player.Title;
		await SendStateAsync(new LinkState(Math.Clamp(player.Position.Ticks, 0, LinkWire.MaxPositionTicks), player.Paused || loading, double.IsFinite(player.Speed) ? Math.Clamp(player.Speed, 0.25, 4) : 1.0,
			player.TitleKey, PartyTicks(now))
		{
			Version = LinkWords.Version,
			Epoch = _epoch,
			Title = title?.ToText(),
			Unnamed = title is null && !loading,
			Hold = loading || (title is null && player.TitleKey is not null) ? LinkHold.Loading : _held ? LinkHold.Waiting : LinkHold.None,
			Ack = _ack,
		}, now).ConfigureAwait(false);
	}

	/// <summary>The side that follows paused, played or moved the video: this player does it, and the next state says so.</summary>
	private async Task DoAsync(LinkDo ask, IWatchPlayer player, DateTimeOffset now)
	{
		if (ask.PositionTicks is { } position)
		{
			// playing on since they let go of the seek bar; a made-up time moves nothing far
			var since = player.Paused || ask.Paused == true ? 0 : Math.Clamp(PartyTicks(now) - ask.AtTicks, 0, TimeSpan.FromSeconds(10).Ticks);
			await player.SeekAsync(TimeSpan.FromTicks(position + since)).ConfigureAwait(false);
		}

		if (ask.Paused is { } paused)
		{
			if (_held)
			{
				(_held, _holdSpent) = (false, true);
			}

			if (player.Paused != paused)
			{
				await player.SetPausedAsync(paused).ConfigureAwait(false);
			}
		}

		lock (_talk)
		{
			_ack = ask.Number;
			Acted(false, ask.Paused is { } p ? p ? PartyActKind.Paused : PartyActKind.Played : PartyActKind.Jumped, ask.PositionTicks is { } to ? TimeSpan.FromTicks(to) : null);
		}
	}

	/// <summary>The friend's side is loading: this video waits for it, not long, and not again and again.</summary>
	private async Task HoldAsync(IWatchPlayer player, bool loading, bool away, DateTimeOffset now)
	{
		var waits = !away && Friend is { Place: PartyPlace.Loading };
		if (!waits)
		{
			_holdSpent = false;
		}

		bool pause;
		lock (_talk) // the person's own play or pause ends a wait on the window's thread: decided before it or after it, never across it
		{
			if (_held)
			{
				var held = now - _heldAt;
				if (held < HoldMost && !away && (waits || held < HoldLeast))
				{
					return;
				}

				(_held, _holdSpent, _heldEnd) = (false, waits, now);
				_log?.LogInformation("[watch party] waited {Ms} ms for the friend's side ({How})", (long)held.TotalMilliseconds, waits ? "it still loads" : away ? "it dropped" : "it is ready");
				pause = false;
			}
			else if (waits && !_holdSpent && !loading && !player.Paused && now - _heldEnd >= HoldGap)
			{
				(_held, _heldAt) = (true, now);
				_log?.LogInformation("[watch party] the friend's side is loading: waiting for it");
				pause = true;
			}
			else
			{
				return;
			}
		}

		await player.SetPausedAsync(pause).ConfigureAwait(false);
	}

	/// <summary>Sends where this side is when that is news, and about once a second when it isn't.</summary>
	private async Task SendStateAsync(LinkState state, DateTimeOffset now)
	{
		if (_lastSent is { } last && now - _lastSentAt < SendEvery)
		{
			var expected = last.PositionTicks + (last.Paused ? 0 : (long)((now - _lastSentAt).Ticks * last.Speed));
			if (Math.Abs(state.PositionTicks - expected) <= TimeSpan.FromSeconds(1.5).Ticks && state == last with { PositionTicks = state.PositionTicks, AtTicks = state.AtTicks })
			{
				return;
			}
		}

		await (_host is { } host ? host.SendStateAsync(state) : _guest is { } guest ? guest.SendStateAsync(state) : Task.CompletedTask).ConfigureAwait(false);
		_lastSent = state;
		_lastSentAt = now;
	}

	private async Task SayMeAsync(IPartyLink link, IWatchPlayer? player, DateTimeOffset now)
	{
		var place = _lead != Lead.Them ? PartyPlace.None : !InStep ? Place?.Invoke() ?? PartyPlace.None : player is { Loading: true } ? PartyPlace.Loading : PartyPlace.Watching;
		var me = new LinkMe(LinkWords.Version, place, _epoch, place == PartyPlace.Watching ? _drift : TimeSpan.Zero);
		if (_meSent is { } sent && sent with { Drift = me.Drift } == me && now - _meSentAt < MeEvery)
		{
			return;
		}

		(_meSent, _meSentAt) = (me, now);
		await link.SendAsync(LinkWords.Me(me)).ConfigureAwait(false);
	}

	private static bool IsTheirs(LinkState state, IWatchPlayer player) =>
		state.Title is { } title ? WatchTitleRef.TryParse(title)?.IsSame(player.Title) == true : state.Version == 0 && SameTitle(state.TitleId, player.TitleKey);

	private async Task FollowAsync(LinkState host, IWatchPlayer? player, DateTimeOffset now, int party, IPartyLink link)
	{
		var who = Who;
		if (player is null || !IsTheirs(host, player))
		{
			if (_nudged)
			{
				RestoreSpeed(player); // 1.20.1: nothing is followed now: the speed is the user's own again
				_sync = new WatchSync();
			}

			InStep = false;
			(_theirLoadAt, _theirLoadSpent) = (null, false);
			if (player is { Loading: false })
			{
				await PlayOnHereAsync(player).ConfigureAwait(false); // the leader went on to something else
			}

			if (player is not null || Place is not null)
			{
				SayInParty(party, host.IsStop ? $"{who} isn't playing anything yet." : host.Title is null && host.Hold != LinkHold.None ? $"{who} is opening something."
					: Place is not null ? $"{who} is watching something." : $"{who} is watching something else. Open the same title and press play.");
			}

			return;
		}

		InStep = true;
		if (host.Hold != LinkHold.Loading)
		{
			_theirLoadAt = null;
			_theirLoadSpent &= host.Paused; // a pause says nothing of their stream: the wait for it is over until their video plays
		}
		else if (now - (_theirLoadAt ??= now) >= HoldMost && !_theirLoadSpent)
		{
			_theirLoadSpent = true;
			_log?.LogInformation("[watch party] waited {Ms} ms for the leader's side (it still loads)", (long)(now - _theirLoadAt.Value).TotalMilliseconds);
		}

		if (player.Loading)
		{
			SayInParty(party, "Loading…");
			return; // it can't be moved yet; where the leader is by then is read then
		}

		LinkDo? send = null;
		lock (_talk)
		{
			if (_pending is { } ask)
			{
				if (host.Ack >= ask.Number || now - _pendingAt > AskFor)
				{
					_pending = null;
				}
				else if (now - _pendingSentAt >= AskAgain)
				{
					(send, _pendingSentAt) = (ask, now);
				}
			}
		}

		if (send is not null)
		{
			await link.SendAsync(LinkWords.Do(send)).ConfigureAwait(false);
		}

		if (_pending is not null)
		{
			return; // what was done here stands until the leader has done it too
		}

		var (state, clock, localNow) = (SyncOf(host), LeaderClock, TimeSpan.FromTicks(now.UtcTicks));
		if (_theirLoadSpent && host.Hold == LinkHold.Loading)
		{
			await PlayOnHereAsync(player).ConfigureAwait(false);
			RestoreSpeed(player);
			_sync = new WatchSync(); // once it has loaded the two are brought together
			_drift = player.Position - state.Position;
			SayInParty(party, $"{who} is still loading.");
			return;
		}

		var before = player.Position - WatchSync.HostPositionAt(state, clock.ToRemote(localNow));
		var action = _sync.Next(state, clock, player.Position, player.Paused, localNow);
		switch (action.Kind)
		{
			case SyncKind.Pause:
				var waits = host.Hold != LinkHold.None;
				lock (_talk)
				{
					(_heldHere, _heldHereAt) = (waits, now);
				}

				await player.SetPausedAsync(true).ConfigureAwait(false);
				if (waits && party != Volatile.Read(ref _party))
				{
					await player.SetPausedAsync(false).ConfigureAwait(false); // it ended just now, and with it the wait
					return;
				}

				if (action.Position is { } at)
				{
					await player.SeekAsync(at).ConfigureAwait(false);
				}

				break;
			case SyncKind.Resume:
				if (action.Position is { } from)
				{
					await player.SeekAsync(from).ConfigureAwait(false);
				}

				_heldHere = false;
				await player.SetPausedAsync(false).ConfigureAwait(false);
				break;
			case SyncKind.Seek:
				await player.SeekAsync(action.Position ?? player.Position).ConfigureAwait(false);
				break;
			case SyncKind.Nudge:
				if (!_nudged)
				{
					_nudged = true;
					_speedBefore = player.Speed;
				}

				await player.SetSpeedAsync(action.Speed).ConfigureAwait(false);
				break;
		}

		// one line a nudge, not one a step of it: its speed changes twice a second until the two are together
		var nudges = action.Kind == SyncKind.Nudge ? Math.Abs(action.Speed - host.Speed) > 0.0001 : action.Kind == SyncKind.None && _nudges;
		if (nudges ? !_nudges : action.Kind is SyncKind.Seek or SyncKind.Pause or SyncKind.Resume)
		{
			_log?.LogInformation("[watch party] brought into step: {Kind}, {Ms} ms {Way}", action.Kind.ToString().ToLowerInvariant(), (long)before.Duration().TotalMilliseconds, before < TimeSpan.Zero ? "behind" : "ahead");
		}

		_nudges = nudges;

		_drift = player.Position - WatchSync.HostPositionAt(state, clock.ToRemote(localNow));
		SayInParty(party, host.Hold == LinkHold.Loading ? $"Waiting for {who} to load."
			: host is { Paused: true, Hold: LinkHold.None } && LastAct is { Mine: true, Kind: PartyActKind.Paused } ? $"You paused. {SyncText(_drift)}"
			: DriftText(who, host.Paused && host.Hold == LinkHold.None, _drift));
	}

	internal static string SyncText(TimeSpan drift)
	{
		var seconds = Math.Abs(drift.TotalSeconds);
		return seconds < 0.3 ? "In sync." : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{seconds:0.0} s {(drift < TimeSpan.Zero ? "behind" : "ahead")}.");
	}
}
