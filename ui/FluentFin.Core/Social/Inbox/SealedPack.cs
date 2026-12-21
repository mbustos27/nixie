using System.Text;
using System.Text.Json;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): a suggestion pack sealed for one recipient, as the relay holds it. The relay sees only this text.
/// The layout is <see cref="SealedEnvelope"/>'s. At most <see cref="MaxText"/> characters, the
/// relay's 16 KB; <see cref="Seal"/> drops titles from the end until it fits. The first byte says what is inside: 1 a suggestion pack,
/// 2 a watch code (an invite, or the answer to a direct one), so a friend gets it without copying and pasting.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 16 * 1024;
	private const int MaxId = 64; // a pack's own id is stored on this PC: 32 characters as Nixie makes them
	private static readonly EnvelopeKind KindPack = new(Prefix, 1, "nixie-inbox-v1", "nixie-inbox-pack-v1", MaxText, 48 * 1024);
	private static readonly EnvelopeKind KindWatch = KindPack with { Kind = 2 };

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
		IsWatchCode(code) && InboxKeys.IsPoint(to.PublicKey) ? SealedEnvelope.Seal(KindWatch, Encoding.ASCII.GetBytes(code), from, to, null, at) : null;

	private static bool IsWatchCode(string? code) =>
		code is { Length: <= WatchInvite.MaxCode } && (code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal) || code.StartsWith(Punch.PunchAnswer.Prefix, StringComparison.Ordinal))
		&& code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null, DateTimeOffset? at = null) =>
		SealedEnvelope.Seal(KindPack, JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options), from, to, claimedSender, at);

	/// <summary>
	/// Opens one pack for <paramref name="me"/>. A pack whose sender isn't among <paramref name="knownSenders"/> is dropped
	/// (<see cref="OpenResult.Unknown"/>; the relay can't tell), and so is one with a bad signature, a damaged body or titles that
	/// aren't titles. Never throws on bad input.
	/// </summary>
	public static OpenResult Open(string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		var opened = SealedEnvelope.Open(KindPack, text, me, knownSenders);
		if (opened is { From: { } friend, Plain: { } json })
		{
			return ReadPack(json) is { } pack ? new OpenResult(friend, SuggestionPack.Cleaned(pack), false) { Stamp = opened.Stamp } : OpenResult.Bad;
		}

		if (!opened.IsUnknownSender)
		{
			opened = SealedEnvelope.Open(KindWatch, text, me, knownSenders);
			if (opened is { From: { } from, Plain: { } bytes } && Encoding.ASCII.GetString(bytes) is var code && IsWatchCode(code))
			{
				return new OpenResult(from, null, false, code) { Stamp = opened.Stamp };
			}
		}

		return opened.IsUnknownSender ? OpenResult.Unknown : OpenResult.Bad;
	}

	private static SuggestionPack? ReadPack(byte[] json)
	{
		try
		{
			return JsonSerializer.Deserialize<SuggestionPack>(json, SuggestionPack.Options) is { Titles: not null, Id.Length: > 0 and <= MaxId, Version: <= SuggestionPack.CurrentVersion } pack ? pack : null;
		}
		catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
		{
			return null;
		}
	}
}

/// <summary>Which sealing a pack is and when it was made, both signed by the sender: how <see cref="InboxSeen"/> knows one that comes again.</summary>
public sealed record SealStamp(string Id, DateTimeOffset At);

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack or the watch code, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender, string? WatchCode = null)
{
	public SealStamp? Stamp { get; init; }

	public bool IsOk => Pack is not null || WatchCode is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
