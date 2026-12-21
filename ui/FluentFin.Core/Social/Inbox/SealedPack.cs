using System.Text.Json;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): a suggestion pack sealed for one recipient (<see cref="SealedEnvelope"/>), as the relay holds it. At most
/// <see cref="MaxText"/> characters, the relay's 4 KB; <see cref="Seal"/> drops titles from the end until it fits.
/// </summary>
public static class SealedPack
{
	public const string Prefix = "NXS1.";
	public const int MaxText = 4096;
	private static readonly EnvelopeKind Kind = new(Prefix, 1, "nixie-inbox-v1", MaxText, 48 * 1024);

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

	/// <param name="claimedSender">Tests only: the key written as the sender, to build what a forger would send.</param>
	internal static string SealAll(SuggestionPack pack, InboxIdentity from, InboxAddress to, byte[]? claimedSender = null) =>
		SealedEnvelope.Seal(Kind, JsonSerializer.SerializeToUtf8Bytes(pack, SuggestionPack.Options), from, to, claimedSender);

	/// <summary>
	/// Opens one pack for <paramref name="me"/>. A pack whose sender isn't among <paramref name="knownSenders"/> is dropped
	/// (<see cref="OpenResult.Unknown"/>; the relay can't tell), and so is one with a bad signature, a damaged body or titles that
	/// aren't titles. Never throws on bad input.
	/// </summary>
	public static OpenResult Open(string? text, InboxIdentity me, IEnumerable<InboxAddress> knownSenders)
	{
		var opened = SealedEnvelope.Open(Kind, text, me, knownSenders);
		if (opened.Plain is null)
		{
			return opened.IsUnknownSender ? OpenResult.Unknown : OpenResult.Bad;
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

/// <summary>What <see cref="SealedPack.Open"/> found: the sender and the pack, or why not.</summary>
public sealed record OpenResult(InboxAddress? From, SuggestionPack? Pack, bool IsUnknownSender)
{
	public bool IsOk => Pack is not null;

	public static OpenResult Bad { get; } = new(null, null, false);

	/// <summary>A sender the user hasn't added: dropped, so a stranger who knows a box name can't put anything on Home.</summary>
	public static OpenResult Unknown { get; } = new(null, null, true);
}
