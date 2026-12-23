using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the subtitle usability review, finding 1): the subtitle and audio keys say what they did, in the line where
/// the speed and the volume show. The words are pinned here: "Subtitles: English", "Subtitles: off", "Audio: Japanese (5.1)".
/// </summary>
public sealed class PlayerTrackNoticeTests
{
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly MpvControlsViewModel _vm;

	public PlayerTrackNoticeTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero))
		{
			PreferredSubtitleLanguage = () => "eng",
		};
	}

	private static readonly BridgeTrack Japanese51 = new(1, "jpn", "Japanese - DTS - 5.1 - Default", Codec: "dts", Channels: 6, IsDefault: true);
	private static readonly BridgeTrack EnglishStereo = new(2, "eng", "English - AAC - Stereo", Codec: "aac", Channels: 2);
	private static readonly BridgeTrack Spanish = new(3, "spa", "Spanish - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack English = new(4, "eng", "English - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack EnglishCaptions = new(5, "eng", "English - SUBRIP - SDH", StreamTitle: "SDH", Codec: "subrip", IsHearingImpaired: true);
	private static readonly BridgeTrack EnglishForced = new(6, "eng", "English - SUBRIP - Forced", Codec: "subrip", IsForced: true);

	private void Tracks(IReadOnlyList<BridgeTrack> audio, IReadOnlyList<BridgeTrack> subtitles) =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Tracks, System.Text.Json.JsonSerializer.SerializeToNode(new BridgeTracks(audio, subtitles), Bridge.JsonOptions)));

	private void Playing(int? audio, int? subtitle) => _vm.OnState(new BridgeState { State = Bridge.States.Playing, AudioStreamIndex = audio, SubtitleStreamIndex = subtitle });

	// what is on screen after a key: the line, or null when none shows
	private string? Press(int key)
	{
		Assert.True(_vm.HandleKey(key));
		return _vm.ToastVisible ? _vm.ToastText : null;
	}

	private const int C = MpvControlsViewModel.Keys.C, V = MpvControlsViewModel.Keys.V, B = MpvControlsViewModel.Keys.B;

	[Fact]
	public void C_SaysWhichTrackCameOn_AndThatTheyAreOff()
	{
		Tracks([Japanese51], [Spanish, English, EnglishCaptions]);
		Playing(audio: 1, subtitle: -1);

		Assert.Equal("Subtitles: English", Press(C));
		Assert.Equal("Subtitles: off", Press(C));
		Assert.Equal("Subtitles: English", Press(C));
	}

	/// <summary>
	/// Nixie 1.22: a gamepad's X is C, by the same action (the key map sends both to it, so they cannot drift apart): the same
	/// lines, the same commands to the backend, in the full window and in the mini player; and with no subtitles the same words.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void XOnAGamepad_DoesWhatCDoes_AndSaysTheSame(bool mini)
	{
		const int X = MpvControlsViewModel.Keys.GamepadX;
		Assert.Equal(0xC5, X); // VK_GAMEPAD_X
		Assert.Equal(MpvControlsViewModel.ActionFor(C, false, false, false), MpvControlsViewModel.ActionFor(X, false, false, false));
		Tracks([Japanese51], [Spanish, English, EnglishCaptions]);
		Playing(audio: 1, subtitle: -1);
		_vm.IsMini = mini;

		Assert.Equal("Subtitles: English", Press(X));
		Assert.Equal("Subtitles: off", Press(X));
		// mixed with the keyboard: one state, whichever turned it
		Assert.Equal("Subtitles: English", Press(C));
		Assert.Equal("Subtitles: off", Press(X));
		Assert.Equal(new[] { 4, -1, 4, -1 }, _sent.Where(x => x.Command == Bridge.Commands.SetSubtitle).Select(x => (int)x.Args!["index"]!).ToArray());

		Tracks([Japanese51], []);
		Assert.Equal("This title has no subtitles", Press(X));
	}

	[Fact]
	public void V_NamesEachTrackItPasses_SoTwoOfOneLanguageReadApart()
	{
		Tracks([Japanese51], [Spanish, English, EnglishCaptions, EnglishForced]);
		Playing(audio: 1, subtitle: -1);

		Assert.Equal("Subtitles: Spanish", Press(V));
		Assert.Equal("Subtitles: English", Press(V));
		Assert.Equal("Subtitles: English (CC)", Press(V));
		Assert.Equal("Subtitles: English (Forced)", Press(V));
		Assert.Equal("Subtitles: off, foreign-language lines too", Press(V)); // off from the forced track: the backend keeps those off too
		Assert.Equal("Subtitles: Spanish", Press(V));
	}

	[Fact]
	public void B_NamesTheAudioTrack()
	{
		Tracks([Japanese51, EnglishStereo], [English]);
		Playing(audio: 2, subtitle: -1);

		Assert.Equal("Audio: Japanese (5.1)", Press(B));
		Assert.Equal("Audio: English", Press(B));
	}

	[Fact]
	public void B_WithOneTrack_NamesItAndSaysItIsTheOnlyOne_AndSendsNothing()
	{
		Tracks([Japanese51], [English]);
		Playing(audio: 1, subtitle: -1);

		Assert.Equal("Audio: Japanese (5.1), the only track", Press(B));
		Assert.Empty(_sent);
	}

	[Fact]
	public void TheSubtitleKeys_InATitleWithNone_SaySo_OnceItsTracksAreKnown()
	{
		Playing(audio: 1, subtitle: null);
		Assert.Null(Press(C)); // the tracks have not come yet: nothing is known, nothing is said
		Assert.Null(Press(V));

		Tracks([Japanese51], []);
		Assert.Equal("This title has no subtitles", Press(C));
		Assert.Equal("This title has no subtitles", Press(V));
		Assert.Empty(_sent);
	}

	[Fact]
	public void TheNextTitle_IsNotSaidToHaveNone_BeforeItsOwnTracksCome()
	{
		Tracks([Japanese51], [English]);
		Playing(audio: 1, subtitle: -1);

		_vm.OnItem(new BridgeItem("next", "Next", "Episode"));

		Assert.Null(Press(C));
		Assert.Null(Press(V));
	}

	[Fact]
	public void C_WhileAForcedTrackShows_NamesTheWholeTrackItTurnedOn()
	{
		Tracks([EnglishStereo], [Spanish, English, EnglishForced]);
		Playing(audio: 2, subtitle: EnglishForced.Index);

		Assert.Equal("Subtitles: English", Press(C));
		Assert.Equal("Subtitles: off", Press(C)); // from the whole track: the forced lines of later titles stay
	}

	[Fact]
	public void C_TurningTheOnlyForcedTrackOff_SaysTheForcedLinesGoToo()
	{
		Tracks([EnglishStereo], [EnglishForced]);
		Playing(audio: 2, subtitle: EnglishForced.Index);

		Assert.Equal("Subtitles: off, foreign-language lines too", Press(C));
		Assert.Equal("Subtitles: English (Forced)", Press(C));
	}

	[Fact]
	public void TheMenusPicks_ShowNoLine_TheMenuShowsItsOwnCheck()
	{
		Tracks([Japanese51, EnglishStereo], [Spanish, English]);
		Playing(audio: 1, subtitle: -1);

		_ = _vm.SetSubtitle(English.Index);
		_ = _vm.SetAudio(EnglishStereo.Index);
		_ = _vm.SetSubtitle(-1);

		Assert.False(_vm.ToastVisible);
		Assert.Equal(3, _sent.Count);
	}

	[Fact]
	public void TheLine_TakesTheVolumeIndicatorsPlace_AndGoesAfterItsTime()
	{
		Tracks([Japanese51], [English]);
		Playing(audio: 1, subtitle: -1);

		Press(C);

		Assert.True(_vm.ToastVisible);
		Assert.False(_vm.VolumeIndicatorVisible);
		Assert.True(_vm.AnythingVisible, "the line shows while the bars are hidden");
	}

	[Fact]
	public void TheWords_ArePinned()
	{
		Assert.Equal("Subtitles: off", MpvControlsViewModel.SubtitlesOffNotice);
		Assert.Equal("Subtitles: off, foreign-language lines too", MpvControlsViewModel.SubtitlesOffForcedNotice);
		Assert.Equal("This title has no subtitles", MpvControlsViewModel.NoSubtitlesNotice);
		Assert.Equal("Subtitles: English (CC)", MpvControlsViewModel.SubtitlesNotice("English (CC)"));
		Assert.Equal("Audio: Japanese (5.1)", MpvControlsViewModel.AudioNotice("Japanese (5.1)"));
		Assert.Equal("Audio: Japanese (5.1), the only track", MpvControlsViewModel.AudioNotice("Japanese (5.1)", only: true));
	}
}
