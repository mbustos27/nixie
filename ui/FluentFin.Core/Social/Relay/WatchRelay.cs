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

	/// <param name="wait">1.23: how long the host waits in the room; null: <see cref="HostWait"/> (the friend is on the way). A room's invite waits as long as the invite lasts.</param>
	public RelayHostLink Host(byte[] secret, string name, TimeSpan? wait = null) => new(Peer(secret, true, name, wait ?? HostWait), Timing);

	/// <summary>1.23: the relay of this app: on while the friend inbox is on and <see cref="Settings.SettingKeys.WatchRelay"/> says so, with the inbox's own key and address.</summary>
	public static WatchRelay FromInbox(FriendInbox inbox, Contracts.Services.ILocalSettingsService settings) =>
		new(() => inbox.Enabled && Contracts.Services.LocalSettingsServiceExtensions.ReadSetting(settings, Settings.SettingKeys.WatchRelay), () => inbox.RelayAddress, () => inbox.Me);

	/// <summary>The friend's end; it opens the room at <see cref="RelayGuestLink.Start"/>.</summary>
	public RelayGuestLink Guest(byte[] secret, string name, TimeSpan inviteLeft) => new(Peer(secret, false, name, Capped(inviteLeft) + GuestExtra), _time);

	/// <summary>
	/// The date in an invite is its maker's word. No invite Nixie makes for the room lasts longer than <see cref="WatchInvite.PunchLifetime"/>; one that says
	/// 400 days asked for a wait no timer takes (49 days at most), so the room never opened and the try went on until Leave.
	/// </summary>
	internal static TimeSpan Capped(TimeSpan inviteLeft) => inviteLeft > WatchInvite.PunchLifetime ? WatchInvite.PunchLifetime : inviteLeft;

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
