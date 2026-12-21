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
	private bool HostThroughRelay(PunchedHostLink failed, WatchInvite invite, string myName)
	{
		if (failed.EndReason != PunchText.Failed || Relay is not { CanUse: true } relay)
		{
			return false;
		}

		var link = relay.Host(invite.Secret, myName);
		lock (_lock)
		{
			if (!ReferenceEquals(_host, failed))
			{
				link.Dispose();
				return true; // the party ended meanwhile, and said so
			}

			_host = link;
			_inviteExpires = _time.GetUtcNow() + WatchRelay.HostWait + TimeSpan.FromSeconds(30); // the link's own wait ends first
		}

		failed.Dispose();
		link.Closed += () => EndedOnRelay(link);
		Say(RelayText.Trying);
		_ = Task.Run(async () =>
		{
			var joined = await link.AcceptAsync(CancellationToken.None).ConfigureAwait(false);
			if (!ReferenceEquals(_host, link))
			{
				return;
			}

			if (joined)
			{
				Say($"{link.GuestName} is watching with you, through the relay.");
				LogPunch("connected through the relay");
				RaiseInviteSpent();
			}
			else
			{
				EndedOnRelay(link); // it closed before the handler above was on
			}
		});
		return true;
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
		if (Relay is not { CanUse: true } relay)
		{
			return;
		}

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
		Say(RelayText.Trying);
		return true;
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
