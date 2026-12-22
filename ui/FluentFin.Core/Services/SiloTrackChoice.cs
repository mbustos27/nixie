using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.21 (Silo, your way): the tracks a play starts with when this PC has its own languages or subtitles (Settings &gt; Audio and subtitles,
/// "Only on this PC"). Silo picks by the profile's settings, which don't know this PC's, so a start names the tracks itself. A pick made for the
/// play (or kept for the show) comes first, and with no choice of this PC's nothing is named: Silo chooses, as before.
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
		if (settings?.ThisPc is not { } here || here == SiloProfileValues.None)
		{
			return (audio, subtitle);
		}

		var sounds = List(version, "audio_tracks");
		if (audio is null && here.AudioLanguage is { } language)
		{
			// no preference is the file's own default; a language the file lacks leaves the choice to Silo
			var at = language.Length == 0 ? Math.Max(0, sounds.FindIndex(IsDefault)) : sounds.FindIndex(t => Speaks(t, language));
			audio = at >= 0 ? tracks.AudioIndex(at) : null;
		}

		if (subtitle is null && (here.SubtitleMode is not null || here.SubtitleLanguage is not null))
		{
			subtitle = Subtitle(settings.Values, version, tracks, LanguageOf(version, sounds, tracks, audio));
		}

		return (audio, subtitle);
	}

	// Jellyfin's rules for the same words (SettingsViewModel.SubtitleModes says each to the user)
	private static int Subtitle(SiloProfileValues values, JsonElement version, SiloTrackMap tracks, string heard)
	{
		var wanted = Code(values.SubtitleLanguage);
		var all = List(version, "subtitle_tracks").Zip(tracks.SubtitleIndexes, (Track, Index) => (Track, Index)).ToList();
		var mine = wanted.Length == 0 ? all : [.. all.Where(x => Code(Text(x.Track)) == wanted)];
		var forced = mine.Where(x => Is(x.Track, "forced")).ToList();
		if (wanted.Length == 0 && forced.Any(x => Code(Text(x.Track)) == heard))
		{
			forced = [.. forced.Where(x => Code(Text(x.Track)) == heard)]; // no language chosen: the forced lines that go with the audio
		}

		var full = mine.Where(x => !Is(x.Track, "forced")).OrderByDescending(x => IsDefault(x.Track)).ToList();
		var picked = values.SubtitleMode switch
		{
			UserConfiguration_SubtitleMode.None => [],
			UserConfiguration_SubtitleMode.OnlyForced => forced,
			UserConfiguration_SubtitleMode.Always => [.. full, .. forced],
			UserConfiguration_SubtitleMode.Smart => wanted.Length > 0 && wanted != heard ? [.. full, .. forced] : forced,
			_ => mine.Where(x => IsDefault(x.Track) || Is(x.Track, "forced")).ToList(),
		};
		return picked.Count > 0 ? picked[0].Index : PlaybackSelection.NoSubtitles;
	}

	// the language of the audio that will play: the one named, else the one Silo says is in force for the profile, else the file's first
	private static string LanguageOf(JsonElement version, List<JsonElement> sounds, SiloTrackMap tracks, int? audio)
	{
		var at = audio is { } named ? tracks.AudioOrdinal(named)
			: version.TryGetProperty("effective_audio_track_index", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n) ? n : null;
		return at is { } i && i >= 0 && i < sounds.Count ? Code(Text(sounds[i])) : sounds.Count > 0 ? Code(Text(sounds[0])) : "";
	}

	private static List<JsonElement> List(JsonElement version, string name) =>
		version.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray()] : [];

	private static bool Speaks(JsonElement track, string language) => Code(Text(track)) is { Length: > 0 } code && code == Code(language);

	private static string? Text(JsonElement track) => SiloTrackMap.Text(track, "language");

	// one form for "ja", "jpn", "fre" and "fra"
	private static string Code(string? language) => string.IsNullOrWhiteSpace(language) ? "" : SiloProfileSettings.PickerCode(language.Trim());

	private static bool IsDefault(JsonElement track) => Is(track, "default");

	private static bool Is(JsonElement track, string name) => track.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
