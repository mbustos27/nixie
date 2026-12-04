using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Kiota.Serialization.Json;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S0; the review's Minor 7): the languages, made on this PC in the shape Jellyfin's <c>/Localization/Cultures</c> gives
/// them, for a server that has no such list (Silo's own API): Settings > Playback's audio and subtitle language pickers read them. As
/// Jellyfin's list: the ISO 639-2 bibliographic code first where a language has one ("fre", "ger"; the codes video files carry), then the
/// terminological one, and the English name.
/// </summary>
public static class LocalCultures
{
	// the list as the server's answer would be (the SDK's model sets the three-letter code only as it reads one)
	private static readonly Lazy<string> s_json = new(Make);

	/// <summary>Every neutral language .NET knows, one per three-letter code, by English name (a fresh list each time).</summary>
	public static List<CultureDto> All()
	{
		using var document = JsonDocument.Parse(s_json.Value);
		return [.. new JsonParseNode(document.RootElement).GetCollectionOfObjectValues(CultureDto.CreateFromDiscriminatorValue) ?? []];
	}

	private static string Make()
	{
		var bibliographic = TrackLabels.BibliographicCodes.ToDictionary(x => x.Value, x => x.Key, StringComparer.Ordinal); // /T to /B
		var cultures = new Dictionary<string, (string Name, string Two, string[] Codes)>(StringComparer.Ordinal);
		foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
		{
			var terminological = culture.ThreeLetterISOLanguageName.ToLowerInvariant();
			if (string.IsNullOrEmpty(culture.Name) || string.IsNullOrEmpty(culture.EnglishName) || terminological.Length != 3 || cultures.ContainsKey(terminological))
			{
				continue;
			}

			cultures[terminological] = (culture.EnglishName, culture.TwoLetterISOLanguageName,
				bibliographic.TryGetValue(terminological, out var b) ? [b, terminological] : [terminological]);
		}

		var list = new JsonArray();
		foreach (var (name, two, codes) in cultures.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
		{
			list.Add(new JsonObject
			{
				["Name"] = name,
				["DisplayName"] = name,
				["TwoLetterISOLanguageName"] = two,
				["ThreeLetterISOLanguageName"] = codes[0],
				["ThreeLetterISOLanguageNames"] = new JsonArray([.. codes.Select(x => (JsonNode)JsonValue.Create(x))]),
			});
		}

		return list.ToJsonString();
	}
}
