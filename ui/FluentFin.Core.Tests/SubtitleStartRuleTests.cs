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
			return new SubtitleFacts(10 + i, SubtitleStartRule.Code(parts[0]), marks.Contains('f'), marks.Contains('d'));
		})];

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
	[InlineData("eng", "eng:f, fre", 0, 1)] // none in that language: the rule's next (here the first whole track)
	[InlineData("eng", "eng:f", 0, null)] // nothing whole: there is nothing to go to
	[InlineData("eng", "eng:f, eng", 1, null)] // a whole track shows: nothing instead of it
	[InlineData("eng", "eng:f, eng", 99, null)] // a track that is not there
	public void WholeInsteadOf_IsOnlyForAForcedTrackWithAWholeOne(string wanted, string tracks, int showing, int? expected)
	{
		var all = List(tracks);
		var index = showing < all.Count ? all[showing].Index : showing;
		Assert.Equal(expected is { } at ? all[at].Index : (int?)null, SubtitleStartRule.WholeInsteadOf(index, SubtitleStartRule.Code(wanted), "", all));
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
