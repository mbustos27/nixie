using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (Silo, your way): this PC's own languages and subtitles choose a Silo play's tracks; without them Silo does.</summary>
public sealed class SiloTrackChoiceTests
{
	// audio: en (default), fr, en; subtitles: en, es, en, fr (external), by the shared fake's watch answer
	private static readonly JsonElement Version = JsonDocument.Parse(SiloPlaybackFake.Watch().ToJsonString()).RootElement.GetProperty("versions")[0];
	private static readonly SiloTrackMap Tracks = SiloTrackMap.Of(Version);

	private static (int? Audio, string? Subtitle) Pick(SiloProfileValues here, SiloProfileValues? silo = null, int? audio = null, int? subtitle = null)
	{
		var (a, s) = SiloTrackChoice.For(SiloProfileSettings.Resolve(new SiloKeptSettings(here, null), silo ?? SiloProfileValues.None), Version, Tracks, audio, subtitle);
		return (a is { } i ? Tracks.AudioOrdinal(i) : null, s switch
		{
			null => null,
			PlaybackSelection.NoSubtitles => "off",
			{ } index => Version.GetProperty("subtitle_tracks")[Tracks.SubtitleIndexes.ToList().IndexOf(index)].GetProperty("language").GetString(),
		});
	}

	[Fact]
	public void WithNoChoiceOfThisPcs_SiloChooses()
	{
		Assert.Equal((null, null), Pick(SiloProfileValues.None, new SiloProfileValues("fre", "spa", UserConfiguration_SubtitleMode.Always)));
		Assert.Equal((null, null), Pick(new SiloProfileValues(NextEpisode: false)));
		Assert.Equal((null, null), SiloTrackChoice.For(null, Version, Tracks, null, null));
	}

	[Theory]
	[InlineData("fre", 1)]
	[InlineData("eng", 0)]
	[InlineData("", 0)] // any language: the file's default
	[InlineData("jpn", null)] // not in the file: Silo's own choice
	public void TheAudio_IsThisPcsLanguage(string language, int? ordinal) => Assert.Equal((ordinal, null), Pick(new SiloProfileValues(language)));

	[Theory]
	[InlineData(UserConfiguration_SubtitleMode.None, "spa", "off")]
	[InlineData(UserConfiguration_SubtitleMode.Always, "spa", "es")]
	[InlineData(UserConfiguration_SubtitleMode.Always, "fre", "fr")]
	[InlineData(UserConfiguration_SubtitleMode.Always, "jpn", "off")]
	[InlineData(UserConfiguration_SubtitleMode.Smart, "spa", "es")] // the audio is English
	[InlineData(UserConfiguration_SubtitleMode.Smart, "eng", "off")]
	[InlineData(UserConfiguration_SubtitleMode.OnlyForced, "spa", "off")] // none is forced
	public void TheSubtitles_FollowThisPcsModeAndLanguage(UserConfiguration_SubtitleMode mode, string language, string expected) =>
		Assert.Equal((null, expected), Pick(new SiloProfileValues(SubtitleLanguage: language, SubtitleMode: mode)));

	[Fact]
	public void ThisPcsMode_GoesWithTheProfilesLanguage_AndTheAudioItPicked()
	{
		var silo = new SiloProfileValues("eng", "fre", UserConfiguration_SubtitleMode.None);
		Assert.Equal((null, "fr"), Pick(new SiloProfileValues(SubtitleMode: UserConfiguration_SubtitleMode.Smart), silo));
		Assert.Equal((1, "off"), Pick(new SiloProfileValues("fre", SubtitleMode: UserConfiguration_SubtitleMode.Smart), silo)); // French audio: no French subtitles
	}

	[Fact]
	public void APickForThePlay_ComesFirst()
	{
		var es = Tracks.SubtitleIndexes[1];
		Assert.Equal((2, "es"), Pick(new SiloProfileValues("fre", "fre", UserConfiguration_SubtitleMode.Always), audio: Tracks.AudioIndex(2), subtitle: es));
		Assert.Equal((null, "off"), Pick(new SiloProfileValues(SubtitleLanguage: "fre", SubtitleMode: UserConfiguration_SubtitleMode.Always), subtitle: PlaybackSelection.NoSubtitles));
	}
}
