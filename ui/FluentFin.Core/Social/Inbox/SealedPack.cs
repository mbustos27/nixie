using System.Text;
using System.Text.Json;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): what a friend sends, sealed for one recipient (<see cref="SealedEnvelope"/>), as the relay holds it. At most
/// <see cref="MaxText"/> characters, the relay's 16 KB; <see cref="Seal"/> drops titles from the end until it fits. The envelope's version says
/// what is inside: 1 a suggestion pack, 2 a watch code (an invite, or the answer to a direct one), so a friend gets it without copying and pasting.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 16 * 1024;
	private static readonly EnvelopeKind KindPack = new(Prefix, 1, "nixie-inbox-v1", MaxText, 48 * 1024);
	private static readonly EnvelopeKind KindWatch = KindPack with { Version = 2 };

	/// <summary>The sealed text for <paramref name="to"/>, with as many of the pack's titles as fit; null when not even the note fits.</summary>
	public static string? Seal(SuggestionPack pack, InboxIdentity from, InboxAddress to)
	{
		ArgumentNullException.ThrowIfNull(pack);
		var titles = pack.Titles.ToList();
		while (true)
		{
			var text = SealAll(pack with { Titles = titles }, from, to);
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
	public static string? SealWatch(string code, InboxIdentity from, InboxAddress to) =>
		IsWatchCode(code) ? SealedEnvelope.Seal(KindWatch, Encoding.ASCII.GetBytes(code), from, to) : null;

	private static bool IsWatchCode(string? code) =>
		code is { Length: <= WatchInvite.MaxCode } && (code.StartsWith(WatchInvite.Prefix, StringComparison.Ordinal) || code.StartsWith(Punch.PunchAnswer.Prefix, StringComparison.Ordinal))
		&& code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null) =>
		SealedEnvelope.Seal(KindPack, JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options), from, to, claimedSender);

	/// <summary>
	/// Opens one pack for <paramref name="me"/>. A pack whose sender isn't among <paramref name="knownSenders"/> is dropped
	/// (<see cref="OpenResult.Unknown"/>; the relay can't tell), and so is one with a bad signature, a damaged body or titles that
	/// aren't titles. Never throws on bad input.
	/// </summary>
	public static OpenResult Open(string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		var opened = SealedEnvelope.Open(KindPack, text, me, knownSenders);
		var isWatch = opened.Plain is null && !opened.IsUnknownSender;
		if (isWatch)
		{
			opened = SealedEnvelope.Open(KindWatch, text, me, knownSenders);
		}

		if (opened.Plain is null)
		{
			return opened.IsUnknownSender ? OpenResult.Unknown : OpenResult.Bad;
		}

		if (isWatch)
		{
			var code = Encoding.ASCII.GetString(opened.Plain);
			return IsWatchCode(code) ? new OpenResult(opened.From, null, false, code) : OpenResult.Bad;
		}

		try
		{
			var pack = JsonSerializer.Deserialize<SuggestionPack>(opened.Plain, SuggestionPack.Options);
			return pack is null || pack.Titles is null || string.IsNullOrEmpty(pack.Id) || pack.Version > SuggestionPack.CurrentVersion
				? OpenResult.Bad
				: new OpenResult(opened.From, SuggestionPack.Cleaned(pack), false);
		}
		catch (JsonException)
		{
			return OpenResult.Bad;
		}
	}
}

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack or the watch code, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender, string? WatchCode = null)
{
	public bool IsOk => Pack is not null || WatchCode is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
