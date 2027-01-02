using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.21 (Silo, your way): the tracks a play starts with when this PC has its own languages or subtitles (Settings &gt; Audio and subtitles,
/// "Only on this PC"). Silo picks by the profile's settings, which don't know this PC's, so a start names the tracks itself. A pick made for the
/// play (or kept for the show) comes first, and with no choice of this PC's nothing is named: Silo chooses, as before. 1.25.3: but when the
/// track Silo would start is a commentary, which nobody picked, the normal audio is named (<see cref="AudioNames"/>).
/// </summary>
public static class SiloTrackChoice
{
	/// <summary>
	/// The Jellyfin indexes to start with (null: Silo chooses; <see cref="PlaybackSelection.NoSubtitles"/>: none) for <paramref name="version"/>,
	/// from what was asked (<paramref name="audio"/>, <paramref name="subtitle"/>).
	/// </summary>
	public static (int? Audio, int? Subtitle) For(SiloResolvedSettings? settings, JsonElement version, SiloTrackMap tracks, int? audio, int? subtitle)
	{
		ArgumentNullException.ThrowIfNull(tracks);
		var sounds = List(version, "audio_tracks");
		List<AudioFacts> facts = [.. sounds.Select(AudioFacts.FromSilo)];
		if (settings?.ThisPc is not { } here || here == SiloProfileValues.None)
		{
			return (audio ?? NotACommentary(version, sounds, facts, tracks), subtitle);
		}

		if (audio is null && here.AudioLanguage is { } language)
		{
			// no preference is the file's own default; a language the file lacks leaves the choice to Silo
			int? at = language.Length == 0 ? AudioNames.Instead(Math.Max(0, sounds.FindIndex(IsDefault)), facts) : AudioNames.InLanguage(language, facts);
			audio = at is { } found ? tracks.AudioIndex(found) : null;
		}

		audio ??= NotACommentary(version, sounds, facts, tracks);

		if (subtitle is null && (here.SubtitleMode is not null || here.SubtitleLanguage is not null))
		{
			subtitle = Subtitle(settings.Values, version, tracks, LanguageOf(version, sounds, tracks, audio));
		}

		return (audio, subtitle);
	}

	/// <summary>1.25.3: why a start names <paramref name="chosen"/>, for the log (<paramref name="asked"/>: what the player asked for).</summary>
	internal static string Why(SiloResolvedSettings? settings, int? asked, int? chosen) =>
		chosen is null ? "left to Silo"
		: asked is not null ? "picked or kept"
		: settings?.ThisPc?.AudioLanguage is not null ? "this PC's language"
		: "the normal audio: Silo's own pick is a commentary or a description";

	// Jellyfin's rules for the same words (SettingsViewModel.SubtitleModes says each to the user)
	private static int Subtitle(SiloProfileValues values, JsonElement version, SiloTrackMap tracks, string heard)
	{
		// Nixie 1.22: the rule itself is SubtitleStartRule's (the player's subtitles key reads it too); this hands it Silo's tracks
		List<SubtitleFacts> all = [.. List(version, "subtitle_tracks").Zip(tracks.SubtitleIndexes, (track, index) => new SubtitleFacts(index, Code(Text(track)), Is(track, "forced"), IsDefault(track)))];
		var picked = SubtitleStartRule.Candidates(values.SubtitleMode, Code(values.SubtitleLanguage), heard, all);
		return picked.Count > 0 ? picked[0].Index : PlaybackSelection.NoSubtitles;
	}

	// the language of the audio that will play: the one named, else the one Silo says is in force for the profile, else the file's first
	private static string LanguageOf(JsonElement version, List<JsonElement> sounds, SiloTrackMap tracks, int? audio)
	{
		var at = audio is { } named ? tracks.AudioOrdinal(named) : Effective(version);
		return at is { } i && i >= 0 && i < sounds.Count ? Code(Text(sounds[i])) : sounds.Count > 0 ? Code(Text(sounds[0])) : "";
	}

	// the track Silo starts for the profile when none is named
	private static int? Effective(JsonElement version) =>
		version.TryGetProperty("effective_audio_track_index", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n) ? n : null;

	// 1.25.3: the normal audio when Silo's own pick is a commentary; null while it isn't, which leaves it to Silo
	private static int? NotACommentary(JsonElement version, List<JsonElement> sounds, List<AudioFacts> facts, SiloTrackMap tracks)
	{
		var pick = Effective(version) is { } own && own >= 0 && own < facts.Count ? own : Math.Max(0, sounds.FindIndex(IsDefault));
		return AudioNames.Instead(pick, facts) is var normal && normal != pick ? tracks.AudioIndex(normal) : null;
	}

	private static List<JsonElement> List(JsonElement version, string name) =>
		version.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray()] : [];

	private static string? Text(JsonElement track) => SiloTrackMap.Text(track, "language");

	// one form for "ja", "jpn", "fre" and "fra"
	private static string Code(string? language) => SubtitleStartRule.Code(language);

	private static bool IsDefault(JsonElement track) => Is(track, "default");

	private static bool Is(JsonElement track, string name) => track.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
