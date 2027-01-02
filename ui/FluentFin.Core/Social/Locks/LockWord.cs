using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace FluentFin.Core.Social.Locks;

/// <summary>
/// Nixie 1.26 (Watch together lock, docs/WATCH-TOGETHER.md): what one friend says about one lock, sealed for the other like a pack (kind 5, which
/// older versions drop unread). It carries all its sender has to say of that lock, so only the newest one counts: one that is lost, comes twice, late
/// or out of order does no harm (<see cref="LockEntry"/>).
/// </summary>
/// <param name="Id">The lock's id, made by who asked first: 32 hex characters.</param>
/// <param name="Title">The film, or the show for all of it. Read from the first word about a lock only.</param>
/// <param name="What">One of the words below.</param>
/// <param name="No">The sender's counter: one more at each word of their own, 0 before the first.</param>
/// <param name="Seen">The newest counter of the other side's that the sender has seen.</param>
/// <param name="At">When the sender said it, in Unix milliseconds by their clock.</param>
public sealed record LockWord(
	[property: JsonPropertyName("i")] string Id,
	[property: JsonPropertyName("t")] PackTitle Title,
	[property: JsonPropertyName("w")] string What,
	[property: JsonPropertyName("q")] int No,
	[property: JsonPropertyName("a")] int Seen,
	[property: JsonPropertyName("at")] long At,
	[property: JsonPropertyName("v")] int Version = LockWord.CurrentVersion)
{
	public const int CurrentVersion = 1;

	/// <summary>Nothing said yet: only that the question came.</summary>
	public const string Got = "got";

	public const string Ask = "ask";
	public const string Yes = "yes";
	public const string No_ = "no";

	/// <summary>The asker takes the question back before it was agreed.</summary>
	public const string Back = "back";

	/// <summary>Asks to end an agreed lock: it holds until the other says so too.</summary>
	public const string End = "end";

	/// <summary>Stays in an agreed lock: the no to the other's <see cref="End"/>, or an own one taken back.</summary>
	public const string Keep = "keep";

	/// <summary>Ended by one alone: after days with no answer, because the two are no friends any more, or because the sender's PC knows nothing of this lock.</summary>
	public const string Over = "over";

	/// <summary>1: the sender hasn't seen that this word arrived, and wants an answer.</summary>
	[JsonPropertyName("r")]
	public int? Reply { get; init; }

	/// <summary>The newest <see cref="End"/> of the other side's that the sender said no to, by its counter.</summary>
	[JsonPropertyName("e")]
	public int? Kept { get; init; }

	/// <summary>The sender's own other devices, by friend id: a party with one of them is a party with the sender. For Nixie TV; a PC sends none.</summary>
	[JsonPropertyName("d")]
	public IReadOnlyList<string>? Devices { get; init; }

	/// <summary>Room for the longest name in any script (six bytes a letter in this JSON) and all the devices.</summary>
	public const int MaxBytes = 4096;
	public const int MaxDevices = 8;

	internal static readonly JsonSerializerOptions Options = new()
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Plain } },
	};

	/// <summary>What a title only works out (<see cref="PackTitle.HasId"/>) doesn't go on the wire.</summary>
	private static void Plain(JsonTypeInfo type)
	{
		if (type.Type == typeof(PackTitle) && type.Properties.FirstOrDefault(p => p.Name == nameof(PackTitle.HasId)) is { } worked)
		{
			type.Properties.Remove(worked);
		}
	}

	internal static bool IsId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);

	internal static string NewId() => Guid.NewGuid().ToString("N");

	/// <summary>A word as it may be used; null for anything that isn't one. It is read as a stranger's, also from a friend.</summary>
	internal static LockWord? Clean(LockWord? word)
	{
		if (word is not { Version: CurrentVersion, What: Got or Ask or Yes or No_ or Back or End or Keep or Over } || !IsId(word.Id) || word.Title is null
			|| word.No is < 0 or > LockEntry.MostWords || word.Seen is < 0 or > LockEntry.MostWords || word.Kept is < 0 or > LockEntry.MostWords || (word.What == Got) != (word.No == 0)
			|| word.At < 0 || word.At > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
		{
			return null;
		}

		return CleanTitle(word.Title) is { } title
			? word with { Title = title, Devices = word.Devices is { Count: > 0 } d ? [.. d.Where(IsId).Distinct().Take(MaxDevices)] : null }
			: null;
	}

	/// <summary>As a suggestion's titles are cleaned: a film or a show with a real id and a name that can be shown.</summary>
	internal static PackTitle? CleanTitle(PackTitle title) =>
		SuggestionPack.Cleaned(new SuggestionPack(SuggestionPack.CurrentVersion, "x", default, null, [title])).Titles is [var clean] ? clean : null;
}
