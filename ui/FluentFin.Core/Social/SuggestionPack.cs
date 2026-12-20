using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Outside;
using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social): one title in a pack, by the ids every server shares (TMDb, IMDb, TheTVDB), never a server's item id, so a
/// pack made on one server (Jellyfin or Silo) matches on any other. The name and year are for showing when nothing matches.
/// </summary>
public sealed record PackTitle(
	[property: JsonPropertyName("k")] string Kind,
	[property: JsonPropertyName("n")] string Name,
	[property: JsonPropertyName("y")] int? Year = null,
	[property: JsonPropertyName("tmdb")] string? Tmdb = null,
	[property: JsonPropertyName("imdb")] string? Imdb = null,
	[property: JsonPropertyName("tvdb")] string? Tvdb = null)
{
	public const string Movie = "movie";
	public const string Show = "show";

	public bool HasId => !string.IsNullOrEmpty(Tmdb) || !string.IsNullOrEmpty(Imdb) || !string.IsNullOrEmpty(Tvdb);

	/// <summary>For <see cref="OutsideMatcher"/>: the same match the public lists use, on this PC only.</summary>
	public OutsideRef ToRef() => new(Tmdb, Imdb, Tvdb, Kind == Show ? IndexKind.Series : Kind == Movie ? IndexKind.Movie : null);
}

/// <summary>A suggestion pack: a short note and up to <see cref="MaxTitles"/> titles. Text on the wire is "NXP1." + body + "." + signature.</summary>
public sealed record SuggestionPack(
	[property: JsonPropertyName("v")] int Version,
	[property: JsonPropertyName("id")] string Id,
	[property: JsonPropertyName("at")] DateTimeOffset At,
	[property: JsonPropertyName("note")] string? Note,
	[property: JsonPropertyName("titles")] IReadOnlyList<PackTitle> Titles)
{
	public const string Prefix = "NXP1.";
	public const int CurrentVersion = 1;
	public const int MaxTitles = 50;
	public const int MaxNote = 140;
	public const int MaxText = 48 * 1024;

	private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	public static SuggestionPack Create(IEnumerable<PackTitle> titles, string? note, DateTimeOffset now) =>
		new(CurrentVersion, Guid.NewGuid().ToString("N"), now, CleanNote(note), [.. titles.Where(t => t.HasId && t.Name.Length > 0).Take(MaxTitles)]);

	public static string? CleanNote(string? note)
	{
		var clean = new string((note ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
		return clean.Length == 0 ? null : clean.Length > MaxNote ? clean[..MaxNote].TrimEnd() : clean;
	}

	/// <summary>Signs and writes the pack. The sender's friend id is inside the signed body, so a copied pack can't be passed off as another person's.</summary>
	public string Encode(SocialIdentity from)
	{
		var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Wire(this, from.Me.Id), Options));
		return Prefix + Base64Url.Encode(body) + "." + Base64Url.Encode(from.Sign(body));
	}

	private sealed record Wire([property: JsonPropertyName("p")] SuggestionPack Pack, [property: JsonPropertyName("from")] string From);

	/// <summary>
	/// Reads a pasted pack and checks it against the friends the user already added. Never throws on bad input.
	/// <paramref name="knownFriends"/> picks the key: a pack from someone not added is <see cref="PackReadResult.Unknown"/>.
	/// </summary>
	public static PackReadResult Decode(string? text, IEnumerable<Friend> knownFriends)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return PackReadResult.Bad("Nothing to read.");
		}

		var clean = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
		if (clean.Length > MaxText || !clean.StartsWith(Prefix, StringComparison.Ordinal))
		{
			return PackReadResult.Bad("That isn't a Nixie suggestion.");
		}

		var parts = clean[Prefix.Length..].Split('.');
		var body = parts.Length == 2 ? Base64Url.TryDecode(parts[0]) : null;
		var signature = parts.Length == 2 ? Base64Url.TryDecode(parts[1]) : null;
		if (body is null || signature is null)
		{
			return PackReadResult.Bad("That suggestion is cut off. Copy it again.");
		}

		Wire? wire;
		try
		{
			wire = JsonSerializer.Deserialize<Wire>(body, Options);
		}
		catch (JsonException)
		{
			return PackReadResult.Bad("That suggestion is damaged.");
		}

		if (wire?.Pack is not { } pack || string.IsNullOrEmpty(wire.From) || pack.Titles is null || string.IsNullOrEmpty(pack.Id))
		{
			return PackReadResult.Bad("That suggestion is damaged.");
		}

		if (pack.Version > CurrentVersion)
		{
			return PackReadResult.Bad("That suggestion is from a newer Nixie. Update to read it.");
		}

		var friend = knownFriends.FirstOrDefault(f => f.Id == wire.From);
		if (friend is null)
		{
			return PackReadResult.UnknownSender(wire.From);
		}

		if (!SocialKeys.Verify(friend.PublicKey, body, signature))
		{
			return PackReadResult.Bad($"That suggestion isn't really from {friend.Name}.");
		}

		var titles = pack.Titles.Where(t => t is not null && t.HasId && !string.IsNullOrWhiteSpace(t.Name)).Take(MaxTitles)
			.Select(t => t with { Name = Friend.CleanName(t.Name) }).ToList();
		return PackReadResult.Good(friend, pack with { Note = CleanNote(pack.Note), Titles = titles });
	}
}

public sealed record PackReadResult(Friend? From, SuggestionPack? Pack, string? Error, string? UnknownFriendId)
{
	public bool IsOk => Pack is not null;

	public static PackReadResult Good(Friend from, SuggestionPack pack) => new(from, pack, null, null);

	public static PackReadResult Bad(string error) => new(null, null, error, null);

	public static PackReadResult UnknownSender(string id) => new(null, null, "That suggestion is from someone you haven't added. Add their friend code first.", id);

	public bool IsUnknown => UnknownFriendId is not null;
}
