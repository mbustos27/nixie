using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Relay;

/// <summary>
/// Nixie 1.21 (docs/FRIEND-INBOX.md): the way on when a direct link can't be punched. Makes the two ends of a relayed party from the invite both people already
/// have. Off by default: while <c>enabled</c> says no, or there is no relay address or key, no room is ever opened.
/// </summary>
public sealed class WatchRelay(Func<bool> enabled, Func<Uri?> relay, Func<InboxIdentity?> me, TimeProvider? time = null)
{
	/// <summary>How long the host waits in the room: the friend is there already when their relay is on.</summary>
	public static readonly TimeSpan HostWait = TimeSpan.FromSeconds(40);

	/// <summary>How much longer than the invite the friend waits: the host may take the answer at the last moment, then uses up its tries.</summary>
	public static readonly TimeSpan GuestExtra = TimeSpan.FromSeconds(60);

	private readonly TimeProvider _time = time ?? TimeProvider.System;

	internal RelayTiming Timing { get; set; } = new();

	internal TimeSpan? WaitOverride { get; set; }

	/// <summary>Tests: a made-up relay.</summary>
	internal Func<string, CancellationToken, Task<IRelaySocket>>? SocketFactory { get; set; }

	public bool CanUse => enabled() && (SocketFactory is not null || (relay() is not null && me() is not null));

	public RelayHostLink Host(byte[] secret, string name) => new(Peer(secret, true, name, HostWait), Timing);

	/// <summary>The friend's end; it opens the room at <see cref="RelayGuestLink.Start"/>.</summary>
	public RelayGuestLink Guest(byte[] secret, string name, TimeSpan inviteLeft) => new(Peer(secret, false, name, inviteLeft + GuestExtra), _time);

	private RelayPeer Peer(byte[] secret, bool host, string name, TimeSpan within)
	{
		var path = RelayRoom.Path(secret, host);
		return new RelayPeer(Open, secret, host, name, WaitOverride ?? within, _time, Timing);

		Task<IRelaySocket> Open(CancellationToken cancel) =>
			SocketFactory is { } make ? make(path, cancel)
			: enabled() && relay() is { } address && me() is { } who ? RelaySocket.OpenAsync(address, path, who, _time.GetUtcNow(), cancel)
			: throw new RelayRefusedException();
	}
}
