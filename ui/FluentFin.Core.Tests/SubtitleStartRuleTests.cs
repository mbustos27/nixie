using FluentFin.Core;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22: which track "subtitles on" means when nothing showed before (the player's C key), over made-up track lists.
/// A track is "eng", with ":f" for forced (or signs and songs) and ":d" for marked default; the answer is its place in the list.
/// </summary>
public sealed class SubtitleStartRuleTests
{
	private static IReadOnlyList<SubtitleFacts> List(string tracks) =>
		[.. tracks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select((text, i) =>
		{
			var parts = text.Split(':');
			var marks = parts.Length > 1 ? parts[1] : "";
			return new SubtitleFacts(10 + i, SubtitleStartRule.Code(parts[0]), marks.Contains('f'), marks.Contains('d'), marks.Contains('p'));
		})];

	// ":p" is a picture track (PGS). The review of 1.22 (Minor 1): the key picked the default PGS over the same language's text
	[Theory]
	[InlineData("eng", "eng", "eng:dp, eng", 1)] // the review's case
	[InlineData("eng", "eng", "eng:p, spa, eng", 2)]
	[InlineData("", "eng", "spa, eng:dp, eng", 2)] // no language chosen: the marked default's language, its text
	[InlineData("eng", "eng", "eng:p, eng, eng:d", 2)] // two text tracks: the one marked default
	[InlineData("eng", "eng", "eng:p, spa", 0)] // no text in the language: the picture track, never another language
	[InlineData("eng", "eng", "eng:p, eng:f", 0)] // nor the forced lines in place of the whole dialogue
	[InlineData("eng", "jpn", "eng:fp, eng:f", 1)] // forced lines: text over pictures too
	[InlineData("eng", "eng", "eng:p, eng:p", 0)]
	[InlineData("eng", "eng", "eng, eng:dp", 0)]
	public void TurnOn_PrefersTextOverPictures_WithinTheSameLanguage(string wanted, string heard, string tracks, int expected)
	{
		var all = List(tracks);
		Assert.Equal(all[expected].Index, SubtitleStartRule.TurnOn(SubtitleStartRule.Code(wanted), SubtitleStartRule.Code(heard), all));
	}

	[Fact]
	public void Candidates_KeepJellyfinsOrder_PictureOrNot()
	{
		var all = List("eng:dp, eng");
		Assert.Equal(10, SubtitleStartRule.Candidates(UserConfiguration_SubtitleMode.Always, "eng", "eng", all)[0].Index);
	}

	[Fact]
	public void WholeInsteadOf_PrefersTextToo()
	{
		var all = List("eng:f, eng:dp, eng");
		Assert.Equal(12, SubtitleStartRule.WholeInsteadOf(10, "eng", "eng", all));
	}

	[Theory]
	// the review's case: the profile's language, wherever it is in the file
	[InlineData("eng", "eng", "ara, bul, cze, eng", 3)]
	[InlineData("eng", "jpn", "ara, bul, cze, eng", 3)]
	// two tracks of the language: the whole dialogue over the forced one, whichever comes first
	[InlineData("eng", "jpn", "eng:f, eng", 1)]
	[InlineData("eng", "jpn", "eng, eng:f", 0)]
	[InlineData("eng", "jpn", "eng:fd, eng", 1)] // signs and songs marked default, as fansubs do
	// two whole tracks of the language: the one marked default
	[InlineData("eng", "eng", "eng, eng:d", 1)]
	[InlineData("eng", "eng", "eng, eng", 0)]
	// only a forced track in the language: it, over another language's whole dialogue
	[InlineData("eng", "eng", "fre, eng:f", 1)]
	// the language in its other forms
	[InlineData("fre", "eng", "eng, fr", 1)]
	[InlineData("en", "jpn", "spa, eng", 1)]
	// the language is not in the file: a whole track marked default
	[InlineData("jpn", "eng", "ara, fre:d", 1)]
	// then a whole track in the audio's language
	[InlineData("jpn", "eng", "ara, eng", 1)]
	// then the forced track a start would show: marked default, or in the audio's language
	[InlineData("", "eng", "ara, eng:f", 1)]
	[InlineData("", "", "ara, eng:fd", 1)]
	// never a third language's forced track over a whole one
	[InlineData("", "jpn", "eng, fre:f", 0)]
	[InlineData("", "jpn", "fre:f, eng", 1)]
	// no language chosen and nothing marked: the first whole track, else the first
	[InlineData("", "", "ara, bul", 0)]
	[InlineData("", "", "ara:f, bul:f", 0)]
	[InlineData("jpn", "kor", "ara:f, bul", 1)]
	public void TurnOn_IsTheTrackAStartWouldPick(string wanted, string heard, string tracks, int expected)
	{
		var all = List(tracks);
		Assert.Equal(all[expected].Index, SubtitleStartRule.TurnOn(SubtitleStartRule.Code(wanted), SubtitleStartRule.Code(heard), all));
	}

	[Fact]
	public void TurnOn_WithNoTracks_IsNothing() => Assert.Null(SubtitleStartRule.TurnOn("eng", "eng", []));

	[Theory]
	[InlineData("eng", "eng:f, fre, eng", 0, 2)] // the forced track shows: the whole dialogue in the profile's language
	[InlineData("eng", "eng:f", 0, null)] // nothing whole: there is nothing to go to
	[InlineData("eng", "eng:f, eng", 1, null)] // a whole track shows: nothing instead of it
	[InlineData("eng", "eng:f, eng", 99, null)] // a track that is not there
	// the review's Major: never another language's whole dialogue in place of the forced lines
	[InlineData("eng", "eng:f, spa", 0, null)]
	[InlineData("eng", "eng:f, fre", 0, null)]
	[InlineData("", "eng:f, spa", 0, null)] // no language chosen
	[InlineData("", "eng:f, spa, eng", 0, 2)] // the forced track's own language
	[InlineData("", "eng:f, spa:d, eng", 0, 2)] // not the other language's, marked default or not
	// the forced lines are in another language than the profile's: either language's whole dialogue, the profile's first
	[InlineData("eng", "spa:f, spa, eng", 0, 2)]
	[InlineData("eng", "spa:f, spa", 0, 1)]
	[InlineData("eng", "spa:f, fre", 0, null)]
	// the profile's language in its other form
	[InlineData("fr", "fre:f, spa, fra", 0, 2)]
	// a forced track with no language tag: a whole one with none, or the profile's; never a guess
	[InlineData("", ":f, eng", 0, null)]
	[InlineData("", ":f, spa, :", 0, 2)]
	[InlineData("eng", ":f, spa, eng", 0, 2)]
	[InlineData("eng", ":f, spa", 0, null)]
	// two whole tracks to go to: the one marked default
	[InlineData("eng", "eng:f, eng, eng:d", 0, 2)]
	public void WholeInsteadOf_IsOnlyForAForcedTrackWithItsOwnWholeDialogue(string wanted, string tracks, int showing, int? expected)
	{
		var all = List(tracks);
		var index = showing < all.Count ? all[showing].Index : showing;
		foreach (var heard in new[] { "", "eng", "spa", "jpn" }) // the audio's language never widens it
		{
			Assert.Equal(expected is { } at ? all[at].Index : (int?)null, SubtitleStartRule.WholeInsteadOf(index, SubtitleStartRule.Code(wanted), SubtitleStartRule.Code(heard), all));
		}
	}

	[Fact]
	public void Candidates_AreEachModesTracks_TheBestFirst()
	{
		var all = List("eng:f, spa, eng, eng:d, fre:f");
		int[] Places(UserConfiguration_SubtitleMode mode, string wanted, string heard) =>
			[.. SubtitleStartRule.Candidates(mode, SubtitleStartRule.Code(wanted), SubtitleStartRule.Code(heard), all).Select(x => x.Index - 10)];

		Assert.Empty(Places(UserConfiguration_SubtitleMode.None, "eng", "eng"));
		Assert.Equal([3, 2, 0], Places(UserConfiguration_SubtitleMode.Always, "eng", "eng"));
		Assert.Equal([0], Places(UserConfiguration_SubtitleMode.OnlyForced, "eng", "jpn"));
		Assert.Equal([0], Places(UserConfiguration_SubtitleMode.Smart, "eng", "eng")); // the audio is in the language: only the forced lines
		Assert.Equal([3, 2, 0], Places(UserConfiguration_SubtitleMode.Smart, "eng", "jpn"));
		Assert.Equal([4], Places(UserConfiguration_SubtitleMode.OnlyForced, "", "fre")); // no language chosen: the forced lines that go with the audio
		Assert.Equal([0, 3, 4], Places(UserConfiguration_SubtitleMode.Default, "", "eng"));
	}

	[Theory]
	[InlineData(true, null, true)]
	[InlineData(false, null, false)]
	[InlineData(false, "Forced", true)]
	[InlineData(false, "Signs & Songs", true)]
	[InlineData(false, "English Signs/Songs", true)]
	[InlineData(false, "Songs", true)]
	[InlineData(false, "signs and songs only", true)]
	[InlineData(false, "Full, songs translated", false)]
	[InlineData(false, "Full Subtitles", false)]
	[InlineData(false, "SDH", false)]
	[InlineData(false, "Director's Commentary", false)]
	public void IsPartial_IsAForcedOrSignsAndSongsTrack(bool forced, string? title, bool expected) => Assert.Equal(expected, TrackLabels.IsPartial(forced, title));
}
