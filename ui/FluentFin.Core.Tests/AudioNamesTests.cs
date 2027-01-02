using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.25.3: the same cases as the backend's <c>test_audio_names.py</c> and Nixie for Android TV's <c>AudioNamesTest</c>.</summary>
public sealed class AudioNamesTests
{
	private const string C = "Commentary";

	private static AudioFacts Sound(string? name, int? channels, bool isDefault = false, string? language = "eng") => new(language, name, channels, isDefault);

	private static void Starts(int wanted, params AudioFacts[] file) => Assert.Equal(wanted, AudioNames.Instead(Math.Max(0, Array.FindIndex(file, t => t.Default)), file));

	[Fact]
	public void TheMainTrackStarts_WhateverTheFlags()
	{
		Starts(0, Sound(null, 6, true), Sound(C, 2));
		Starts(0, Sound("Surround", 6), Sound(C, 2, true));
		Starts(1, Sound(C, 2, true), Sound(null, 6));
		Starts(0, Sound(null, 2), Sound(C, 2, true));
		Starts(1, Sound(C, 2, true), Sound(null, 1));
	}

	[Fact]
	public void SwappedNames_TheSurroundIsTheNormalAudio()
	{
		foreach (var isDefault in new[] { true, false })
		{
			AudioFacts big = Sound(C, 6, isDefault), small = Sound(null, 2);
			Assert.Equal(0, AudioNames.Instead(0, [big, small]));
			Assert.Equal(0, AudioNames.Instead(1, [big, small]));
			Assert.Equal(1, AudioNames.Instead(0, [small, big]));
		}

		Assert.Equal(0, AudioNames.Instead(1, [Sound(C, 6, true), Sound("English Stereo", 2)]));
		Assert.Equal(0, AudioNames.InLanguage("en", [Sound(C, 6, true), Sound(null, 2)]));
	}

	[Fact]
	public void BothStereo_TheDefaultThatComesFirst_BesideANamelessOne()
	{
		Starts(0, Sound(C, 2, true), Sound(null, 2));
		Starts(1, Sound(C, 2, true), Sound("Original mix", 2));
		Starts(1, Sound(C, 2, true), Sound(null, 2, true));
	}

	[Fact]
	public void EveryTrackNamedCommentary_AndThreeOfThem()
	{
		Starts(0, Sound(C, 6, true), Sound(C, 2));
		Starts(1, Sound(C, 2), Sound("Commentary 2", 2, true));
		Starts(0, Sound(C, 6, true));
		AudioFacts[] three = [Sound("Commentary 1", 2), Sound("Commentary 2", 2, true), Sound("Commentary 3", 2)];
		Starts(0, [Sound(null, 6), .. three]);
		Starts(3, [.. three, Sound(null, 6)]);
	}

	[Fact]
	public void EachLanguageOnItsOwn()
	{
		var german = Sound(null, 6, true, "ger");
		Starts(0, german, Sound(C, 6), Sound(null, 2));
		Assert.Equal(1, AudioNames.Instead(2, [german, Sound(C, 6), Sound(null, 2)]));
		Assert.Equal(1, AudioNames.Instead(2, [german, Sound(null, 2, true), Sound(C, 6)]));
		Starts(0, Sound(C, 6, true), Sound(null, 2, language: null));
		Assert.Null(AudioNames.InLanguage("eng", [german, Sound(C, 2)]));
	}

	[Fact]
	public void AnAudioDescription_IsNoMainTrack_AndUnknownChannelsLeaveTheName()
	{
		Starts(1, Sound("Audio Description", 6, true), Sound(null, 2));
		Starts(0, Sound(C, 6, true), Sound("Audio Description", 6), Sound(null, 2));
		Starts(1, Sound(C, null, true), Sound(null, null));
	}

	[Theory]
	[InlineData("Original 1977 mix", 1)]
	[InlineData("Track 2", 1)]
	[InlineData("Take 5.1", 1)]
	[InlineData("DTS 5.1 @ 768 kbps", 0)]
	[InlineData("AC3 2.0", 0)]
	[InlineData("English (Stereo) 48 kHz", 0)]
	[InlineData("E-AC-3 6ch", 0)]
	[InlineData("DDP5.1", 0)]
	[InlineData("2.0", 0)]
	public void ANumberInAName_IsNoFormat(string name, int wanted) => Starts(wanted, Sound(C, 2, true), Sound(name, 2));

	[Fact]
	public void TheWords()
	{
		Assert.All(["Director's Commentary", "AUDIOKOMMENTAR", "Comentário", "Комментарий", "English_Commentary"], x => Assert.True(AudioNames.SaysCommentary(x), x));
		Assert.All([null, "", "Commentaryless", "Main"], x => Assert.False(AudioNames.SaysCommentary(x), x));
		Assert.All(["audio-description", "Hörfilm", "German AD"], x => Assert.True(AudioNames.SaysDescription(x), x));
		Assert.False(AudioNames.SaysDescription("Advanced"));
	}

	[Fact]
	public void TheServersPick_ComesBeforeTheFilesDefault()
	{
		MediaStream[] file =
		[
			new() { Index = 1, Language = "eng", Channels = 6, IsDefault = true },
			new() { Index = 2, Language = "jpn", Channels = 2 },
			new() { Index = 3, Language = "eng", Channels = 2, Title = C },
		];
		Assert.Equal(1, AudioNames.Start(file)?.Index);
		Assert.Equal(2, AudioNames.Start(file, 2)?.Index);
		Assert.Equal(1, AudioNames.Start(file, 3)?.Index);
		Assert.Null(AudioNames.Start([]));
	}
}
