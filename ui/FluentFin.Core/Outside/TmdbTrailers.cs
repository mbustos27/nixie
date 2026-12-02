using System.Globalization;
using System.Text.Json;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Outside;

// 1.10 trailer (B11, the owner's "Yes, add it" of 2026-11-29): when the server gives no trailer for a film or show, the Trailer
// button asks TMDb for one by the title's TMDb id. These are the pure parts: which titles can be asked, the requests, and which
// video of TMDb's answer plays. The requests themselves go through TmdbTrailerLookup, on a press only.

/// <summary>1.10: which of TMDb's two kinds a title is: a film (<c>/3/movie</c>) or a show (<c>/3/tv</c>).</summary>
public enum TmdbMedia
{
	Movie,
	Tv,
}

/// <summary>1.10: a title TMDb can be asked about: its kind and its TMDb id.</summary>
public sealed record TmdbTitle(TmdbMedia Media, long Id)
{
	/// <summary>"movie/603", "tv/6357": the title's part of the request's path, and of the lookup's cache key.</summary>
	public string Path => (Media == TmdbMedia.Movie ? "movie/" : "tv/") + Id.ToString(CultureInfo.InvariantCulture);

	/// <summary>Narrator's and the log's word for it: "film" or "show" (never the id).</summary>
	public string Noun => Media == TmdbMedia.Movie ? "film" : "show";
}

/// <summary>
/// 1.10: the language trailers are looked for in: TMDb's <c>iso_639_1</c> code ("de", "pt", "no") and, when the app's culture
/// names one, its region ("BR" of pt-BR: a Brazilian trailer before a Portuguese one).
/// </summary>
public sealed record TmdbLanguage(string Code, string? Region = null)
{
	public static TmdbLanguage English { get; } = new("en");

	/// <summary>"pt-BR", "de", "en": the cache key's part (the region matters to the pick).</summary>
	public override string ToString() => Region is null ? Code : $"{Code}-{Region}";
}

/// <summary>1.10: the video of TMDb's answer that plays: its YouTube id, TMDb's name for it, its type and language.</summary>
public sealed record TmdbVideo(string VideoId, string Name, string Type, string Language, bool Official, string Region = "");

/// <summary>1.10: TMDb's answer about one title: its original language (when TMDb gives it) and its YouTube videos.</summary>
public sealed record TmdbVideos(string? OriginalLanguage, IReadOnlyList<TmdbVideo> Videos);

/// <summary>
/// 1.10 trailer (B11): the rules of Nixie's own trailer lookup on TMDb's API. Only films and shows with a TMDb id are asked
/// (an episode's or a season's id is not a show's). One request reads the title (for its original language) with its videos
/// in the app's language, English and no language (<see cref="DetailsPathAndQuery"/>); a second, only when nothing there
/// fits and the title's original language is another, reads its videos in that one (<see cref="VideosPathAndQuery"/>). The
/// videos are read on this PC: YouTube only, a Trailer or else a Teaser, official first; the app's language (its region first),
/// then English, then the title's original language, then a video with no language; TMDb's own order (newest first) breaks
/// ties, as the server's first remote trailer comes from it.
/// </summary>
public static class TmdbTrailers
{
	/// <summary>The types that count as a trailer, in the order they are taken.</summary>
	public static IReadOnlyList<string> Types { get; } = ["Trailer", "Teaser"];

	/// <summary>The one site whose videos Nixie plays (its theatre is YouTube's privacy-enhanced embed).</summary>
	public const string Site = "YouTube";

	/// <summary>TMDb's word for "no language" in <c>include_video_language</c>.</summary>
	public const string NoLanguage = "null";

	/// <summary>TMDb's <c>status_code</c> for "The resource you requested could not be found": the title isn't on TMDb.</summary>
	public const int NotFoundCode = 34;

	/// <summary>The most characters of a TMDb id read (a real one has up to 7; anything longer isn't one).</summary>
	private const int MostIdDigits = 10;

	/// <summary>
	/// The title TMDb can be asked about for <paramref name="dto"/>: a film or a show with a TMDb id (<c>ProviderIds.Tmdb</c>,
	/// any case) of digits only; null for anything else (an episode, a season, a collection, no id, a malformed one).
	/// </summary>
	public static TmdbTitle? TitleOf(BaseItemDto? dto)
	{
		var media = dto?.Type switch
		{
			BaseItemDto_Type.Movie => TmdbMedia.Movie,
			BaseItemDto_Type.Series => TmdbMedia.Tv,
			_ => (TmdbMedia?)null,
		};
		var id = media is null ? null : IndexEntry.ProviderId(dto, "Tmdb");
		return media is { } kind && id is { Length: > 0 and <= MostIdDigits } && id.All(char.IsAsciiDigit)
			&& long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
			? new TmdbTitle(kind, number)
			: null;
	}

	/// <summary>
	/// The app's language as TMDb names it: Windows' display language, which Nixie runs under (it has no language setting of its
	/// own). Its region when the culture names one ("pt-BR" stays pt-BR); Norwegian Bokmal and Nynorsk ("nb", "nn") are TMDb's
	/// "no"; English for the invariant culture or anything that isn't a two-letter language.
	/// </summary>
	public static TmdbLanguage Language(CultureInfo? culture)
	{
		var two = culture?.TwoLetterISOLanguageName?.ToLowerInvariant();
		if (two is not { Length: 2 } || !two.All(char.IsAsciiLetterLower) || two == "iv")
		{
			return TmdbLanguage.English;
		}

		var code = two is "nb" or "nn" ? "no" : two;
		string? region = null;
		if (culture is { Name.Length: > 0 } && !culture.IsNeutralCulture)
		{
			try
			{
				var name = new RegionInfo(culture.Name).TwoLetterISORegionName;
				region = name.Length == 2 && name.All(char.IsAsciiLetterUpper) ? name : null;
			}
			catch (ArgumentException)
			{
				region = null;
			}
		}

		return new TmdbLanguage(code, region);
	}

	/// <summary>The languages the first request asks for: the app's, then English ("en" once when it is English), then none.</summary>
	public static IReadOnlyList<string> FirstLanguages(TmdbLanguage language) =>
		language.Code == "en" ? ["en", NoLanguage] : [language.Code, "en", NoLanguage];

	/// <summary>
	/// The first request: the title with its videos appended, in <see cref="FirstLanguages"/>:
	/// "/3/movie/603?append_to_response=videos&amp;include_video_language=de,en,null". Nothing else goes in it: no key (the token
	/// is only ever the Authorization header), nothing about the user.
	/// </summary>
	public static string DetailsPathAndQuery(TmdbTitle title, TmdbLanguage language) =>
		$"/3/{title.Path}?append_to_response=videos&include_video_language={string.Join(',', FirstLanguages(language))}";

	/// <summary>The second request, only for the title's original language: "/3/movie/129/videos?include_video_language=ja".</summary>
	public static string VideosPathAndQuery(TmdbTitle title, string originalLanguage) =>
		$"/3/{title.Path}/videos?include_video_language={originalLanguage}";

	/// <summary>
	/// Whether the second request is worth sending: nothing fit in the first, and TMDb named an original language (two letters)
	/// that is neither the app's nor English.
	/// </summary>
	public static string? OriginalToAsk(TmdbVideos first, TmdbLanguage language) =>
		first.OriginalLanguage is { Length: 2 } original && original.All(char.IsAsciiLetterLower) && original != language.Code && original != "en"
			? original
			: null;

	/// <summary>
	/// The video to play among <paramref name="videos"/> in <paramref name="language"/> (or <see cref="NoLanguage"/>): a
	/// Trailer, else a Teaser; the region's first when one is given, then official first, each in TMDb's order. Null when none.
	/// </summary>
	public static TmdbVideo? PickIn(IEnumerable<TmdbVideo> videos, string language, string? region = null)
	{
		var all = videos.ToList();
		foreach (var type in Types)
		{
			var fitting = all.Where(v => InLanguage(v, language) && string.Equals(v.Type, type, StringComparison.OrdinalIgnoreCase))
				.OrderByDescending(v => region is not null && string.Equals(v.Region, region, StringComparison.OrdinalIgnoreCase))
				.ThenByDescending(v => v.Official)
				.ToList(); // OrderBy is stable: TMDb's order within each
			if (fitting.FirstOrDefault() is { } video)
			{
				return video;
			}
		}

		return null;
	}

	/// <summary>The first answer's pick: the app's language (its region first), then English. Null when neither has one.</summary>
	public static TmdbVideo? PickFirst(TmdbVideos first, TmdbLanguage language) =>
		PickIn(first.Videos, language.Code, language.Region) ?? (language.Code == "en" ? null : PickIn(first.Videos, "en"));

	/// <summary>A video with no language (TMDb's null or "xx"): the last fallback.</summary>
	public static TmdbVideo? PickNoLanguage(TmdbVideos first) => PickIn(first.Videos, NoLanguage);

	private static bool InLanguage(TmdbVideo video, string language) =>
		language == NoLanguage
			? video.Language is "" or "xx" or "null"
			: string.Equals(video.Language, language, StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// TMDb's answer read: the details' <c>original_language</c> and <c>videos.results</c> (the first request), or a
	/// <c>/videos</c> answer's <c>results</c> (the second). YouTube videos with a valid id only, in TMDb's order.
	/// </summary>
	/// <exception cref="ListUnreadable">The answer has no list of videos.</exception>
	public static TmdbVideos Read(string json)
	{
		JsonDocument document;
		try
		{
			document = JsonDocument.Parse(json);
		}
		catch (JsonException)
		{
			throw new ListUnreadable("TMDb answered something that isn't a list of videos.");
		}

		using (document)
		{
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				throw new ListUnreadable("TMDb answered something that isn't a list of videos.");
			}

			var list = root.TryGetProperty("videos", out var appended) && appended.ValueKind == JsonValueKind.Object ? appended : root;
			if (!list.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
			{
				throw new ListUnreadable("TMDb answered something that isn't a list of videos.");
			}

			var videos = new List<TmdbVideo>();
			foreach (var result in results.EnumerateArray())
			{
				if (result.ValueKind != JsonValueKind.Object
					|| !string.Equals(Text(result, "site"), Site, StringComparison.OrdinalIgnoreCase)
					|| Text(result, "key") is not { } key || !Trailers.IsVideoId(key))
				{
					continue;
				}

				var official = result.TryGetProperty("official", out var o) && o.ValueKind == JsonValueKind.True;
				videos.Add(new TmdbVideo(key, Text(result, "name") ?? "", Text(result, "type") ?? "", Text(result, "iso_639_1") ?? "", official,
					Text(result, "iso_3166_1") ?? ""));
			}

			return new TmdbVideos(Text(root, "original_language")?.ToLowerInvariant(), videos);
		}
	}

	/// <summary>
	/// Whether a refusal is TMDb saying it doesn't have the title: a 404 whose body is TMDb's own, with <c>status_code</c> 34.
	/// Any other 404 (a proxy's page, a changed route) is a failure, never "no trailer".
	/// </summary>
	public static bool SaysNotFound(OutsideResult answer)
	{
		if (answer is not { Outcome: OutsideOutcome.Refused, Status: 404, Body: { Length: > 0 } body })
		{
			return false;
		}

		try
		{
			using var document = JsonDocument.Parse(body);
			return document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty("status_code", out var code) && code.ValueKind == JsonValueKind.Number
				&& code.TryGetInt32(out var value) && value == NotFoundCode;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>A language's English name for Nixie's words ("German", "Japanese"); the code itself when .NET doesn't know it.</summary>
	public static string LanguageName(string code)
	{
		try
		{
			var culture = CultureInfo.GetCultureInfo(code == "no" ? "nb" : code);
			return culture.EnglishName.StartsWith("Unknown", StringComparison.Ordinal) ? code : culture.EnglishName.Split(" (")[0];
		}
		catch (CultureNotFoundException)
		{
			return code;
		}
	}

	private static string? Text(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
