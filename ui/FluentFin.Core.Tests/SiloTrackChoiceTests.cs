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

	// 1.25.3: a commentary nobody picked. The tracks: a surround track and a stereo one, in English, and a German one
	private static int? Starts(string json, SiloProfileValues? here = null, int? audio = null)
	{
		var version = JsonDocument.Parse(json).RootElement;
		var tracks = SiloTrackMap.Of(version);
		var (a, _) = SiloTrackChoice.For(here is null ? null : SiloProfileSettings.Resolve(new SiloKeptSettings(here, null), SiloProfileValues.None), version, tracks, audio, null);
		return a is { } i ? tracks.AudioOrdinal(i) : null;
	}

	private static string File(int effective, string? surround, string? stereo) => $$"""
		{"file_id":"1","effective_audio_track_index":{{effective}},"audio_tracks":[
		{"title":"English Stereo","embedded_title":{{(stereo is null ? "null" : $"\"{stereo}\"")}},"language":"en","codec":"ac3","channels":2,"default":false},
		{"title":"English 5.1","embedded_title":{{(surround is null ? "null" : $"\"{surround}\"")}},"language":"en","codec":"dts","channels":6,"default":true},
		{"title":"German","language":"de","codec":"ac3","channels":2,"default":false}]}
		""";

	[Theory]
	[InlineData(null, "Commentary")]
	[InlineData("Commentary", null)] // swapped names
	public void ACommentary_DoesNotStartByItself(string? surround, string? stereo)
	{
		Assert.Equal(1, Starts(File(0, surround, stereo))); // Silo's own pick is the commentary
		Assert.Null(Starts(File(1, surround, stereo))); // it isn't: left to Silo, as before
		Assert.Null(Starts(File(2, surround, stereo)));
		Assert.Equal(1, Starts(File(2, surround, stereo), new SiloProfileValues("eng"))); // the commentary comes first in the file
		Assert.Equal(1, Starts(File(2, surround, stereo), new SiloProfileValues("")));
		Assert.Equal(1, Starts(File(0, surround, stereo), new SiloProfileValues("jpn")));
		Assert.Equal(0, Starts(File(1, surround, stereo), new SiloProfileValues("eng"), audio: 1)); // picked by a person
	}

	[Theory]
	[InlineData(null, "Commentary")]
	[InlineData("Commentary", null)]
	public void ThePage_StartsWhereThePlayDoes(string? surround, string? stereo)
	{
		var version = JsonDocument.Parse(File(0, surround, stereo)).RootElement;
		var ids = Directory.CreateTempSubdirectory("nixie-tracks-").FullName;
		var source = SiloCatalogMap.Version(version, new SiloCatalogContext(new SiloIds(ids, "tracks"), new SiloArtwork()))!;
		Directory.Delete(ids, recursive: true);
		Assert.Equal(SiloTrackMap.Of(version).AudioIndex(1), source.DefaultAudioStreamIndex);
		Assert.Equal(stereo ?? "English Stereo", source.MediaStreams!.First(x => x.Type == MediaStream_Type.Audio).Title);
	}

	[Fact]
	public void TheBackendsStreams_HaveSilosNameWhereTheFileHasNone_AndNoChannelsWhereNotKnown()
	{
		var version = JsonDocument.Parse(File(0, "", "Commentary").Replace("\"channels\":6", "\"channels\":0", StringComparison.Ordinal)).RootElement;
		var streams = new System.Text.Json.Nodes.JsonArray();
		SiloPlayPlans.AddAudio(streams, version, SiloTrackMap.Of(version));
		Assert.Equal(["Commentary", "English 5.1", "German"], streams.Select(x => (string?)x!["Title"]));
		Assert.Equal("English 5.1", (string?)streams[1]!["DisplayTitle"]);
		Assert.Equal([2L, null, 2L], streams.Select(x => (long?)x!["Channels"]));
	}

	[Fact]
	public void APickForThePlay_ComesFirst()
	{
		var es = Tracks.SubtitleIndexes[1];
		Assert.Equal((2, "es"), Pick(new SiloProfileValues("fre", "fre", UserConfiguration_SubtitleMode.Always), audio: Tracks.AudioIndex(2), subtitle: es));
		Assert.Equal((null, "off"), Pick(new SiloProfileValues(SubtitleLanguage: "fre", SubtitleMode: UserConfiguration_SubtitleMode.Always), subtitle: PlaybackSelection.NoSubtitles));
	}
}
