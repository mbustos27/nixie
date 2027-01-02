namespace FluentFin.Core.Social.Locks;

/// <summary>Why the party a lock needs isn't there.</summary>
public enum PartyGap
{
	/// <summary>None was on with this friend.</summary>
	None,

	FriendLeft,
	Lost,

	/// <summary>It ended on this PC.</summary>
	Here,
}

/// <summary>
/// Nixie 1.26 (Watch together lock): whether a watch party with a lock's friend is on. The friend is known by their key, so a party made by pasting a code
/// doesn't count: who joined it isn't known. A dropped line is given <see cref="Grace"/> to come back, also past the party's own 45 seconds, and a new party
/// with the same friend goes on where the last one stopped. Somebody who leaves has left.
/// </summary>
public sealed class LockParty(WatchTogetherSession session, WatchFlow flow, TimeProvider? time = null)
{
	public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);

	private readonly TimeProvider _time = time ?? TimeProvider.System;
	private readonly Lock _lock = new();
	private string? _with; // who the last party with a known friend was with
	private DateTimeOffset? _since; // since when they are away
	private PartyGap _gap;

	/// <summary>The party is on now, if only on its way back: a play may begin.</summary>
	public bool IsOn(LockEntry entry) => entry.IsWith(flow.With?.Id);

	/// <summary>The party is on, or its friend's line dropped less than <see cref="Grace"/> ago: what plays plays on.</summary>
	public bool Holds(LockEntry entry)
	{
		lock (_lock)
		{
			Look();
			return entry.IsWith(_with) && _gap is PartyGap.None or PartyGap.Lost && (_since is not { } since || _time.GetUtcNow() - since < Grace);
		}
	}

	/// <summary>Why it isn't on, when one was.</summary>
	public PartyGap Gap(LockEntry entry)
	{
		lock (_lock)
		{
			Look();
			return !entry.IsWith(_with) ? PartyGap.None : _gap == PartyGap.None && _since is not null ? PartyGap.Lost : _gap;
		}
	}

	private void Look()
	{
		if (flow.With is { } now)
		{
			(_with, _gap, _since) = (now.Id, PartyGap.None, session.IsReconnecting ? session.AwaySince : null);
			return;
		}

		if (_with is null || _gap != PartyGap.None || session.IsActive && session.LastEnd == PartyEnd.None)
		{
			return;
		}

		(_gap, _since) = session.LastEnd switch
		{
			PartyEnd.FriendLeft => (PartyGap.FriendLeft, null),
			PartyEnd.Lost => (PartyGap.Lost, session.AwaySince ?? _since ?? _time.GetUtcNow()),
			_ => (PartyGap.Here, (DateTimeOffset?)null),
		};
	}
}
