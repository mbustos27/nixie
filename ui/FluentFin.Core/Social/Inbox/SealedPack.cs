using System.Text;
using System.Text.Json;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): a suggestion pack sealed for one recipient, as the relay holds it. The relay sees only this text.
/// The layout is <see cref="SealedEnvelope"/>'s. At most <see cref="MaxText"/> characters, the
/// relay's 16 KB; <see cref="Seal"/> drops titles from the end until it fits. The first byte says what is inside: 1 a suggestion pack,
/// 2 a watch code (an invite, or the answer to a direct one), so a friend gets it without copying and pasting,
/// 3 a <see cref="FriendHello"/>.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 16 * 1024;
	private const int MaxId = 64; // a pack's own id is stored on this PC: 32 characters as Nixie makes them
	internal const byte KindPack = 1;
	private const byte KindWatch = 2;
	internal const byte KindHello = 3;

	/// <summary>1.23: a <see cref="WatchNote"/>. Nixie 1.21 and 1.22 open only kinds 1 and 2 here, so they drop it unread.</summary>
	internal const byte KindNote = 4;

	/// <summary>1.26: a <see cref="Locks.LockWord"/>. Nixie 1.21 to 1.25 drop it unread.</summary>
	internal const byte KindLock = 5;
	private static readonly EnvelopeUse Use = new(Prefix, "nixie-inbox-v1", "nixie-inbox-pack-v1", MaxText, 48 * 1024);

	/// <summary>The sealed text for <paramref name="to"/>, with as many of the pack's titles as fit; null when not even the note fits, or the key is no key.</summary>
	/// <param name="at">When it is sealed: now, unless a test says otherwise.</param>
	public static string? Seal(SuggestionPack pack, InboxIdentity from, InboxAddress to, DateTimeOffset? at = null)
	{
		ArgumentNullException.ThrowIfNull(pack);
		if (!InboxKeys.IsPoint(to.PublicKey))
		{
			return null;
		}

		var titles = pack.Titles.ToList();
		while (true)
		{
			var text = SealAll(pack with { Titles = titles }, from, to, at: at);
			if (text.Length <= MaxText)
			{
				return text;
			}

			if (titles.Count == 0)
			{
				return null;
			}

			titles.RemoveRange(titles.Count - Math.Max(1, titles.Count / 10), Math.Max(1, titles.Count / 10));
		}
	}

	/// <summary>A watch code sealed for <paramref name="to"/>: an invite (<c>NXW1-</c>) or an answer (<c>NXA1-</c>), as its own ToCode wrote it; null for anything else.</summary>
	public static string? SealWatch(string code, InboxIdentity from, InboxAddress to, DateTimeOffset? at = null) =>
		IsWatchCode(code) && InboxKeys.IsPoint(to.PublicKey) ? SealBytes(KindWatch, Encoding.ASCII.GetBytes(code), from, to, null, at) : null;

	/// <summary>1.23: a word about a watch invite sealed for <paramref name="to"/>; null when it isn't one, or the key is no key.</summary>
	public static string? SealNote(WatchNote note, InboxIdentity from, InboxAddress to, DateTimeOffset? at = null) =>
		note.IsValid && InboxKeys.IsPoint(to.PublicKey) ? SealBytes(KindNote, JsonSerializer.SerializeToUtf8Bytes(note, WatchNote.Options), from, to, null, at) : null;

	/// <summary>1.26: a word about a Watch together lock sealed for <paramref name="to"/>; null when it isn't one, or the key is no key.</summary>
	public static string? SealLock(Locks.LockWord word, InboxIdentity from, InboxAddress to, DateTimeOffset? at = null) =>
		Locks.LockWord.Clean(word) is { } clean && InboxKeys.IsPoint(to.PublicKey) ? SealBytes(KindLock, JsonSerializer.SerializeToUtf8Bytes(clean, Locks.LockWord.Options), from, to, null, at) : null;

	private static bool IsWatchCode(string? code) =>
		code is { Length: <= WatchInvite.MaxCode } && (code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal) || code.StartsWith(Punch.PunchAnswer.Prefix, StringComparison.Ordinal))
		&& code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null, DateTimeOffset? at = null) =>
		SealBytes(KindPack, JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options), from, to, claimedSender, at);

	internal static string SealBytes(byte kind, byte[] content, InboxIdentity from, InboxAddress to, byte[]? claimedSender, DateTimeOffset? at) =>
		SealedEnvelope.Seal(Use, kind, content, from, to, claimedSender, at);

	/// <summary>
	/// Opens one pack for <paramref name="me"/>. A pack whose sender isn't among <paramref name="knownSenders"/> is dropped
	/// (<see cref="OpenResult.Unknown"/>; the relay can't tell), and so is one with a bad signature, a damaged body or titles that
	/// aren't titles. Never throws on bad input.
	/// </summary>
	public static OpenResult Open(string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		if (Unseal(text, me) is not { Kind: KindPack or KindWatch or KindNote or KindLock } sealing)
		{
			return OpenResult.Bad;
		}

		var friend = knownSenders.FirstOrDefault(s => s.PublicKey.AsSpan().SequenceEqual(sealing.Sender));
		if (friend is null)
		{
			return OpenResult.Unknown;
		}

		try
		{
			var (json, stamp) = (sealing.Content, sealing.Stamp);
			if (sealing.Kind == KindWatch)
			{
				var code = json is null ? null : Encoding.ASCII.GetString(json);
				return IsWatchCode(code) ? new OpenResult(friend, null, false, code) { Stamp = stamp } : OpenResult.Bad;
			}

			if (sealing.Kind == KindNote)
			{
				var note = json is { Length: > 0 and <= 200 } ? JsonSerializer.Deserialize<WatchNote>(json, WatchNote.Options) : null;
				return note is { IsValid: true } ? new OpenResult(friend, null, false) { Stamp = stamp, Note = note } : OpenResult.Bad;
			}

			if (sealing.Kind == KindLock)
			{
				var word = json is { Length: > 0 and <= Locks.LockWord.MaxBytes } ? Locks.LockWord.Clean(JsonSerializer.Deserialize<Locks.LockWord>(json, Locks.LockWord.Options)) : null;
				return word is null ? OpenResult.Bad : new OpenResult(friend, null, false) { Stamp = stamp, Lock = word };
			}

			var pack = json is null ? null : JsonSerializer.Deserialize<SuggestionPack>(json, SuggestionPack.Options);
			if (pack is null || pack.Titles is null || pack.Id is not { Length: > 0 and <= MaxId } || pack.Version > SuggestionPack.CurrentVersion)
			{
				return OpenResult.Bad;
			}

			return new OpenResult(friend, SuggestionPack.Cleaned(pack), false) { Stamp = stamp };
		}
		catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
		{
			return OpenResult.Bad;
		}
	}

	/// <summary>What was sealed to <paramref name="me"/> and who signed it, whether or not the user knows them (<see cref="SealedEnvelope.Unseal"/>).</summary>
	internal static Unsealed? Unseal(string? text, InboxIdentity me) => SealedEnvelope.Unseal(Use, text, me);
}

/// <summary>Which sealing a pack is and when it was made, both signed by the sender: how <see cref="InboxSeen"/> knows one that comes again.</summary>
public sealed record SealStamp(string Id, DateTimeOffset At);

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack or the watch code, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender, string? WatchCode = null)
{
	public SealStamp? Stamp { get; init; }

	/// <summary>1.23: a word about a watch invite.</summary>
	public WatchNote? Note { get; init; }

	/// <summary>1.26: a word about a Watch together lock.</summary>
	public Locks.LockWord? Lock { get; init; }

	public bool IsOk => Pack is not null || WatchCode is not null || Note is not null || Lock is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
