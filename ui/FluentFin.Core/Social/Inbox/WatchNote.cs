using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.23 (one-click invites): a word about a watch invite, sealed for one friend like a pack (kind 4, which Nixie 1.21 and 1.22 drop unread):
/// "not now", "I'm coming through the relay's room", or "the invite is off". It names the invite by a hash of its secret, so it means something only to
/// the two who have that invite, and it carries no name, title or address.
/// </summary>
public sealed record WatchNote(
	[property: JsonPropertyName("w")] string What,
	[property: JsonPropertyName("i")] string Invite,
	[property: JsonPropertyName("v")] int Version = WatchNote.CurrentVersion)
{
	public const int CurrentVersion = 1;

	/// <summary>The friend turned the invite down.</summary>
	public const string NotNow = "no";

	/// <summary>The friend joins through the relay's room, with no answer code: their Direct link is off.</summary>
	public const string Room = "room";

	/// <summary>The host took the invite back before anyone joined.</summary>
	public const string Off = "off";

	internal static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	/// <summary>Which invite, without giving its secret away: 128 bits of a hash, as hex.</summary>
	public static string IdOf(WatchInvite invite) =>
		Convert.ToHexString(SHA256.HashData([.. Encoding.ASCII.GetBytes("nixie-watch-note-v1|"), .. invite.Secret]), 0, 16).ToLowerInvariant();

	public static WatchNote About(WatchInvite invite, string what) => new(what, IdOf(invite));

	public bool IsAbout(WatchInvite? invite) => invite is not null && Invite == IdOf(invite);

	/// <summary>One this Nixie understands: a known word, an id of the right shape, a version not newer than its own.</summary>
	internal bool IsValid => Version is >= 1 and <= CurrentVersion && What is NotNow or Room or Off && Invite is { Length: 32 } && Invite.All(char.IsAsciiHexDigitLower);
}
