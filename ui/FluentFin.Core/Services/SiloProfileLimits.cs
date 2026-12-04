using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11.2: a Silo profile's age limits (Silo's <c>Profile</c>: <c>max_content_rating</c>, <c>max_advisory_age</c>,
/// <c>require_advisory_age</c>). Silo hides the titles over them from the profile, in every list and page; the library index made
/// before a limit was added still has them, so the index keeps the limits it was read under (<see cref="SmartCollections.LibraryIndex"/>)
/// and is read again at once when the profile's are stricter.
/// </summary>
public sealed record SiloProfileLimits(
	[property: JsonPropertyName("max_content_rating")] string? MaxContentRating,
	[property: JsonPropertyName("max_advisory_age")] int? MaxAdvisoryAge,
	[property: JsonPropertyName("require_advisory_age")] bool RequireAdvisoryAge)
{
	/// <summary>No limit at all.</summary>
	public static SiloProfileLimits None { get; } = new(null, null, false);

	/// <summary>Whether any limit is set.</summary>
	[JsonIgnore]
	public bool Any => !string.IsNullOrWhiteSpace(MaxContentRating) || MaxAdvisoryAge is not null || RequireAdvisoryAge;

	/// <summary>
	/// Whether these limits may hide a title that <paramref name="before"/> showed (so an index read under <paramref name="before"/> may
	/// hold titles the profile can't open now): a limit added, an advisory age lowered, advisory ages now required, or a content rating
	/// lowered. A content rating changed to one whose age isn't known counts as stricter (a read again costs less than a hidden card).
	/// <paramref name="before"/> null (not known: an index read before 1.11.2) counts as no limit.
	/// </summary>
	public bool StricterThan(SiloProfileLimits? before)
	{
		before ??= None;
		if (RequireAdvisoryAge && !before.RequireAdvisoryAge)
		{
			return true;
		}

		if (MaxAdvisoryAge is { } age && (before.MaxAdvisoryAge is not { } was || age < was))
		{
			return true;
		}

		var rating = MaxContentRating?.Trim() ?? "";
		var wasRating = before.MaxContentRating?.Trim() ?? "";
		if (rating.Length == 0 || string.Equals(rating, wasRating, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		return wasRating.Length == 0 || AgeOf(rating) is not { } now || AgeOf(wasRating) is not { } then || now < then;
	}

	/// <summary>The minimum age of a US content rating (Silo's ceiling is "by minimum age"); null for one not in this list.</summary>
	internal static int? AgeOf(string rating) => rating.Trim().ToUpperInvariant() switch
	{
		"G" or "TV-Y" or "TV-G" => 0,
		"TV-Y7" or "TV-Y7-FV" => 7,
		"PG" or "TV-PG" => 10,
		"PG-13" => 13,
		"TV-14" => 14,
		"R" or "TV-MA" => 17,
		"NC-17" => 18,
		_ => null,
	};

	/// <summary>A profile's limits from Silo's <c>Profile</c> object (absent fields: none).</summary>
	internal static SiloProfileLimits Of(JsonElement profile) => new(
		profile.TryGetProperty("max_content_rating", out var r) && r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } rating ? rating : null,
		profile.TryGetProperty("max_advisory_age", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out var age) ? age : null,
		profile.TryGetProperty("require_advisory_age", out var q) && q.ValueKind == JsonValueKind.True);
}
