using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.21 (docs/FRIEND-INBOX.md): when a direct link can't be punched, the same party goes on through the relay. The host gives up after its tries (about 40
/// seconds) and then opens the room; the friend's punch goes on until the invite runs out, so the friend stands by in the room as well, and whichever way
/// connects first is the one that's used.
/// </summary>
public sealed partial class WatchTogetherSession
{
	private RelayGuestLink? _spare;

	/// <summary>The relay's settings and links. Set by the app; null where there is none. Off by default.</summary>
	public WatchRelay? Relay { get; set; }

	/// <summary>How long the friend tries only the direct link: most connect in this time, and the relay never hears of them.</summary>
	internal TimeSpan RelayStandBy { get; set; } = TimeSpan.FromSeconds(20);

	/// <summary>This party goes (or is about to go) through the relay.</summary>
	public bool IsRelayed => _host is RelayHostLink || _guest is RelayGuestLink;

	/// <summary>Settings' relay switch was turned off: a party on the relay ends, and a friend standing by there leaves.</summary>
	public void RelayTurnedOff()
	{
		if (IsRelayed)
		{
			Leave("The watch party ended: the relay was turned off.");
		}
		else
		{
			DropSpare();
		}
	}

	/// <summary>Host: the punch failed. False when there is no relay to go on with (or this isn't a failed punch): the party ends as before.</summary>
	/// <param name="asked">1.23: the friend said they come through the room (their Direct link is off): no failed punch is needed.</param>
	private bool HostThroughRelay(PunchedHostLink failed, WatchInvite invite, string myName, bool asked = false)
	{
		// 1.23: a one-click invite also moves when this PC's address changed while it waited: the friend's Nixie comes to the room by itself
		// 1.23 (the review's Minor 8): only an invite that says its maker comes to the room (a one-click one). A direct invite made by hand may be in the
		// hands of a Nixie 1.22, which never comes: the host waited 40 s more and then read that both need the friend inbox, which may be untrue
		if (!invite.OneClick)
		{
			return false;
		}

		var moved = _with is not null && failed.EndReason == PunchText.MappingChanged && !failed.IsAnswered;
		if ((!asked && !moved && failed.EndReason != PunchText.Failed) || Relay is not { CanUse: true } relay)
		{
			return false;
		}

		var left = invite.ExpiresAt - _time.GetUtcNow();
		TimeSpan? wait = moved && left > WatchRelay.HostWait ? left : null; // nobody answered yet: as long as the invite lasts
		var link = relay.Host(invite.Secret, myName, wait);
		lock (_lock)
		{
			if (!ReferenceEquals(_host, failed))
			{
				link.Dispose();
				return true; // the party ended meanwhile, and said so
			}

			_host = link;
			_inviteExpires = _time.GetUtcNow() + (wait ?? WatchRelay.HostWait) + TimeSpan.FromSeconds(30); // the link's own wait ends first
		}

		failed.Dispose();
		link.Closed += () => EndedOnRelay(link);
		Say(_with is not { } who ? RelayText.Trying : moved ? PartyText.Waiting(who) : PartyText.Connecting(who));
		AcceptOnRelay(link);
		return true;
	}

	private void AcceptOnRelay(RelayHostLink link)
	{
		_ = Task.Run(async () =>
		{
			var joined = await link.AcceptAsync(CancellationToken.None).ConfigureAwait(false);
			if (!ReferenceEquals(_host, link))
			{
				return;
			}

			if (joined)
			{
				Say(_with is { } who ? PartyText.Watching(who) : $"{link.GuestName} is watching with you, through the relay.");
				LogPunch("connected through the relay");
				RaiseInviteSpent();
			}
			else
			{
				EndedOnRelay(link); // it closed before the handler above was on
			}
		});
	}

	private void EndedOnRelay(RelayHostLink link)
	{
		if (ReferenceEquals(_host, link))
		{
			Leave(link.EndReason ?? RelayText.Lost);
		}
	}

	/// <summary>Friend: after a while with no direct link, waits in the room too.</summary>
	private void StandByOnRelay(PunchedGuestLink punched, WatchInvite invite, string myName)
	{
		if (Relay is not { CanUse: true } relay || !invite.OneClick) // an invite without the mark: its host never comes to the room
		{
			return;
		}

		var spare = RelayGuest(relay, invite, myName);
		lock (_lock)
		{
			if (!ReferenceEquals(_guest, punched) || punched.IsConnected)
			{
				spare.Dispose();
				return;
			}

			_spare = spare;
		}

		_ = Task.Run(async () =>
		{
			await Task.Delay(RelayStandBy).ConfigureAwait(false);
			spare.Start(); // nothing when it was disposed meanwhile
		});
	}

	/// <summary>The friend's end of the room, with what it does to the party: used standing by behind a punch, and (1.23) as the only way in.</summary>
	private RelayGuestLink RelayGuest(WatchRelay relay, WatchInvite invite, string myName)
	{
		var spare = relay.Guest(invite.Secret, myName, invite.ExpiresAt - _time.GetUtcNow());
		spare.Connected += () =>
		{
			IGuestLink? other = null;
			lock (_lock)
			{
				if (ReferenceEquals(_spare, spare))
				{
					(other, _guest, _spare) = (_guest, spare, null);
				}
				else if (!ReferenceEquals(_guest, spare))
				{
					return; // the direct link was first, or the party is over
				}
			}

			other?.Dispose();
			AnswerCode = null;
			LogPunch("connected through the relay");
			_lastPing = _time.GetUtcNow();
			Say(JoinedLine());
			_ = spare.PingAsync(_time);
		};
		spare.HostState += s =>
		{
			if (ReferenceEquals(_guest, spare))
			{
				_lastHost = s;
			}
		};
		spare.Pinged += _clock.Add;
		spare.Closed += () =>
		{
			if (ReferenceEquals(_guest, spare))
			{
				Leave(spare.EndReason ?? RelayText.Lost);
				return;
			}

			lock (_lock)
			{
				_spare = ReferenceEquals(_spare, spare) ? null : _spare; // the punch goes on alone
			}
		};
		return spare;
	}

	/// <summary>Friend: the punch gave up. True while the relay is still a way in: the party waits on it.</summary>
	private bool WaitForRelay(PunchedGuestLink punched)
	{
		lock (_lock)
		{
			if (_spare is null || !ReferenceEquals(_guest, punched))
			{
				return false;
			}

			(_guest, _spare) = (_spare, null);
		}

		punched.Dispose();
		Say(_with is { } who ? PartyText.Connecting(who) : RelayText.Trying);
		return true;
	}

	/// <summary>
	/// Nixie 1.23 (one-click invites): starts hosting in the relay's room, with no address of this PC anywhere: nothing is asked of a STUN server and no port
	/// is opened. For when Direct link is off. Null when the invite is ready (<see cref="InviteCode"/>), else why not.
	/// </summary>
	public string? HostRoom(string myName, SocialIdentity? signer = null, string? with = null, string? title = null)
	{
		if (Relay is not { CanUse: true } relay)
		{
			return RelayText.NeedsInboxToInvite;
		}

		Leave(null);
		var invite = WatchInvite.CreateRoom(myName, _time.GetUtcNow()) with { Title = title };
		if (signer is not null)
		{
			invite = invite.Signed(signer);
		}

		var link = relay.Host(invite.Secret, myName, WatchInvite.PunchLifetime + TimeSpan.FromSeconds(30)); // the invite's own end comes first, and says so
		lock (_lock)
		{
			_host = link;
			Role = WatchRole.Host;
			_startedAs = Identity?.Invoke();
			(_with, _myName) = (with, myName);
			_inviteExpires = invite.ExpiresAt;
		}

		InviteCode = invite.ToCode();
		link.Closed += () => EndedOnRelay(link);
		Say(with is null ? "Waiting for a friend to join…" : PartyText.WaitingInRoom(with));
		AcceptOnRelay(link);
		StartTimer();
		return null;
	}

	/// <summary>1.23: joins through the room only: the room's own invite, or a direct one while this PC's Direct link is off.</summary>
	private string? JoinRoom(WatchInvite invite, string myName, string? hostLabel, string? with)
	{
		if (Relay is not { CanUse: true } relay)
		{
			return invite.IsRoom ? RelayText.NeedsInbox : PunchText.NeedsDirectLink;
		}

		if (invite.IsExpired(_time.GetUtcNow()))
		{
			return "That invite has expired. Ask for a new one.";
		}

		Leave(null);
		var link = RelayGuest(relay, invite, myName);
		lock (_lock)
		{
			_guest = link;
			Role = WatchRole.Guest;
			_startedAs = Identity?.Invoke();
			_with = with;
		}

		_hostLabel = hostLabel;
		Say(with is null ? RelayText.Joining : PartyText.Connecting(with));
		link.Start();
		StartTimer();
		return null;
	}

	/// <summary>
	/// 1.23, host: the invited friend said they come through the room (their Direct link is off, so no answer will come): the invite that waits for an
	/// answer moves there now. False when no such invite waits, or there is no relay to use.
	/// </summary>
	public bool GoThroughRelay()
	{
		PunchedHostLink? link;
		WatchInvite? invite;
		string? name;
		lock (_lock)
		{
			(link, invite, name) = (_host as PunchedHostLink, _punchInvite, _myName);
		}

		return link is { IsAnswered: false } && invite is not null && name is not null && HostThroughRelay(link, invite, name, asked: true);
	}

	private void DropSpare()
	{
		RelayGuestLink? spare;
		lock (_lock)
		{
			(spare, _spare) = (_spare, null);
		}

		spare?.Dispose();
	}
}
