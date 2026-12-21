using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Social.Inbox;

/// <summary>
/// Nixie 1.21 (friend inbox): "I added you", what makes an add by link mutual. Sealed like a pack (kind 3), but it may come from someone
/// not added yet: that is its point. <paramref name="WantsAnswer"/> asks for one back; an answer never does, so two PCs can't go on answering each other.
/// </summary>
public sealed record FriendHello([property: JsonPropertyName("n")] string Name, [property: JsonPropertyName("ask")] bool WantsAnswer)
{
	public static string Seal(FriendHello hello, InboxIdentity from, InboxAddress to, DateTimeOffset at) =>
		SealedPack.SealBytes(SealedPack.KindHello, JsonSerializer.SerializeToUtf8Bytes(hello), from, to, null, at);

	/// <summary>The hello, who signed it (under the name they gave) and when; null when it isn't one for <paramref name="me"/>. Never throws.</summary>
	public static (InboxAddress From, FriendHello Hello, DateTimeOffset At)? Open(string? text, InboxIdentity me)
	{
		if (SealedPack.Unseal(text, me) is not { Kind: SealedPack.KindHello, Content: { } json } sealing || !InboxKeys.IsPoint(sealing.Sender))
		{
			return null;
		}

		try
		{
			var hello = JsonSerializer.Deserialize<FriendHello>(json);
			var name = Friend.CleanName(hello?.Name);
			return name.Length == 0 ? null : (new InboxAddress(name, sealing.Sender), hello! with { Name = name }, sealing.Stamp.At);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
