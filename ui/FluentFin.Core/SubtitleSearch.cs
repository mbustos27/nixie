using System.Globalization;
using System.Text.RegularExpressions;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>What the viewer wants, and what is known of the file being played.</summary>
/// <param name="ReleaseName">The file's name, for matching a release; null when the server doesn't tell (Silo's paths are stand-ins).</param>
public sealed record SubtitleWish(string? ReleaseName = null, double? FrameRate = null, bool HearingImpaired = false, bool Forced = false);

/// <param name="Available">False: this server or this user can't search, so nothing was asked and "none found" would be wrong.</param>
public sealed record SubtitleSearchResult(bool Available, IReadOnlyList<RemoteSubtitleInfo> Subtitles);

/// <summary>
/// Nixie 1.16.x (Silo, "subtitle tools"): a subtitle search for the viewer, best match first, over the client's existing
/// <see cref="IJellyfinClient.SearchSubtitles"/>. On a Silo sign-in that call is a stub that always answers with nothing (Silo's own search
/// isn't in docs/SILO-NATIVE.md), so the search says it is not available there. A failed Jellyfin search can't be told from an empty one:
/// the client answers both with an empty list.
/// </summary>
public static partial class SubtitleSearch
{
	/// <summary>Whether this server and user can search: Jellyfin, for a user it lets manage subtitles.</summary>
	public static bool IsAvailable(ServerSessionKind kind, UserPolicy? policy) =>
		kind != ServerSessionKind.Silo && policy?.EnableSubtitleManagement == true;

	public static async Task<SubtitleSearchResult> SearchAsync(IJellyfinClient client, ServerSessionKind kind, UserPolicy? policy, BaseItemDto item, CultureInfo language, SubtitleWish wish)
	{
		ArgumentNullException.ThrowIfNull(client);
		return IsAvailable(kind, policy)
			? new SubtitleSearchResult(true, Rank(await client.SearchSubtitles(item, language), wish))
			: new SubtitleSearchResult(false, []);
	}

	/// <summary>
	/// 1.21: the language to look for: the profile's preferred subtitle language, else the showing track's, else this PC's. The first that
	/// names a language (two or three letters, or a culture's name).
	/// </summary>
	public static CultureInfo LanguageFor(string? preferred, string? showing, CultureInfo own) =>
		LanguageOf(preferred) ?? LanguageOf(showing) ?? LanguageOf(own.TwoLetterISOLanguageName) ?? CultureInfo.GetCultureInfo("en");

	private static CultureInfo? LanguageOf(string? code)
	{
		if (string.IsNullOrWhiteSpace(code))
		{
			return null;
		}

		code = code.Trim();
		return s_languages.Value.FirstOrDefault(c => code.Equals(c.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)
			|| code.Equals(c.ThreeLetterISOLanguageName, StringComparison.OrdinalIgnoreCase) || code.Equals(c.Name, StringComparison.OrdinalIgnoreCase)
			|| Bibliographic.TryGetValue(code, out var other) && other == c.ThreeLetterISOLanguageName);
	}

	// the plain languages first ("English" before "English (United States)")
	private static readonly Lazy<CultureInfo[]> s_languages = new(() =>
		[.. CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => c.Name.Length > 0).OrderBy(c => c.Name.Length)]);

	// ISO 639-2's older codes, as files and servers write them ("fre"), to the ones .NET knows ("fra")
	private static readonly Dictionary<string, string> Bibliographic = new(StringComparer.OrdinalIgnoreCase)
	{
		["alb"] = "sqi", ["arm"] = "hye", ["baq"] = "eus", ["bur"] = "mya", ["chi"] = "zho", ["cze"] = "ces", ["dut"] = "nld", ["fre"] = "fra",
		["geo"] = "kat", ["ger"] = "deu", ["gre"] = "ell", ["ice"] = "isl", ["mac"] = "mkd", ["may"] = "msa", ["per"] = "fas", ["rum"] = "ron",
		["slo"] = "slk", ["tib"] = "bod", ["wel"] = "cym",
	};

	/// <summary>
	/// Best first: made for this very file (its hash), the asked-for kind (forced, hearing impaired), written by people rather than
	/// machines, the most words of the release's name in common, the same frame rate, then the most downloaded. One that has no id (it
	/// can't be downloaded) or was already listed is left out.
	/// </summary>
	public static IReadOnlyList<RemoteSubtitleInfo> Rank(IEnumerable<RemoteSubtitleInfo> found, SubtitleWish wish)
	{
		ArgumentNullException.ThrowIfNull(found);
		ArgumentNullException.ThrowIfNull(wish);
		var release = Words(wish.ReleaseName);
		return
		[
			.. found
				.Where(s => !string.IsNullOrEmpty(s.Id))
				.DistinctBy(s => s.Id, StringComparer.Ordinal)
				.OrderByDescending(s => s.IsHashMatch == true)
				.ThenByDescending(s => (s.Forced == true) == wish.Forced)
				.ThenByDescending(s => (s.HearingImpaired == true) == wish.HearingImpaired)
				.ThenBy(s => s.MachineTranslated == true || s.AiTranslated == true)
				.ThenByDescending(s => Words(s.Name).Count(release.Contains))
				.ThenByDescending(s => wish.FrameRate is { } rate && s.FrameRate is { } its && Math.Abs(its - rate) < 0.01)
				.ThenByDescending(s => s.DownloadCount ?? 0),
		];
	}

	private static HashSet<string> Words(string? name) =>
		[.. Word().Matches(name ?? "").Select(m => m.Value.ToLowerInvariant())];

	[GeneratedRegex(@"[\p{L}\p{N}]+")]
	private static partial Regex Word();
}
