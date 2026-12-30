using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.23 (one-click invites): the lines of a party started with a friend picked by name. They say who and what, and never how: no address, port,
/// code, router or relay word. A party made the other way (a pasted invite) keeps the lines it had.
/// </summary>
public static class PartyText
{
	public const string InviteRanOut = "The invite ran out. Make a new one.";

	public static string Inviting(string who) => $"Inviting {who}…";

	/// <summary>The invite is made and not yet with the relay (it can't be reached just now): nobody has it, so "waiting for them to join" would be untrue.</summary>
	public static string Queued(string who) => $"The invite goes to {who} once Nixie is connected. Keep Nixie open until then.";

	public static string Waiting(string who) => $"Waiting for {who} to join…";

	public static string Connecting(string who) => $"Connecting to {who}…";

	public static string Watching(string who) => $"Watching with {who}.";

	public static string CouldNotConnect(string who) => $"Nixie couldn't connect you and {who}. Check that both PCs are online, then invite again.";

	public static string RanOut(string who) => $"{who} didn't join before the invite ran out.";

	/// <summary>
	/// What an invite with no address in it needs of the friend (Direct link is off here): a Nixie older than 1.23 can't read one, shows nothing for it, and
	/// its user is never told. The fact, and the other way.
	/// </summary>
	public const string RoomNeeds = "This kind of invite needs Nixie 1.23 or newer on their PC. For an older Nixie, use Connect another way.";

	/// <summary>The session's own word for such an invite running out (<see cref="Ended"/> names the friend).</summary>
	public const string RoomInviteRanOut = "The invite ran out. " + RoomNeeds;

	public static string WaitingInRoom(string who) => $"{Waiting(who)} {RoomNeeds}";

	/// <summary>After 1.23.11: what a friend's older Nixie can't do, on the host's side and on the friend's.</summary>
	public static string OlderFriend(string who) => $"{who}'s Nixie is older: {who} has to open the title there, and only you can pause and move the video.";

	public static string OlderHost(string who) => $"{who}'s Nixie is older: only {who} can pause and move the video.";

	public static string NotNow(string who) => $"{who} can't join right now.";

	public static string TookBack(string who) => $"{who} took the invite back.";

	/// <summary>Both invited each other: one invite goes on, by a rule both PCs know (the keys' order), and this PC's was the other.</summary>
	public static string Crossed(string who) => $"{who} invited you at the same time. Join their invite.";

	/// <summary>This PC's own line when the friend was removed on the Friends page with an invite out or the party on. The friend reads that this PC left.</summary>
	public static string Removed(string who) => $"The watch party ended: you removed {who} from your friends.";

	/// <summary>This PC's own line when the friend inbox was turned off with an invite out that nobody joined yet. The friend reads that it was taken back.</summary>
	public static string InboxOffInvite(string who) => $"The invite to {who} was taken back: you turned the friend inbox off.";

	/// <summary>This PC's own line when the friend inbox was turned off during a one-click party. The friend reads that this PC left.</summary>
	public const string InboxOffParty = "The watch party ended: you turned the friend inbox off.";

	public static string Left(string who) => $"The watch party ended: {who} left.";

	public static string Gone(string who) => $"The watch party ended: {who} left or lost the connection.";

	/// <summary>Why a party ended, in the words of a one-click party when <paramref name="with"/> names the friend; else as it was.</summary>
	public static string Ended(string why, string? with) => with is null ? why : why switch
	{
		PunchText.Failed or PunchText.GuestTimedOut or RelayText.Failed => CouldNotConnect(with),
		InviteRanOut => RanOut(with),
		RoomInviteRanOut => $"{RanOut(with)} {RoomNeeds}",
		RelayText.Left => Left(with),
		RelayText.Lost or "The watch party ended: your friend's connection closed." or "The watch party ended: the host's connection closed." => Gone(with),
		_ => why,
	};

	/// <summary>A friend with no name is "your friend" inside a line and "Your friend" at its start.</summary>
	public static string Sentence(string text) => text.Length > 0 && (text.StartsWith("your friend", StringComparison.Ordinal) || text.StartsWith("the host", StringComparison.Ordinal))
		? char.ToUpperInvariant(text[0]) + text[1..] : text;
}
