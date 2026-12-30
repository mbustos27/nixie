using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Sync;

/// <summary>What a sealed value is.</summary>
public enum ValueKind { Watch, Presence, List }

/// <summary>
/// Nixie 1.21 (friend sync, docs/FRIEND-INBOX.md): one value as it is sealed into a slot ("NXT1."): its kind, an id (a list's; empty for the two
/// others), the writer's stamp in ms (a reader ignores one older than the last it saw from that writer) and the value itself.
/// </summary>
public sealed record SyncValue(
	[property: JsonPropertyName("k")] ValueKind Kind,
	[property: JsonPropertyName("id")] string Id,
	[property: JsonPropertyName("at")] long At,
	[property: JsonPropertyName("d")] JsonElement Data)
{
	/// <summary>The relay's 16 KB.</summary>
	public const int MaxText = 16384;

	internal static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };
	private const byte State = 1;
	private static readonly EnvelopeUse Envelope = new("NXT1.", "nixie-state-v1", "nixie-state-value-v1", MaxText, 128 * 1024, PadTo: 256);

	public static SyncValue Of<T>(ValueKind kind, string id, long at, T data) => new(kind, id, at, JsonSerializer.SerializeToElement(data, Options));

	/// <summary><paramref name="data"/> goes into one value: what <see cref="Seal"/> adds to it is the same for every value.</summary>
	internal static bool Fits<T>(T data)
	{
		var plain = JsonSerializer.SerializeToUtf8Bytes(new SyncValue(ValueKind.List, new string('0', 32), long.MaxValue, JsonSerializer.SerializeToElement(data, Options)), Options);
		return plain.Length < MaxText / 2 || SealedEnvelope.LengthOf(Envelope, plain) <= MaxText; // half of it can't be too long: most are, and none is packed twice
	}

	/// <summary>The sealed text for <paramref name="to"/>; null when it is over the relay's size.</summary>
	public string? Seal(InboxIdentity from, InboxAddress to) =>
		SealedEnvelope.Seal(Envelope, State, JsonSerializer.SerializeToUtf8Bytes(this, Options), from, to) is { Length: <= MaxText } text ? text : null;

	/// <summary>Who wrote it and what it is; null for anything damaged, forged, not for <paramref name="me"/>, or from someone not in <paramref name="known"/>.</summary>
	public static (InboxAddress From, SyncValue Value)? Open(string? text, InboxIdentity me, IEnumerable<InboxAddress> known)
	{
		if (SealedEnvelope.Unseal(Envelope, text, me) is not { Kind: State, Content: { } plain } sealing || known.FirstOrDefault(k => k.PublicKey.AsSpan().SequenceEqual(sealing.Sender)) is not { } from)
		{
			return null;
		}

		try
		{
			// a kind of a newer Nixie, or a list with no usable id, is nothing to this one
			return JsonSerializer.Deserialize<SyncValue>(plain, Options) is { } value && Enum.IsDefined(value.Kind) && value.At >= 0
				&& (value.Kind == ValueKind.List ? SharedList.IsId(value.Id) : string.IsNullOrEmpty(value.Id)) ? (from, value with { Id = value.Id ?? "" }) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>The value as a <typeparamref name="T"/>; null when it isn't one.</summary>
	public T? Read<T>() where T : class
	{
		try
		{
			return Data.Deserialize<T>(Options);
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException)
		{
			return null;
		}
	}
}
