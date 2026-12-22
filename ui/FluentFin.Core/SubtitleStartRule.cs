using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>What the subtitle rule reads of one track: its index, its language in one form (<see cref="SubtitleStartRule.Code"/>), and its marks.</summary>
/// <param name="Forced">Only the lines in another language than the audio's, or only signs and songs: not the whole dialogue.</param>
/// <param name="Picture">Drawn subtitles (PGS, VobSub), not text: where the player cannot draw them itself the server burns them in, a restart.</param>
public readonly record struct SubtitleFacts(int Index, string Language, bool Forced, bool Default, bool Picture = false);

/// <summary>
/// Nixie 1.22: the one rule for which subtitle track goes with a profile's settings, as Settings &gt; Audio and subtitles says
/// each mode (<c>SettingsViewModel.SubtitleModes</c>, Jellyfin's rules for the same words). A start on Silo with this PC's
/// own settings uses it (<see cref="Services.SiloTrackChoice"/>, where it was written for 1.21), and so does the player's
/// subtitles key the first time it is pressed in a title (<see cref="TurnOn"/>), so a key press and a start agree.
/// </summary>
public static class SubtitleStartRule
{
	/// <summary>One form for "ja", "jpn", "fre" and "fra"; "" for none or one nobody can name.</summary>
	public static string Code(string? language) => string.IsNullOrWhiteSpace(language) ? "" : SiloProfileSettings.PickerCode(language.Trim());

	/// <summary>
	/// The tracks a start would show under <paramref name="mode"/>, the best first; empty for none. <paramref name="wanted"/>:
	/// the profile's subtitle language ("" for any); <paramref name="heard"/>: the language of the audio that plays.
	/// </summary>
	public static IReadOnlyList<SubtitleFacts> Candidates(UserConfiguration_SubtitleMode? mode, string wanted, string heard, IReadOnlyList<SubtitleFacts> all)
	{
		ArgumentNullException.ThrowIfNull(all);
		List<SubtitleFacts> mine = wanted.Length == 0 ? [.. all] : [.. all.Where(x => x.Language == wanted)];
		var forced = mine.Where(x => x.Forced).ToList();
		if (wanted.Length == 0 && forced.Any(x => x.Language == heard))
		{
			forced = [.. forced.Where(x => x.Language == heard)]; // no language chosen: the forced lines that go with the audio
		}

		var full = mine.Where(x => !x.Forced).OrderByDescending(x => x.Default).ToList();
		return mode switch
		{
			UserConfiguration_SubtitleMode.None => [],
			UserConfiguration_SubtitleMode.OnlyForced => forced,
			UserConfiguration_SubtitleMode.Always => [.. full, .. forced],
			UserConfiguration_SubtitleMode.Smart => wanted.Length > 0 && wanted != heard ? [.. full, .. forced] : forced,
			_ => [.. mine.Where(x => x.Default || x.Forced)],
		};
	}

	/// <summary>
	/// The track "subtitles on" means when the viewer asks for them in a title and nothing was showing before: the whole
	/// dialogue in the profile's language (the one marked default first), else that language's forced track; with no such
	/// track, or no language chosen, a whole track marked default, then a whole one in the audio's language, then the forced
	/// track a start would show (marked default, or in the audio's language); and only then the first whole track, else the
	/// first. Null when there is no track. Where that track is a picture one (PGS) and the same language has a text track of
	/// the same kind (whole or forced), the text track: on Silo a picture track is burnt in, which restarts the stream, and a
	/// key press should not (the review of 1.22). A start's own pick (<see cref="Candidates"/>) is as Jellyfin's, unchanged.
	/// </summary>
	public static int? TurnOn(string wanted, string heard, IReadOnlyList<SubtitleFacts> all)
	{
		ArgumentNullException.ThrowIfNull(all);
		if (Pick(wanted, heard, all) is not { } index)
		{
			return null;
		}

		var picked = all.First(x => x.Index == index);
		if (!picked.Picture)
		{
			return index;
		}

		var text = all.Where(x => !x.Picture && x.Language == picked.Language && x.Forced == picked.Forced).OrderByDescending(x => x.Default).ToList();
		return text.Count > 0 ? text[0].Index : index;
	}

	private static int? Pick(string wanted, string heard, IReadOnlyList<SubtitleFacts> all)
	{
		if (all.Count == 0)
		{
			return null;
		}

		// the profile's language, as the Always mode starts it
		if (wanted.Length > 0 && Candidates(UserConfiguration_SubtitleMode.Always, wanted, heard, all) is [var mine, ..])
		{
			return mine.Index;
		}

		// what the Default mode starts with: a track marked default or forced, the whole dialogue first
		var marked = Candidates(UserConfiguration_SubtitleMode.Default, "", heard, all);
		if (marked.Any(x => x is { Forced: false }))
		{
			return marked.First(x => !x.Forced).Index;
		}

		if (heard.Length > 0 && Candidates(UserConfiguration_SubtitleMode.Always, heard, heard, all) is [{ Forced: false } spoken, ..])
		{
			return spoken.Index;
		}

		// a forced track: the one marked default, else the audio's language's (never a third language's over a whole track)
		if (marked.Any(x => x.Default))
		{
			return marked.First(x => x.Default).Index;
		}

		if (heard.Length > 0 && all.Any(x => x.Forced && x.Language == heard))
		{
			return all.First(x => x.Forced && x.Language == heard).Index;
		}

		return (all.Any(x => !x.Forced) ? all.First(x => !x.Forced) : all[0]).Index;
	}

	/// <summary>
	/// Whether <paramref name="index"/> is a forced track with the whole dialogue to go to instead: that track, else null. The
	/// whole dialogue of the profile's language or of the forced track's own language only, never another language's (with
	/// English forced lines and a whole Spanish track, the subtitles key turned Spanish on: the review of 1.22). A forced
	/// track with no language tag goes only to a whole track with none, or to the profile's language.
	/// </summary>
	public static int? WholeInsteadOf(int index, string wanted, string heard, IReadOnlyList<SubtitleFacts> all)
	{
		ArgumentNullException.ThrowIfNull(all);
		if (all.FirstOrDefault(x => x.Index == index && x.Forced) is not { Forced: true } showing)
		{
			return null;
		}

		List<SubtitleFacts> whole = [.. all.Where(x => !x.Forced && (x.Language == showing.Language || (wanted.Length > 0 && x.Language == wanted)))];
		return TurnOn(wanted, heard, whole);
	}
}
